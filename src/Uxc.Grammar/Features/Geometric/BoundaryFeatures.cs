using Uxc.Core.Colors;
using Uxc.Primitives;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Shapes;
using Uxc.Vom;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Geometric;

// Boundary features describe how an edge is drawn. None of them is evidence that a control is absent: a latent
// (white-on-white) boundary scores 0 on visibleBoundary but is never penalised by it alone (constitution § IV).

/// <summary>
/// <c>visibleBoundary</c>: the strongest drawn edge: a border ring or outline (1), a drop shadow (0.8), a gradient
/// (0.6), or a fill contrasting with the parent (ΔE00 2 → 0, 10 → 1). Text and icon ink is content, not a boundary: 0.
/// </summary>
public sealed class VisibleBoundaryFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "visibleBoundary";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (element.PrimitiveType is PrimitiveType.TextRegion or PrimitiveType.IconRegion)
        {
            return new(0, $"{element.PrimitiveType} ink is content, not a boundary");
        }

        if (element.Border is BorderInfo border)
        {
            return new(1, $"border ring {border.Color} ({F(border.Widths.Top)}/{F(border.Widths.Right)}/{F(border.Widths.Bottom)}/{F(border.Widths.Left)}px)");
        }

        IReadOnlyList<EdgeKind> kinds = element.Edges.Kinds;
        if (kinds.Contains(EdgeKind.Border) || kinds.Contains(EdgeKind.Outline))
        {
            return new(1, "outline edge");
        }

        double contrast = ParentContrast(element, context) is double d ? d : 0;
        (double value, string detail) = (Ramp(contrast, 2, 10), $"fill ΔE00 {F(contrast)} to parent");
        if (kinds.Contains(EdgeKind.Shadow) || element.Shadow.Count > 0)
        {
            (value, detail) = value >= 0.8 ? (value, detail) : (0.8, "drop shadow");
        }

        if (kinds.Contains(EdgeKind.Gradient) && value < 0.6)
        {
            (value, detail) = (0.6, "gradient edge");
        }

        return new(value, element.BoundaryKind == BoundaryKind.Latent && value == 0 ? "latent boundary: nothing drawn" : detail);
    }

    internal static double? ParentContrast(VomElement element, InferenceContext context) =>
        EffectiveFill(element, context) is Color fill && context.Parent(element) is VomElement parent && EffectiveFill(parent, context) is Color under
            ? DeltaE.Ciede2000(fill, under)
            : null;
}

/// <summary><c>explicitBorderAbsent</c>: 1 when no border ring or outline is drawn; 0 when one is.</summary>
public sealed class ExplicitBorderAbsentFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "explicitBorderAbsent";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        bool bordered = element.Border is not null || element.Edges.Kinds.Contains(EdgeKind.Border) || element.Edges.Kinds.Contains(EdgeKind.Outline);
        return bordered ? new(0, "border ring detected") : new(1, "no border ring detected");
    }
}

/// <summary>
/// <c>fillContrastToParent</c>: ΔE00 between the element's fill (composited by its opacity) and its parent's, from
/// <c>minDeltaE</c> (default 2) → 0 to <c>fullDeltaE</c> (default 15) → 1.
/// </summary>
public sealed class FillContrastToParentFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "fillContrastToParent";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (VisibleBoundaryFeature.ParentContrast(element, context) is not double contrast)
        {
            return new(0, element.Fill is null ? "no fill" : "no parent fill to contrast with");
        }

        double value = Ramp(contrast, parameters.GetDouble("minDeltaE", 2), parameters.GetDouble("fullDeltaE", 15));
        return new(value, $"fill {EffectiveFill(element, context)} ΔE00 {F(contrast)} to parent {EffectiveFill(context.Parent(element)!, context)}");
    }
}
