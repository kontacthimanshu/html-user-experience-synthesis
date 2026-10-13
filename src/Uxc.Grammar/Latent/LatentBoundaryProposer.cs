using System.Globalization;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Grammar.Features;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Vom;
using static Uxc.Grammar.Features.Controls.ControlPixels;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Latent;

/// <summary>Which generator hypothesised a latent box (research R-006).</summary>
public enum LatentGenerator
{
    /// <summary>A box below (or right of) a text line that looks like a label.</summary>
    LabelAnchored,

    /// <summary>A box around a low-contrast text run with the left inset typical of a field's placeholder.</summary>
    PlaceholderAnchored,

    /// <summary>A constant-height hole in the whitespace between stacked elements, aligned with its siblings.</summary>
    WhitespaceGap,
}

/// <summary>
/// A hypothesised control box with no drawn boundary (tasks.md T101; research R-006): where it is, which generator proposed
/// it, the element it was anchored on (a label or a text run; null for a whitespace gap), and how it was derived.
/// </summary>
/// <param name="Bounds">The proposed box, in source pixels.</param>
/// <param name="Generator">The generator that proposed it.</param>
/// <param name="Anchor">The element it was anchored on, if any.</param>
/// <param name="Detail">How the box was derived (its width and height sources), for explanations.</param>
public sealed record LatentProposal(Box Bounds, LatentGenerator Generator, ElementId? Anchor, string Detail);

/// <summary>
/// Proposes latent candidate boxes where no explicit boundary exists (tasks.md T101; research R-006; constitution § White-on-
/// White Control Recognition). Proposals are hypotheses with their derivation; the latent rules (T103) score them and the
/// pipeline (T104) keeps those that reach Probable.
/// </summary>
/// <remarks>
/// <para>
/// <b>Measured from the page.</b> Every size comes from what the page shows, so proposals scale with the image: the field
/// size is the modal size of the drawn fields (input-like boxes, at least four times as wide as tall, whose fill is what
/// surrounds them); without one, its width is that of any input-like box (a column-wide button) or of the column, and its
/// height a button's (single-line controls share a height) or 4.5 x-heights. The gap between a label and its field, the
/// inset of a field's text (never a button's centred caption) and the spacing below a field are measured on drawn fields
/// and their labels, with x-height defaults. R-006's "≈ 2.0–2.8 × x-height" for the height is not used: real single-line fields are about 4.5
/// x-heights tall, and the measured sibling height is R-006's own first choice.
/// </para>
/// <para>
/// <b>Columns.</b> A text line looks like a label when it stands on its own (not inside a drawn box), is not muted (a
/// placeholder) or heading-sized (an x-height 1.3 times the page's), and its left edge is on a column: a left edge shared
/// by another label or a drawn box (within half an x-height).
/// </para>
/// <para>
/// <b>Generators.</b>
/// <list type="bullet">
/// <item><b>Label-anchored</b>: under each label, a field-sized box one label gap below it; when that box is blocked, one to
/// its right, vertically centred on it, starting on the column of a drawn input-like box within three x-heights (a field
/// beside its label lines up with the form's other fields; without one, nothing is proposed there).</item>
/// <item><b>Placeholder-anchored</b>: around a low-contrast text run (contrast to its background below 4.5:1) standing on
/// its own, a field-sized box starting one text inset to its left, vertically centred on it.</item>
/// <item><b>Whitespace-gap</b>: under each label, the hole down to the next element in the column (less the spacing a field
/// keeps from what follows it; when that element is text inset from the column, a value or placeholder, down to the top
/// of the field around it), when it is at least two field heights tall; a hole running to the page's edge is not
/// bounded and not proposed.</item>
/// </list>
/// </para>
/// <para>
/// <b>Inside its container.</b> A proposal stops as far inside the drawn container holding its anchor (a card or panel) as
/// the anchor stands inside that container's left edge: a panel's fields are as wide as its own content, not the page's.
/// </para>
/// <para>
/// <b>Never through ink.</b> No proposal partially overlaps a drawn element (a label, a value, a box): it holds text whole
/// or nothing, or it is dropped. A proposal that mostly covers a drawn box (IoU ≥ 0.5) duplicates it, and one holding text
/// flush with its left edge holds the next label: both are dropped. Labels are taken top-down, and text a field box holds
/// (inset from its edge) becomes that field's value, no longer a label of its own.
/// </para>
/// <para>
/// <b>Order.</b> By generator, then top, left, height and width: deterministic.
/// </para>
/// </remarks>
public sealed class LatentBoundaryProposer
{
    /// <summary>A placeholder's contrast to its background is below this (WCAG body text needs 4.5:1).</summary>
    public const double PlaceholderContrast = 4.5;

