using System.Globalization;
using System.Text.RegularExpressions;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Generation.Css;
using Uxc.Generation.Html;
using Uxc.Semantic.Model;

namespace Uxc.Generation.Bootstrap;

/// <summary>The mapper's output: the page body, its title, and every generated element in document order.</summary>
/// <param name="Body">The body content (the page's <c>&lt;main&gt;</c>).</param>
/// <param name="Title">The most prominent heading's text, or <see langword="null"/> without one.</param>
/// <param name="Elements">Each semantic element's generated element, in document order: the CSS generator's targets.</param>
public sealed record MappedPage(IReadOnlyList<HtmlNode> Body, string? Title, IReadOnlyList<StyleTarget> Elements);

/// <summary>
/// The US1 baseline mapping from the Semantic UI Model to Bootstrap markup (contracts/generated-output.md §2–§3, §5;
/// tasks.md T071). It reads only the model and its layout nodes (FR-122).
/// </summary>
/// <remarks>
/// <para>
/// <b>Controls.</b> Text inputs → <c>&lt;input class="form-control"&gt;</c> (<c>type</c> text, password, number or
/// search; recognised text as its value); buttons → <c>&lt;button type="button" class="btn"&gt;</c>; a label →
/// <c>&lt;label for class="form-label"&gt;</c> <em>only</em> when its <c>labelFor</c> names a generated form control,
/// otherwise a plain <c>&lt;p&gt;</c> (FR-215); headings → <c>&lt;h1&gt;</c> for the largest (by its box height in the
/// layout's source geometry; document order breaks ties and ranks headings without geometry last) and
/// <c>&lt;h2&gt;</c> for the rest, a minimal rank that the heading ranker replaces; paragraphs → <c>&lt;p&gt;</c>.
/// Everything generic (Unknown, or a type the baseline does not map) → <c>&lt;div class="pxr-visual-region"&gt;</c>
/// with its recognised text, never with a role or tab stop (no false affordances, §5).
/// </para>
/// <para>
/// <b>Containers (T116).</b> Each container type has its element of §2: Form → <c>&lt;form&gt;</c>, Fieldset →
/// <c>&lt;fieldset&gt;</c>, Section → <c>&lt;section&gt;</c>, Navbar → <c>&lt;nav class="navbar"&gt;</c>, Sidebar →
/// <c>&lt;aside&gt;</c>, Toolbar → <c>role="toolbar"</c>, Card and Panel → <c>.card</c> around a <c>.card-body</c>, List →
/// <c>&lt;ul class="list-unstyled"&gt;</c> with an <c>&lt;li&gt;</c> per child, Table → <c>&lt;table class="table"&gt;</c> with
/// its first row as the <c>&lt;thead&gt;</c>, Modal and Dialog → a static, open <c>role="dialog" aria-modal="true"</c>, Tabs →
/// <c>nav nav-tabs</c> with a <c>role="tab"</c> button per item (<c>aria-selected</c> and <c>active</c> on the active one),
/// Accordion → <c>accordion-item</c>s whose button is <c>collapsed</c> unless its body is drawn open (<c>show</c>). Breadcrumb,
/// Pagination, Alert and Tooltip-like are controls (§2). The rest (Row, Column, Grid, FlexGroup, Unknown) are generic regions.
/// </para>
/// <para>
/// <b>Layout-derived containers (T123).</b> A grid whose tracks map to twelve columns is a <c>.row</c> per grid row of
/// <c>.col-12 .col-md-{span}</c> columns (its spans); a grid that keeps its tracks is plain rows and columns, laid out as a
/// CSS grid by <c>uxc.css</c>; a flow is a <c>d-flex flex-wrap</c> group. An overlay keeps its markup: <c>uxc.css</c>
/// positions it over its parent.
/// </para>
/// <para>
/// <b>Layout.</b> The page is the <c>&lt;main&gt;</c>. A vertical
/// layout is normal flow, in layout order. A horizontal layout makes its container a <c>.row</c> and wraps each child in
/// <c>.col-12 .col-{bp}-{span}</c> by the <see cref="ResponsivePolicy"/> (stack below md by default, research R-013): N equal
/// children take 12/N columns each, unequal ones the nearest spans to their widths, never more than 12 in total. Exact sizes
/// come from <c>uxc.css</c>, released below the home breakpoint by the policy's overrides.
/// </para>
/// <para>
/// <b>Text.</b> Recognised text is real text (a multi-line text gets <c>&lt;br&gt;</c> between its lines); text kept
/// as a raster has no text node, and the raster exporter supplies its pixels. Every element carries its per-element
/// class (<see cref="StyleNames.ClassOf"/>) and is listed in <see cref="MappedPage.Elements"/> for the source map.
/// </para>
/// </remarks>
public sealed class BootstrapMapper
{
    /// <summary>The default breakpoint below which horizontal layouts stack (research R-013, <c>stack-below: md</c>).</summary>
    public const string StackBelow = "md";

