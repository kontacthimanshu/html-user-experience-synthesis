using System.Globalization;
using Uxc.Core.Colors;
using Uxc.Text.Effects;

namespace Uxc.Generation.Css;

/// <summary>
/// The CSS of the FR-214 text effects (contracts/generated-output.md §4; tasks.md T189, T190): the declarations that reproduce a
/// region's <see cref="TextEffectSet"/>. <c>TextEffectVerifier</c> renders exactly these as each region's candidate, and the
/// stylesheet emits them for the effects it confirms, so what is verified is what is shipped.
/// </summary>
/// <remarks>
/// Lengths in the set are device px of the source; they are divided by <c>scale</c> into CSS px. Uppercase has no declaration:
/// the recognised capitals are emitted as displayed (FR-217). An outline whose colour is the text's own colour is hollow
/// lettering, so the fill becomes transparent.
/// </remarks>
public static class TextEffectCss
{
    /// <summary>The declarations reproducing <paramref name="effects"/>, in a fixed order; empty when there is nothing to style.</summary>
    /// <param name="effects">The detected effects.</param>
    /// <param name="scale">Device px per CSS px of the source.</param>
    /// <param name="textColor">The text's own colour, when known.</param>
    public static IReadOnlyList<CssDeclaration> Declarations(TextEffectSet effects, double scale, Color? textColor = null)
    {
        ArgumentNullException.ThrowIfNull(effects);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);
        List<CssDeclaration> d = [];
        string Len(double devicePx) => Css.Px(devicePx / scale);

        if (effects.Decoration is { } line && (line.Underline || line.LineThrough || line.Overline))
        {
            string[] lines = [.. new[] { (line.Underline, "underline"), (line.Overline, "overline"), (line.LineThrough, "line-through") }.Where(l => l.Item1).Select(l => l.Item2)];
            d.Add(new("text-decoration-line", string.Join(' ', lines)));
            if (line.Color is Color lineColor)
            {
                d.Add(new("text-decoration-color", Css.Colour(lineColor)));
            }

            if (line.Thickness > 0)
            {
                d.Add(new("text-decoration-thickness", Len(line.Thickness)));
            }
        }

        if (effects.Shadows.Count > 0)
        {
            d.Add(new("text-shadow", string.Join(", ", effects.Shadows.Select(s => $"{Len(s.Dx)} {Len(s.Dy)} {Len(s.Blur)} {Css.Colour(s.Color)}"))));
        }

        if (effects.Stroke is { } stroke)
        {
            d.Add(new("-webkit-text-stroke", $"{Len(Math.Max(stroke.Width, 1))} {Css.Colour(stroke.Color)}"));
            d.Add(new("paint-order", "stroke fill"));
            if (textColor is Color ink && Near(ink, stroke.Color))
            {
                d.Add(new("color", "transparent"));   // hollow lettering: only the outline is drawn
            }
        }

        if (effects.GradientFill is { } gradient && gradient.Stops.Count >= 2)
        {
            string stops = string.Join(", ", gradient.Stops.Select(s => $"{Css.Colour(s.Color)} {Css.Number(s.Offset * 100)}%"));
            d.Add(new("background-image", $"linear-gradient({Css.Number(gradient.Angle)}deg, {stops})"));
            d.Add(new("-webkit-background-clip", "text"));
            d.Add(new("background-clip", "text"));
            d.Add(new("color", "transparent"));
        }

        if (effects.Rotation is { } rotation)
        {
            if (rotation.Band is { } band)
            {
                // The band itself (T215): a box the band's size at the region's corner, its lettering centred on one line,
                // moved onto the band; the individual translate applies after the rotation about the centre.
                d.Add(new("display", "block"));
                d.Add(new("width", Len(band.Length)));
                d.Add(new("height", Len(band.Thickness)));
                d.Add(new("line-height", Len(band.Thickness)));
                d.Add(new("text-align", "center"));
                d.Add(new("white-space", "nowrap"));
                d.Add(new("overflow", "hidden"));
                d.Add(new("background-color", Css.Colour(band.Fill)));
                d.Add(new("translate", $"{Len(band.ShiftX)} {Len(band.ShiftY)}"));
            }

            d.Add(new("transform", string.Create(CultureInfo.InvariantCulture, $"rotate({Css.Number(rotation.Degrees)}deg)")));
            d.Add(new("transform-origin", "center"));
        }

        if (effects.WritingMode is { Mode: not WritingMode.Horizontal } mode)
        {
            d.Add(new("writing-mode", mode.Mode == WritingMode.VerticalLr ? "vertical-lr" : "vertical-rl"));
            d.Add(new("text-orientation", "mixed"));
        }

        return d;
    }

    private static bool Near(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) <= 48;
}
