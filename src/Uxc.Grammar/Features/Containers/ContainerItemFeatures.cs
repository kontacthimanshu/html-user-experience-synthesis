using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Grammar.Features.Controls;
using Uxc.Vom;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Containers;

// Item-level container features (tasks.md T112): how a container's items are arranged and marked: navigation rows and
// columns with an active item, tabs on a rule, breadcrumbs with separators and a current item, toolbars and page boxes,
// accordions and lists, and the marks of overlays (a dialog over content, an alert's icon, a tooltip's dark fill and tail).
// The three item states (activeItem, currentItem, openItem) are visually grounded (FR-102): they read colour and geometry,
// never position alone.

/// <summary>Item measurements shared by the T112 features.</summary>
internal static class ContainerItems
{
    /// <summary>
    /// The candidate's items: its members (see <see cref="ContainerMeasure.Members"/>) without thin marks (rules, underlines:
    /// at most half a scale unit thick), left to right then top to bottom.
    /// </summary>
    public static IReadOnlyList<VomElement> Of(VomElement e, InferenceContext c, double scale) =>
        [.. ContainerMeasure.Members(e, c).Where(m => IsText(m) || Math.Min(m.Bounds.Width, m.Bounds.Height) > 0.5 * scale)
            .OrderBy(m => m.Bounds.Y).ThenBy(m => m.Bounds.X).ThenBy(m => m.Id)];

    /// <summary>The thin marks among the members (rules and underlines), in id order.</summary>
    public static IReadOnlyList<VomElement> Thin(VomElement e, InferenceContext c, double scale) =>
        [.. ContainerMeasure.Members(e, c).Where(m => !IsText(m) && Math.Min(m.Bounds.Width, m.Bounds.Height) <= 0.5 * scale).OrderBy(m => m.Id)];

    /// <summary>
    /// An item's colour: a box's fill; a text's ink core read from the pixels (the colour farthest from what surrounds it),
    /// since a text region's own fill is the colour of its largest piece, which can be anti-aliasing fringe.
    /// </summary>
    public static Color? ColourOf(VomElement item, InferenceContext c) =>
        IsText(item) ? ControlPixels.InkIn(item.Bounds, ControlPixels.Around(item, c), c) ?? item.Fill : EffectiveFill(item, c);

    /// <summary>
    /// Whether two item colours differ (ΔE00 above 8): a text's measured ink varies with its glyphs' anti-aliasing (two grey
    /// labels are a few ΔE00 apart), while an active item's colour differs by far more.
    /// </summary>
    public static bool Differ(Color a, Color b) => ControlPixels.Distance(a, b) > 8;

    /// <summary>
    /// The one item whose colour differs from every other item, the others all sharing one colour (at least two items), or
    /// null.
    /// </summary>
    public static VomElement? OddOneOut(IReadOnlyList<VomElement> items, InferenceContext c)
    {
        if (items.Count < 2)
        {
            return null;
        }

        Color?[] colours = [.. items.Select(i => ColourOf(i, c))];
        if (colours.Any(k => k is null))
        {
            return null;
        }

        int[] odd = [.. Enumerable.Range(0, items.Count).Where(i => Enumerable.Range(0, items.Count).All(j => j == i || Differ(colours[i]!.Value, colours[j]!.Value)))];
        if (odd.Length != 1)
        {
            return null;
        }

        Color[] rest = [.. Enumerable.Range(0, items.Count).Where(i => i != odd[0]).Select(i => colours[i]!.Value)];
        return rest.All(k => !Differ(k, rest[0])) ? items[odd[0]] : null;
    }

    /// <summary>The items in one row (vertical centres within half the tallest item's height), left to right, or null.</summary>
    public static IReadOnlyList<VomElement>? OneRow(IReadOnlyList<VomElement> items)
    {
        IReadOnlyList<IReadOnlyList<VomElement>> rows = ContainerMeasure.Rows(items);
        return rows.Count == 1 ? rows[0] : null;
    }
}