    private readonly ResponsivePolicy _policy;

    /// <summary>A mapper with the default responsive policy.</summary>
    public BootstrapMapper()
        : this(ResponsivePolicy.Default)
    {
    }

    /// <summary>A mapper whose rows and columns follow <paramref name="policy"/> (T134).</summary>
    public BootstrapMapper(ResponsivePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        _policy = policy;
    }

    private static readonly Dictionary<ControlType, string> InputTypes = new()
    {
        [ControlType.TextInput] = "text",
        [ControlType.PasswordInput] = "password",
        [ControlType.NumericInput] = "number",
        [ControlType.SearchInput] = "search",
    };

    /// <summary>Maps <paramref name="model"/> to the page body.</summary>
    public MappedPage Map(SemanticUiModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return new Mapping(model, _policy).Run();
    }

    private sealed class Mapping
    {
        private readonly SemanticUiModel _model;
        private readonly ResponsivePolicy _policy;
        private readonly Dictionary<ElementId, SemanticControl> _controls;
        private readonly Dictionary<ElementId, SemanticContainer> _containers;
        private readonly Dictionary<ElementId, LayoutNode> _layoutOf;
        private readonly HashSet<ElementId> _labelTargets;
        private readonly ElementId? _h1;
        private readonly List<StyleTarget> _elements = [];
        private readonly Dictionary<ElementId, Box> _boxes = [];
        private readonly Dictionary<ElementId, LayoutNode> _nodes;
        private int _formDepth;
        private readonly Dictionary<ElementId, ElementId> _parentOf = [];
        private readonly HashSet<ElementId> _nested;   // dismiss buttons, emitted inside their tag (T191)

        public Mapping(SemanticUiModel model, ResponsivePolicy policy)
        {
            _policy = policy;
            _model = model;
            _controls = model.Controls.ToDictionary(c => c.Id);
            _containers = model.Containers.ToDictionary(c => c.Id);
            _layoutOf = model.Layout.Where(n => n.Kind != LayoutKind.AbsoluteOverlay).ToDictionary(n => n.ContainerId);   // overlays are keyed to their element
            _nodes = model.Layout.ToDictionary(n => n.Id);
            _nested = [.. model.Controls.Select(c => c.Relations.Dismiss).OfType<ElementId>().Where(_controls.ContainsKey)];
            foreach (SemanticContainer c in model.Containers)
            {
                foreach (ElementId child in c.ChildIds)
                {
                    _parentOf[child] = c.Id;
                }
            }

            // Labels resolve only to controls that are generated as form controls.
            _labelTargets = [.. model.Controls.Where(c => c.Type == ControlType.Label && c.LabelFor is ElementId t && _controls.TryGetValue(t, out SemanticControl? target) && IsFormControl(target.Type))
                .Select(c => c.LabelFor!.Value)];

            foreach (ChildGeometry g in model.Layout.SelectMany(n => n.SourceGeometry))
            {
                _boxes.TryAdd(g.Id, g.Box);
            }

            _h1 = model.Controls.Where(c => c.Type == ControlType.Heading)
                .OrderByDescending(c => _boxes.TryGetValue(c.Id, out Box b) ? b.Height : -1)
                .ThenBy(c => c.Id).Select(c => (ElementId?)c.Id).FirstOrDefault();
        }

        public MappedPage Run()
        {
            HtmlElement main = Container(_model.Page, "main");
            // The model's title (PageTitleSelector, T136), else the baseline: the largest heading's text.
            string? title = _model.Title ?? (_h1 is ElementId h && _controls[h].TextRecognized ? _controls[h].Text?.Split('\n')[0] : null);
            return new MappedPage([main], title, WithFrameworkClasses(main));
        }

