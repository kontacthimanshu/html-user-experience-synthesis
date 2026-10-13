using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Vom;
using static Uxc.Grammar.Features.Controls.ControlPixels;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Latent;

// The white-on-white weights (tasks.md T102; constitution § White-on-White Control Recognition: Candidate Textbox
// Confidence = LabelAbove + LeftAlignment + StandardHeight + SiblingWidth + Repetition + InnerText + WhitespaceBoundary).
// They judge a candidate box by its context alone, never by a fill difference: a latent element (white on white) has none.
// Lengths are relative to the local x-height (the rule's resolution), so 1× and 2× score alike. A field-like box is a box
// (rectangle, rounded rectangle, polygon or latent) at least four times as wide as tall and 2–8 x-heights tall.

/// <summary>Shared measurements for the white-on-white weights.</summary>
internal static class LatentContext
{
    /// <summary>Whether <paramref name="e"/> is a field-like box: a box at least 4× as wide as tall, 2–8 scale units tall.</summary>
    public static bool FieldLike(VomElement e, double scale) =>
        (e.BoundaryKind == BoundaryKind.Latent || e.PrimitiveType is PrimitiveType.Rectangle or PrimitiveType.RoundedRectangle or PrimitiveType.Polygon)
        && !IsText(e) && e.Bounds.Width >= 4 * e.Bounds.Height && e.Bounds.Height >= 2 * scale && e.Bounds.Height <= 8 * scale;

    /// <summary>The other field-like boxes of the page (explicit or latent), in id order.</summary>
    public static IEnumerable<VomElement> OtherFields(VomElement e, InferenceContext c, double scale) =>
        c.Vom.Elements.Where(o => o.Id != e.Id && o.Id != c.Vom.Root.Id && FieldLike(o, scale)).OrderBy(o => o.Id);

    /// <summary>The page's text elements outside <paramref name="e"/>.</summary>
    public static IEnumerable<VomElement> TextOutside(VomElement e, InferenceContext c) =>
        c.Vom.Elements.Where(t => IsText(t) && !e.Bounds.Contains(t.Bounds));

    /// <summary>Within <paramref name="tolerance"/> of each other.</summary>
    public static bool Near(double a, double b, double tolerance) => Math.Abs(a - b) <= tolerance;
}

/// <summary>
/// <c>labelAboveWeight</c>: a text line directly above the box, left-aligned with it: its bottom 0–1.5 scale units above the
/// box's top scores 1 (3 units → 0), its left edge within half a unit of the box's, and no wider than the box.
/// </summary>
public sealed class LabelAboveWeightFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "labelAboveWeight";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double scale = Scale(element, context, parameters), tolerance = Math.Max(context.Vom.ScaleFactor, 0.5 * scale);
        Box b = element.Bounds;
        VomElement? label = LatentContext.TextOutside(element, context)
            .Where(t => t.Bounds.Bottom <= b.Y + context.Vom.ScaleFactor && LatentContext.Near(t.Bounds.X, b.X, tolerance) && t.Bounds.Width <= b.Width)
            .OrderBy(t => b.Y - t.Bounds.Bottom).ThenBy(t => t.Id).FirstOrDefault();
        if (label is null)
        {
            return new(0, "no left-aligned text above");
        }

        double gap = Math.Max(0, b.Y - label.Bounds.Bottom) / scale;
        return new(Ramp(gap, 3, 1.5), $"{label.Id} {F(gap)}× {Unit(parameters)} above, left-aligned");
    }
}

/// <summary>
/// <c>leftAlignmentWeight</c>: the box's left edge is a column the page shares: other labels and field-like boxes start
/// within half a scale unit of it. Two or more score 1, one 0.6, none 0.
/// </summary>
public sealed class LeftAlignmentWeightFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "leftAlignmentWeight";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double scale = Scale(element, context, parameters), tolerance = Math.Max(context.Vom.ScaleFactor, 0.5 * scale);
        int count = LatentContext.TextOutside(element, context).Concat(LatentContext.OtherFields(element, context, scale))
            .Count(o => LatentContext.Near(o.Bounds.X, element.Bounds.X, tolerance));
        double value = count switch { 0 => 0, 1 => 0.6, _ => 1 };
        return new(value, $"{count} other elements start on its left edge (±{F(tolerance)}px)");
    }
}

/// <summary>
/// <c>standardHeightWeight</c>: the box has a single-line field's height: the modal height of the page's other field-like
/// boxes, else 4.5 scale units. Within 15 % scores 1, 50 % or more off scores 0.
/// </summary>
public sealed class StandardHeightWeightFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "standardHeightWeight";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double scale = Scale(element, context, parameters);
        int[] heights = [.. LatentContext.OtherFields(element, context, scale).Select(o => o.Bounds.Height)];
        double reference = heights.Length > 0 ? heights.GroupBy(h => h).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key : 4.5 * scale;
        double off = Math.Abs(element.Bounds.Height - reference) / reference;
        return new(Ramp(off, 0.5, 0.15), $"height {element.Bounds.Height}px against a field's {F(reference)}px ({(heights.Length > 0 ? "the page's fields" : "4.5 scale units")})");
    }
}