/// <summary>
/// The items the container states name (tasks.md T116: generation marks the active tab, the current breadcrumb item, the open
/// accordion item): the same measurements as the <c>activeItem</c>, <c>currentItem</c> and <c>openItem</c> features.
/// </summary>
public static class ContainerItemStates
{
    /// <summary>The item that stands out by its colour (the active tab, page or navigation entry), if exactly one does.</summary>
    public static VomElement? ActiveItem(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(parameters);
        IReadOnlyList<VomElement> items = ContainerItems.Of(element, context, Scale(element, context, parameters));
        IReadOnlyList<VomElement> text = [.. items.Where(IsText)];
        IReadOnlyList<VomElement> boxes = [.. items.Where(i => !IsText(i))];

        // The items are the boxes when there are several (page boxes, a highlighted menu item), else the text.
        return ContainerItems.OddOneOut(boxes.Count >= 2 ? boxes : items, context)
            ?? ContainerItems.OddOneOut(text.Where(t => t.Text?.XHeight is double h && Math.Abs(h - text.Select(o => o.Text?.XHeight ?? 0).Order().ElementAt(text.Count / 2)) <= 0.2 * h).ToList(), context);
    }

    /// <summary>The last item in a row when the earlier ones share one colour (links) and it differs (the current page).</summary>
    public static VomElement? CurrentItem(VomElement element, InferenceContext context)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(context);
        VomElement[] text = [.. ContainerMeasure.Members(element, context).Where(IsText).OrderBy(t => t.Bounds.X)];
        Color?[] inks = [.. text.Select(t => ContainerItems.ColourOf(t, context))];
        if (text.Length < 2 || inks.Any(k => k is null))
        {
            return null;
        }

        Color last = inks[^1]!.Value, first = inks[0]!.Value;
        bool links = inks[..^1].All(k => !ContainerItems.Differ(k!.Value, first));
        return links && ContainerItems.Differ(last, first) ? text[^1] : null;
    }

    /// <summary>The open body: a stacked box directly under another and at least 1.5 times the others' median height.</summary>
    public static VomElement? OpenItem(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(parameters);
        double scale = Scale(element, context, parameters);
        VomElement[] boxes = [.. ContainerItems.Of(element, context, scale).Where(i => !IsText(i)).OrderBy(b => b.Bounds.Y)];
        for (int i = 1; i < boxes.Length; i++)
        {
            double[] others = [.. boxes.Where((_, j) => j != i).Select(b => (double)b.Bounds.Height).Order()];
            if (boxes[i].Bounds.Y - boxes[i - 1].Bounds.Bottom <= 0.5 * scale && others.Length > 0 && boxes[i].Bounds.Height >= 1.5 * others[others.Length / 2])
            {
                return boxes[i];
            }
        }

        return null;
    }
}

/// <summary>
/// <c>activeItem</c> (navbar, sidebar, tabs, pagination; a state): one item stands out: its colour (a text's ink, a box's
/// fill) differs from every other item's (ΔE00 above 8), the others sharing one colour. 1 when exactly one does, else 0.
/// </summary>
public sealed class ActiveItemFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "activeItem";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        VomElement? active = ContainerItemStates.ActiveItem(element, context, parameters);
        return active is null ? new(0, "no single item stands out") : new(1, $"{active.Id} {ContainerItems.ColourOf(active, context)} stands out");
    }
}

/// <summary>
/// <c>currentItem</c> (breadcrumb; a state): the items in a row share one colour (links) except the last, which differs (the
/// current page, plain). 1 when so, else 0.
/// </summary>
public sealed class CurrentItemFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "currentItem";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        VomElement? current = ContainerItemStates.CurrentItem(element, context);
        return current is null ? new(0, "no last item differs from links before it") : new(1, $"{current.Id} differs from the links before it");
    }
}