        // Each element's framework classes, and the framework-styled elements inside it without a class of their own (the CSS
        // generator overrides their Bootstrap defaults, T138): read back from the markup, so they are exactly what is emitted.
        private List<StyleTarget> WithFrameworkClasses(HtmlElement root)
        {
            HashSet<string> registered = new(_elements.Select(e => e.ClassName), StringComparer.Ordinal);
            Dictionary<string, (List<string> Classes, List<FrameworkPart> Parts)> found = new(StringComparer.Ordinal);
            void Walk(HtmlNode node, string? owner, int depth)
            {
                if (node is not HtmlElement element)
                {
                    return;
                }

                string[] classes = element.Attributes.FirstOrDefault(a => a.Name == "class")?.Value?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
                if (classes.FirstOrDefault(registered.Contains) is string own)
                {
                    found[own] = ([.. classes.Where(c => !c.StartsWith("uxc-", StringComparison.Ordinal))], []);
                    owner = own;
                    depth = 0;
                }
                else if (owner is not null && classes.Length > 0 && !found[owner].Parts.Any(p => p.Classes.SequenceEqual(classes) && p.Child == (depth == 1)))
                {
                    found[owner].Parts.Add(new FrameworkPart(classes, depth == 1));
                }

                foreach (HtmlNode child in element.Children)
                {
                    Walk(child, owner, depth + 1);
                }
            }

            Walk(root, null, 0);
            return [.. _elements.Select(e => found.TryGetValue(e.ClassName, out var f) ? e with { FrameworkClasses = f.Classes, Parts = f.Parts } : e)];
        }

        private HtmlNode Node(ElementId id) => _controls.TryGetValue(id, out SemanticControl? control)
            ? Control(control)
            : Container(_containers[id], "div");

        private HtmlElement Container(SemanticContainer container, string tag)
        {
            switch (container.Type)
            {
                case ContainerType.List:
                    return new HtmlElement("ul", [new("class", $"list-unstyled {Register(container.Id, "List", "ul")}")],
                        [.. container.ChildIds.Where(id => !_nested.Contains(id)).Select(id => (HtmlNode)new HtmlElement("li", [], [Node(id)]))]);
                case ContainerType.Table:
                    return Table(container);
                case ContainerType.Tabs:
                    return Tabs(container);
                case ContainerType.Accordion:
                    return Accordion(container);
                case ContainerType.Card or ContainerType.Panel:
                {
                    // The wrapper takes the box's geometry; the body holds the content in flow.
                    string card = Register(container.Id, container.Type.ToString(), "div");
                    return new HtmlElement("div", [new("class", $"card {card}")], [new HtmlElement("div", [new("class", "card-body")], Children(container))]);
                }
            }

            (string element, string type, string? bootstrap, HtmlAttribute[] attributes) = container.Type switch
            {
                ContainerType.Unknown => (tag, "region", StyleNames.GenericRegion, Array.Empty<HtmlAttribute>()),
                ContainerType.Page => (tag, "page", null, []),
                ContainerType.Row => (tag, "row", null, []),
                ContainerType.Column => ("div", "column", ColumnClasses(container), []),
                ContainerType.FlexGroup => ("div", "flexgroup", "d-flex flex-wrap", []),
                // HTML forms cannot nest (a parser drops the inner <form> and corrupts the tree): a form inside one is a role="form" div.
                ContainerType.Form => _formDepth > 0 ? ("div", "Form", null, [new HtmlAttribute("role", "form")]) : ("form", "Form", null, []),
                ContainerType.FormGroup => ("div", "FormGroup", null, []),
                ContainerType.Fieldset => ("fieldset", "Fieldset", null, []),
                ContainerType.Section => ("section", "Section", null, []),
                ContainerType.Navbar => ("nav", "Navbar", "navbar", []),
                ContainerType.Sidebar => ("aside", "Sidebar", null, []),
                ContainerType.Toolbar => ("div", "Toolbar", null, [new HtmlAttribute("role", "toolbar")]),
                ContainerType.Modal or ContainerType.Dialog => ("div", container.Type.ToString(), null, [new HtmlAttribute("role", "dialog"), new HtmlAttribute("aria-modal", "true")]),
                _ => (tag, "region", StyleNames.GenericRegion, []),
            };
            LayoutNode? layout = _layoutOf.GetValueOrDefault(container.Id);
            bool row = (layout?.Kind == LayoutKind.Horizontal && container.ChildIds.Count > 0) || TwelveColumnRow(container);
            string cls = Register(container.Id, type, element);
            List<string> classes = [];
            if (row)
            {
                classes.Add("row");
            }

            if (bootstrap is not null)
            {
                classes.Add(bootstrap);
            }

            classes.Add(cls);
            bool form = container.Type == ContainerType.Form;
            _formDepth += form ? 1 : 0;
            List<HtmlNode> children = Children(container);
            _formDepth -= form ? 1 : 0;
            return new HtmlElement(element, [new("class", string.Join(' ', classes)), .. attributes], children);
        }

        // The grid node a layout-derived row or column comes from (T122), when its tracks map to twelve columns.
        private LayoutNode? TwelveColumnGrid(SemanticContainer c) =>
            c.VomId is null && c.LayoutNodeId is ElementId id && _nodes.TryGetValue(id, out LayoutNode? node)
                && node.Kind == LayoutKind.Grid && node.Realisation?.Kind == LayoutRealisationKind.TwelveColumns ? node : null;

