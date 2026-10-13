using Uxc.Core.Colors;

namespace Uxc.Text.Effects;

// The text-effect model (FR-214; data-model §8 TextEffectSet). It lives in Uxc.Text, below the semantic model, so that the
// detector here (TextEffectDetector, T188) produces the very set the semantic model carries (SemanticControl.TextEffects).

/// <summary>
/// One detected text effect (FR-214): how sure the detection is, and whether the effect can be reproduced within the
/// fidelity threshold. Generators read <see cref="CssReproducible"/>; they never consult rendering directly (R-021).
/// </summary>
public abstract record TextEffect
{
    /// <summary>Detection confidence in [0, 1].</summary>
    public required double Confidence
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 0);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 1);
            field = value;
        }
    }

    /// <summary>
    /// Whether the effect can be reproduced as styled text; false forces raster preservation of the region. The detector sets
    /// it true; TextEffectVerifier (T189) settles it by rendering.
    /// </summary>
    public required bool CssReproducible { get; init; }
}

/// <summary>Text drawn in capitals.</summary>
public sealed record UppercaseEffect : TextEffect;

/// <summary>Lines drawn with the text.</summary>
public sealed record DecorationEffect : TextEffect
{
    /// <summary>A line under the text.</summary>
    public bool Underline { get; init; }

    /// <summary>A line through the text.</summary>
    public bool LineThrough { get; init; }

    /// <summary>A line over the text.</summary>
    public bool Overline { get; init; }

    /// <summary>The line colour, when it differs from the text.</summary>
    public Color? Color { get; init; }

    /// <summary>The line thickness in px.</summary>
    public double Thickness { get; init; }
}

/// <summary>A shadow behind the text.</summary>
public sealed record TextShadowEffect : TextEffect
{
    /// <summary>Horizontal offset in px.</summary>
    public double Dx { get; init; }

    /// <summary>Vertical offset in px.</summary>
    public double Dy { get; init; }

    /// <summary>Blur radius in px.</summary>
    public double Blur { get; init; }

    /// <summary>Shadow colour.</summary>
    public required Color Color { get; init; }
}

/// <summary>An outline stroked around the glyphs.</summary>
public sealed record StrokeEffect : TextEffect
{
    /// <summary>Stroke width in px.</summary>
    public required double Width { get; init; }

    /// <summary>Stroke colour.</summary>
    public required Color Color { get; init; }
}

/// <summary>One stop of a gradient fill; <see cref="Offset"/> is in [0, 1].</summary>
public sealed record ColorStop(double Offset, Color Color);

/// <summary>Glyphs filled with a gradient.</summary>
public sealed record GradientFillEffect : TextEffect
{
    /// <summary>The gradient angle in degrees.</summary>
    public required double Angle { get; init; }

    /// <summary>The colour stops, by offset.</summary>
    public required IReadOnlyList<ColorStop> Stops { get; init; }
}

/// <summary>Text rotated from the horizontal.</summary>
public sealed record RotationEffect : TextEffect
{
    /// <summary>Clockwise rotation in degrees.</summary>
    public required double Degrees { get; init; }

    /// <summary>The band the lettering is drawn on (a corner ribbon, T215), or null for rotated text on its parent's surface.</summary>
    public RotatedBand? Band { get; init; }
}

/// <summary>
/// The band under rotated lettering (T215), in source device px: an unrotated <see cref="Length"/> × <see cref="Thickness"/>
/// rectangle at the region's top-left corner, moved by (<see cref="ShiftX"/>, <see cref="ShiftY"/>) and rotated about its centre,
/// covers the band as the source shows it.
/// </summary>
public sealed record RotatedBand
{
    /// <summary>The visible length along the lettering.</summary>
    public required double Length { get; init; }

    /// <summary>The thickness across the lettering.</summary>
    public required double Thickness { get; init; }

    /// <summary>The horizontal move from the region's top-left corner.</summary>
    public required double ShiftX { get; init; }

    /// <summary>The vertical move from the region's top-left corner.</summary>
    public required double ShiftY { get; init; }

    /// <summary>The band's fill.</summary>
    public required Color Fill { get; init; }
}

/// <summary>Line direction.</summary>
public enum WritingMode
{
    /// <summary>Horizontal lines, top to bottom.</summary>
    Horizontal,

    /// <summary>Vertical lines, right to left (CSS <c>vertical-rl</c>).</summary>
    VerticalRl,

    /// <summary>Vertical lines, left to right (CSS <c>vertical-lr</c>).</summary>
    VerticalLr,
}

/// <summary>Text set in a vertical writing mode.</summary>
public sealed record WritingModeEffect : TextEffect
{
    /// <summary>The mode.</summary>
    public required WritingMode Mode { get; init; }
}

/// <summary>The effects detected on one text region (FR-214; data-model §8 <c>TextEffectSet</c>).</summary>
public sealed record TextEffectSet
{
    /// <summary>No effects.</summary>
    public static TextEffectSet None { get; } = new();

    /// <summary>Capitals.</summary>
    public UppercaseEffect? Uppercase { get; init; }

    /// <summary>Underline, line-through, overline.</summary>
    public DecorationEffect? Decoration { get; init; }

    /// <summary>Shadows, in paint order.</summary>
    public IReadOnlyList<TextShadowEffect> Shadows { get; init; } = [];

    /// <summary>An outline stroke.</summary>
    public StrokeEffect? Stroke { get; init; }

    /// <summary>A gradient fill.</summary>
    public GradientFillEffect? GradientFill { get; init; }

    /// <summary>A rotation.</summary>
    public RotationEffect? Rotation { get; init; }

    /// <summary>A vertical writing mode.</summary>
    public WritingModeEffect? WritingMode { get; init; }

    /// <summary>Why the region is raster-preserved, when an effect is not reproducible.</summary>
    public string? FallbackReason { get; init; }

    /// <summary>Every detected effect, in field order.</summary>
    public IEnumerable<TextEffect> All() =>
        new TextEffect?[] { Uppercase, Decoration }.Concat(Shadows).Concat(new TextEffect?[] { Stroke, GradientFill, Rotation, WritingMode })
            .Where(e => e is not null).Select(e => e!);

    /// <summary>True when any effect cannot be reproduced, so the whole region is raster-preserved (FR-214).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool RasterPreserved => All().Any(e => !e.CssReproducible);
}
