using Uxc.Primitives;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Shapes;
using Uxc.Vom;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Geometric;

// Shape features measure an element against its own dimensions (radius ÷ shorter side, width ÷ height), so they are
// scale-free and give the same value at every resolution and under every rule resolution (FR-114).

/// <summary>
/// <c>rectangleLike</c>: a rectangle, a rounded rectangle whose radius is small against its shorter side, or a latent
/// (inferred) boundary. Falls to 0 as the radius approaches half the shorter side (a pill or a circle).
/// Params: <c>maxRadius</c> (px at 1×; larger radii score 0).
/// </summary>
public sealed class RectangleLikeFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "rectangleLike";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!IsBox(element))
        {
            return new(0, $"{element.PrimitiveType} is not a rectangle");
        }

        double radius = MaxRadius(element), shorter = Math.Min(element.Bounds.Width, element.Bounds.Height);
        double share = radius / shorter;
        double value = Ramp(share, 0.45, 0.25);
        double maxRadius = parameters.GetDouble("maxRadius", double.PositiveInfinity);
        if (CssPx(radius, context) > maxRadius)
        {
            return new(0, $"radius {F(radius)}px exceeds maxRadius {F(maxRadius)}px");
        }

        string kind = element.BoundaryKind == BoundaryKind.Latent ? "latent boundary" : element.PrimitiveType.ToString();
        return new(value, $"{kind}, radius {F(radius)}px = {F(share)}× shorter side");
    }
}

/// <summary>
/// <c>roundedCorners</c>: a visible corner radius, judged against the shorter side and against the local scale. A
/// radius under 1.5 device pixels is anti-aliasing, not rounding.
/// </summary>
public sealed class RoundedCornersFeature : IFeatureExtractor
{
    private static readonly ScaledBand Visible = new(
        new(0.4, double.PositiveInfinity, 0.25, 0),
        new(0.1, double.PositiveInfinity, 0.07, 0),
        new(0.006, double.PositiveInfinity, 0.004, 0),
        new(0.3, double.PositiveInfinity, 0.2, 0));

    /// <inheritdoc />
    public string Name => "roundedCorners";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double radius = MaxRadius(element);
        if (radius < 1.5 * context.Vom.ScaleFactor || element.PrimitiveType is not (PrimitiveType.RoundedRectangle or PrimitiveType.Rectangle))
        {
            return new(0, $"{element.PrimitiveType}, radius {F(radius)}px: no visible rounding");
        }

        double shorter = Math.Min(element.Bounds.Width, element.Bounds.Height), scale = Scale(element, context, parameters);
        double value = Math.Max(Ramp(radius / shorter, 0.015, 0.06), Visible.For(parameters).Score(radius / scale));
        return new(value, $"radius {F(radius)}px = {F(radius / shorter)}× shorter side, {F(radius / scale)}× {Unit(parameters)}");
    }
}

/// <summary>
/// <c>circleLike</c>: a circle, or a near-square ellipse or fully rounded square. An opaque icon, unknown or composite region
/// is judged by the corner radius its pixels show (tasks.md T087: small controls are often reported as icon regions).
/// </summary>
public sealed class CircleLikeFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "circleLike";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double w = element.Bounds.Width, h = element.Bounds.Height;
        double squareness = Math.Min(w, h) / Math.Max(w, h);
        double round = element.PrimitiveType switch
        {
            PrimitiveType.Circle or PrimitiveType.Ellipse => 1,
            PrimitiveType.RoundedRectangle => Ramp(MaxRadius(element) / (Math.Min(w, h) / 2), 0.7, 0.9),

            // An opaque region (a small control the detector could not fit, or a photograph: an avatar, T094): its corner
            // radius estimated from its pixels.
            PrimitiveType.IconRegion or PrimitiveType.UnknownRegion or PrimitiveType.CompositeRegion or PrimitiveType.ImageRegion
                when context.Pixels is not null => Ramp(Controls.ControlPixels.ShapeRadius(element, context) / (Math.Min(w, h) / 2), 0.7, 0.9),
            _ => 0,
        };
        double value = round * Ramp(squareness, 0.8, 0.95);
        return new(value, $"{element.PrimitiveType}, {F(w)}×{F(h)}px (squareness {F(squareness)})");
    }
}

/// <summary>
/// <c>capsuleLike</c>: a pill: fully rounded ends (radius ≈ half the shorter side) on an elongated box. An opaque region's
/// radius is estimated from its pixels, as for <c>circleLike</c>.
/// </summary>
public sealed class CapsuleLikeFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "capsuleLike";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double w = element.Bounds.Width, h = element.Bounds.Height, shorter = Math.Min(w, h), elongation = Math.Max(w, h) / shorter;

        // An opaque region (a small switch the detector could not fit): its end radius estimated from its pixels (T090).
        bool opaque = element.PrimitiveType is PrimitiveType.IconRegion or PrimitiveType.UnknownRegion or PrimitiveType.CompositeRegion && context.Pixels is not null;
        double radius = opaque ? Controls.ControlPixels.ShapeRadius(element, context) : MaxRadius(element);
        double ends = element.PrimitiveType switch
        {
            PrimitiveType.Ellipse => 0.5,
            PrimitiveType.RoundedRectangle => Ramp(radius / (shorter / 2), 0.7, 0.9),
            _ when opaque => Ramp(radius / (shorter / 2), 0.7, 0.9),
            _ => 0,
        };
        double value = ends * Ramp(elongation, 1.2, 1.6);
        return new(value, $"{element.PrimitiveType}, radius {F(radius)}px on {F(shorter)}px side, elongation {F(elongation)}");
    }
}

/// <summary>
/// <c>aspectRatio</c>: width ÷ height within [<c>min</c>, <c>max</c>] (params; defaults 2 and ∞: wider than tall, as
/// fields are), falling off over <c>softness</c> (default 0.5 of the bound) outside.
/// </summary>
public sealed class AspectRatioFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "aspectRatio";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double ratio = element.Bounds.Width / (double)element.Bounds.Height;
        double min = parameters.GetDouble("min", 2), max = parameters.GetDouble("max", double.PositiveInfinity), soft = parameters.GetDouble("softness", 0.5);
        Band band = new(min, max, soft * min, double.IsPositiveInfinity(max) ? 0 : soft * max);
        return new(band.Score(ratio), $"width/height {F(ratio)} against {band}");
    }
}