        // A grid row on twelve columns is a .row of its columns (§3, T123).
        private bool TwelveColumnRow(SemanticContainer c) => c.Type == ContainerType.Row && TwelveColumnGrid(c) is not null;

        // A grid cell's column: col-12 col-md-{span} on twelve columns (stacking below md, R-013); a CSS-grid cell has none.
        private string? ColumnClasses(SemanticContainer column)
        {
            if (TwelveColumnGrid(column) is not LayoutNode grid || !_parentOf.TryGetValue(column.Id, out ElementId rowId))
            {
                return null;
            }

            int index = _containers[rowId].ChildIds.ToList().IndexOf(column.Id);
            IReadOnlyList<int> spans = grid.Realisation!.Spans;
            return index >= 0 && index < spans.Count ? _policy.ColumnClass(spans[index].ToString(CultureInfo.InvariantCulture)) : null;
        }

        // The children in flow; a horizontal layout wraps each in its column (§3).
        private List<HtmlNode> Children(SemanticContainer container)
        {
            LayoutNode? layout = _layoutOf.GetValueOrDefault(container.Id);
            bool row = layout?.Kind == LayoutKind.Horizontal && container.ChildIds.Count > 0 && container.Type is not (ContainerType.Card or ContainerType.Panel);
            List<HtmlNode> children = [];
            IReadOnlyList<string> spans = row ? _policy.RowSpans(container, layout!) : [];
            int? stack = layout?.ResponsiveHints.StackBelow;   // the node's own breakpoint (a reviewer override, T197), else the policy's
            for (int i = 0; i < container.ChildIds.Count; i++)
            {
                if (_nested.Contains(container.ChildIds[i]))
                {
                    continue;   // a tag's dismiss button is emitted inside its tag
                }

                HtmlNode child = Node(container.ChildIds[i]);
                children.Add(row ? new HtmlElement("div", [new("class", _policy.ColumnClass(spans[i], stack))], [child]) : child);
            }

            return children;
        }

        // <table class="table">: the child rows (a row container's children are its cells; loose cells are grouped into rows by
        // their vertical centres), the first as the header.
        private HtmlElement Table(SemanticContainer table)
        {
            string cls = Register(table.Id, "Table", "table");
            List<List<ElementId>> rows = [];
            List<(ElementId Id, Box Box)> loose = [];
            Dictionary<List<ElementId>, ElementId> rowOf = new(ReferenceEqualityComparer.Instance);   // a row container's cells → the row
            foreach (ElementId id in table.ChildIds.Where(id => !_nested.Contains(id)))
            {
                if (_containers.TryGetValue(id, out SemanticContainer? row) && row.ChildIds.Count > 0)
                {
                    List<ElementId> cells = [.. row.ChildIds];
                    rows.Add(cells);
                    rowOf[cells] = id;
                }
                else if (BoxOf(id) is Box box)
                {
                    loose.Add((id, box));
                }
                else
                {
                    rows.Add([id]);
                }
            }

            foreach ((ElementId id, Box box) in loose.OrderBy(l => l.Box.Y + (l.Box.Height / 2.0)))
            {
                double centre = box.Y + (box.Height / 2.0);
                List<ElementId>? same = rows.FirstOrDefault(r => r.Count > 0 && BoxOf(r[0]) is Box b && centre >= b.Y && centre <= b.Bottom);
                if (same is null)
                {
                    rows.Add([id]);
                }
                else
                {
                    same.Add(id);
                }
            }

            // Rows in source order (a row container's cells left to right, keeping which row container they came from).
            rows = [.. rows.OrderBy(r => BoxOf(r[0])?.Y ?? int.MaxValue)];
            int columns = rows.Select(r => r.Count).DefaultIfEmpty(1).Max();

            // A row container is a <tr> carrying its own class, so its measured place in the table's flow and its cells' gaps
            // apply (the CSS generator lays a table's rows out in flow, like any other container). A lone element between rows
            // (a rule, a stray mark) spans every column, so its width never becomes the first column's.
            HtmlElement Tr(List<ElementId> cells, string cell)
            {
                List<ElementId> ordered = [.. cells.OrderBy(id => BoxOf(id)?.X ?? 0)];
                List<HtmlAttribute> attributes = [];
                if (rowOf.TryGetValue(cells, out ElementId rowId))
                {
                    // A horizontal row is a .row like any other (§3), its own rule neutralising the gutters.
                    bool flex = _layoutOf.GetValueOrDefault(rowId)?.Kind == LayoutKind.Horizontal;
                    string own = Register(rowId, "row", "tr");
                    attributes.Add(new("class", flex ? $"row {own}" : own));
                }

                HtmlAttribute[] span = !rowOf.ContainsKey(cells) && ordered.Count == 1 && columns > 1
                    ? [new("colspan", columns.ToString(CultureInfo.InvariantCulture))]
                    : [];
                return new("tr", attributes, [.. ordered.Select(id => (HtmlNode)new HtmlElement(cell, cell == "th" ? [new("scope", "col"), .. span] : span, [Node(id)]))]);
            }

            List<HtmlNode> parts = [];
            if (rows.Count > 0)
            {
                parts.Add(new HtmlElement("thead", [], [Tr(rows[0], "th")]));
                parts.Add(new HtmlElement("tbody", [], [.. rows.Skip(1).Select(r => (HtmlNode)Tr(r, "td"))]));
            }

            return new HtmlElement("table", [new("class", $"table {cls}")], parts);
        }