    /// <summary>Every proposal for <paramref name="context"/>, in a deterministic order.</summary>
    public IReadOnlyList<LatentProposal> Propose(InferenceContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Page page = Page.Of(context);
        List<LatentProposal> proposals = [];
        HashSet<ElementId> values = [];
        foreach (VomElement label in page.Labels.Where(l => !values.Contains(l.Id)))
        {
            // Top-down: text a field box holds is that field's value, not a label of its own.
            LatentProposal? anchored = page.Below(label) ?? page.RightOf(label);
            if (anchored is not null)
            {
                proposals.Add(anchored);
                values.UnionWith(page.TextIn(anchored.Bounds));
            }

            if (page.Gap(label) is LatentProposal gap)
            {
                proposals.Add(gap);
            }
        }

        proposals.AddRange(page.Placeholders());
        return [.. proposals
            .OrderBy(p => p.Generator).ThenBy(p => p.Bounds.Y).ThenBy(p => p.Bounds.X).ThenBy(p => p.Bounds.Height).ThenBy(p => p.Bounds.Width)
            .ThenBy(p => p.Anchor?.Ordinal ?? -1)];
    }

    // What the generators measure on the page.
    private sealed class Page
    {
        private readonly InferenceContext _c;
        private readonly VomElement[] _ink;
        private readonly VomElement[] _boxes;
        private readonly double _x;

        private Page(InferenceContext c, VomElement[] ink, VomElement[] boxes, VomElement[] labels, double xHeight, (int W, int H, string Source) field,
            int labelGap, int inset, int spacing)
        {
            _c = c;
            _ink = ink;
            _boxes = boxes;
            Labels = labels;
            _x = xHeight;
            Field = field;
            LabelGap = labelGap;
            Inset = inset;
            Spacing = spacing;
        }

        public IReadOnlyList<VomElement> Labels { get; }

        public (int W, int H, string Source) Field { get; }

        public int LabelGap { get; }

        public int Inset { get; }

        public int Spacing { get; }

        public static Page Of(InferenceContext c)
        {
            Uxc.Vom.Vom vom = c.Vom;
            VomElement[] ink = [.. vom.Elements.Where(e => e.Id != vom.Root.Id && e.BoundaryKind == BoundaryKind.Explicit)];
            VomElement[] texts = [.. ink.Where(IsText)];
            double xHeight = Median(texts.Select(t => t.Text?.XHeight ?? 0).Where(h => h > 0)) is double m and > 0 ? m : 8 * vom.ScaleFactor;
            VomElement[] boxes = [.. ink.Where(e => !IsText(e) && e.Bounds.Width >= 4 * e.Bounds.Height && e.Bounds.Height >= 2 * xHeight
                && e.Bounds.Height <= 8 * xHeight && !e.Bounds.Contains(Union(texts) ?? e.Bounds))];

            // Free-standing text (not inside a drawn box) whose left edge is on a column shared with others.
            VomElement[] free = [.. texts.Where(t => !boxes.Any(b => b.Bounds.Contains(t.Bounds)) && !ink.Any(o => !IsText(o) && o.Bounds.Contains(t.Bounds) && Shaped(o)))];
            double tolerance = Math.Max(1, 0.5 * xHeight);
            // Muted text (placeholders) does not make a column: only labels and drawn boxes do. Heading-sized text (an x-height
            // 1.3 times the page's or more) titles a section; it labels no field.
            VomElement[] candidates = [.. free.Where(t => t.Text is { } metrics && metrics.XHeight < 1.3 * xHeight && !IsMuted(c, t))];
            int[] lefts = [.. candidates.Select(t => t.Bounds.X).Concat(boxes.Select(b => b.Bounds.X))];
            VomElement[] labels = [.. candidates.Where(t => lefts.Count(x => Math.Abs(x - t.Bounds.X) <= tolerance) >= 2)
                .OrderBy(t => t.Bounds.Y).ThenBy(t => t.Bounds.X)];

            // The field: its size and text inset from drawn fields (input-like boxes whose fill is what surrounds them); its width
            // else from any input-like box (a column-wide button), else from the column; its height else from a button's (single-
            // line controls share a height), else 4.5 x-heights.
            VomElement[] fields = [.. boxes.Where(b => b.Fill is Color f && Distance(f, Around(b, c)) < 5)];
            VomElement[] widths = fields.Length > 0 ? fields : boxes, heights = fields.Length > 0 ? fields : boxes;
            int width = widths.Length > 0 ? Mode(widths.Select(b => b.Bounds.Width)) : Math.Max(1, (int)Math.Round(ColumnWidth(free, labels, xHeight)));
            int height = heights.Length > 0 ? Mode(heights.Select(b => b.Bounds.Height)) : (int)Math.Round(4.5 * xHeight);
            string source = fields.Length > 0 ? $"modal size of {fields.Length} drawn field(s)"
                : boxes.Length > 0 ? $"modal size of {boxes.Length} drawn control(s)" : "column width, 4.5 x-heights";
            (int W, int H, string Source) field = (width, height, source);
            VomElement[] sizing = fields;

            // Gap from a label to its drawn field, the inset of a drawn field's text, and the spacing below a drawn field.
            int[] gaps = [.. boxes.Select(b => labels.Where(l => l.Bounds.Bottom <= b.Bounds.Y && Math.Abs(l.Bounds.X - b.Bounds.X) <= tolerance)
                    .Select(l => b.Bounds.Y - l.Bounds.Bottom).Where(g => g <= 3 * xHeight).DefaultIfEmpty(-1).Min()).Where(g => g >= 0)];
            // A field's text inset: measured on the field-like boxes (a button's centred caption is no field's value).
            int[] insets = [.. sizing.SelectMany(b => texts.Where(t => b.Bounds.Contains(t.Bounds)).Select(t => t.Bounds.X - b.Bounds.X))];
            int[] spacings = [.. boxes.Select(b => ink.Where(o => o.Bounds.Y >= b.Bounds.Bottom && Overlaps(o.Bounds, b.Bounds))
                .Select(o => o.Bounds.Y - b.Bounds.Bottom).DefaultIfEmpty(-1).Min()).Where(g => g >= 0 && g <= 6 * xHeight)];
            int labelGap = gaps.Length > 0 ? Mode(gaps) : (int)Math.Round(xHeight);
            int inset = insets.Length > 0 ? Mode(insets) : (int)Math.Round(1.5 * xHeight);
            int spacing = spacings.Length > 0 ? Mode(spacings) : (int)Math.Round(1.5 * xHeight);
            return new Page(c, ink, boxes, labels, xHeight, field, labelGap, inset, spacing);
        }

