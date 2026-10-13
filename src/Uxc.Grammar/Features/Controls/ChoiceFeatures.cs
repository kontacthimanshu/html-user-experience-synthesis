using Uxc.Core.Colors;
using Uxc.Vom;
using static Uxc.Grammar.Features.Controls.ControlPixels;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Controls;

// Features of small choice controls (radio, checkbox, toggle), measured on the control's interior pixels: the detector
// often reports these controls as opaque icon regions, so their marks are not VOM children. Sizes are shares of the
// control itself, so the features are scale-free. A control is "small" when its longer side is at most six times the
// local scale (an x-height by default); larger elements score 0, which also keeps the pixel work to control-sized boxes.

/// <summary>Shared guard: an analysable control no larger than six local scale units.</summary>
internal static class Small
{
    public static bool Control(VomElement e, InferenceContext c, FeatureParameters p, out string why)
    {
        why = string.Empty;
        if (!Analysable(e, c))
        {
            why = c.Pixels is null ? "no pixels" : "too large for a control interior";
            return false;
        }

        double scale = Scale(e, c, p), longer = Math.Max(e.Bounds.Width, e.Bounds.Height);
        if (longer > 6 * scale)
        {
            why = $"{F(longer)}px = {F(longer / scale)}× {Unit(p)}: not a small control";
            return false;
        }

        return true;
    }

    // The interior inside a choice control's ring: past the border and 15 % of the shorter side.
    public static Interior? Inner(VomElement e, InferenceContext c) =>
        Inside(e, c, Math.Max(EdgeInset(e, c), 0.15 * Math.Min(e.Bounds.Width, e.Bounds.Height)));
}

/// <summary>
/// <c>centerDotPresent</c>: a compact round mark at the centre of a small control (a selected radio's dot): the largest mark
/// blob is centred (within 15 % of the control's size), 20–65 % of its width, round (squareness ≥ 0.7) and solid (≥ 60 %
/// of its box filled), and nothing else of note is inside. An empty interior, a check or a bar scores 0.
/// </summary>
public sealed class CenterDotPresentFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "centerDotPresent";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!Small.Control(element, context, parameters, out string why))
        {
            return new(0, why);
        }

        if (Small.Inner(element, context) is not Interior inner || inner.Blobs.Count == 0)
        {
            return new(0, "no mark inside");
        }

        Blob dot = inner.Blobs[0];
        double size = Math.Min(element.Bounds.Width, element.Bounds.Height);
        double off = Math.Max(Math.Abs(dot.CenterX - (element.Bounds.X + (element.Bounds.Width / 2.0))), Math.Abs(dot.CenterY - (element.Bounds.Y + (element.Bounds.Height / 2.0)))) / size;
        double share = dot.Width / (double)element.Bounds.Width;
        double rest = inner.Blobs.Skip(1).Sum(b => b.Area) / (double)dot.Area;
        double value = Ramp(off, 0.2, 0.1) * Math.Min(Ramp(share, 0.12, 0.2), Ramp(share, 0.75, 0.65)) * Ramp(dot.Squareness, 0.55, 0.7)
            * Ramp(dot.Fill, 0.45, 0.6) * Ramp(rest, 0.3, 0.1);
        return new(value, $"mark {dot}: centre offset {F(off)}, {F(share)} of width, squareness {F(dot.Squareness)}, solidity {F(dot.Fill)}");
    }
}

/// <summary>
/// <c>checkGlyphInside</c>: a check-like stroke inside a small control: the marks span at least 40 % of the interior in both
/// directions, roughly as wide as tall (0.55–1.8), yet are sparse (10–55 % of their box), as a stroke is, unlike a solid
/// dot or a bar.
/// </summary>
public sealed class CheckGlyphInsideFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "checkGlyphInside";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!Small.Control(element, context, parameters, out string why))
        {
            return new(0, why);
        }

        if (Inside(element, context, Math.Max(EdgeInset(element, context), 0.1 * Math.Min(element.Bounds.Width, element.Bounds.Height))) is not Interior inner || inner.Blobs.Count == 0)
        {
            return new(0, "no mark inside");
        }

        Blob glyph = inner.Blobs[0];
        double spanX = glyph.Width / (double)inner.Region.Width, spanY = glyph.Height / (double)inner.Region.Height;
        double aspect = glyph.Width / (double)glyph.Height;
        double value = Ramp(Math.Min(spanX, spanY), 0.3, 0.4) * Math.Min(Ramp(aspect, 0.45, 0.55), Ramp(aspect, 2.2, 1.8))
            * Math.Min(Ramp(glyph.Fill, 0.05, 0.1), Ramp(glyph.Fill, 0.65, 0.55));
        return new(value, $"mark {glyph}: spans {F(spanX)}×{F(spanY)} of the interior, aspect {F(aspect)}, solidity {F(glyph.Fill)}");
    }
}