        // ul.nav.nav-tabs[role=tablist] › li.nav-item[role=presentation] › button.nav-link[role=tab]: each item a tab named by
        // its text; the active one (the item drawn apart) is .active and aria-selected.
        private HtmlElement Tabs(SemanticContainer tabs)
        {
            string cls = Register(tabs.Id, "Tabs", "ul");
            List<HtmlNode> items = [];
            foreach (ElementId id in tabs.ChildIds)
            {
                bool active = tabs.State.ActiveItem is ElementId a && Holds(id, a);
                string tab = Register(id, "Tab", "button");
                items.Add(new HtmlElement("li", [new("class", "nav-item"), new("role", "presentation")],
                [
                    new HtmlElement("button", [new("class", active ? $"nav-link active {tab}" : $"nav-link {tab}"), new("role", "tab"), new("aria-selected", active ? "true" : "false"), new("type", "button")], Text(ItemText(id))),
                ]));
            }

            return new HtmlElement("ul", [new("class", $"nav nav-tabs {cls}"), new("role", "tablist")], items);
        }

        // .accordion › .accordion-item › h2.accordion-header › button.accordion-button + .accordion-collapse.collapse: each
        // header an item; the drawn-open body under its header is shown, every other item collapsed (no JS, statically).
        private HtmlElement Accordion(SemanticContainer accordion)
        {
            string cls = Register(accordion.Id, "Accordion", "div");
            ElementId? open = accordion.State.Open == true ? accordion.State.ActiveItem : null;
            List<HtmlNode> items = [];
            IReadOnlyList<ElementId> children = accordion.ChildIds;
            for (int i = 0; i < children.Count; i++)
            {
                if (open is ElementId body && Holds(children[i], body))
                {
                    continue;   // a body without a header before it stays out of the items (it is listed with its header)
                }

                ElementId? shown = i + 1 < children.Count && open is ElementId o && Holds(children[i + 1], o) ? children[i + 1] : null;
                string header = Register(children[i], "AccordionItem", "button");
                List<HtmlNode> collapse = shown is ElementId s ? [new HtmlElement("div", [new("class", "accordion-body")], [Node(s)])] : [];
                items.Add(new HtmlElement("div", [new("class", "accordion-item")],
                [
                    new HtmlElement("h2", [new("class", "accordion-header")],
                    [
                        new HtmlElement("button", [new("class", shown is null ? $"accordion-button collapsed {header}" : $"accordion-button {header}"), new("type", "button"), new("aria-expanded", shown is null ? "false" : "true")], Text(ItemText(children[i]))),
                    ]),
                    new HtmlElement("div", [new("class", shown is null ? "accordion-collapse collapse" : "accordion-collapse collapse show")], collapse),
                ]));
            }

            return new HtmlElement("div", [new("class", $"accordion {cls}")], items);
        }

        // Whether item is the element or holds it.
        private bool Holds(ElementId item, ElementId element) =>
            item == element || (_containers.TryGetValue(item, out SemanticContainer? c) && c.ChildIds.Any(child => Holds(child, element)));

        // An item's recognised text: a control's own, or its content's, one line each.
        private string ItemText(ElementId id) => _controls.TryGetValue(id, out SemanticControl? c)
            ? (c.TextRecognized ? c.Text ?? string.Empty : string.Empty)
            : string.Join(' ', _containers[id].ChildIds.Select(ItemText).Where(t => t.Length > 0));

        private Box? BoxOf(ElementId id) => _boxes.TryGetValue(id, out Box b) ? b : _containers.GetValueOrDefault(id)?.SourceGeometry;

        private static bool Hint(SemanticControl c) => c.State.Flags.HasFlag(ControlStateFlags.Placeholder);