        // The width a field anchored at `anchor` may take: the field's, stopping as far inside the drawn container holding the
        // anchor (a card or panel) as the anchor stands inside its left edge.
        private int WidthAt(VomElement anchor, int left)
        {
            VomElement? holder = _ink.Where(o => !IsText(o) && o.Bounds.Contains(anchor.Bounds) && Shaped(o) && o.Bounds.Width > Field.W / 2)
                .OrderBy(o => o.Bounds.Area).ThenBy(o => o.Id).FirstOrDefault();
            return holder is null ? Field.W : Math.Max(1, Math.Min(Field.W, holder.Bounds.Right - (anchor.Bounds.X - holder.Bounds.X) - left));
        }

        public LatentProposal? Below(VomElement label)
        {
            Box b = new(label.Bounds.X, label.Bounds.Bottom + LabelGap, WidthAt(label, label.Bounds.X), Field.H);
            return Clear(b) ? new(b, LatentGenerator.LabelAnchored, label.Id, $"below {label.Id}: {Field.W}×{Field.H} ({Field.Source}), {LabelGap}px under the label") : null;
        }

        public LatentProposal? RightOf(VomElement label)
        {
            // A field right of its label starts on the column the form's other fields share: one left edge with a drawn box.
            double tolerance = Math.Max(1, 0.5 * _x);
            int x = label.Bounds.Right + LabelGap, y = label.Bounds.Y + (label.Bounds.Height / 2) - (Field.H / 2);
            VomElement? column = _boxes.Where(o => o.Bounds.X >= x - tolerance).OrderBy(o => o.Bounds.X).ThenBy(o => o.Id).FirstOrDefault();
            if (column is null || column.Bounds.X - x > 3 * _x)
            {
                return null;
            }

            Box b = new(column.Bounds.X, y, WidthAt(label, column.Bounds.X), Field.H);
            return Clear(b) ? new(b, LatentGenerator.LabelAnchored, label.Id, $"right of {label.Id} on the column of {column.Id}: {Field.W}×{Field.H} ({Field.Source})") : null;
        }

