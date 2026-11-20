using System.Globalization;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Shapes;
using Uxc.Semantic.Model;
using Uxc.Text.Fonts;
using Uxc.Text.Lines;
using Uxc.Vom;

namespace Uxc.Generation.Css;

/// <summary>A generated element to style: its semantic element, its per-element class and its tag.</summary>
/// <param name="SemanticId">The semantic element.</param>
/// <param name="ClassName">The element's class (<see cref="StyleNames.ClassOf"/>), the rule's selector.</param>
/// <param name="Tag">The generated element name.</param>
public sealed record StyleTarget(ElementId SemanticId, string ClassName, string Tag)
{
    /// <summary>The element's framework classes (its other classes, Bootstrap's), whose defaults <c>uxc.css</c> overrides (T138).</summary>
    public IReadOnlyList<string> FrameworkClasses { get; init; } = [];

    /// <summary>The framework-styled elements inside this one that have no per-element class of their own (T138).</summary>
    public IReadOnlyList<FrameworkPart> Parts { get; init; } = [];
}

/// <summary>An element the mapper adds inside a styled one, styled only by its framework classes (a card's body, a check box's input).</summary>
/// <param name="Classes">Its classes.</param>
/// <param name="Child">Whether it is a direct child of the styled element.</param>
public sealed record FrameworkPart(IReadOnlyList<string> Classes, bool Child);

/// <summary>What the stylesheet is generated from.</summary>
/// <param name="Model">The Semantic UI Model (its tree and layout nodes).</param>
/// <param name="Vom">The VOM: every element's exact geometry and appearance.</param>
/// <param name="Targets">The generated elements, in document order (from the mapper).</param>
/// <param name="Text">The measured text lines, for typography; without them the VOM's text metrics are used.</param>
/// <param name="Adjustments">Geometry corrections per semantic element, added to the PXR-derived values (research R-012).</param>
public sealed record CssInputs(
    SemanticUiModel Model, Uxc.Vom.Vom Vom, IReadOnlyList<StyleTarget> Targets, TextLayout? Text = null,
    IReadOnlyDictionary<ElementId, StyleAdjustment>? Adjustments = null);

/// <summary>
/// A correction of one element's generated style, added to what the source measures (research R-012; tasks.md T076, T150).
/// Offsets move the element (and, in flow, the siblings after it); size changes its border box; the appearance fields
/// override its border, scale or shift its text, re-emit it as a generic region, or hide it.
/// </summary>
/// <param name="Top">Added to the top margin, in px.</param>
/// <param name="Left">Added to the left margin, in px.</param>
/// <param name="Width">Added to the width, in px.</param>
/// <param name="Height">Added to the height, in px.</param>
public sealed record StyleAdjustment(double Top = 0, double Left = 0, double Width = 0, double Height = 0)
{
    /// <summary>No change.</summary>
    public static StyleAdjustment None { get; } = new();

    /// <summary>The border colour to draw (a Boundary correction), or <see langword="null"/> to keep the measured one.</summary>
    public Color? BorderColor { get; init; }

    /// <summary>The border widths to draw (all zero: no border), or <see langword="null"/> to keep the measured ones.</summary>
    public Sides? BorderWidths { get; init; }

    /// <summary>The corner radii to draw, or <see langword="null"/> to keep the measured ones.</summary>
    public Corners? BorderRadius { get; init; }

    /// <summary>The factor applied to the font size (a Text correction); 1 keeps it.</summary>
    public double FontScale { get; init; } = 1;

    /// <summary>Added to the line height, in px: shifts a single line's ink by half of it.</summary>
    public double LineHeight { get; init; }

    /// <summary>The text indent, in px: shifts the text horizontally within its box.</summary>
    public double TextIndent { get; init; }

    /// <summary>Draw the element with its measured appearance, visibly, whatever its type's own drawing (a missing region).</summary>
    public bool EmitGeneric { get; init; }

    /// <summary>Hide the element, keeping its place in the flow (an unexpected region it alone produced).</summary>
    public bool Hidden { get; init; }

    /// <summary>The combination of two adjustments: offsets, sizes and shifts add, scales multiply, overrides take the later.</summary>
    public StyleAdjustment Plus(StyleAdjustment other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new(Top + other.Top, Left + other.Left, Width + other.Width, Height + other.Height)
        {
            BorderColor = other.BorderColor ?? BorderColor,
            BorderWidths = other.BorderWidths ?? BorderWidths,
            BorderRadius = other.BorderRadius ?? BorderRadius,
            FontScale = FontScale * other.FontScale,
            LineHeight = LineHeight + other.LineHeight,
            TextIndent = TextIndent + other.TextIndent,
            EmitGeneric = EmitGeneric || other.EmitGeneric,
            Hidden = Hidden || other.Hidden,
        };
    }
}

/// <summary>
/// The US1 stylesheet (contracts/generated-output.md §4; tasks.md T072): one rule per generated element with its exact
/// PXR-derived geometry, appearance and typography, in px at the source breakpoint, each ending with its
/// <c>/* sem:… vom:… */</c> source-map comment (SC-025). Consolidation into shared classes comes in US10.
/// </summary>
/// <remarks>
/// <para>
/// <b>Geometry in flow.</b> Absolute source positions are reproduced in normal flow, not with absolute positioning:
/// every element has its exact <c>width</c> and <c>height</c> (border-box), and its <c>margin</c> places it relative
/// to where the flow puts it. In a vertical flow (the default) the top margin is the gap from the previous sibling's
/// bottom (or the parent's content top) and the left margin the offset from the parent's content left. In a horizontal
/// layout (a Bootstrap <c>.row</c> whose children sit in column wrappers) the left margin is the gap from the previous
/// sibling's right edge and the top margin the offset from the row's top. Margins can be negative where elements overlap.
/// Containers are <c>display: flow-root</c>, so children's margins never collapse through them; rows have zero gutters,
/// no wrapping, and neutral column wrappers (an extra <c>.row &gt; *</c> rule per row). The parent's content box starts
/// inside its border.
/// </para>
/// <para>
/// <b>Layout-derived containers and overlays (T123).</b> A grid row on twelve columns is a <c>.row</c> like a horizontal
/// layout. A grid that keeps its tracks is <c>display: grid</c> with its column tracks (each holding the gap before it as
/// its cell's left margin, so unequal gaps stay), its row gap and the padding to its first cell; its rows are <c>display: contents</c>, so its cells are
/// the grid's items. A flow is <c>display: flex; flex-wrap: wrap</c> with its gaps, as wide as its container's content lets it
/// be, its items without margins. An overlay alone is <c>position: absolute</c> at its static position, shifted by margins
/// measured like its siblings' (so it lands at its source position in the same frame); its parent becomes
/// <c>position: relative</c>, and the flow ignores it. The page itself is never absolutely positioned (FR-154).
/// </para>
/// <para>
/// <b>Appearance</b> comes from the VOM element: fill (or gradient), border widths and colour (none when there is no
/// visible border, so a latent white-on-white field gets no framework border), corner radii, shadows and opacity. Text
/// elements have no background of their own.
/// </para>
/// <para>
/// <b>Typography</b> comes from the element's first text line: font size from the cap height (0.716 em, the Arial and
/// Helvetica ratio; from the x-height at 0.519 em when the line has no capitals), weight 700 when the strokes are at
/// least 0.2 x-heights thick, colour from the measured ink. Text elements take their own height as line height and do
/// not wrap. A text field's left padding is its value's inset; buttons centre their caption. With font inference (T161) the
/// text style's bundled family (declared by <see cref="BundledFonts"/>), size, weight, letter spacing and paragraph line
/// height replace those estimates; without it the family is left to the framework.
/// </para>
/// </remarks>
public sealed class CssGenerator
{
    /// <summary>Cap height of the default sans-serif faces (Arial, Helvetica), in em.</summary>
    public const double CapHeightEm = 0.716;