        private HtmlNode Control(SemanticControl c)
        {
            string text = c.TextRecognized ? c.Text ?? string.Empty : string.Empty;
            switch (c.Type)
            {
                case ControlType.TextInput or ControlType.PasswordInput or ControlType.NumericInput or ControlType.SearchInput:
                {
                    string cls = Register(c.Id, c.Type.ToString(), "input");
                    List<HtmlAttribute> attributes = [new("type", InputTypes[c.Type]), new("class", $"form-control {cls}"), new("id", StyleNames.IdOf(c.Id))];
                    // A hint (the Placeholder state: muted text the user types over) is the placeholder, not a value; a
                    // password's masked value is never text.
                    if (c.Mask is MaskedValue mask)
                    {
                        // A masked value is drawn by the browser as the placeholder (one bullet per mask character): the
                        // field looks as drawn, and nothing is pre-filled or submitted.
                        attributes.Add(new("placeholder", new string('•', mask.Count)));
                    }
                    else if (text.Length > 0 && Hint(c))
                    {
                        attributes.Add(new("placeholder", text.Split('\n')[0]));
                    }
                    else if (text.Length > 0 && c.Type != ControlType.PasswordInput)
                    {
                        attributes.Add(new("value", text));
                    }

                    return new HtmlElement("input", [.. attributes, .. StateAttributes(c)]);
                }

                case ControlType.TextArea:
                    return text.Length > 0 && Hint(c)
                        ? new HtmlElement("textarea", [new("class", $"form-control {Register(c.Id, "TextArea", "textarea")}"), new("id", StyleNames.IdOf(c.Id)), new("placeholder", text), .. StateAttributes(c)])
                        : new HtmlElement("textarea", [new("class", $"form-control {Register(c.Id, "TextArea", "textarea")}"), new("id", StyleNames.IdOf(c.Id)), .. StateAttributes(c)], Text(text));

                case ControlType.Select:
                {
                    // contracts/generated-output.md §2: the value read inside the body as the one selected option; Bootstrap's
                    // form-select draws the chevron. Brought forward from T096 with the select rule (T089), so the recognised
                    // select keeps its indicator in the render.
                    List<HtmlNode> options = text.Length > 0 ? [new HtmlElement("option", [new("selected", null)], [new HtmlText(text)])] : [];
                    return new HtmlElement("select", [new("class", $"form-select {Register(c.Id, "Select", "select")}"), new("id", StyleNames.IdOf(c.Id)), .. StateAttributes(c)], options);
                }

                case ControlType.ListBox:
                {
                    // contracts/generated-output.md §2: one option per recognised row, `selected` on each highlighted row,
                    // `multiple` when more than one is; `size` shows every row. Brought forward from T096 with the list-box
                    // rule (T092), so the recognised list keeps its rows, highlight and scrollbar in the render.
                    string[] rows = text.Length > 0 ? text.Split('\n') : [];
                    HashSet<string> selected = [.. c.State.SelectedOptions];
                    List<HtmlAttribute> attributes = [new("class", $"form-select {Register(c.Id, "ListBox", "select")}"), new("id", StyleNames.IdOf(c.Id))];
                    if (selected.Count > 1)
                    {
                        attributes.Add(new("multiple", null));
                    }

                    if (rows.Length > 0)
                    {
                        attributes.Add(new("size", rows.Length.ToString(CultureInfo.InvariantCulture)));
                    }

                    return new HtmlElement("select", [.. attributes, .. StateAttributes(c)], [.. rows.Select(r => (HtmlNode)new HtmlElement("option", selected.Contains(r) ? [new("selected", null)] : [], [new HtmlText(r)]))]);
                }

                case ControlType.Button:
                {
                    // The variant is a hook class only; its colours come from uxc.css (contracts/generated-output.md §2).
                    string variant = c.Variant is ControlVariant v ? $" uxc-btn-{VariantName(v)}" : string.Empty;
                    return new HtmlElement("button", [new("type", "button"), new("class", $"btn {Register(c.Id, "Button", "button")}{variant}"), .. StateAttributes(c)], Text(text));
                }

                case ControlType.Checkbox or ControlType.RadioButton or ControlType.Toggle:
                {
                    // form-check (form-switch for a toggle) around its input; the wrapper carries the box's geometry and the
                    // input its look (CssGenerator). An indeterminate checkbox has no static HTML form: uxc.css draws its bar.
                    ControlStateFlags flags = c.State.Flags;
                    string cls = Register(c.Id, c.Type.ToString(), "div");
                    List<HtmlAttribute> input = [new("class", "form-check-input"), new("type", c.Type == ControlType.RadioButton ? "radio" : "checkbox"), new("id", StyleNames.IdOf(c.Id))];
                    if (c.Type == ControlType.Toggle)
                    {
                        input.Add(new("role", "switch"));
                    }

                    if ((flags & (ControlStateFlags.Checked | ControlStateFlags.Selected | ControlStateFlags.On)) != 0)
                    {
                        input.Add(new("checked", null));
                    }

                    string wrapper = c.Type == ControlType.Toggle ? "form-check form-switch" : "form-check";
                    return new HtmlElement("div", [new("class", $"{wrapper} {cls}")], [new HtmlElement("input", [.. input, .. StateAttributes(c)])]);
                }

                case ControlType.Slider:
                {
                    List<HtmlAttribute> attributes = [new("type", "range"), new("class", $"form-range {Register(c.Id, "Slider", "input")}"), new("id", StyleNames.IdOf(c.Id))];
                    if (c.State.Value is double value)
                    {
                        attributes.Add(new("value", Percent(value)));
                    }

                    return new HtmlElement("input", [.. attributes, .. StateAttributes(c)]);
                }

                case ControlType.ProgressBar:
                {
                    // The bar's width is the value, set in uxc.css (no inline style).
                    List<HtmlAttribute> attributes = [new("class", $"progress {Register(c.Id, "ProgressBar", "div")}"), new("role", "progressbar"), new("aria-valuemin", "0"), new("aria-valuemax", "100")];
                    if (c.State.Value is double value)
                    {
                        attributes.Add(new("aria-valuenow", Percent(value)));
                    }

                    return new HtmlElement("div", attributes, [new HtmlElement("div", [new("class", "progress-bar")])]);
                }

                case ControlType.Breadcrumb:
                {
                    // nav › ol.breadcrumb › li.breadcrumb-item: one per crumb (the separators are Bootstrap's); the current one
                    // (the observed selection, else the last) is .active with aria-current.
                    string[] crumbs = Items(text, words: false);
                    int current = Current(crumbs, c.State.SelectedValue, last: true);
                    return new HtmlElement("nav", [new("aria-label", "breadcrumb"), new("class", Register(c.Id, "Breadcrumb", "nav"))],
                    [
                        new HtmlElement("ol", [new("class", "breadcrumb")], [.. crumbs.Select((t, i) => (HtmlNode)new HtmlElement("li",
                            i == current ? [new("class", "breadcrumb-item active"), new("aria-current", "page")] : [new("class", "breadcrumb-item")],
                            i == current ? [new HtmlText(t)] : [new HtmlElement("a", [new("href", "#")], [new HtmlText(t)])]))]),
                    ]);
                }

                case ControlType.Pagination:
                {
                    // nav › ul.pagination › li.page-item › a.page-link: the observed current page is .active with aria-current.
                    string[] pages = Items(text, words: true);
                    int current = Current(pages, c.State.SelectedValue, last: false);
                    return new HtmlElement("nav", [new("aria-label", "Pagination"), new("class", Register(c.Id, "Pagination", "nav"))],
                    [
                        new HtmlElement("ul", [new("class", "pagination")], [.. pages.Select((t, i) => (HtmlNode)new HtmlElement("li", [new("class", i == current ? "page-item active" : "page-item")],
                        [
                            new HtmlElement("a", i == current ? [new("class", "page-link"), new("href", "#"), new("aria-current", "page")] : [new("class", "page-link"), new("href", "#")], [new HtmlText(t)]),
                        ]))]),
                    ]);
                }

                case ControlType.Alert:
                    // Colours come from uxc.css: no alert-* variant default (§2).
                    return new HtmlElement("div", [new("class", $"alert {Register(c.Id, "Alert", "div")}"), new("role", "alert")], Text(text));

                case ControlType.TooltipLike:
                    // Static, no Bootstrap tooltip JS; uxc.css places and styles it.
                    return new HtmlElement("div", [new("class", Register(c.Id, "TooltipLike", "div")), new("role", "tooltip")], Text(text));

                case ControlType.Badge:
                    return new HtmlElement("span", [new("class", $"badge {Register(c.Id, "Badge", "span")}")], Text(text));

                case ControlType.Tag or ControlType.StatusLabel:
                {
                    // Non-interactive styled text (T191; §2): a badge whose colours come from uxc.css (no bg-* default). A chip's
                    // dismiss glyph is its only button, nested in it and named "Remove <text>" (FR-213).
                    List<HtmlNode> content = [.. Text(text)];
                    if (c.Relations.Dismiss is ElementId dismiss && _controls.ContainsKey(dismiss))
                    {
                        string name = text.Length > 0 ? $"Remove {text.Replace('\n', ' ')}" : "Remove";
                        content.Add(new HtmlElement("button", [new("type", "button"), new("class", $"btn {Register(dismiss, "Button", "button")} uxc-btn-icon-only"), new("aria-label", name)]));
                    }

                    return new HtmlElement("span", [new("class", $"badge {Register(c.Id, c.Type.ToString(), "span")}")], content);
                }

                case ControlType.Ribbon:
                    // Rotated by uxc.css, in its container's AbsoluteOverlay layout (T191; §2).
                    return new HtmlElement("span", [new("class", $"uxc-ribbon {Register(c.Id, "Ribbon", "span")}")], Text(text));

                case ControlType.EyebrowText:
                    // Before its heading, never a heading itself (FR-215).
                    return new HtmlElement("p", [new("class", Register(c.Id, "EyebrowText", "p"))], Text(text));

                case ControlType.DecorativeText:
                    // Real text, hidden from assistive technology (FR-216, SC-027).
                    return new HtmlElement("span", [new("class", Register(c.Id, "DecorativeText", "span")), new("aria-hidden", "true")], Text(text));

                case ControlType.Link:
                    return new HtmlElement("a", [new("href", "#"), new("class", Register(c.Id, "Link", "a"))], Text(text));

                case ControlType.Label when c.LabelFor is ElementId target && _labelTargets.Contains(target):
                    return LabelElementPolicy.Label(StyleNames.IdOf(target), [new("class", $"form-label {Register(c.Id, "Label", "label")}")], Text(text));

                case ControlType.Label:
                    return new HtmlElement("p", [new("class", Register(c.Id, "Label", "p"))], Text(text));

                case ControlType.Heading:
                {
                    // The ranked level (T136), else the baseline: h1 for the largest, h2 for the rest.
                    string tag = c.HeadingLevel is int level and >= 1 and <= 6 ? $"h{level.ToString(CultureInfo.InvariantCulture)}" : c.Id == _h1 ? "h1" : "h2";
                    return new HtmlElement(tag, [new("class", Register(c.Id, "Heading", tag))], Text(text));
                }

                case ControlType.Paragraph:
                    return new HtmlElement("p", [new("class", Register(c.Id, "Paragraph", "p"))], Text(text));

                default:
                    return new HtmlElement("div", [new("class", $"{StyleNames.GenericRegion} {Register(c.Id, "Unknown", "div")}")], Text(text));
            }
        }

