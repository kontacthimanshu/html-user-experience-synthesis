# uxc — Image Mock Up UX-to-HTML UX Generator (MVP - Complete (Feature Rich))

**Quick links:** [Quick start](#quick-start) · [Full walk-through](#full-walk-through-mock-up-to-finished-page) ·
[Commands](#commands) · [Features](#features) · [Output](#what-you-get) · [Reports](#run-reports) · [Exit codes](#exit-codes) ·
[Pipeline](#how-it-works) · [Repository](#repository) · [Docs](#specification-and-docs)

`uxc` turns a picture of a user interface (a mock-up) into a real web page. You give it a PNG, JPEG, WEBP, BMP, GIF,
TIFF or PXR file. It gives back semantic, responsive Bootstrap 5.3 HTML and a stylesheet measured from the pixels.

Then it checks its own work. It opens the page in a pinned Chrome, takes a screenshot, and compares it with your
mock-up pixel by pixel. Where they differ, it fixes the CSS and tries again.

- **Offline and repeatable.** No network, no CDN. The same input always gives byte-identical output.
- **Explainable on request.** Every decision records its evidence and the rule that made it. Generate with `--internals`
  and ask `uxc explain` why.
- **Lean by default.** The output folder holds the page, its fidelity report and its source map (with the name editor),
  nothing that shows how the mock-up was analysed. `--internals` adds the full analysis artefacts.
- **Nothing is lost.** Every region of the picture is accounted for. Anything it cannot understand is kept as an
  image, never dropped.

**Web portal.** `web/Uxc.Web` is an ASP.NET Core MVC site that sells conversions (USD 5 per mock-up, charged only at or above a configurable 95–99.9% fidelity bar, 95% as shipped, Razorpay, delivery by email). It runs this CLI as a child process; see [docs/web-portal.md](docs/web-portal.md). [azure-deploy/](azure-deploy/README.md) deploys it to Azure with one script.

## Quick start

You need: **.NET SDK 10.0.302** (pinned in `global.json`), **Git**, and **Windows x64 or Linux x64**. Python is
optional; it is only used to serve the result. For the Linux OCR packages, see
[quickstart.md](specs/001-pxr-ux-to-html/quickstart.md).

**1. Set up once**

```powershell
git submodule update --init --recursive
pwsh external/cssimg/tools/fetch-chrome.ps1     # pinned Chrome for Testing (hash-checked)
pwsh tools/fetch-tessdata.ps1                    # pinned OCR language data (hash-checked)
dotnet build Uxc.slnx -c Release -p:WarningsNotAsErrors="NU1902%3BNU1903"
```

**2. Make a `uxc` shortcut** (for the current shell)

```powershell
# PowerShell
function uxc { dotnet run --no-build -c Release --project src/Uxc.Cli -- @args }
```

```bash
# bash
uxc() { dotnet run --no-build -c Release --project src/Uxc.Cli -- "$@"; }
```

The shortcut runs the Release build from step 1 and does not rebuild. After pulling or changing code, run the
`dotnet build … -c Release` line again. Otherwise you get an old binary, which can report errors such as
"not implemented yet".

**3. Turn a mock-up into a page**

```powershell
uxc generate tests/golden/synthetic/login-basic/mockup.png --out out/login
python -m http.server -d out/login               # then open http://localhost:8000
```

Serve the page over HTTP rather than opening it from disk. The bundled Bootstrap is integrity-pinned, and browsers
drop it under `file://`.

## Full walk-through: mock-up to finished page

These commands take one mock-up through every step. Replace `my-design.png` with your own picture.

```powershell
# 1. Generate: analyse, generate HTML/CSS, render in Chrome, compare, and auto-correct.
#    --internals keeps the analysis artefacts that steps 3-5 read; leave it out for a lean, shareable output.
uxc generate my-design.png --out out/my-design --internals

#    Useful options:
#      --scale 2               the picture was exported at 2x (retina)
#      --threshold 0.995       stricter pass mark (default 0.99)
#      --interactive           include Bootstrap JS (tabs, accordions, modals)
#      --diagnostics           write overlay images that show what was found
#      --internals             also write the analysis artefacts (needed by explain, regenerate, validate)
#      --breakpoints sm,md     also render at these Bootstrap breakpoints to check responsiveness
#      --force                 replace an --out folder that is not an earlier uxc output
#    Re-running into the same --out replaces the earlier output automatically.

# 2. Look at the result.
python -m http.server -d out/my-design
#    out/my-design/reports/index.html   -> readable reports: score, differences, source map
#                                           (+ structure and decisions with --internals)

# 3. Ask why an element was read the way it was.
uxc explain out/my-design --at 120,240            # by pixel position
uxc explain out/my-design --element vom:00042 --all-candidates

# 4. Correct anything it got wrong, without touching the picture again.
#    Write overrides.json (see "Overrides" below), then regenerate:
uxc regenerate out/my-design --overrides overrides.json

# 5. Re-check the corrected page against the mock-up.
uxc validate out/my-design
```

Other ways in:

```powershell
uxc analyze my-design.png --out out/analysis     # stop after understanding; no page (for rule work)
uxc generate my-design.png --out out/x --rules my-rules/   # add your own recognition rules
uxc golden render page.html --out mockup.png     # make a test mock-up from an HTML page
uxc golden run --filter login-basic --twice      # run the test goldens and check determinism
```

## Commands

Full details are in [contracts/cli.md](specs/001-pxr-ux-to-html/contracts/cli.md).

| Command | What it does |
| --- | --- |
| `uxc generate <image> --out <dir>` | The whole job: analyse, generate HTML/CSS, render, compare and correct. |
| `uxc analyze <image> --out <dir>` | Analyse only. Writes the model files and their report pages, no generated page. |
| `uxc regenerate <run> [--overrides f]` | Rebuild HTML/CSS from a run's saved model, applying your overrides. Reads no pixels. Needs a `--internals` run. |
| `uxc validate <run>` | Re-render an output, compare it, optionally correct it, and rewrite the report. Needs a `--internals` run. |
| `uxc explain <run> --element <id>` / `--at x,y` | Show why an element got its type: evidence, rule and runners-up. Needs a `--internals` run. |
| `uxc rules list` / `uxc rules validate <path>` | List the active rules, or check your rule files against the schema. |
| `uxc golden run [--twice]` / `uxc golden render` | Run the test goldens, or render an HTML page into a test mock-up. |

Add `--json` to any command for machine-readable output.

## Features

### HTML controls

Each control becomes a real HTML element with the matching Bootstrap class, so keyboards and screen readers work.

| Seen in the picture | Generated as |
| --- | --- |
| Text box, password, number, search | `<input type="text / password / number / search" class="form-control">`, with placeholder or value |
| Multi-line text box | `<textarea class="form-control">` |
| Drop-down | `<select class="form-select">` with the shown option |
| List box | `<select multiple size="n">` with its rows and selection |
| Button (primary, secondary, danger, outline, icon-only, link-style) | `<button class="btn …">` |
| Checkbox, radio button | `<input type="checkbox / radio" class="form-check-input">`, checked state kept |
| Toggle switch | `<input type="checkbox" role="switch">` in `form-switch` |
| Slider | `<input type="range" class="form-range">` with its value |
| Progress bar | `<div class="progress" role="progressbar">` with its value |
| Link | `<a href="#">` |
| Label | `<label for="…">` tied to its control |
| Disabled, read-only, focused, checked | Matching HTML attributes |

### Text

| Seen in the picture | Generated as |
| --- | --- |
| Heading, section heading | `<h1>`–`<h6>`, levels by size |
| Paragraph, body text | `<p>` |
| Badge, tag or chip (with dismiss ×), status label | `<span class="badge">`, the × as its own button |
| Eyebrow/overline text, ribbon (rotated too), vertical text | Styled `<p>` / `<span>` |
| Decorative or watermark text | `<span aria-hidden="true">` |
| Font, size, weight, letter spacing, colour | Measured from the pixels and checked by rendering candidate fonts |
| Underline, strike-through, shadow, outline, gradient text | Matching CSS text effects |

Text is read with Tesseract OCR (on by default). Text it cannot read confidently is kept as an image.

### Images and icons

| Seen in the picture | Generated as |
| --- | --- |
| Photo or image | `<img>` cropped from the mock-up, with alt text from its caption |
| Icon | A Bootstrap Icons glyph when one matches, else a cropped image |
| Avatar | `<img>` cropped from the mock-up, with alt text |

### Containers and Bootstrap components

| Seen in the picture | Generated as |
| --- | --- |
| Card, panel | `.card` with `.card-body` |
| Form, field group, fieldset | `<form>`, grouped `<div>`, `<fieldset>` |
| Page section | `<section>` |
| Navigation bar, sidebar, toolbar | `<nav class="navbar">`, `<aside>`, `role="toolbar"` |
| Tabs | `.nav-tabs` with `role="tab"` buttons |
| Accordion | `.accordion` items, open/closed state kept |
| Table | `<table class="table">` with rows and cells |
| List | `<ul>` / `<li>` |
| Breadcrumb, pagination | Bootstrap `.breadcrumb` / `.pagination` with the current item |
| Alert, tooltip-like callout | `.alert` (`role="alert"`), `role="tooltip"` |
| Modal, dialog | `role="dialog" aria-modal="true"` |

### Layouts

| Layout | How it is built |
| --- | --- |
| Side by side | Bootstrap `.row` and 12-column `.col-*` classes that stack on small screens (below `md` by default) |
| Stacked | Normal block flow |
| Grid | Bootstrap columns when the grid fits 12 columns, CSS grid otherwise |
| Wrapping (tags, chips) | `d-flex flex-wrap` |
| Overlapping (badges on icons, floating parts) | `position: absolute` and `z-index`, only where things really overlap |
| Nested | Any mix of the above, inside each other |
| Responsive | The exact layout down to the stacking breakpoint (`md`, 768 px, by default): a narrower window scrolls, as the mock-up would. Below it, rows stack into one column |

### Custom and non-Bootstrap designs

- **Any visual style.** Colours, borders, corner radii, shadows and gradients are measured from the pixels into
  `uxc.css`. The page does not need to look like Bootstrap.
- **Low-contrast and white-on-white designs.** Boxes with no visible border are found from alignment and spacing.
- **Repeated styles become tokens.** Shared colours, sizes and patterns are collected into CSS variables and classes.
- **Unknown widgets are kept.** Anything not recognised confidently is reproduced as a styled `<div>` or an image, so
  the page still looks right.
- **Your own rules.** Recognition is driven by JSON rules in `rules/`. Add yours with `--rules`; see
  [authoring-rules.md](docs/authoring-rules.md).

### Overrides

Fix the reading of one element without editing code. Put the fixes in an `overrides.json`, then run
`uxc regenerate --overrides` or `uxc generate --overrides`. See [overrides.md](specs/001-pxr-ux-to-html/contracts/overrides.md).

| Kind | What it changes |
| --- | --- |
| `controlType` / `containerType` | What an element is (for example, "this is a TextInput") |
| `layout` | Its layout: horizontal, vertical or grid, columns, gap |
| `text` | The recognised text |
| `responsive` | Where its columns stack |
| `confidenceDecision` | Keep it generic, or accept a "probable" reading |

### Quality checks

- **Visual fidelity.** The page is rendered in pinned Chrome and compared with the mock-up. The default pass mark
  is 0.99 (`--threshold`).
- **Auto-correction.** Measured differences are turned into CSS fixes, for up to 5 rounds (`--max-iterations`).
- **Semantic accuracy.** Reported separately from fidelity, so a page can't pass by looking right with wrong elements.
- **Accessibility.** Native elements, tied labels, ARIA roles, names and relations (unlabelled fields named by their visible text, named landmarks and dialogs, icon buttons named after their icon, accordions linked to their panels) and keyboard focus wherever the control type allows. Guessed names carry `data-uxc-aria="todo"` for review.

## What you get

By default the output folder holds the page and only the reports you need to check and adjust it:

```text
out/my-design/
├── index.html                  the generated page
├── input-mock-up.png           your mock-up, copied here to compare with the page
├── styles/uxc.css              CSS measured from the mock-up
├── vendor/                     bundled Bootstrap (+ icons and JS only if used)
├── fonts/                      bundled fallback fonts actually used
├── assets/regions/             parts kept as images
├── artifacts/
│   ├── validation-report.json  fidelity score, pass mark, verdict, and where the page still differs
│   ├── source-map.json         every element's id, tag, selector, classes and the mock-up area it came from
│   └── render/                 Chrome screenshots of the generated page:
│                               page-at-source-width.png, plus one per --breakpoints
├── reports/                    readable pages: index.html, the fidelity report and the source map (with Edit names)
└── diagnostics/                overlays (only with --diagnostics)
```

With `--internals` the run also writes the analysis artefacts (`semantic-model.json`, `explanations.json`, `vom.json`,
`layout.json`, `design-tokens.json`, `ledger.json`, `candidates.json`, `spatial-graph.json`, `generation-inputs.json`,
`run-manifest.json`, the `.pxr` matrices), the full fidelity report and source map, CSS source-map comments, and a report
page for each. `uxc explain`, `uxc regenerate` and `uxc validate` read these, so they need a run written with `--internals`.

### Run reports

Every run writes `reports/`, readable pages for its report files. Open `reports/index.html`; it works straight
from disk, and the pages need no internet.

| Page | Shows |
| --- | --- |
| Fidelity report | The visual match against the pass mark, where the differences are, and your mock-up beside the browser's render |
| Source map | Every element of the page: its id, tag, CSS selector and classes, and the part of the mock-up it came from. Its **Edit names** tab renames ids and classes and edits ARIA (below) |
| Run summary | Inputs, tool and browser versions, and the steps the run took (`--internals` only) |
| Page structure | What each part was recognised as, how it nests, and its text (`--internals` only) |
| Decisions explained | Why each element got its type: the winning rule, the evidence, the alternatives (`--internals` only) |
| Design tokens, Layout | The repeated values, and how each container arranges its contents (`--internals` only) |
| Region accounting | What became of every patch of the mock-up (`--internals` only) |
| Visual elements, Recognition candidates, Spatial relationships, Generation inputs | The detailed working (`--internals` only) |

Each page has a **Report** tab and a **Field guide** tab. The guide explains every field in plain words, with its
technical name and an example. Long lists show their first 300 rows and link to the full JSON file. The pages adapt
to phone screens and to dark mode.

#### Renaming ids and classes, editing ARIA

Open `reports/source-map.html`, choose the **Edit names** tab and click **Open the output folder…** (pick the folder
holding `index.html`). Then, for any element:

- **Id**: rename it. Every reference follows: `label for`, `aria-labelledby`, `aria-describedby`, `aria-controls`, `#id`
  selectors.
- **Own class**: rename its `uxc-…` class, for example to your organisation's naming. Its rules in `styles/uxc.css`
  follow.
- **Role and ARIA**: change or remove an attribute (leave it empty), or add one. Names uxc guessed are marked
  "name to review"; editing them clears the mark.

**Save** rewrites only the attributes and selectors you changed in `index.html`, `styles/uxc.css` and
`artifacts/source-map.json`, and records each edit in `edits/names.json`. Clashes are refused before saving: an id used
twice, an invalid name, a class that already exists.

Chrome and Edge save straight into the folder through the File System Access API (they ask for permission once). Other
browsers read the folder and download the changed files, for you to copy back. The page needs no server and sends
nothing anywhere. Running `uxc generate` into the same folder again starts from scratch, edits included.

## Exit codes

| Code | Meaning |
| --- | --- |
| `0` | Done, and the page passed the fidelity check |
| `1` | Done, but the page did not pass; the differences are reported |
| `2` | The input could not be read or was refused |
| `3` | A region would have been lost (internal safety stop) |
| `4` | Invalid arguments, config, rules or overrides |
| `5` | Pinned Chrome or OCR data missing (run the fetch scripts) |
| `6` | Internal error |

## How it works

```text
 mock-up ──► ingest ──► PXR pixel matrix
                            │
                            ▼
                 primitives (tolerant segmentation, boundary evidence, shapes)
                            │
                            ▼
                 VOM ── Visual Object Model: boxes, nesting, z-order          vom.json
                            │
                 text lines + OCR (Tesseract, on by default)
                            │
                            ▼
                 spatial graph + relational geometry                           spatial-graph.json
                            │
                            ▼
                 grammar: JSON rules → weighted, explainable candidates        candidates.json
                 latent boundaries (white-on-white) · containers · layout
                            │
                            ▼
                 Semantic UI Model (framework-neutral)                         semantic-model.json
                            │
               ┌────────────┼──────────────┐
               ▼            ▼              ▼
         Bootstrap map   typed HTML    PXR-derived CSS                       index.html, styles/uxc.css
               └────────────┬──────────────┘
                            ▼
                 render in pinned Chrome ──► PXR ──► compare with the source   validation-report.json
                            │
                 bounded correction loop (attributed differences → CSS)
```

Each stage checks the region ledger. If a region would be lost, the run stops with exit code 3.

## Repository

| Path | Contents |
| --- | --- |
| `src/` | 18 assemblies, one per subsystem; see [docs/architecture.md](docs/architecture.md) |
| `rules/` | Built-in recognition rules (`*.rule.json`) for controls, containers, text and media |
| `vendor/` | Bootstrap 5.3, Bootstrap Icons 1.13 and fallback fonts, with SRI hashes in `manifest.json` |
| `tests/` | One test project per assembly, plus architecture, contract and golden end-to-end suites |
| `tests/golden/` | Test mock-ups with expected results: synthetic (rendered from HTML) and curated |
| `tools/` | Pinned-data fetchers and the golden generators (`tools/golden/*.py`) |
| `external/cssimg` | The PXR implementation (git submodule), used in-process |

**Tests:** `dotnet test Uxc.slnx`.
- The golden suite includes a run-twice determinism test (`Category=Determinism`).
- The performance benchmarks (`Category=Performance`) run only when `UXC_PERFORMANCE=1` is set; see
  [RESULTS.md](tests/Uxc.Golden.Tests/RESULTS.md).

## Specification and docs

- [Constitution](.specify/memory/constitution.md): the principles every change is checked against.
- [Feature specification](specs/001-pxr-ux-to-html/spec.md), with its [plan](specs/001-pxr-ux-to-html/plan.md),
  [research](specs/001-pxr-ux-to-html/research.md), [data model](specs/001-pxr-ux-to-html/data-model.md),
  [contracts](specs/001-pxr-ux-to-html/contracts/), [tasks](specs/001-pxr-ux-to-html/tasks.md) and
  [quickstart](specs/001-pxr-ux-to-html/quickstart.md).
- [Architecture](docs/architecture.md), [rule authoring](docs/authoring-rules.md),
  [dependencies](docs/dependencies.md) and [known follow-ups](docs/follow-ups.md).

Licence: [MIT](LICENSE).