    /// <summary>X-height of the default sans-serif faces, in em.</summary>
    public const double XHeightEm = 0.519;

    /// <summary>The stroke width, in x-heights, from which text is bold.</summary>
    public const double BoldStroke = 0.2;

    /// <summary>
    /// The line height that puts a single line's baseline <paramref name="baseline"/> px below its line box's top, in
    /// <paramref name="face"/> at <paramref name="size"/> px. The browser centres the face's ascent and descent in the line box
    /// in whole pixels: it rounds the ascent A = round(a·S) and the descent D = round(d·S) and floors the half-leading, so the
    /// baseline lies A + ⌊(L − A − D) / 2⌋ below the top, which is <paramref name="baseline"/> exactly for L = 2b − A + D.
    /// </summary>
    public static double BaselineLineHeight(FontMetricTable face, double size, int baseline)
    {
        ArgumentNullException.ThrowIfNull(face);
        return (2 * baseline) - Math.Round(face.Ascent * size, MidpointRounding.AwayFromZero) + Math.Round(face.Descent * size, MidpointRounding.AwayFromZero);
    }

    /// <summary>Generates the stylesheet.</summary>
    public CssStylesheet Generate(CssInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        return new Generation(inputs).Run();
    }

    private sealed class Generation
    {
        private readonly CssInputs _in;
        private readonly Dictionary<ElementId, SemanticControl> _controls;
        private readonly Dictionary<ElementId, SemanticContainer> _containers;
        private readonly Dictionary<ElementId, LayoutNode> _layoutOf;
        private readonly Dictionary<ElementId, LayoutNode> _nodes;
        private readonly HashSet<ElementId> _overlays;
        private readonly PositioningPolicy _policy;
        private readonly Dictionary<ElementId, ElementId> _parentOf = [];
        private readonly Dictionary<ElementId, ElementId> _dismissOf;   // a tag's dismiss button → the tag it is nested in (T191)
        private readonly Dictionary<ElementId, TextLineGeometry> _lines;

        // A list box's option padding (T161): half of the row pitch less the bundled face's natural line height. A browser
        // sizes a list box's options by their font, not by line-height, so the rows keep the source pitch only this way.
        private readonly Dictionary<ElementId, double> _optionPadding = [];

        public Generation(CssInputs inputs)
        {
            _in = inputs;
            _controls = inputs.Model.Controls.ToDictionary(c => c.Id);
            _containers = inputs.Model.Containers.ToDictionary(c => c.Id);
            _layoutOf = inputs.Model.Layout.Where(n => n.Kind != LayoutKind.AbsoluteOverlay).ToDictionary(n => n.ContainerId);   // overlays are keyed to their element
            _nodes = inputs.Model.Layout.ToDictionary(n => n.Id);
            _overlays = [.. inputs.Model.Layout.Where(n => n.Kind == LayoutKind.AbsoluteOverlay).Select(n => n.ContainerId)];
            _policy = new PositioningPolicy(inputs.Model, inputs.Vom);
            _lines = inputs.Text?.Lines.ToDictionary(l => l.ElementId) ?? [];
            _dismissOf = inputs.Model.Controls.Where(c => c.Relations.Dismiss is ElementId d && _controls.ContainsKey(d))
                .ToDictionary(c => c.Relations.Dismiss!.Value, c => c.Id);
            foreach (SemanticContainer container in inputs.Model.Containers)
            {
                foreach (ElementId child in container.ChildIds)
                {
                    _parentOf[child] = container.Id;
                }
            }
        }

        public CssStylesheet Run()
        {
            List<CssRule> rules = [];
            SemanticContainer page = _in.Model.Page;
            VomElement root = _in.Vom[page.VomId ?? _in.Vom.Root.Id];
            List<CssDeclaration> body = [new("margin", "0")];
            if (root.Fill is Color pageFill)
            {
                body.Add(new("background-color", Css.Colour(pageFill)));
            }

            rules.Add(new CssRule("body.uxc-page", body, Map(page.Id, root.Id)));
            foreach (StyleTarget target in _in.Targets)
            {
                rules.AddRange(Rules(target));
            }

            // No list markers from the browser: a list's bullets or numbers in the source are elements of their own, generated as
            // such, and Bootstrap's list-unstyled, pagination, breadcrumb and nav classes only reset the markers they would draw.
            // Said here too, the page shows none where Bootstrap is not loaded (opened from file://, which refuses its SRI-pinned
            // stylesheet). Only list-style: the selector outranks the elements' own rules, which set everything else.
            rules.Add(new CssRule("body.uxc-page ul", [new("list-style", "none")], Map(page.Id, root.Id)));
            rules.Add(new CssRule("body.uxc-page ol", [new("list-style", "none")], Map(page.Id, root.Id)));
            return new CssStylesheet(rules);
        }