/// <summary>
/// <c>openItem</c> (accordion; a state): among stacked boxes, one directly under another (within half a scale unit) is at
/// least 1.5 times as tall as the others' median: an item's body is open. 1 when so, else 0.
/// </summary>
public sealed class OpenItemFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "openItem";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        VomElement? open = ContainerItemStates.OpenItem(element, context, parameters);
        return open is null ? new(0, "no open body") : new(1, $"{open.Id} open");
    }
}

/// <summary>
/// <c>itemsOnRule</c> (tabs): two or more text items in one row stand on a rule: a thin line under them (within one scale
/// unit of their bottoms) spanning at least all of them. 1 when so, else 0.
/// </summary>
public sealed class ItemsOnRuleFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "itemsOnRule";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double scale = Scale(element, context, parameters);
        IReadOnlyList<VomElement>? row = ContainerItems.OneRow([.. ContainerItems.Of(element, context, scale).Where(IsText)]);
        if (row is null || row.Count < 2)
        {
            return new(0, "not a row of two or more text items");
        }

        Box span = row.Skip(1).Aggregate(row[0].Bounds, (u, t) => u.Union(t.Bounds));
        VomElement? rule = ContainerItems.Thin(element, context, scale)
            .Where(l => l.Bounds.Width >= span.Width && l.Bounds.X <= span.X && l.Bounds.Right >= span.Right && l.Bounds.Y >= span.Bottom && l.Bounds.Y - span.Bottom <= 2 * scale)
            .OrderBy(l => l.Id).FirstOrDefault();
        return rule is null ? new(0, $"no rule under the {row.Count} items") : new(1, $"{row.Count} items on {rule.Id} {rule.Bounds}");
    }
}

/// <summary>
/// <c>separatedItems</c> (breadcrumb): text items in one row with a small mark (at most 1.5 scale units wide and the items'
/// height) between each neighbouring pair: two or more separators score 1, one 0.5, none 0.
/// </summary>
public sealed class SeparatedItemsFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "separatedItems";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double scale = Scale(element, context, parameters);
        IReadOnlyList<VomElement> members = ContainerMeasure.Members(element, context);
        VomElement[] text = [.. members.Where(IsText).OrderBy(t => t.Bounds.X)];
        if (text.Length < 2 || ContainerItems.OneRow(text) is null)
        {
            return new(0, "not a row of two or more text items");
        }

        int separators = 0;
        for (int i = 1; i < text.Length; i++)
        {
            Box l = text[i - 1].Bounds, r = text[i].Bounds;
            separators += members.Any(m => !IsText(m) && m.Bounds.X >= l.Right - context.Vom.ScaleFactor && m.Bounds.Right <= r.X + context.Vom.ScaleFactor
                && m.Bounds.Width <= 1.5 * scale && m.Bounds.Height <= 1.5 * Math.Max(l.Height, r.Height)) ? 1 : 0;
        }

        return new(separators switch { >= 2 => 1, 1 => 0.5, _ => 0 }, $"{separators} separators between {text.Length} items");
    }
}

/// <summary>
/// <c>rowOfEqualBoxes</c> (toolbar, pagination): boxes of one size in one row, each 1.5 to six scale units tall and at least
/// 1.5 wide (buttons, not separator marks): three or more score 1, two 0.5, else 0.
/// </summary>
public sealed class RowOfEqualBoxesFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "rowOfEqualBoxes";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double scale = Scale(element, context, parameters);
        VomElement[] boxes = [.. ContainerItems.Of(element, context, scale).Where(i => !IsText(i) && i.Bounds.Height <= 6 * scale
            && Math.Min(i.Bounds.Width, i.Bounds.Height) >= 1.5 * scale)];   // buttons, not separator marks
        VomElement[] equal = ContainerMeasure.Largest(boxes);
        int n = ContainerItems.OneRow(equal) is null ? 0 : equal.Length;
        return new(n switch { >= 3 => 1, 2 => 0.5, _ => 0 }, $"{n} equal boxes in a row");
    }
}