/// <summary>
/// <c>siblingWidthWeight</c>: other field-like boxes have the box's width (within 5 %, at least a device pixel or two): two
/// or more score 1, one 0.75, none 0.
/// </summary>
public sealed class SiblingWidthWeightFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "siblingWidthWeight";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double scale = Scale(element, context, parameters), tolerance = Math.Max(2 * context.Vom.ScaleFactor, 0.05 * element.Bounds.Width);
        int same = LatentContext.OtherFields(element, context, scale).Count(o => LatentContext.Near(o.Bounds.Width, element.Bounds.Width, tolerance));
        double value = same switch { 0 => 0, 1 => 0.75, _ => 1 };
        return new(value, $"{same} other fields {element.Bounds.Width}px wide (±{F(tolerance)}px)");
    }
}

/// <summary>
/// <c>repetitionWeight</c>: the box repeats down its column: other field-like boxes of its size (width and height within
/// 10 %) starting on its left edge (within half a scale unit). Two or more score 1, one 0.75, none 0.
/// </summary>
public sealed class RepetitionWeightFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "repetitionWeight";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double scale = Scale(element, context, parameters), tolerance = Math.Max(context.Vom.ScaleFactor, 0.5 * scale);
        Box b = element.Bounds;
        int repeats = LatentContext.OtherFields(element, context, scale).Count(o => LatentContext.Near(o.Bounds.X, b.X, tolerance)
            && LatentContext.Near(o.Bounds.Width, b.Width, Math.Max(context.Vom.ScaleFactor, 0.1 * b.Width))
            && LatentContext.Near(o.Bounds.Height, b.Height, Math.Max(context.Vom.ScaleFactor, 0.1 * b.Height)));
        double value = repeats switch { 0 => 0, 1 => 0.75, _ => 1 };
        return new(value, $"{repeats} fields of its size in its column");
    }
}

/// <summary><c>innerTextWeight</c>: text inside the box (a value or a placeholder): any text element it contains scores 1.</summary>
public sealed class InnerTextWeightFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "innerTextWeight";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        VomElement? text = context.Vom.Elements.Where(t => IsText(t) && t.Id != element.Id && element.Bounds.Contains(t.Bounds)).OrderBy(t => t.Id).FirstOrDefault();
        return text is null ? new(0, "no text inside") : new(1, $"{text.Id} inside");
    }
}

/// <summary>
/// <c>whitespaceBoundaryWeight</c>: the box's edges run through whitespace: no drawn element crosses them (text and marks
/// lie wholly inside or wholly outside), and its one-pixel outline is the colour around it (ΔE00 &lt; 5) along 90 % → 0 to
/// 99 % → 1 of its length. A box whose edge cuts a label is not a field's boundary.
/// </summary>
public sealed class WhitespaceBoundaryWeightFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "whitespaceBoundaryWeight";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        Box b = element.Bounds;
        VomElement? crossing = context.Vom.Elements
            .Where(o => o.Id != element.Id && o.Id != context.Vom.Root.Id && o.BoundaryKind == BoundaryKind.Explicit
                && o.Bounds.IoU(b) > 0 && !b.Contains(o.Bounds) && !o.Bounds.Contains(b))
            .OrderBy(o => o.Id).FirstOrDefault();
        if (crossing is not null)
        {
            return new(0, $"its edge crosses {crossing.Id} {crossing.PrimitiveType} {crossing.Bounds}");
        }

        if (context.Pixels is not PixelMatrix m)
        {
            return new(1, "no element crosses its edges (no pixels to check the outline)");
        }

        Color around = Around(element, context);
        int clear = 0, total = 0;
        void Check(int x, int y)
        {
            if (x >= 0 && y >= 0 && x < m.Width && y < m.Height)
            {
                total++;
                clear += Distance(At(m, x, y), around) < 5 ? 1 : 0;
            }
        }

        for (int x = b.X; x < b.Right; x++)
        {
            Check(x, b.Y);
            Check(x, b.Bottom - 1);
        }

        for (int y = b.Y + 1; y < b.Bottom - 1; y++)
        {
            Check(b.X, y);
            Check(b.Right - 1, y);
        }

        double share = total == 0 ? 0 : clear / (double)total;
        return new(Ramp(share, 0.9, 0.99), $"{F(share)} of its outline is the colour around it ({around})");
    }
}

/// <summary>The white-on-white weights (tasks.md T102), for registration in a <see cref="FeatureRegistry"/>.</summary>
public static class LatentFeatures
{
    /// <summary>One instance of each weight, in name order.</summary>
    public static IReadOnlyList<IFeatureExtractor> All { get; } =
    [
        new InnerTextWeightFeature(),
        new LabelAboveWeightFeature(),
        new LeftAlignmentWeightFeature(),
        new RepetitionWeightFeature(),
        new SiblingWidthWeightFeature(),
        new StandardHeightWeightFeature(),
        new WhitespaceBoundaryWeightFeature(),
    ];

    /// <summary>Registers every white-on-white weight in <paramref name="registry"/>.</summary>
    public static FeatureRegistry RegisterLatent(this FeatureRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        foreach (IFeatureExtractor extractor in All)
        {
            registry.Register(extractor);
        }

        return registry;
    }
}