        private IEnumerable<CssRule> Rules(StyleTarget target)
        {
            ElementId id = target.SemanticId;
            VomElement? vom = VomOf(id);
            Box box = BoxOf(id);
            string selector = "." + target.ClassName;
            if (_controls.TryGetValue(id, out SemanticControl? listBox) && listBox.Type == ControlType.ListBox)
            {
                // Bootstrap's .form-select[size]:not([size="1"]) resets padding and background-image at three classes'
                // specificity; the list box's own rule matches it (its class twice) and wins by coming later, so its rows
                // and scrollbar marks stay (T092; T096 found the reset once validation renders loaded Bootstrap).
                selector = ".form-select" + selector + selector;
            }

            string map = Map(id, vom?.Id);
            List<CssDeclaration> d = [new("box-sizing", "border-box")];

            bool isContainer = _containers.TryGetValue(id, out SemanticContainer? container);
            bool row = isContainer && container!.ChildIds.Count > 0 && Horizontal(id);
            LayoutNode? tracks = isContainer ? TrackGrid(id) : null;
            if (isContainer && TrackGridRow(container!))
            {
                // A row of a CSS grid has no box of its own: its columns are the grid's items (T123).
                yield return new CssRule(selector, [new("display", "contents")], map);
                yield break;
            }

            LayoutNode? flex = isContainer && container!.Type == ContainerType.FlexGroup && DerivedNode(container) is { Kind: LayoutKind.Flow } f ? f : null;
            d.Add(new("display", row ? "flex" : tracks is not null ? "grid" : flex is not null ? "flex" : isContainer ? "flow-root" : "block"));
            StyleAdjustment adjust = _in.Adjustments?.GetValueOrDefault(id) ?? StyleAdjustment.None;
            double width = flex is not null ? FlowWidth(id, box) : box.Width;
            d.Add(new("width", Css.Px(Math.Max(1, width + adjust.Width))));
            d.Add(new("height", Css.Px(Math.Max(1, box.Height + adjust.Height))));
            PositioningDecision? positioning = _overlays.Contains(id) && _parentOf.ContainsKey(id)
                ? _policy.Decide(new PositioningRequest(id, AbsoluteReason.Overlay))
                : null;
            bool overlay = positioning is { Absolute: true };
            if (overlay)
            {
                // An overlay only (FR-154–FR-156; §3; granted by PositioningPolicy, T128): out of the flow, at its static position
                // (top and left auto) shifted by its margins, which are measured in the same frame as its siblings' (in a row or
                // grid, from the content start).
                d.AddRange(PositioningPolicy.Declarations(positioning!));
                if (positioning!.SourceMapNote is string note)
                {
                    map += " " + note;
                }

                (double top, double left) = OverlayOffset(id, box);
                d.Add(new("margin", Css.Box(top + adjust.Top, 0, 0, left + adjust.Left)));
            }
            else if (_dismissOf.TryGetValue(id, out ElementId tag))
            {
                // A tag's dismiss button, nested in the tag after its text (T191; FR-213): inline, the source gap after the text.
                d[d.FindIndex(x => x.Property == "display")] = new("display", "inline-block");
                double textRight = _in.Model.TextContent.Where(t => t.SemanticId == tag).Select(t => (double)_in.Vom[t.VomId].Bounds.Right).DefaultIfEmpty(BoxOf(tag).X).Max();
                d.Add(new("margin", Css.Box(0, 0, 0, Math.Max(0, box.X - textRight) + adjust.Left)));
                d.Add(new("vertical-align", "middle"));
                d.Add(new("padding", "0"));
            }
            else
            {
                (double top, double left) = Offset(id, box);
                d.Add(new("margin", Css.Box(top + adjust.Top, 0, 0, left + adjust.Left)));
            }

            if (vom is { Overlaps.Count: > 0 })
            {
                // Paint order (FR-023; constitution § Layering): an element overlapping others stacks by its VOM z-order, so a
                // modal over the page's rows is painted above them.
                if (!overlay)
                {
                    d.Add(new("position", "relative"));
                }

                d.Add(new("z-index", vom.ZOrder.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
            else if (isContainer && container!.ChildIds.Any(_overlays.Contains) && !overlay)
            {
                d.Add(new("position", "relative"));   // the containing block of its overlays
            }

            if (tracks is not null)
            {
                GridDeclarations(id, tracks, box, d);
            }

            if (flex is not null)
            {
                d.Add(new("flex-wrap", "wrap"));
                d.Add(new("align-items", "flex-start"));
                d.Add(new("justify-content", "flex-start"));
                d.Add(new("align-content", "flex-start"));
                d.Add(new("column-gap", Css.Px(flex.Gaps.Column)));
                d.Add(new("row-gap", Css.Px(FlowRowGap(flex))));
            }

            bool text = vom?.PrimitiveType == PrimitiveType.TextRegion;
            ControlType? type = _controls.TryGetValue(id, out SemanticControl? control) ? control.Type : null;
            bool check = type is ControlType.Checkbox or ControlType.RadioButton or ControlType.Toggle;
            bool range = type is ControlType.Slider or ControlType.ProgressBar;
            List<CssDeclaration> inner = [];
            if (check)
            {
                // The form-check wrapper takes the box's place; its input fills it and takes its look (T096).
                d.Add(new("padding", "0"));
                d.Add(new("min-height", "0"));
                inner.AddRange([new("float", "none"), new("margin", "0"), new("width", "100%"), new("height", "100%")]);

                // Bootstrap draws the box, circle or switch. An opaque region's colour is its commonest pixel, outline and
                // anti-aliasing included, so only a control the image shows filled (checked, selected, on, indeterminate)
                // takes it, as its fill and border.
                const ControlStateFlags Filled = ControlStateFlags.Checked | ControlStateFlags.Selected | ControlStateFlags.On | ControlStateFlags.Indeterminate;
                if ((control!.State.Flags & Filled) != 0 && vom?.Fill is Color fill)
                {
                    inner.Add(new("background-color", Css.Colour(fill)));
                    inner.Add(new("border-color", Css.Colour(fill)));
                }

                if (control.State.Flags.HasFlag(ControlStateFlags.Indeterminate))
                {
                    // No static HTML expresses indeterminate: a centred bar over the input's fill, CSS only.
                    inner.Add(new("background-image", "linear-gradient(#FFFFFF, #FFFFFF)"));
                    inner.Add(new("background-size", $"50% {Css.Px(Math.Max(1, Math.Round(box.Height / 8.0)))}"));
                    inner.Add(new("background-position", "center"));
                    inner.Add(new("background-repeat", "no-repeat"));
                }
            }
            else if (range)
            {
                // Bootstrap draws the track, thumb and bar; the source box sets the size, and the value the bar's width.
                if (type == ControlType.ProgressBar)
                {
                    d[d.FindIndex(x => x.Property == "display")] = new("display", "flex");   // .progress lays its bar out as a flex item
                    if (control!.State.Value is double value && vom is not null)
                    {
                        inner.Add(new("width", $"{Math.Round(BarShare(vom, value)).ToString(System.Globalization.CultureInfo.InvariantCulture)}%"));
                    }
                }
            }
            else if (vom is not null && !text)
            {
                Appearance(vom, d);
            }
            else if (text)
            {
                d.Add(new("background", "none"));
                d.Add(new("border", "0"));
            }

            Typography(id, vom, box, text, d);
            TextEffects(id, d);
            if (row)
            {
                d.Add(new("--bs-gutter-x", "0"));
                d.Add(new("--bs-gutter-y", "0"));
                d.Add(new("flex-wrap", "nowrap"));
                d.Add(new("align-items", "flex-start"));
                // The children sit at their measured margins; .navbar's space-between would spread them across the row.
                d.Add(new("justify-content", "flex-start"));
            }

            Correct(adjust, vom, d, field: type is ControlType.TextInput or ControlType.PasswordInput or ControlType.NumericInput
                or ControlType.SearchInput or ControlType.Select);

            // Bootstrap overrides (T138; FR-146/147): an element with a Bootstrap component class has every visual group written,
            // measured or neutral; where Bootstrap's own rules are more specific than one class, those groups move to a rule
            // repeating the element's class (geometry stays in the one-class rule, which the responsive overrides target).
            IReadOnlyList<string> framework = target.FrameworkClasses;
            CssRule? visual = null;
            if (BootstrapDefaultsTable.IsComponent(framework))
            {
                VisualProperty keep = VisualProperty.None;
                if (type == ControlType.ProgressBar && vom is not null)
                {
                    keep = ProgressTrack(vom, control!.State.Value, d);
                }

                Complete(d, keep);
                int needed = BootstrapDefaultsTable.Specificity(framework);
                if (selector.Count(ch => ch == '.') < needed)
                {
                    visual = new CssRule(Repeat(target.ClassName, needed), [.. d.Where(x => IsVisual(x.Property))], map);
                    d.RemoveAll(x => IsVisual(x.Property));
                }
            }

            yield return new CssRule(selector, d, map);
            if (visual is not null)
            {
                yield return visual;
            }

            // A field showing a hint (the Placeholder state) is mapped with placeholder="…" (contracts/generated-output.md §2):
            // the browser paints it in ::placeholder's colour, Bootstrap's grey unless restated with the source's ink, and
            // Firefox dims it unless its opacity is 1.
            if (control?.Mask is MaskedValue mask)
            {
                yield return new CssRule(selector + "::placeholder", [new("color", Css.Colour(mask.Ink)), new("opacity", "1")], map);   // the mask's bullets
            }
            else if (control is not null && control.State.Flags.HasFlag(ControlStateFlags.Placeholder) && control.TextRecognized
                && type is ControlType.TextInput or ControlType.PasswordInput or ControlType.NumericInput or ControlType.SearchInput or ControlType.TextArea
                && d.Concat(visual?.Declarations ?? []).LastOrDefault(x => x.Property == "color") is CssDeclaration ink)
            {
                yield return new CssRule(selector + "::placeholder", [ink, new("opacity", "1")], map);
            }

            // The framework's elements inside this one (T138): a check box's input and a bar keep the look generated for them
            // above, completed; every other part (a card's body, an accordion's items, breadcrumb and pagination items) is
            // neutral. A table's cells are styled by Bootstrap through the table (.table>:not(caption)>*>*).
            string? innerClass = check ? "form-check-input" : type == ControlType.ProgressBar ? "progress-bar" : null;
            (string Class, FrameworkPart Part)[] parts = [.. target.Parts
                .Select(p => (Class: p.Classes.FirstOrDefault(c => BootstrapDefaultsTable.IsComponent([c])), Part: p))
                .Where(p => p.Class is not null).Select(p => (p.Class!, p.Part))];
            if (inner.Count > 0 && !parts.Any(p => p.Class == innerClass))
            {
                yield return new CssRule(selector + (check ? " > .form-check-input" : " > .progress-bar"), inner, map);
            }

            foreach (IGrouping<string, (string Class, FrameworkPart Part)> group in parts.GroupBy(p => p.Class, StringComparer.Ordinal))
            {
                List<CssDeclaration> part = group.Key == innerClass ? [.. inner] : [];
                VisualProperty keep = BootstrapDefaultsTable.Draws([group.Key]) ? VisualProperty.Background | VisualProperty.Border | VisualProperty.Radius : VisualProperty.None;
                if (group.Key == innerClass && vom is not null)
                {
                    keep = check ? CheckInput(vom, part) : ProgressBar(vom, control!.State.Value, part);
                }

                Complete(part, keep);
                int owner = Math.Max(1, BootstrapDefaultsTable.Specificity(group.SelectMany(p => p.Part.Classes)) - 1);
                yield return new CssRule(Repeat(target.ClassName, owner) + (group.All(p => p.Part.Child) ? " > ." : " .") + group.Key, part, map);
            }

            if (framework.Contains(BootstrapDefaultsTable.TableCells.Class))
            {
                List<CssDeclaration> cells = [];
                Complete(cells);
                cells.Add(new("display", "block"));
                yield return new CssRule(Repeat(target.ClassName, BootstrapDefaultsTable.TableCells.Specificity) + " > * > * > *", cells, map);

                // The table's rows are laid out in flow like any container's children (each row at its measured margins, its
                // cells at theirs), not by the table algorithm, which would size the columns from the widest cell (a full-width
                // rule between rows) and move every other column away: the row groups have no box, and every row is a flex line
                // of its cells (what a row container's own rule says too, so the two agree in any order), its cells blocks.
                yield return new CssRule(selector + " > *", [new("display", "contents")], map);
                yield return new CssRule(selector + " > * > *", [new("display", "flex"), new("flex-wrap", "nowrap"), new("align-items", "flex-start")], map);
            }

            if (_optionPadding.TryGetValue(id, out double optionPadding))
            {
                yield return new CssRule(selector + " > *", [new("padding", Css.Box(optionPadding, 0, optionPadding, 0))], map);
            }

            if (row)
            {
                yield return new CssRule(selector + " > *",
                    [new("flex", "0 0 auto"), new("width", "auto"), new("max-width", "none"), new("padding", "0"), new("margin", "0")], map);
            }
        }

        // The appearance corrections of an adjustment (T150): border overrides, text scale and shifts, generic re-emission, hiding.
        private static void Correct(StyleAdjustment adjust, VomElement? vom, List<CssDeclaration> d, bool field = false)
        {
            void Set(string property, string value)
            {
                d.RemoveAll(x => x.Property == property);
                d.Add(new(property, value));
            }

            if (adjust.EmitGeneric && vom is not null)
            {
                d.RemoveAll(x => x.Property is "background" or "background-color" or "background-image" or "border" or "border-style" or "border-width"
                    or "border-color" or "border-radius" or "box-shadow" or "opacity");
                Appearance(vom, d);
                Set("visibility", "visible");
            }

            if (adjust.BorderWidths is Sides w)
            {
                d.RemoveAll(x => x.Property is "border" or "border-style" or "border-width");
                if (w.Top + w.Right + w.Bottom + w.Left > 0)
                {
                    d.Add(new("border-style", "solid"));
                    d.Add(new("border-width", Css.Box(w.Top, w.Right, w.Bottom, w.Left)));
                }
                else
                {
                    d.Add(new("border", "0"));
                }
            }

            if (adjust.BorderColor is Color c)
            {
                Set("border-color", Css.Colour(c));
            }

            if (adjust.BorderRadius is Corners r)
            {
                Set("border-radius", Css.Box(r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft));
            }

            if (adjust.FontScale != 1 && Px(d, "font-size") is double size)
            {
                Set("font-size", Css.Px(Math.Max(1, size * adjust.FontScale)));
            }

            if (adjust.LineHeight != 0 && field)
            {
                // A field (an <input>, a <select>) centres its text in its content box whatever its line-height, so the text
                // moves by padding: extra bottom padding lifts it by half, extra top padding lowers it. A line-height change of
                // −2k (lift by k) becomes 2k of bottom padding.
                double[] padding = Paddings(d);
                double lift = -adjust.LineHeight / 2;
                padding[lift > 0 ? 2 : 0] += 2 * Math.Abs(lift);
                Set("padding", Css.Box(padding[0], padding[1], padding[2], padding[3]));
            }
            else if (adjust.LineHeight != 0 && Px(d, "line-height") is double line)
            {
                Set("line-height", Css.Px(Math.Max(1, line + adjust.LineHeight)));
            }

            if (adjust.TextIndent != 0)
            {
                Set("text-indent", Css.Px(adjust.TextIndent));
            }

            if (adjust.Hidden)
            {
                Set("visibility", "hidden");
            }
        }

        // A declared length in px, or null when absent or not a plain length.
        // The element's padding as [top, right, bottom, left] px, from its last padding declaration (CSS shorthand of one to four px values).
        private static double[] Paddings(List<CssDeclaration> d)
        {
            string[] parts = (d.LastOrDefault(x => x.Property == "padding")?.Value ?? "0").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            double[] v = [.. parts.Select(p => p == "0" ? 0 : double.TryParse(p.EndsWith("px", StringComparison.Ordinal) ? p[..^2] : p, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) ? x : 0)];
            return v.Length switch
            {
                1 => [v[0], v[0], v[0], v[0]],
                2 => [v[0], v[1], v[0], v[1]],
                3 => [v[0], v[1], v[2], v[1]],
                _ => [v[0], v[1], v[2], v[3]],
            };
        }

        private static double? Px(List<CssDeclaration> d, string property)
        {
            string? value = d.LastOrDefault(x => x.Property == property)?.Value;
            return value is null ? null
                : value == "0" ? 0
                : value.EndsWith("px", StringComparison.Ordinal) && double.TryParse(value[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out double px) ? px
                : null;
        }

        private static string Repeat(string className, int times) => string.Concat(Enumerable.Repeat("." + className, Math.Max(1, times)));

        // The properties of the seven groups Bootstrap's rules set (BootstrapDefaultsTable).
        private static bool IsVisual(string p) =>
            p is "color" or "background" or "background-color" or "background-image" or "padding" or "box-shadow"
                or "font" or "font-size" or "font-weight" or "font-family" or "line-height"
            || p.StartsWith("border", StringComparison.Ordinal) || p.StartsWith("padding-", StringComparison.Ordinal);

        // Every group not yet written gets its neutral value, so Bootstrap's default never shows (FR-146): inherited colour and
        // type, no fill, border, radius, padding or shadow. A group in keep is left to Bootstrap's widget drawing when unmeasured.
        private static void Complete(List<CssDeclaration> d, VisualProperty keep = VisualProperty.None)
        {
            bool Has(Func<string, bool> p) => d.Any(x => p(x.Property));
            void Neutral(VisualProperty group, Func<string, bool> written, CssDeclaration value)
            {
                if (!keep.HasFlag(group) && !Has(written))
                {
                    d.Add(value);
                }
            }

            Neutral(VisualProperty.Colour, p => p == "color", new("color", "inherit"));
            Neutral(VisualProperty.Background, p => p is "background" or "background-color" or "background-image", new("background-color", "transparent"));
            Neutral(VisualProperty.Border, p => p.StartsWith("border", StringComparison.Ordinal) && !p.Contains("radius", StringComparison.Ordinal), new("border", "0"));
            Neutral(VisualProperty.Radius, p => p.Contains("radius", StringComparison.Ordinal), new("border-radius", "0"));
            Neutral(VisualProperty.Padding, p => p.StartsWith("padding", StringComparison.Ordinal), new("padding", "0"));
            foreach (string font in (string[])["font-size", "font-weight", "line-height"])
            {
                Neutral(VisualProperty.Font, p => p == font, new(font, "inherit"));
            }

            Neutral(VisualProperty.Shadow, p => p == "box-shadow", new("box-shadow", "none"));
        }

        // A check box's, radio's or switch's input: its measured border and radius (its fill is set when the source shows it
        // filled); unmeasured, Bootstrap's drawing stays.
        private static VisualProperty CheckInput(VomElement vom, List<CssDeclaration> d)
        {
            if (vom.Border is BorderInfo border)
            {
                Sides w = border.Widths;
                d.Add(new("border-style", "solid"));
                d.Add(new("border-width", Css.Box(w.Top, w.Right, w.Bottom, w.Left)));
                if (!d.Any(x => x.Property == "border-color"))
                {
                    d.Add(new("border-color", Css.Colour(border.Color)));
                }
            }

            Corners r = vom.Radius;
            if (r.All.Any(v => v > 0))
            {
                d.Add(new("border-radius", Css.Box(r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft)));
            }

            return VisualProperty.Background | VisualProperty.Border | VisualProperty.Radius;
        }

        // A progress bar's track: its measured border, radius and track colour; unmeasured, Bootstrap's drawing stays.
        private VisualProperty ProgressTrack(VomElement vom, double? value, List<CssDeclaration> d)
        {
            if (vom.Border is BorderInfo border)
            {
                Sides w = border.Widths;
                d.Add(new("border-style", "solid"));
                d.Add(new("border-width", Css.Box(w.Top, w.Right, w.Bottom, w.Left)));
                d.Add(new("border-color", Css.Colour(border.Color)));
            }

            Corners r = vom.Radius;
            if (r.All.Any(v => v > 0))
            {
                d.Add(new("border-radius", Css.Box(r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft)));
            }

            if (ProgressColours(vom, value).Track is Color track)
            {
                d.Add(new("background-color", Css.Colour(track)));
            }

            return VisualProperty.Background | VisualProperty.Radius;
        }

        // A progress bar's fill: its measured colour; unmeasured, Bootstrap's drawing stays.
        private VisualProperty ProgressBar(VomElement vom, double? value, List<CssDeclaration> d)
        {
            if (ProgressColours(vom, value).Bar is Color bar)
            {
                d.Add(new("background-color", Css.Colour(bar)));
            }

            return VisualProperty.Background;
        }

        // The bar's and the track's colours: the first and last segments when the detector split the track where the fill
        // ends; else the element's colour is the bar's when full and the track's when empty, and the other is unknown.
        private (Color? Bar, Color? Track) ProgressColours(VomElement vom, double? value)
        {
            VomElement[] segments = TrackSegments(vom);
            if (segments.Length >= 2)
            {
                return (segments[0].Fill, segments[^1].Fill);
            }

            return value switch
            {
                >= 100 => (vom.Fill, null),
                <= 0 => (null, vom.Fill),
                _ => (null, null),
            };
        }

        // The parts of a track the detector split: this element and the same-row elements touching it, left to right.
        private VomElement[] TrackSegments(VomElement vom)
        {
            VomElement[] row = vom.ParentId is ElementId parent
                ? [.. _in.Vom[parent].ChildIds.Select(id => _in.Vom[id]).Where(o => o.Id != vom.Id && o.PrimitiveType != PrimitiveType.TextRegion
                    && Math.Abs(o.Bounds.Y - vom.Bounds.Y) <= 1 && Math.Abs(o.Bounds.Height - vom.Bounds.Height) <= 1)]
                : [];
            List<VomElement> segments = [vom];
            Box track = vom.Bounds;
            bool grown = true;
            while (grown)
            {
                grown = false;
                foreach (VomElement o in row.Where(o => !segments.Contains(o)))
                {
                    int gap = Math.Max(o.Bounds.X - track.Right, track.X - o.Bounds.Right);
                    if (gap <= 2)
                    {
                        track = track.Union(o.Bounds);
                        segments.Add(o);
                        grown = true;
                    }
                }
            }

            return [.. segments.OrderBy(s => s.Bounds.X)];
        }

        // A select's chevron in the source: the largest small mark (at most half its height) in its right quarter.
        private VomElement? Chevron(VomElement select)
        {
            Box b = select.Bounds;
            return _in.Vom.Elements
                .Where(e => e.Id != select.Id && e.PrimitiveType != PrimitiveType.TextRegion && b.Contains(e.Bounds)
                    && e.Bounds.X >= b.Right - (0.25 * b.Width) && e.Bounds.Height <= 0.5 * b.Height && e.Bounds.Width >= 4)
                .OrderByDescending(e => e.Bounds.Area).ThenBy(e => e.Id).FirstOrDefault();
        }

        // The bar's width within this element, in percent: the value is a share of the whole track, and the detector may
        // have split the track where its fill ends, so the track is this element plus the parts of it touching it in the
        // same row (same top and height, within a device pixel or two; T096).
        private double BarShare(VomElement vom, double value)
        {
            Box track = vom.Bounds;
            VomElement[] row = vom.ParentId is ElementId parent
                ? [.. _in.Vom[parent].ChildIds.Select(id => _in.Vom[id]).Where(o => o.Id != vom.Id && o.PrimitiveType != PrimitiveType.TextRegion
                    && Math.Abs(o.Bounds.Y - vom.Bounds.Y) <= 1 && Math.Abs(o.Bounds.Height - vom.Bounds.Height) <= 1)]
                : [];
            bool grown = true;
            while (grown)
            {
                grown = false;
                foreach (VomElement o in row.Where(o => !track.Contains(o.Bounds)))
                {
                    int gap = Math.Max(o.Bounds.X - track.Right, track.X - o.Bounds.Right);
                    if (gap <= 2)
                    {
                        track = track.Union(o.Bounds);
                        grown = true;
                    }
                }
            }

            double end = track.X + (value / 100 * track.Width);
            return Math.Clamp((end - vom.Bounds.X) / Math.Max(1, vom.Bounds.Width) * 100, 0, 100);
        }

        // The margins that put the element at its source position, given where the parent's flow places it.
        private (double Top, double Left) Offset(ElementId id, Box box)
        {
            if (!_parentOf.TryGetValue(id, out ElementId parentId))
            {
                return (0, 0);
            }

            Box parent = BoxOf(parentId);
            Sides border = VomOf(parentId)?.Border?.Widths ?? default;
            double contentTop = parent.Y + border.Top, contentLeft = parent.X + border.Left;
            SemanticContainer p = _containers[parentId];
            if (p.Type == ContainerType.FlexGroup && DerivedNode(p) is { Kind: LayoutKind.Flow })
            {
                return (0, 0);   // a flex-wrap item: the flex group places it
            }

            if (TrackGridRow(p))
            {
                // A CSS grid cell: the grid places it in its column's track, after the gap it holds.
                int j = IndexOf(p.ChildIds, id);
                return (0, j > 0 ? box.X - BoxOf(p.ChildIds[j - 1]).Right : 0);
            }

            // The previous sibling in the flow: overlays are out of it.
            int index = IndexOf(p.ChildIds, id);
            ElementId? before = p.ChildIds.Take(Math.Max(0, index)).Where(c => !_overlays.Contains(c) && !_dismissOf.ContainsKey(c)).Select(c => (ElementId?)c).LastOrDefault();
            Box? previous = before is ElementId b ? BoxOf(b) : null;
            return Horizontal(parentId)
                ? (box.Y - contentTop, box.X - (previous?.Right ?? contentLeft))
                : (box.Y - (previous?.Bottom ?? contentTop), box.X - contentLeft);
        }

        // An overlay's margins from its static position: after its previous flow sibling in a block flow, else the content start.
        private (double Top, double Left) OverlayOffset(ElementId id, Box box)
        {
            ElementId parentId = _parentOf[id];
            SemanticContainer p = _containers[parentId];
            bool block = !Horizontal(parentId) && TrackGrid(parentId) is null && p.Type != ContainerType.FlexGroup;
            if (block)
            {
                return Offset(id, box);
            }

            Box parent = BoxOf(parentId);
            Sides border = VomOf(parentId)?.Border?.Widths ?? default;
            return (box.Y - (parent.Y + border.Top), box.X - (parent.X + border.Left));
        }

        // The layout node a layout-derived container (a grid's row or column, a flow's group) comes from (T122).
        private LayoutNode? DerivedNode(SemanticContainer c) =>
            c.VomId is null && c.LayoutNodeId is ElementId id && _nodes.TryGetValue(id, out LayoutNode? node) ? node : null;

        // A horizontal layout, or a grid row on twelve columns (a Bootstrap .row of its columns, T123).
        private bool Horizontal(ElementId containerId) =>
            _layoutOf.GetValueOrDefault(containerId)?.Kind == LayoutKind.Horizontal
            || (_containers.TryGetValue(containerId, out SemanticContainer? c) && c.Type == ContainerType.Row
                && DerivedNode(c) is { Kind: LayoutKind.Grid, Realisation.Kind: LayoutRealisationKind.TwelveColumns });

        // The grid node of a container laid out as a CSS grid (its tracks kept, T121/T123).
        private LayoutNode? TrackGrid(ElementId containerId) =>
            _layoutOf.GetValueOrDefault(containerId) is { Kind: LayoutKind.Grid, Realisation.Kind: LayoutRealisationKind.Tracks, Grid: not null } node ? node : null;

        // A row of a CSS grid: display: contents, so its columns are the grid's items.
        private bool TrackGridRow(SemanticContainer c) =>
            c.Type == ContainerType.Row && DerivedNode(c) is { Kind: LayoutKind.Grid, Realisation.Kind: LayoutRealisationKind.Tracks };

        // The CSS grid: its measured tracks and gaps (never forced uniform: unequal gaps become tracks of their own) and the
        // padding that puts its first cell where the source has it.
        private void GridDeclarations(ElementId id, LayoutNode grid, Box box, List<CssDeclaration> d)
        {
            Box cells = grid.SourceGeometry.Skip(1).Aggregate(grid.SourceGeometry[0].Box, (u, g) => u.Union(g.Box));
            Sides border = VomOf(id)?.Border?.Widths ?? default;
            double[] lefts = [.. grid.SourceGeometry.Take(grid.Grid!.Columns).Select(g => (double)g.Box.X)];
            // Each column's track holds the gap before it and the column (a cell's left margin is that gap), so unequal gaps stay.
            List<string> template = [];
            for (int j = 0; j < grid.Grid.Columns; j++)
            {
                double gap = j == 0 ? 0 : lefts[j] - (lefts[j - 1] + grid.Grid.Tracks[j - 1]);
                template.Add(Css.Px(gap + grid.Grid.Tracks[j]));
            }

            d.Add(new("grid-template-columns", string.Join(' ', template)));
            d.Add(new("column-gap", "0"));
            d.Add(new("row-gap", Css.Px(grid.Gaps.Row)));
            d.Add(new("align-items", "start"));
            d.Add(new("padding", Css.Box(cells.Y - box.Y - border.Top, 0, 0, cells.X - box.X - border.Left)));
        }

        // A flex group as wide as the flow's container lets it be (its content edge, padding mirrored), so it wraps where the source does.
        private double FlowWidth(ElementId id, Box box)
        {
            if (!_parentOf.TryGetValue(id, out ElementId parentId))
            {
                return box.Width;
            }

            Box parent = BoxOf(parentId);
            Sides border = VomOf(parentId)?.Border?.Widths ?? default;
            double inset = box.X - (parent.X + border.Left);
            return Math.Max(box.Width, parent.Right - border.Right - inset - box.X);
        }

        // The gap between a flow's rows: from one row's bottom to the next row's top.
        private static double FlowRowGap(LayoutNode flow)
        {
            int[] tops = [.. flow.SourceGeometry.Select(g => g.Box.Y).Distinct().Order()];
            if (tops.Length < 2)
            {
                return 0;
            }

            int firstBottom = flow.SourceGeometry.Where(g => g.Box.Y == tops[0]).Max(g => g.Box.Bottom);
            return Math.Max(0, tops[1] - firstBottom);
        }

        private static int IndexOf(IReadOnlyList<ElementId> ids, ElementId id)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                if (ids[i] == id)
                {
                    return i;
                }
            }

            return -1;
        }

        private static void Appearance(VomElement vom, List<CssDeclaration> d)
        {
            if (vom.Gradient is GradientInfo gradient && gradient.Stops.Count >= 2)
            {
                string stops = string.Join(", ", gradient.Stops.Select(s => $"{Css.Colour(s.Color)} {Css.Number(s.Offset * 100)}%"));
                d.Add(new("background-image", gradient.Kind == GradientKind.Linear
                    ? $"linear-gradient({Css.Number(gradient.Angle)}deg, {stops})"
                    : $"radial-gradient(ellipse farthest-corner at center, {stops})"));
            }
            else if (vom.Fill is Color fill && vom.PrimitiveType != PrimitiveType.TextRegion
                && !(vom.BoundaryKind == Uxc.Primitives.BoundaryKind.Latent && vom.PrimitiveType == PrimitiveType.CompositeRegion))
            {
                // A text region's fill is its ink, not a surface: painted as a background it hid the text under a bar. An
                // inferred group draws nothing (its fill is only what shows through it): painted, it covered the hairline
                // gaps between the table rows it grouped.
                d.Add(new("background-color", Css.Colour(fill)));
            }

            if (vom.Border is BorderInfo border)
            {
                Sides w = border.Widths;
                d.Add(new("border-style", "solid"));
                d.Add(new("border-width", Css.Box(w.Top, w.Right, w.Bottom, w.Left)));
                d.Add(new("border-color", Css.Colour(border.Color)));
            }
            else
            {
                d.Add(new("border", "0"));
            }

            Corners r = vom.Radius;
            if (r.All.Any(v => v > 0))
            {
                d.Add(new("border-radius", Css.Box(r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft)));
            }

            if (vom.Shadow.Count > 0)
            {
                d.Add(new("box-shadow", string.Join(", ", vom.Shadow.Select(s => $"{Css.Px(s.Dx)} {Css.Px(s.Dy)} {Css.Px(s.Blur)} {Css.Px(s.Spread)} {Css.Colour(s.Color)}"))));
            }

            if (vom.Opacity < 1)
            {
                d.Add(new("opacity", Css.Number(vom.Opacity)));
            }
        }

        // A single text line's line height. With a bundled face (T161) it puts the baseline on the measured one, as the browser
        // lays it out in whole pixels (BaselineLineHeight); the unrounded centring, 2b − (a − d)·S, left it a pixel off whenever
        // the roundings did not cancel. Without a face, or without a positive solution, the box height.
        private static double SingleLineHeight(TextStyle? style, TextLineGeometry? geometry, Box box, double size)
        {
            if (style?.FontFamily is string family && geometry is not null && BundledFonts.Table(family, style.FontWeight ?? 400) is FontMetricTable face)
            {
                double height = BaselineLineHeight(face, size, geometry.Baseline - box.Y);
                if (height > 0)
                {
                    return height;
                }
            }

            return box.Height;
        }

        // The FR-214 text effects (T190; contracts/generated-output.md §4): the declarations TextEffectVerifier rendered (T189), for
        // a set it found reproducible. A raster-preserved set paints nothing of its own: the region's crop (RasterRegionExporter)
        // shows it, and the text stays real and selectable but transparent over it. Lengths are source px, as all of this
        // stylesheet's geometry (scale 1).
        private void TextEffects(ElementId id, List<CssDeclaration> d)
        {
            if (!_controls.TryGetValue(id, out SemanticControl? control) || !control.TextEffects.All().Any())
            {
                return;
            }

            void Set(CssDeclaration declaration)
            {
                int at = d.FindIndex(x => x.Property == declaration.Property);
                if (at >= 0)
                {
                    d[at] = declaration;
                }
                else
                {
                    d.Add(declaration);
                }
            }

            if (control.TextEffects.RasterPreserved)
            {
                Set(new("color", "transparent"));
                return;
            }

            Color? ink = _in.Model.TextContent.FirstOrDefault(t => t.SemanticId == id)?.Style.Color;
            foreach (CssDeclaration declaration in TextEffectCss.Declarations(control.TextEffects, 1, ink))
            {
                Set(declaration);
            }
        }

        private void Typography(ElementId id, VomElement? vom, Box box, bool text, List<CssDeclaration> d)
        {
            VomElement[] lines = text && vom is not null
                ? [vom]
                : [.. _in.Model.TextContent.Where(t => t.SemanticId == id && t.VomId != vom?.Id).Select(t => _in.Vom[t.VomId]).OrderBy(l => l.Bounds.Y).ThenBy(l => l.Bounds.X)];
            if (lines.Length == 0 && !text && vom is not null && _controls.TryGetValue(id, out SemanticControl? masked) && masked.Mask is MaskedValue mask)
            {
                // A masked value, drawn by the browser as bullets (the placeholder): in the family of the page's other
                // text-entry fields (a form's fields share one), sized so a bullet's ink is as tall as the source's mask
                // character, spaced (letter-spacing) to the source's pitch, from where the source's mask starts.
                TextStyle? peer = _controls.Values.Where(c => c.Id != id && c.Mask is null && c.Type is ControlType.TextInput or ControlType.PasswordInput
                        or ControlType.NumericInput or ControlType.SearchInput)
                    .SelectMany(c => _in.Model.TextContent.Where(t => t.SemanticId == c.Id && t.Style?.FontSize is not null)).OrderBy(t => t.VomId).Select(t => t.Style).FirstOrDefault();
                if (peer is not null && BundledFonts.FamilyValue(peer) is string peerValue)
                {
                    d.Add(new("font-family", peerValue));
                }

                int maskWeight = peer?.FontWeight ?? 400;
                FontMetricTable? face = peer?.FontFamily is string fam ? BundledFonts.Table(fam, maskWeight) : null;
                double advance = face is not null && face.Advances.TryGetValue('•', out double a) ? a : 0;
                double inkHeight = face?.Bullet is BulletInk b ? b.Top - b.Bottom : 0;
                double maskSize = inkHeight > 0 ? mask.Extent.Height / inkHeight   // the bullet as tall as the source's mark
                    : advance > 0 ? mask.Pitch / advance
                    : peer?.FontSize ?? (16 * _in.Vom.ScaleFactor);
                d.Add(new("font-size", Css.Px(maskSize)));
                d.Add(new("font-weight", maskWeight.ToString(CultureInfo.InvariantCulture)));
                if (advance > 0 && Math.Abs(mask.Pitch - (advance * maskSize)) >= 0.05)
                {
                    d.Add(new("letter-spacing", Css.Px(mask.Pitch - (advance * maskSize))));   // and at the source's pitch
                }

                d.Add(new("color", Css.Colour(mask.Ink)));

                // The field centres its line: the baseline lies (ascent − descent) / 2 below the content box's middle, and the
                // bullet's ink centre above it by the middle of its ink box. Padding at the bottom (or top) moves that middle
                // by half its height onto the source mask's centre; the left padding starts the first bullet's ink where
                // the source's first character starts.
                Sides edge = vom.Border?.Widths ?? default;
                double left = mask.Extent.X - box.X - edge.Left - ((face?.Bullet?.Left ?? 0) * maskSize), bottom = 0, top = 0;
                if (face?.Bullet is BulletInk ink)
                {
                    double middle = box.Y + edge.Top + ((box.Height - edge.Top - edge.Bottom) / 2.0);
                    double centre = middle + ((face.Ascent - face.Descent) / 2 * maskSize) - ((ink.Top + ink.Bottom) / 2 * maskSize);
                    double lift = centre - (mask.Extent.Y + (mask.Extent.Height / 2.0));
                    (top, bottom) = lift >= 0 ? (0.0, 2 * lift) : (-2 * lift, 0.0);
                }

                d.Add(new("padding", Css.Box(top, 0, bottom, Math.Max(0, left))));
                return;
            }

            if (lines.Length == 0)
            {
                // Lettering read on the control's own region (a ribbon's band, T215): its measured typography alone; the band's
                // box and line come from its effect declarations.
                if (!text && vom is not null && _in.Model.TextContent.FirstOrDefault(t => t.SemanticId == id && t.VomId == vom.Id)?.Style is TextStyle own)
                {
                    if (BundledFonts.FamilyValue(own) is string ownValue)
                    {
                        d.Add(new("font-family", ownValue));
                    }

                    d.Add(new("font-size", Css.Px(own.FontSize ?? box.Height * 0.6)));
                    d.Add(new("font-weight", (own.FontWeight ?? 400).ToString(CultureInfo.InvariantCulture)));
                    if (own.Color is Color ownColour)
                    {
                        d.Add(new("color", Css.Colour(ownColour)));
                    }
                }

                return;
            }

            VomElement first = lines[0];
            TextLineGeometry? geometry = _lines.GetValueOrDefault(first.Id);
            double xHeight = geometry?.XHeight ?? first.Text?.XHeight ?? first.Bounds.Height * 0.6;
            double cap = geometry?.CapHeight ?? 0;
            double stroke = geometry?.StrokeWidth ?? first.Text?.StrokeWidth ?? 1;
            // The inferred typography (T161) when font inference ran; else the US1 estimate from Arial's proportions.
            TextStyle? style = _in.Model.TextContent.FirstOrDefault(t => t.VomId == first.Id)?.Style;
            double size = style?.FontSize ?? (cap > xHeight ? cap / CapHeightEm : xHeight / XHeightEm);
            if (style is not null && BundledFonts.FamilyValue(style) is string familyValue)
            {
                d.Add(new("font-family", familyValue));
            }

            d.Add(new("font-size", Css.Px(size)));
            d.Add(new("font-weight", style?.FontWeight is int weight ? weight.ToString(CultureInfo.InvariantCulture) : stroke / Math.Max(1, xHeight) >= BoldStroke ? "700" : "400"));
            if (style?.LetterSpacing is double spacing)
            {
                d.Add(new("letter-spacing", Css.Px(spacing)));
            }

            Color? colour = style?.Color ?? geometry?.Color ?? first.Fill;
            if (colour is Color c)
            {
                d.Add(new("color", Css.Colour(c)));
            }

            if (text)
            {
                d.Add(new("line-height", Css.Px(lines.Length == 1 ? SingleLineHeight(style, geometry, box, size) : style?.LineHeight ?? size * 1.2)));
                d.Add(new("padding", "0"));
                if (lines.Length == 1)
                {
                    d.Add(new("white-space", "nowrap"));
                }

                return;
            }

            // A box around its text: a field's value inset from its left edge, a caption centred.
            Sides border = vom?.Border?.Widths ?? default;
            Control? control = _controls.TryGetValue(id, out SemanticControl? sc) ? sc.Type switch
            {
                ControlType.Button or ControlType.Badge => Control.Centred,
                ControlType.TextInput or ControlType.PasswordInput or ControlType.NumericInput or ControlType.SearchInput or ControlType.TextArea
                    or ControlType.Select => Control.Field,
                ControlType.ListBox => Control.List,
                _ => null,
            } : null;
            if (control == Control.List)
            {
                // A list box's rows (T092): each option one row pitch tall (the median step between line tops), the first
                // centred in its pitch below the top edge, every row inset from the left like a field's value.
                double[] steps = [.. lines.Zip(lines.Skip(1), (a, b) => (double)(b.Bounds.Y - a.Bounds.Y)).Where(p => p > 0).Order()];
                double pitch = steps.Length > 0 ? steps[steps.Length / 2] : box.Height - border.Top - border.Bottom;
                double top = Math.Max(0, first.Bounds.Y - box.Y - border.Top - ((pitch - first.Bounds.Height) / 2));
                // The highlight of its selected rows ends where the source's does (short of its scrollbar track): the right
                // padding stops the options' band there. The band is the widest filled surface inside it at least a row tall.
                VomElement? band = vom is null ? null : Descendants(vom).Where(e => e.PrimitiveType is PrimitiveType.Rectangle or PrimitiveType.RoundedRectangle
                    && e.Fill is not null && e.Bounds.Width >= box.Width / 2 && e.Bounds.Height >= 0.8 * pitch).OrderByDescending(e => e.Bounds.Width).ThenBy(e => e.Id).FirstOrDefault();
                double right = band is null ? 0 : Math.Max(0, box.Right - border.Right - band.Bounds.Right);
                d.Add(new("padding", Css.Box(top, right, 0, Math.Max(0, first.Bounds.X - box.X - border.Left))));
                d.Add(new("line-height", Css.Px(Math.Max(1, pitch))));
                if (style?.FontFamily is string listFamily && BundledFonts.Table(listFamily, style.FontWeight ?? 400) is FontMetricTable listFace)
                {
                    _optionPadding[id] = Math.Max(0, (pitch - ((listFace.Ascent + listFace.Descent) * size)) / 2);
                }

                // The source's scrollbar marks (a thumb or the end arrows: narrow marks at the right edge) are painted as
                // solid boxes where the source has them, in their colour: the pinned renderer hides native scrollbars
                // (research.md, --hide-scrollbars), and the output may not reference images beyond raster crops.
                VomElement[] marks = vom is null ? [] : [.. vom.ChildIds.Select(c => _in.Vom[c]).Where(c => c.PrimitiveType != PrimitiveType.TextRegion
                    && c.Fill is not null && c.Bounds.X >= box.Right - (0.15 * box.Width) && c.Bounds.Width <= 0.1 * box.Width).OrderBy(c => c.Bounds.Y)];
                if (marks.Length > 0)
                {
                    List<(string Image, double Width, double Height, double X, double Y)> layers = [];
                    for (int i = 0; i < marks.Length; i++)
                    {
                        VomElement m = marks[i];
                        string ink = Css.Colour(m.Fill!.Value);
                        double x = m.Bounds.X - box.X - border.Left, y = m.Bounds.Y - box.Y - border.Top, w = m.Bounds.Width, h = m.Bounds.Height;
                        bool small = h <= box.Height / 4.0;
                        bool up = i == 0 && small && m.Bounds.Y - box.Y < box.Height / 4.0;
                        bool down = i == marks.Length - 1 && small && box.Bottom - m.Bounds.Bottom < box.Height / 4.0 && !up;
                        if (up || down)
                        {
                            // A scroll arrow: a triangle filling its box, its point at the middle of the top (up) or bottom (down).
                            // Each half is coloured up to its diagonal from the point to the outer corner; the halves are whole
                            // pixels wide and share the middle column, which two half-pixel edges would leave as a faint seam.
                            string vertical = up ? "top" : "bottom";
                            double half = Math.Ceiling(w / 2), start = Math.Floor(w / 2);
                            layers.Add(($"linear-gradient(to {vertical} left, {ink} 50%, transparent 50%)", half, h, x, y));
                            layers.Add(($"linear-gradient(to {vertical} right, {ink} 50%, transparent 50%)", w - start, h, x + start, y));
                        }
                        else
                        {
                            layers.Add(($"linear-gradient({ink}, {ink})", w, h, x, y));   // the thumb, or a mark of another shape
                        }
                    }

                    if (sc?.Track is ScrollTrack track)
                    {
                        // The track the marks sit on, painted beneath them (the last layer is the bottom one).
                        string trackColour = Css.Colour(track.Color);
                        layers.Add(($"linear-gradient({trackColour}, {trackColour})", track.Bounds.Width, track.Bounds.Height,
                            track.Bounds.X - box.X - border.Left, track.Bounds.Y - box.Y - border.Top));
                    }

                    d.Add(new("background-image", string.Join(", ", layers.Select(l => l.Image))));
                    d.Add(new("background-size", string.Join(", ", layers.Select(l => $"{Css.Px(l.Width)} {Css.Px(l.Height)}"))));
                    d.Add(new("background-position", string.Join(", ", layers.Select(l => $"{Css.Px(l.X)} {Css.Px(l.Y)}"))));
                    d.Add(new("background-repeat", "no-repeat"));
                    d.Add(new("scrollbar-width", "none"));   // the source's scrollbar is drawn: the browser's own would be a second
                }

                return;
            }

            if (control == Control.Field)
            {
                // The value's text origin where verification measured it (its ink less the face's side bearing), else its ink.
                double origin = style?.OriginX is double measured ? Math.Round(measured) : first.Bounds.X;
                d.Add(new("padding", Css.Box(0, 0, 0, Math.Max(0, origin - box.X - border.Left))));
                if (sc!.Type == ControlType.Select && vom is not null && Chevron(vom) is VomElement chevron)
                {
                    // Bootstrap's form-select draws its chevron as a 16×16 viewBox image whose stroke spans x 2–14 and
                    // y 5–11: scaled and placed so that stroke covers the source chevron (T096).
                    double s = chevron.Bounds.Width / 12.0;
                    d.Add(new("background-size", $"{Css.Px(16 * s)} {Css.Px(16 * s)}"));
                    d.Add(new("background-position", $"{Css.Px(chevron.Bounds.X - (2 * s) - box.X - border.Left)} {Css.Px(chevron.Bounds.Y - (5 * s) - box.Y - border.Top)}"));
                }
            }
            else
            {
                d.Add(new("padding", "0"));
                d.Add(new("text-align", control == Control.Centred ? "center" : "left"));
            }

            d.Add(new("line-height", Css.Px(Math.Max(1, box.Height - border.Top - border.Bottom))));
            d.Add(new("white-space", "nowrap"));
        }

        // Every element inside vom, depth first.
        private IEnumerable<VomElement> Descendants(VomElement vom) =>
            vom.ChildIds.Select(c => _in.Vom[c]).SelectMany(c => (IEnumerable<VomElement>)[c, .. Descendants(c)]);

        private enum Control
        {
            Field,
            Centred,
            List,
        }

        private VomElement? VomOf(ElementId semanticId) =>
            _controls.TryGetValue(semanticId, out SemanticControl? c) ? _in.Vom[c.VomId]
            : _containers.TryGetValue(semanticId, out SemanticContainer? k) && k.VomId is ElementId v ? _in.Vom[v]
            : null;

        private Box BoxOf(ElementId semanticId) =>
            VomOf(semanticId)?.Bounds ?? _containers.GetValueOrDefault(semanticId)?.SourceGeometry
            ?? throw new InvalidOperationException($"{semanticId} has neither a VOM element nor source geometry.");

        private static string Map(ElementId semanticId, ElementId? vomId) =>
            vomId is ElementId v ? $"{semanticId} {v}" : semanticId.ToString();
    }
}