/// <summary>
/// <c>filledInterior</c>: a small control filled with a colour that stands out from its surroundings (ΔE00 12 → 0 to 25 → 1),
/// as a checked checkbox or a selected control is. A white box on a white page scores 0.
/// </summary>
public sealed class FilledInteriorFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "filledInterior";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!Small.Control(element, context, parameters, out string why))
        {
            return new(0, why);
        }

        if (Inside(element, context, EdgeInset(element, context)) is not Interior inner)
        {
            return new(0, "no interior");
        }

        Color around = Around(element, context);
        double d = Distance(inner.Background, around);
        return new(Ramp(d, 12, 25), $"interior {inner.Background} against {around}: ΔE00 {F(d)}");
    }
}

/// <summary>
/// <c>indeterminateBar</c>: a short solid horizontal bar centred in a small control: aspect ≥ 2.5, at most 30 % of the
/// interior tall, 35–85 % of it wide, solid (≥ 70 %), centred within 15 %.
/// </summary>
public sealed class IndeterminateBarFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "indeterminateBar";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!Small.Control(element, context, parameters, out string why))
        {
            return new(0, why);
        }

        if (Inside(element, context, Math.Max(EdgeInset(element, context), 0.1 * Math.Min(element.Bounds.Width, element.Bounds.Height))) is not Interior inner || inner.Blobs.Count == 0)
        {
            return new(0, "no mark inside");
        }

        Blob bar = inner.Blobs[0];
        double aspect = bar.Width / (double)bar.Height, tall = bar.Height / (double)inner.Region.Height, wide = bar.Width / (double)inner.Region.Width;
        double off = Math.Max(Math.Abs(bar.CenterX - inner.Region.X - (inner.Region.Width / 2.0)) / inner.Region.Width, Math.Abs(bar.CenterY - inner.Region.Y - (inner.Region.Height / 2.0)) / inner.Region.Height);
        double value = Ramp(aspect, 2, 2.5) * Ramp(tall, 0.4, 0.3) * Math.Min(Ramp(wide, 0.25, 0.35), Ramp(wide, 0.95, 0.85)) * Ramp(bar.Fill, 0.55, 0.7) * Ramp(off, 0.2, 0.15);
        return new(value, $"mark {bar}: aspect {F(aspect)}, {F(wide)}×{F(tall)} of the interior, solidity {F(bar.Fill)}, centre offset {F(off)}");
    }
}

/// <summary>Shared knob detection for capsules.</summary>
internal static class Knob
{
    /// <summary>The knob of a capsule-shaped control: the one round, solid blob 40–95 % of the control's height.</summary>
    public static (Blob? Knob, string Detail) Of(VomElement e, InferenceContext c, FeatureParameters p)
    {
        if (!Small.Control(e, c, p, out string why))
        {
            return (null, why);
        }

        double aspect = e.Bounds.Width / (double)e.Bounds.Height;
        if (aspect is < 1.3 or > 3.6)
        {
            return (null, $"aspect {F(aspect)}: not capsule-shaped");
        }

        if (Inside(e, c, EdgeInset(e, c) + (0.5 * c.Vom.ScaleFactor)) is not Interior inner)
        {
            return (null, "no interior");
        }

        double h = e.Bounds.Height;
        Blob? knob = inner.Blobs.Where(b => b.Squareness >= 0.7 && b.Fill >= 0.6 && b.Fill <= 0.95 && b.Height >= 0.4 * h && b.Height <= 0.95 * h)
            .OrderByDescending(b => b.Area).Cast<Blob?>().FirstOrDefault();
        if (knob is not Blob k)
        {
            return (null, $"no round knob among {inner.Blobs.Count} marks");
        }

        // One knob: comparable marks beside it are glyphs (a caption in a pill), not a knob.
        int rivals = inner.Blobs.Count(b => b != k && b.Area >= 0.4 * k.Area);
        return rivals > 0 ? (null, $"{rivals + 1} comparable marks: a caption, not a knob") : (k, $"knob {k} ({F(k.Height / h)} of the height)");
    }
}

/// <summary><c>innerCircleInCapsule</c>: a capsule-shaped control (aspect 1.3–3.6) holding a round knob 40–95 % of its height.</summary>
public sealed class InnerCircleInCapsuleFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "innerCircleInCapsule";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        (Blob? knob, string detail) = Knob.Of(element, context, parameters);
        return new(knob is null ? 0 : 1, detail);
    }
}

/// <summary>
/// <c>innerCirclePosition</c>: the knob sits at the end named by the <c>side</c> param (<c>left</c> or <c>right</c>,
/// default right: "on"): its centre beyond 65 % of the width from the other end scores 1, the middle 0. The rule's
/// <c>knob</c> tolerance (default 0.15) widens or narrows the middle band.
/// </summary>
public sealed class InnerCirclePositionFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "innerCirclePosition";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        (Blob? knob, string detail) = Knob.Of(element, context, parameters);
        if (knob is not Blob k)
        {
            return new(0, detail);
        }

        string side = parameters.GetString("side", "right");
        double pos = (k.CenterX - element.Bounds.X) / element.Bounds.Width, band = parameters.Tolerance("knob", 0.15);
        double value = side == "left" ? Ramp(pos, 0.5, 0.5 - band) : Ramp(pos, 0.5, 0.5 + band);
        return new(value, $"{detail}, centre at {F(pos)} of the width (side {side})");
    }
}