        // Attributes for the observed states (T096): disabled; aria-invalid on a field drawn in error.
        private static IEnumerable<HtmlAttribute> StateAttributes(SemanticControl c)
        {
            if (c.State.Flags.HasFlag(ControlStateFlags.Disabled))
            {
                yield return new("disabled", null);
            }

            if (c.State.Flags.HasFlag(ControlStateFlags.Error))
            {
                yield return new("aria-invalid", "true");
            }
        }

        // The items of a breadcrumb (split at its separator glyphs and lines) or pagination (also at spaces: one per page).
        private static string[] Items(string text, bool words) =>
            [.. Regex.Split(text, words ? @"[\s/\\>›»|]+" : @"\s*(?:[\n/\\>›»|]\s*)+")
                .Select(t => t.Trim()).Where(t => t.Length > 0)];

        // The current item: the one matching the observed selection, else the last (a breadcrumb) or none.
        private static int Current(string[] items, string? selected, bool last)
        {
            int i = selected is null ? -1 : Array.IndexOf(items, selected.Trim());
            return i >= 0 ? i : last ? items.Length - 1 : -1;
        }

        private static string Percent(double value) => Math.Round(value).ToString(CultureInfo.InvariantCulture);

        // IconOnly → icon-only, LinkStyle → link-style.
        private static string VariantName(ControlVariant variant) =>
            string.Concat(variant.ToString().Select((ch, i) => char.IsUpper(ch) && i > 0 ? "-" + char.ToLowerInvariant(ch) : char.ToLowerInvariant(ch).ToString()));

        private static bool IsFormControl(ControlType type) => InputTypes.ContainsKey(type)
            || type is ControlType.TextArea or ControlType.Select or ControlType.ListBox or ControlType.Checkbox or ControlType.RadioButton
                or ControlType.Toggle or ControlType.Slider;

        private string Register(ElementId id, string type, string tag)
        {
            string cls = StyleNames.ClassOf(type, id);
            _elements.Add(new StyleTarget(id, cls, tag));
            return cls;
        }

        // Lines separated by <br>.
        private static IReadOnlyList<HtmlNode> Text(string text)
        {
            if (text.Length == 0)
            {
                return [];
            }

            string[] lines = text.Split('\n');
            List<HtmlNode> nodes = [];
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                {
                    nodes.Add(new HtmlElement("br"));
                }

                nodes.Add(new HtmlText(lines[i]));
            }

            return nodes;
        }

        // Column spans from the children's widths (ResponsivePolicy, T134).
    }
}
