// The source map page's "Edit names" tab (reports/source-map.html): rename element ids and their own CSS classes, and edit
// role and aria-* attributes, in the run's index.html, styles/uxc.css and artifacts/source-map.json, in place.
//
// Files are read and written through the File System Access API (Chrome, Edge: the reader picks the output folder once);
// elsewhere the folder is read through a folder picker and the changed files are downloaded. Nothing is fetched or sent.
// Edits change only the attributes and selectors they name: every other byte of the files is kept, so a diff shows exactly
// the renames. Every edit is also recorded in edits/names.json, cumulatively.
(function () {
  "use strict";

  // ---- Core: text in, text out (no DOM), so the browser tests can drive it directly ----------------------------------

  const REFERENCES = ["for", "aria-labelledby", "aria-describedby", "aria-controls", "aria-owns", "aria-flowto", "aria-details",
    "aria-errormessage", "aria-activedescendant", "headers", "list", "form"];
  const ID = /^[A-Za-z][A-Za-z0-9_-]*$/;
  const CLASS = /^-?[A-Za-z_][A-Za-z0-9_-]*$/;
  const ARIA = /^(role|aria-[a-z]+)$/;
  const REVIEW = "data-uxc-aria";
  const VOID = new Set(["input", "img", "br", "hr", "meta", "link", "source", "col", "wbr"]);
  const TAG = /<([a-zA-Z][a-zA-Z0-9-]*)((?:\s+[^\s=>"'\/]+(?:\s*=\s*"[^"]*")?)*)\s*(\/?)>/g;
  const ATTRIBUTE = /\s+([^\s=>"'\/]+)(?:\s*=\s*"([^"]*)")?/g;

  function decode(s) {
    return s.replace(/&(#x[0-9a-fA-F]+|#[0-9]+|amp|lt|gt|quot|apos);/g, (m, e) =>
      e === "amp" ? "&" : e === "lt" ? "<" : e === "gt" ? ">" : e === "quot" ? "\"" : e === "apos" ? "'"
        : String.fromCodePoint(e[1] === "x" ? parseInt(e.slice(2), 16) : parseInt(e.slice(1), 10)));
  }

  function encode(s) {
    return s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;").replace(/'/g, "&#x27;");
  }

  // Every start tag with its position and attributes (values decoded; null for a boolean attribute).
  function tags(html) {
    const found = [];
    TAG.lastIndex = 0;
    for (let m; (m = TAG.exec(html)) !== null;) {
      const attributes = [];
      ATTRIBUTE.lastIndex = 0;
      for (let a; (a = ATTRIBUTE.exec(m[2])) !== null;) {
        attributes.push({ name: a[1].toLowerCase(), value: a[2] === undefined ? null : decode(a[2]) });
      }
      found.push({ start: m.index, end: m.index + m[0].length, name: m[1].toLowerCase(), attributes, selfClosing: m[3] === "/" });
    }
    return found;
  }

  function serialize(tag) {
    return "<" + tag.name + tag.attributes.map(a => a.value === null ? " " + a.name : " " + a.name + "=\"" + encode(a.value) + "\"").join("")
      + (tag.selfClosing ? " />" : ">");
  }

  const get = (tag, name) => { const a = tag.attributes.find(x => x.name === name); return a ? a.value : undefined; };

  // The text right after a start tag, for a preview (up to the next tag).
  function textAfter(html, tag) {
    const next = html.indexOf("<", tag.end);
    return decode(html.slice(tag.end, next < 0 ? html.length : next)).replace(/\s+/g, " ").trim();
  }

  // The body's elements: id, tag, classes, role and aria-* attributes, preview text.
  function elements(html) {
    const open = html.search(/<body[\s>]/i), close = html.search(/<\/body>/i);
    return tags(html).filter(t => t.start >= open && (close < 0 || t.start < close) && t.name !== "script").map(t => ({
      id: get(t, "id") ?? null,
      tag: t.name,
      classes: (get(t, "class") ?? "").split(/\s+/).filter(Boolean),
      aria: Object.fromEntries(t.attributes.filter(a => ARIA.test(a.name) || a.name === REVIEW).map(a => [a.name, a.value ?? ""])),
      text: VOID.has(t.name) ? "" : textAfter(html, t),
    }));
  }

  // Applies `fn` to the selector preludes of a stylesheet only (never to declarations, strings or comments), keeping the
  // rest byte for byte. Conditional group rules (@media, @supports, @container, @layer, @document) hold rules; any other
  // block (@font-face, @keyframes and declaration blocks) is copied as it is.
  function mapSelectors(css, fn) {
    let out = "", i = 0, prelude = "";
    const groups = /^@(media|supports|container|layer|document|scope)\b/i;
    const skipBlock = () => {   // css[i] is "{": copy to its matching "}"
      let depth = 0, from = i;
      for (; i < css.length; i++) {
        const c = css[i];
        if (c === "/" && css[i + 1] === "*") { const e = css.indexOf("*/", i + 2); i = e < 0 ? css.length : e + 1; continue; }
        if (c === "\"" || c === "'") { for (i++; i < css.length && css[i] !== c; i++) { if (css[i] === "\\") i++; } continue; }
        if (c === "{") depth++;
        else if (c === "}" && --depth === 0) { i++; break; }
      }
      out += css.slice(from, i);
    };
    let depth = 0;
    while (i < css.length) {
      const c = css[i];
      if (c === "/" && css[i + 1] === "*") {
        const e = css.indexOf("*/", i + 2), end = e < 0 ? css.length : e + 2;
        prelude += css.slice(i, end); i = end; continue;
      }
      if (c === "{") {
        const trimmed = prelude.trim();
        if (trimmed.startsWith("@") && groups.test(trimmed)) { out += prelude + "{"; prelude = ""; i++; depth++; continue; }
        out += trimmed.startsWith("@") ? prelude : withComments(prelude, fn);
        prelude = "";
        skipBlock();
        continue;
      }
      if (c === "}" && depth > 0) { out += prelude + "}"; prelude = ""; i++; depth--; continue; }
      if (c === ";" && prelude.trim().startsWith("@")) { out += prelude + ";"; prelude = ""; i++; continue; }   // @import, @charset
      prelude += c; i++;
    }
    return out + prelude;
  }

  // Applies fn to a prelude's text outside its comments.
  function withComments(prelude, fn) {
    return prelude.split(/(\/\*[\s\S]*?\*\/)/).map((part, k) => k % 2 === 1 ? part : fn(part)).join("");
  }

  const escapeRegExp = s => s.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");

  function renameInSelectors(css, ids, classes) {
    if (ids.size === 0 && classes.size === 0) return css;
    return mapSelectors(css, sel => {
      for (const [from, to] of classes) sel = sel.replace(new RegExp("\\." + escapeRegExp(from) + "(?![A-Za-z0-9_-])", "g"), "." + to);
      for (const [from, to] of ids) sel = sel.replace(new RegExp("#" + escapeRegExp(from) + "(?![A-Za-z0-9_-])", "g"), "#" + to);
      return sel;
    });
  }

  // The problems with a set of edits, in words; none when they can be applied.
  // edits: [{ id, newId?, cls?, newCls?, aria?: { name: value | null } }], keyed by each element's current id.
  function check(files, edits) {
    const problems = [];
    const all = elements(files.html);
    const ids = new Set(all.map(e => e.id).filter(Boolean));
    const classes = new Set(all.flatMap(e => e.classes));
    const finalIds = new Map([...ids].map(i => [i, i]));
    for (const e of edits) {
      if (!ids.has(e.id)) problems.push(`#${e.id} is not in index.html any more; reopen the folder.`);
      if (e.newId !== undefined && e.newId !== e.id) {
        if (!ID.test(e.newId)) problems.push(`"${e.newId}" is not a valid id: start with a letter; letters, digits, - and _ only.`);
        finalIds.set(e.id, e.newId);
      }
      if (e.newCls !== undefined && e.newCls !== e.cls) {
        if (!CLASS.test(e.newCls)) problems.push(`"${e.newCls}" is not a valid class name: letters, digits, - and _ only, not starting with a digit.`);
        else if (classes.has(e.newCls) && !edits.some(o => o.cls === e.newCls && o.newCls !== undefined && o.newCls !== o.cls)) {
          problems.push(`.${e.newCls} is already used on the page: renaming .${e.cls} to it would merge their styles.`);
        }
      }
      for (const name of Object.keys(e.aria ?? {})) {
        if (!ARIA.test(name)) problems.push(`"${name}" is not role or an aria-* attribute.`);
      }
    }
    const seen = new Map();
    for (const [, v] of finalIds) seen.set(v, (seen.get(v) ?? 0) + 1);
    for (const [v, n] of seen) if (n > 1) problems.push(`The id "${v}" would be used ${n} times; ids must be unique.`);
    const renamed = edits.filter(e => e.newCls !== undefined && e.newCls !== e.cls).map(e => e.newCls);
    if (new Set(renamed).size !== renamed.length) problems.push("Two classes would get the same new name.");
    return problems;
  }

  // The files with the edits applied: { html, css, map, names } (map and names as text; names is the cumulative log).
  function apply(files, edits, today) {
    const problems = check(files, edits);
    if (problems.length > 0) throw new Error(problems.join("\n"));
    const ids = new Map(edits.filter(e => e.newId !== undefined && e.newId !== e.id).map(e => [e.id, e.newId]));
    const classes = new Map(edits.filter(e => e.newCls !== undefined && e.newCls !== e.cls && e.cls).map(e => [e.cls, e.newCls]));
    const attributes = new Map(edits.filter(e => e.aria && Object.keys(e.aria).length > 0).map(e => [e.id, e.aria]));

    // index.html: only the start tags that change are rewritten.
    let html = "", at = 0;
    for (const tag of tags(files.html)) {
      let changed = false;
      const own = get(tag, "id");
      const next = { ...tag, attributes: tag.attributes.map(a => ({ ...a })) };
      for (const a of next.attributes) {
        if (a.value === null) continue;
        if (a.name === "id" && ids.has(a.value)) { a.value = ids.get(a.value); changed = true; }
        else if (REFERENCES.includes(a.name)) {
          const v = a.value.split(/\s+/).filter(Boolean).map(t => ids.get(t) ?? t).join(" ");
          if (v !== a.value.trim()) { a.value = v; changed = true; }
        } else if (a.name === "class") {
          const v = a.value.split(/\s+/).filter(Boolean).map(t => classes.get(t) ?? t).join(" ");
          if (v !== a.value.trim()) { a.value = v; changed = true; }
        }
      }
      const set = own !== undefined && own !== null ? attributes.get(own) : undefined;
      if (set) {
        for (const [name, value] of Object.entries(set)) {
          const i = next.attributes.findIndex(a => a.name === name);
          if (value === null) { if (i >= 0) { next.attributes.splice(i, 1); changed = true; } }
          else if (i >= 0) { if (next.attributes[i].value !== value) { next.attributes[i].value = value; changed = true; } }
          else { next.attributes.push({ name, value }); changed = true; }
          if (value !== null && (name === "aria-label" || name === "aria-labelledby")) {   // a reviewed name is no longer a placeholder
            const r = next.attributes.findIndex(a => a.name === REVIEW);
            if (r >= 0) { next.attributes.splice(r, 1); changed = true; }
          }
        }
      }
      if (changed) { html += files.html.slice(at, tag.start) + serialize(next); at = tag.end; }
    }
    html += files.html.slice(at);

    const css = renameInSelectors(files.css, ids, classes);

    // source-map.json: each entry's id, selector and classes.
    const doc = JSON.parse(files.map);
    for (const entry of doc.payload.entries) {
      if (ids.has(entry.id)) {
        if (entry.selector === "#" + entry.id) entry.selector = "#" + ids.get(entry.id);
        entry.id = ids.get(entry.id);
      }
      entry.classes = entry.classes.map(c => classes.get(c) ?? c);
      if (entry.selector.startsWith(".") && classes.has(entry.selector.slice(1))) entry.selector = "." + classes.get(entry.selector.slice(1));
    }
    const map = JSON.stringify(doc, null, 2) + "\n";

    // edits/names.json: from the generated names to the current ones (a name renamed twice keeps its first name as key).
    const log = files.names ? JSON.parse(files.names) : { ids: {}, classes: {}, attributes: {} };
    const chain = (table, from, to) => {
      const origin = Object.keys(table).find(k => table[k] === from) ?? from;
      if (origin === to) delete table[origin]; else table[origin] = to;
    };
    for (const [from, to] of ids) {
      chain(log.ids, from, to);
      for (const key of Object.keys(log.attributes)) if (key === from) { log.attributes[to] = log.attributes[key]; delete log.attributes[key]; }
    }
    for (const [from, to] of classes) chain(log.classes, from, to);
    for (const [id, set] of attributes) {
      const key = ids.get(id) ?? id;
      log.attributes[key] = { ...(log.attributes[key] ?? {}), ...set };
    }
    log.updated = today;
    const names = JSON.stringify(sortKeys(log), null, 2) + "\n";
    return { html, css, map, names };
  }

  function sortKeys(v) {
    if (Array.isArray(v)) return v.map(sortKeys);
    if (v && typeof v === "object") return Object.fromEntries(Object.keys(v).sort().map(k => [k, sortKeys(v[k])]));
    return v;
  }

  // The rows of the editor: one per source map entry, with the element's current attributes from index.html.
  function rows(files) {
    const byId = new Map(elements(files.html).filter(e => e.id).map(e => [e.id, e]));
    return JSON.parse(files.map).payload.entries.map(entry => {
      const el = byId.get(entry.id);
      return {
        id: entry.id,
        tag: entry.tag,
        cls: entry.selector.startsWith(".") ? entry.selector.slice(1) : null,
        semanticId: entry.semanticId ?? null,
        aria: el ? el.aria : {},
        text: el ? el.text : "",
        missing: !el,
      };
    });
  }

  const core = { tags, elements, mapSelectors, renameInSelectors, check, apply, rows, decode, encode };
  if (typeof window === "undefined") { if (typeof module !== "undefined") module.exports = core; return; }
  window.uxcNames = core;

  // ---- The editor --------------------------------------------------------------------------------------------------------

  const PATHS = { html: "index.html", css: "styles/uxc.css", map: "artifacts/source-map.json", names: "edits/names.json" };
  const COMMON = ["role", "aria-label", "aria-labelledby", "aria-describedby", "aria-hidden", "aria-live", "aria-required",
    "aria-expanded", "aria-controls", "aria-current", "aria-disabled", "aria-invalid", "aria-haspopup", "aria-pressed",
    "aria-selected", "aria-checked", "aria-modal", "aria-orientation", "aria-roledescription", "aria-description"];
  const $ = id => document.getElementById(id);
  const state = { files: null, folder: null, rows: [], edits: new Map(), writer: null };
  const ui = { status: $("ed-status"), body: $("ed-body"), rows: $("ed-rows"), save: $("ed-save"), reset: $("ed-reset"), filter: $("ed-filter"), problems: $("ed-problems") };
  if (!ui.rows) return;

  const say = (text, kind) => { ui.status.textContent = text; ui.status.className = "ed-status" + (kind ? " " + kind : ""); };
  const el = (name, props, ...children) => {
    const e = document.createElement(name);
    Object.assign(e, props ?? {});
    for (const c of children) e.append(c);
    return e;
  };

  async function readHandle(dir, path) {
    let d = dir;
    const parts = path.split("/");
    for (const p of parts.slice(0, -1)) d = await d.getDirectoryHandle(p);
    return (await (await d.getFileHandle(parts[parts.length - 1])).getFile()).text();
  }

  async function writeHandle(dir, path, text) {
    let d = dir;
    const parts = path.split("/");
    for (const p of parts.slice(0, -1)) d = await d.getDirectoryHandle(p, { create: true });
    const w = await (await d.getFileHandle(parts[parts.length - 1], { create: true })).createWritable();
    await w.write(text);
    await w.close();
  }

  // Opens texts { html, css, map, names? } read from the folder.
  function open(files, writer, where) {
    state.files = files;
    state.writer = writer;
    state.rows = rows(files);
    state.edits.clear();
    ui.body.hidden = false;
    render();
    say(`Opened ${where}: ${state.rows.length} elements.` + (writer.inPlace ? " Changes are saved into the folder." : " Changes are downloaded; put them back into the folder."), "ok");
  }

  async function openFolder() {
    if (typeof window.showDirectoryPicker !== "function") { $("ed-pick").click(); return; }
    try {
      const dir = await window.showDirectoryPicker({ id: "uxc-run", mode: "readwrite" });
      const files = await readAll(path => readHandle(dir, path));
      open(files, { inPlace: true, write: (path, text) => writeHandle(dir, path, text) }, dir.name);
    } catch (e) {
      if (e && e.name === "AbortError") return;
      say(String(e && e.message || e), "bad");
    }
  }

  async function readAll(read) {
    const files = {};
    for (const [key, path] of Object.entries(PATHS)) {
      try { files[key] = await read(path); } catch (e) {
        if (key === "names") continue;
        throw new Error(`This folder has no ${path}. Pick the output folder of a uxc generate run (the one holding index.html), not reports/.`);
      }
    }
    return files;
  }

  // Browsers without the File System Access API: the folder is read from a folder picker and changes are downloaded.
  async function pickedFolder(event) {
    const list = [...event.target.files];
    if (list.length === 0) return;
    const root = list[0].webkitRelativePath.split("/")[0];
    const byPath = new Map(list.map(f => [f.webkitRelativePath.split("/").slice(1).join("/"), f]));
    try {
      const files = await readAll(async path => { const f = byPath.get(path); if (!f) throw new Error(path); return f.text(); });
      open(files, { inPlace: false, write: download }, root);
    } catch (e) { say(String(e.message || e), "bad"); }
    event.target.value = "";
  }

  function download(path, text) {
    const a = el("a", { href: URL.createObjectURL(new Blob([text], { type: "text/plain" })), download: path.split("/").pop() });
    document.body.append(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(a.href), 1000);
  }

  function edit(row) {
    if (!state.edits.has(row.id)) state.edits.set(row.id, { id: row.id, cls: row.cls ?? undefined, aria: {} });
    return state.edits.get(row.id);
  }

  // The edits that change something, in row order.
  function pending() {
    const list = [];
    for (const row of state.rows) {
      const e = state.edits.get(row.id);
      if (!e) continue;
      const out = { id: row.id };
      if (e.newId !== undefined && e.newId !== row.id) out.newId = e.newId;
      if (row.cls && e.newCls !== undefined && e.newCls !== row.cls) { out.cls = row.cls; out.newCls = e.newCls; }
      const aria = Object.fromEntries(Object.entries(e.aria).filter(([k, v]) => (v === null ? k in row.aria : row.aria[k] !== v)));
      if (Object.keys(aria).length > 0) out.aria = aria;
      if (Object.keys(out).length > 1) list.push(out);
    }
    return list;
  }

  function refresh() {
    const list = pending();
    const problems = list.length > 0 ? check(state.files, list) : [];
    ui.problems.replaceChildren(...problems.map(p => el("li", { textContent: p })));
    ui.problems.hidden = problems.length === 0;
    ui.save.disabled = list.length === 0 || problems.length > 0;
    ui.reset.disabled = list.length === 0;
    ui.save.textContent = list.length === 0 ? "Save changes" : `Save ${list.length} change${list.length === 1 ? "" : "s"}`;
  }

  function field(value, placeholder, onInput, label) {
    const input = el("input", { type: "text", value: value ?? "", placeholder: placeholder ?? "", spellcheck: false, className: "ed-input" });
    input.setAttribute("aria-label", label);
    input.addEventListener("input", () => { onInput(input.value.trim()); input.classList.toggle("changed", input.value.trim() !== (value ?? "")); refresh(); });
    return input;
  }

  function render() {
    const query = ui.filter.value.trim().toLowerCase();
    const shown = state.rows.filter(r => !query || [r.id, r.tag, r.cls ?? "", r.text, r.semanticId ?? "", ...Object.values(r.aria)].join(" ").toLowerCase().includes(query));
    ui.rows.replaceChildren(...shown.map(row => {
      const e = state.edits.get(row.id);
      const what = el("td", {}, el("code", { textContent: row.tag }));
      what.dataset.label = "Element";
      if (row.text) what.append(" ", el("span", { className: "ed-text", textContent: row.text.length > 60 ? row.text.slice(0, 57) + "…" : row.text }));
      if (row.semanticId) what.append(el("span", { className: "ed-sem", textContent: row.semanticId }));
      if (row.missing) what.append(el("span", { className: "pill no", textContent: "not in index.html" }));

      const id = el("td", {}, field(e?.newId ?? row.id, "", v => { edit(row).newId = v; }, `Id of ${row.id}`));
      id.dataset.label = "Id";
      const cls = el("td", {}, row.cls ? field(e?.newCls ?? row.cls, "", v => { edit(row).newCls = v; }, `Class of ${row.id}`) : el("span", { className: "none", textContent: "styled by its id" }));
      cls.dataset.label = "Own class";

      const aria = el("td", { className: "ed-aria" });
      aria.dataset.label = "Role and ARIA";
      for (const [name, value] of Object.entries(row.aria)) {
        if (name === REVIEW) { aria.append(el("span", { className: "pill warn", textContent: "name to review", title: "uxc guessed this name: check it" })); continue; }
        const current = e && name in e.aria ? (e.aria[name] ?? "") : value;
        aria.append(el("label", { className: "ed-attr" }, el("span", { textContent: name }),
          field(current, "(empty: remove)", v => { edit(row).aria[name] = v === "" ? null : v; }, `${name} of ${row.id}`)));
      }
      const name = el("input", { type: "text", placeholder: "add role or aria-…", spellcheck: false, className: "ed-input ed-name" });
      name.setAttribute("list", "ed-common");
      name.setAttribute("aria-label", `New attribute of ${row.id}`);
      const value = field("", "value", () => { }, `New attribute value of ${row.id}`);
      const add = () => {
        const n = name.value.trim(), v = value.value.trim();
        const a = edit(row).aria;
        for (const k of Object.keys(a)) if (!(k in row.aria) && k !== n) delete a[k];
        if (n && v) a[n] = v;
        refresh();
      };
      name.addEventListener("input", add);
      value.addEventListener("input", add);
      aria.append(el("div", { className: "ed-add" }, name, value));
      return el("tr", {}, what, id, cls, aria);
    }));
    $("ed-shown").textContent = shown.length === state.rows.length ? `${state.rows.length} elements` : `${shown.length} of ${state.rows.length} elements`;
    refresh();
  }

  async function save() {
    const list = pending();
    let result;
    try { result = apply(state.files, list, new Date().toISOString().slice(0, 10)); } catch (e) { say(e.message, "bad"); return; }
    const changed = Object.entries(PATHS).filter(([key]) => result[key] !== state.files[key]);
    try {
      for (const [key, path] of changed) await state.writer.write(path, result[key]);
    } catch (e) { say(`Not saved: ${e.message || e}`, "bad"); return; }
    state.files = { html: result.html, css: result.css, map: result.map, names: result.names };
    state.rows = rows(state.files);
    state.edits.clear();
    render();
    say(`${state.writer.inPlace ? "Saved" : "Downloaded"} ${changed.map(([, p]) => p).join(", ")}.`
      + (state.writer.inPlace ? " Reload the generated page to see it." : " Replace those files in the output folder."), "ok");
  }

  $("ed-open").addEventListener("click", openFolder);
  $("ed-pick").addEventListener("change", pickedFolder);
  ui.filter.addEventListener("input", render);
  ui.save.addEventListener("click", save);
  ui.reset.addEventListener("click", () => { state.edits.clear(); render(); say("All unsaved changes undone.", "ok"); });
  $("ed-common").replaceChildren(...COMMON.map(v => el("option", { value: v })));
  if (typeof window.showDirectoryPicker !== "function") {
    $("ed-open").textContent = "Choose the output folder…";
    $("ed-mode").textContent = "This browser cannot save into a folder: changed files are downloaded, for you to put back into the output folder. Chrome and Edge save in place.";
  }
  // For tests: open texts directly, with a writer that collects what would be written.
  window.uxcNames.open = (files, writer) => open(files, writer, "the given files");
  window.uxcNames.save = save;
})();