/// <summary>
/// <c>stackedChevronHeaders</c> (accordion): boxes holding a small mark (at most 60 % of their height) in their right fifth,
/// a disclosure chevron: two or more score 1, one 0.5, none 0.
/// </summary>
public sealed class StackedChevronHeadersFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "stackedChevronHeaders";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double scale = Scale(element, context, parameters);
        int headers = ContainerItems.Of(element, context, scale).Where(i => !IsText(i)).Count(b =>
            context.Children(b).Any(k => !IsText(k) && k.Bounds.Height <= 0.6 * b.Bounds.Height
                && k.Bounds.X + (k.Bounds.Width / 2.0) >= b.Bounds.X + (0.8 * b.Bounds.Width)));
        return new(headers switch { >= 2 => 1, 1 => 0.5, _ => 0 }, $"{headers} boxes with a chevron at the right");
    }
}

/// <summary>
/// <c>singleColumnStack</c> (list): two or more items stacked in one column: the share sharing the first item's left edge
/// (within half a scale unit), times the evenness of the gaps between them (smallest over largest, 0.3 → 0 to 0.7 → 1).
/// </summary>
public sealed class SingleColumnStackFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "singleColumnStack";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double scale = Scale(element, context, parameters), tolerance = Math.Max(context.Vom.ScaleFactor, 0.5 * scale);
        VomElement[] items = [.. ContainerItems.Of(element, context, scale).OrderBy(i => i.Bounds.Y)];
        if (items.Length < 2)
        {
            return new(0, "fewer than two items");
        }

        double aligned = items.Count(i => Math.Abs(i.Bounds.X - items[0].Bounds.X) <= tolerance) / (double)items.Length;
        double[] gaps = [.. items.Zip(items.Skip(1), (a, b) => (double)(b.Bounds.Y - a.Bounds.Bottom))];
        if (gaps.Any(g => g < -context.Vom.ScaleFactor))
        {
            return new(0, "items overlap: not stacked");
        }

        double most = gaps.Max(), evenness = most <= 0 ? 1 : Math.Max(0, gaps.Min()) / most;
        double value = aligned * Ramp(evenness, 0.3, 0.7);
        return new(value, $"{F(aligned * 100)} % of {items.Length} items on one left edge, gap evenness {F(evenness)}");
    }
}

/// <summary>
/// <c>cutsContent</c> (dialog): the candidate floats over the page: text outside it is cut off at its left or right edge
/// (ends or starts within half a scale unit of it, at least two device px, across its height). 1 when so, else 0.
/// </summary>
public sealed class CutsContentFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "cutsContent";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        Box b = element.Bounds;
        double near = Math.Max(2 * context.Vom.ScaleFactor, 0.5 * Scale(element, context, parameters));   // a glyph cut at the edge
        VomElement? cut = context.Vom.Elements.Where(t => IsText(t) && !b.Contains(t.Bounds)
                && t.Bounds.Y >= b.Y && t.Bounds.Bottom <= b.Bottom
                && (Math.Abs(t.Bounds.Right - b.X) <= near || Math.Abs(t.Bounds.X - b.Right) <= near))
            .OrderBy(t => t.Id).FirstOrDefault();
        return cut is null ? new(0, "no content cut off at its edges") : new(1, $"{cut.Id} {cut.Bounds} cut off at its edge");
    }
}

