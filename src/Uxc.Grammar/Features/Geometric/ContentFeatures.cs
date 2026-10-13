using Uxc.Core.Geometry;
using Uxc.Vom;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Geometric;

// Content features compare an element's children with its content box (inside any border). Insets are measured in
// the rule's relative scale; the placement of content is measured as a share of the element's own size. Placement
// (centred or left-aligned) is judged on the inner text when there is any, so a select's chevron or a list box's
// highlight does not make left-aligned text look centred; padding is judged on all content.

/// <summary>
/// <c>centeredContent</c>: the content (inner text, else all children, else an opaque region's marks) is centred in the
/// element (a text element is its own content and scores 1): horizontally (offset ≤ the
/// <c>center</c> tolerance × scale, default 0.5, scores 1; else 5 % → 1 to 25 % of the half-width → 0) and
/// vertically (15 % → 1 to 50 % of the half-height → 0). No content scores 0.
/// </summary>
public sealed class CenteredContentFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "centeredContent";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (IsText(element))
        {
            return new(1, "text: its own content, centred by definition");   // a link-style button's caption (T093)
        }

        if (PlacedContent(element, context) is not Box content)
        {
            return new(0, "no content");
        }

        (double x, double y, double right, double bottom) = Content(element);
        double halfW = Math.Max(1, (right - x) / 2), halfH = Math.Max(1, (bottom - y) / 2);
        double dx = Math.Abs(content.X + (content.Width / 2.0) - (x + halfW)), dy = Math.Abs(content.Y + (content.Height / 2.0) - (y + halfH));
        double tolerance = parameters.Tolerance("center", 0.5) * Scale(element, context, parameters);
        double horizontal = dx <= tolerance ? 1 : Ramp(dx / halfW, 0.25, 0.05);
        double vertical = dy <= tolerance ? 1 : Ramp(dy / halfH, 0.5, 0.15);
        return new(horizontal * vertical, $"content offset from centre Δx {F(dx)}px ({F(dx / halfW)} of half-width), Δy {F(dy)}px");
    }
}

/// <summary>
/// <c>leftInnerPadding</c>: content starts a short inset from the left (an inset in the band; default 0.5–4
/// x-heights) and leaves clearly more room on the right (right ÷ left inset 1.5 → 0 to 3 → 1), as typed text does.
/// No content scores 0.
/// </summary>
public sealed class LeftInnerPaddingFeature : IFeatureExtractor
{
    private static readonly ScaledBand Inset = new(
        new(0.5, 4, 0.4, 3),
        new(0.1, 1, 0.08, 0.8),
        new(0.002, 0.03, 0.002, 0.03),
        new(0.2, 2, 0.15, 1.5));

    /// <inheritdoc />
    public string Name => "leftInnerPadding";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (PlacedContent(element, context) is not Box content)
        {
            return new(0, "no content");
        }

        (double x, _, double right, _) = Content(element);
        double left = Math.Max(0, content.X - x), rightInset = Math.Max(0, right - content.Right), scale = Scale(element, context, parameters);
        Band band = Inset.For(parameters);
        double value = band.Score(left / scale) * Ramp(rightInset / Math.Max(1, left), 1.5, 3);
        return new(value, $"left inset {F(left)}px = {F(left / scale)}× {Unit(parameters)}, right inset {F(rightInset)}px");
    }
}

/// <summary>
/// <c>expectedPadding</c>: content sits inside the element with control-like insets: the smallest inset is within the
/// band (default 0.5–5 x-heights) and the top and bottom insets roughly match (ratio 0.3 → 0 to 0.55 → 1; ink
/// boxes are lowered by descenders and raised by capitals, so the match is loose). An element with no
/// content scores a neutral 0.5: padding cannot be judged, which is not evidence either way.
/// </summary>
public sealed class ExpectedPaddingFeature : IFeatureExtractor
{
    private static readonly ScaledBand Inset = new(
        new(0.5, 5, 0.4, 3),
        new(0.1, 1.2, 0.08, 0.8),
        new(0.002, 0.04, 0.002, 0.03),
        new(0.2, 2.5, 0.15, 1.5));

    /// <inheritdoc />
    public string Name => "expectedPadding";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (ContentUnion(element, context) is not Box content)
        {
            return new(0.5, "no content: padding indeterminate");
        }

        (double x, double y, double right, double bottom) = Content(element);
        double top = Math.Max(0, content.Y - y), bottomInset = Math.Max(0, bottom - content.Bottom);
        double left = Math.Max(0, content.X - x), rightInset = Math.Max(0, right - content.Right);
        double smallest = Math.Min(Math.Min(top, bottomInset), Math.Min(left, rightInset)), scale = Scale(element, context, parameters);
        double symmetry = Math.Max(top, bottomInset) == 0 ? 1 : Math.Min(top, bottomInset) / Math.Max(top, bottomInset);
        Band band = Inset.For(parameters);
        double value = band.Score(smallest / scale) * Ramp(symmetry, 0.3, 0.55);
        return new(value, $"insets {F(top)}/{F(rightInset)}/{F(bottomInset)}/{F(left)}px, smallest {F(smallest / scale)}× {Unit(parameters)}, vertical symmetry {F(symmetry)}");
    }
}

/// <summary><c>innerText</c>: text drawn inside the element (a value, placeholder or caption).</summary>
public sealed class InnerTextFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "innerText";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        IReadOnlyList<VomElement> texts = InnerText(element, context);
        return texts.Count == 0
            ? new(0, "no text inside")
            : new(1, $"{string.Join(", ", texts.Select(t => Name(t, context)))} inside");
    }
}