        public LatentProposal? Gap(VomElement label)
        {
            int top = label.Bounds.Bottom + LabelGap;
            Box lane = new(label.Bounds.X, top, Field.W, 1);
            VomElement? next = _ink.Where(o => o.Bounds.Y >= top && Overlaps(o.Bounds, lane)).OrderBy(o => o.Bounds.Y).ThenBy(o => o.Id).FirstOrDefault();
            if (next is null)
            {
                return null;   // the hole runs to the page's edge: not bounded
            }

            // Text inset from the column (a value or placeholder) sits inside a field of its own, centred in it: the hole
            // ends at that field's top, not at its text.
            double tolerance = Math.Max(1, 0.5 * _x);
            int bottom = IsText(next) && next.Bounds.X - label.Bounds.X > tolerance
                ? next.Bounds.Y + (next.Bounds.Height / 2) - (Field.H / 2)
                : next.Bounds.Y;
            int height = bottom - Spacing - top;
            if (height < 2 * Field.H)
            {
                return null;   // a field or two's room: the label-anchored box covers it, it is no text area
            }

            Box b = new(label.Bounds.X, top, WidthAt(label, label.Bounds.X), height);
            return Clear(b) ? new(b, LatentGenerator.WhitespaceGap, null, $"hole under {label.Id} down to {next.Id}, less {Spacing}px spacing; {Field.W} wide ({Field.Source})") : null;
        }

        public IEnumerable<LatentProposal> Placeholders()
        {
            foreach (VomElement t in _ink.Where(e => IsText(e) && IsMuted(_c, e) && !_ink.Any(o => !IsText(o) && o.Bounds.Contains(e.Bounds) && Shaped(o))).OrderBy(e => e.Bounds.Y).ThenBy(e => e.Bounds.X))
            {
                int y = t.Bounds.Y + (t.Bounds.Height / 2) - (Field.H / 2);
                Box b = new(t.Bounds.X - Inset, y, WidthAt(t, t.Bounds.X - Inset), Field.H);
                if (Clear(b))
                {
                    yield return new(b, LatentGenerator.PlaceholderAnchored, t.Id, $"around muted text {t.Id}: {Inset}px inset, {Field.W}×{Field.H} ({Field.Source})");
                }
            }
        }

        // The text elements a box holds.
        public IEnumerable<ElementId> TextIn(Box b) => _ink.Where(o => IsText(o) && b.Contains(o.Bounds)).Select(o => o.Id);

        // Within the page, crossing no drawn element, duplicating no drawn box, and holding no label: text inside a field is
        // inset from its left edge (a value or a placeholder); text flush with it is the next label down the column.
        private bool Clear(Box b)
        {
            Box page = _c.Vom.Root.Bounds;
            if (b.Width <= 0 || b.Height <= 0 || !page.Contains(b))
            {
                return false;
            }

            double flush = Math.Max(1, 0.5 * _x);
            return !_ink.Any(o => (o.Bounds.IoU(b) > 0 && !b.Contains(o.Bounds) && !o.Bounds.Contains(b)) || (!IsText(o) && o.Bounds.IoU(b) >= 0.5)
                || (IsText(o) && b.Contains(o.Bounds) && o.Bounds.X - b.X < flush));
        }
    }

    // A drawn shape (a box or a circle), not a speck or a free mark: what can hold text.
    private static bool Shaped(VomElement e) =>
        e.PrimitiveType is PrimitiveType.Rectangle or PrimitiveType.RoundedRectangle or PrimitiveType.Circle or PrimitiveType.Ellipse or PrimitiveType.Polygon;

    // Low-contrast text: its contrast to what is around it is below PlaceholderContrast.
    // The ink is measured at its core (the colour farthest from the background): an anti-aliased line's commonest pixel may be
    // a mid-tone of its edges.
    private static bool IsMuted(InferenceContext c, VomElement text)
    {
        Color around = Around(text, c);
        return (InkIn(text.Bounds, around, c) ?? text.Fill) is Color ink && ContrastRatio(ink, around) < PlaceholderContrast;
    }

    private static bool Overlaps(Box a, Box b) => Math.Min(a.Right, b.Right) > Math.Max(a.X, b.X);

    private static Box? Union(IEnumerable<VomElement> elements)
    {
        Box? u = null;
        foreach (VomElement e in elements)
        {
            u = u is Box v ? v.Union(e.Bounds) : e.Bounds;
        }

        return u;
    }

    // Without a drawn field: from the leftmost label to the right edge of what stands in its column, at least 20 x-heights.
    private static double ColumnWidth(IReadOnlyList<VomElement> free, IReadOnlyList<VomElement> labels, double xHeight)
    {
        if (labels.Count == 0)
        {
            return 20 * xHeight;
        }

        int left = labels.Min(l => l.Bounds.X);
        int right = free.Where(t => t.Bounds.X >= left).Select(t => t.Bounds.Right).DefaultIfEmpty(left).Max();
        return Math.Max(20 * xHeight, right - left);
    }

    private static int Mode(IEnumerable<int> values) =>
        values.GroupBy(v => v).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First().Key;

    private static double? Median(IEnumerable<double> values)
    {
        double[] sorted = [.. values.Order()];
        return sorted.Length == 0 ? null : sorted[sorted.Length / 2];
    }
}