/// <summary>
/// <c>leadingIcon</c> (alert): the first row of items starts with a small mark (at most three scale units, roughly square)
/// followed by text. 1 when so, else 0.
/// </summary>
public sealed class LeadingIconFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "leadingIcon";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double scale = Scale(element, context, parameters);
        IReadOnlyList<IReadOnlyList<VomElement>> rows = ContainerMeasure.Rows(ContainerItems.Of(element, context, scale));
        if (rows.Count == 0 || rows[0].Count < 2)
        {
            return new(0, "no row of a mark and text");
        }

        VomElement first = rows[0][0];
        double aspect = first.Bounds.Width / (double)Math.Max(1, first.Bounds.Height);
        bool icon = !IsText(first) && Math.Max(first.Bounds.Width, first.Bounds.Height) <= 3 * scale && aspect is >= 0.5 and <= 2 && rows[0].Skip(1).Any(IsText);
        return icon ? new(1, $"{first.Id} {first.Bounds} leads the text") : new(0, $"{first.Id} does not lead as an icon");
    }
}

/// <summary><c>singleRowContent</c> (alert, tooltip): the text below the candidate in one row: 1; two rows 0.5; more 0.</summary>
public sealed class SingleRowContentFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "singleRowContent";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        int rows = ContainerMeasure.Rows(ContainerMeasure.TextBelow(element, context)).Count;
        return new(rows switch { 1 => 1, 2 => 0.5, _ => 0 }, $"{rows} rows of text");
    }
}

/// <summary><c>darkFill</c> (tooltip): the candidate's fill is dark (relative luminance at most 0.08). 1 when so, else 0.</summary>
public sealed class DarkFillFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "darkFill";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        Color? fill = ContainerMeasure.Surface(element, context);
        return fill is Color f && ControlPixels.Luminance(f) <= 0.08 ? new(1, $"dark fill {f}") : new(0, $"fill {fill}");
    }
}

/// <summary>
/// <c>pointerTail</c> (tooltip): a pointer leaves the candidate's top or bottom edge: its own fill continues past the box
/// in a narrow tail (at most 30 % of its width, at most 40 % of its height deep), within its pixels or as a small piece of the
/// same colour touching that edge. 1 when so, else 0.
/// </summary>
public sealed class PointerTailFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "pointerTail";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (EffectiveFill(element, context) is not Color fill)
        {
            return new(0, "no fill");
        }

        Box b = element.Bounds;
        double near = 2 * context.Vom.ScaleFactor;

        // A separate piece of the fill's colour on the top or bottom edge.
        VomElement? piece = context.Vom.Elements.Where(o => o.Id != element.Id && !IsText(o) && EffectiveFill(o, context) is Color f && !ContainerMeasure.Differ(f, fill)
                && o.Bounds.Width <= 0.3 * b.Width && o.Bounds.Height <= 0.4 * b.Height
                && o.Bounds.X >= b.X && o.Bounds.Right <= b.Right
                && (Math.Abs(o.Bounds.Y - b.Bottom) <= near || Math.Abs(o.Bounds.Bottom - b.Y) <= near))
            .OrderBy(o => o.Id).FirstOrDefault();
        if (piece is not null)
        {
            return new(1, $"{piece.Id} {piece.Bounds} points from its edge");
        }

        // The tail inside the element's own pixels: its last (or first) rows much narrower than its widest.
        if (context.Pixels is not PixelMatrix m)
        {
            return new(0, "no pixels to look for a tail");
        }

        int Width(int y)
        {
            int n = 0;
            for (int x = b.X; x < b.Right; x++)
            {
                n += !ContainerMeasure.Differ(ControlPixels.At(m, x, y), fill) ? 1 : 0;
            }

            return n;
        }

        int widest = Enumerable.Range(b.Y, b.Height).Max(Width);
        int depth = Math.Max(1, (int)(0.15 * b.Height));
        bool Narrow(IEnumerable<int> rows)
        {
            int[] widths = [.. rows.Select(Width)];
            return widths.All(w => w <= 0.3 * widest) && widths.Any(w => w > 0);   // narrowing to the tip, which may be empty
        }

        bool tail = Narrow(Enumerable.Range(b.Bottom - depth, depth)) || Narrow(Enumerable.Range(b.Y, depth));
        return tail ? new(1, $"a narrow tail of {fill} at an end (widest {widest}px)") : new(0, "no tail");
    }
}
