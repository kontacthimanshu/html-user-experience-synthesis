using Uxc.Spatial;
using Uxc.Vom;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Geometric;

// Neighbour features look along the spatial graph for the nearest element on one side and score it only when it is
// text. Gaps are in the rule's relative scale; alignment uses the rule's 'alignment' tolerance (default 0.2 scale).

/// <summary>
/// <c>labelAbove</c>: the nearest element above is text, close (gap in the band; default up to 2.5 x-heights, gone
/// at 6) and left-aligned with the element (|Δx| within tolerance → 1, falling to 0 at 2 scales).
/// </summary>
public sealed class LabelAboveFeature : IFeatureExtractor
{
    private static readonly ScaledBand Gap = new(
        new(0, 2.5, 0, 3.5),
        new(0, 0.7, 0, 1),
        new(0, 0.02, 0, 0.03),
        new(0, 1.5, 0, 1.5));

    /// <inheritdoc />
    public string Name => "labelAbove";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (Nearest(element, context, RelationKind.Below) is not (VomElement above, SpatialRelationship edge))
        {
            return new(0, "nothing above");
        }

        if (!IsText(above))
        {
            return new(0, $"nearest element above is {above.PrimitiveType} {above.Id}, not text");
        }

        double scale = Scale(element, context, parameters), dx = Math.Abs(above.Bounds.X - element.Bounds.X);
        double tolerance = AlignmentTolerance(scale, context, parameters);
        double aligned = dx <= tolerance ? 1 : Ramp(dx, 2 * scale, tolerance);
        double value = Gap.For(parameters).Score(edge.Measure / scale) * aligned;
        return new(value, $"{Name(above, context)} {F(edge.Measure)}px above, left-aligned (Δx {F(dx)}px)");
    }
}

/// <summary>
/// <c>labelLeft</c>: the nearest element to the left is text, close (default up to 3 x-heights, gone at 8) and
/// vertically centred or top-aligned with the element.
/// </summary>
public sealed class LabelLeftFeature : IFeatureExtractor
{
    private static readonly ScaledBand Gap = new(
        new(0, 3, 0, 5),
        new(0, 1, 0, 1.5),
        new(0, 0.03, 0, 0.05),
        new(0, 2, 0, 2));

    /// <inheritdoc />
    public string Name => "labelLeft";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (Nearest(element, context, RelationKind.RightOf) is not (VomElement left, SpatialRelationship edge))
        {
            return new(0, "nothing to the left");
        }

        if (!IsText(left))
        {
            return new(0, $"nearest element to the left is {left.PrimitiveType} {left.Id}, not text");
        }

        double scale = Scale(element, context, parameters);
        double value = Gap.For(parameters).Score(edge.Measure / scale) * VerticalAlignment(element, left, scale, context, parameters);
        return new(value, $"{Name(left, context)} {F(edge.Measure)}px to the left");
    }

    // 1 when centred or top-aligned within tolerance, falling to 0 when the centres are half the element's height apart.
    internal static double VerticalAlignment(VomElement element, VomElement text, double scale, InferenceContext context, FeatureParameters parameters)
    {
        double tolerance = AlignmentTolerance(scale, context, parameters);
        double dCentre = Math.Abs(text.Bounds.Y + (text.Bounds.Height / 2.0) - (element.Bounds.Y + (element.Bounds.Height / 2.0)));
        double dTop = Math.Abs(text.Bounds.Y - element.Bounds.Y);
        double d = Math.Min(dCentre, dTop);
        return d <= tolerance ? 1 : Ramp(d, Math.Max(text.Bounds.Height, element.Bounds.Height) / 2.0, tolerance);
    }
}

/// <summary>
/// <c>adjacentTextRight</c>: the nearest element to the right is text, close (default up to 2 x-heights, gone at 5),
/// and vertically centred with the element (the label of a checkbox, radio or toggle).
/// </summary>
public sealed class AdjacentTextRightFeature : IFeatureExtractor
{
    private static readonly ScaledBand Gap = new(
        new(0, 2, 0, 3),
        new(0, 0.8, 0, 1),
        new(0, 0.02, 0, 0.03),
        new(0, 1.5, 0, 1.5));

    /// <inheritdoc />
    public string Name => "adjacentTextRight";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (Nearest(element, context, RelationKind.LeftOf) is not (VomElement right, SpatialRelationship edge))
        {
            return new(0, "nothing to the right");
        }

        if (!IsText(right))
        {
            return new(0, $"nearest element to the right is {right.PrimitiveType} {right.Id}, not text");
        }

        double scale = Scale(element, context, parameters);
        double value = Gap.For(parameters).Score(edge.Measure / scale) * LabelLeftFeature.VerticalAlignment(element, right, scale, context, parameters);
        return new(value, $"{Name(right, context)} {F(edge.Measure)}px to the right");
    }
}
