using Uxc.Core.Colors;
using Uxc.Grammar.Features.Geometric;
using Uxc.Grammar.Features.Text;
using Uxc.Vom;
using static Uxc.Grammar.Features.Controls.ControlPixels;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Controls;

// Button features (tasks.md T093; FR-065): where a button sits, what makes it stand out, and which visual variant it is.
// Colours: a fill is "filled" when it differs from what surrounds it by ΔE00 ≥ 15; its Lab hue and chroma tell the variant
// (red, the danger hue: chroma ≥ 25 at 345–45°, as the state evaluator's validity colours; grey: chroma < 15).

/// <summary>
/// <c>amongControls</c>: the element sits among controls: inside a form (as <c>insideForm</c>), or in a row of other boxes
/// (vertical centres within a quarter of their height; for a box, heights within 25 %; for text, boxes 2–5 times its height:
/// buttons beside a link-style caption, not the checkbox it labels), as a button group or toolbar is; or, for a box, in a card's
/// footer band (TextContext.FooterBand, T210).
/// One row neighbour scores 0.75, two or more 1; the higher of the two readings counts.
/// </summary>
public sealed class AmongControlsFeature : IFeatureExtractor
{
    private static readonly InsideFormFeature Form = new();

    /// <inheritdoc />
    public string Name => "amongControls";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        FeatureValue form = Form.Evaluate(element, context, parameters);
        double centre = element.Bounds.Y + (element.Bounds.Height / 2.0);
        bool text = IsText(element);
        VomElement[] row = [.. context.Siblings(element).Where(s => !IsText(s) && s.Id != context.Vom.Root.Id
            && Math.Abs(s.Bounds.Y + (s.Bounds.Height / 2.0) - centre) <= 0.25 * s.Bounds.Height
            && (text ? s.Bounds.Height >= 2 * element.Bounds.Height && s.Bounds.Height <= 5 * element.Bounds.Height
                : Math.Abs(s.Bounds.Height - element.Bounds.Height) <= 0.25 * element.Bounds.Height))];
        double inRow = row.Length switch { 0 => 0, 1 => 0.75, _ => 1 };
        if (TextContext.FooterBand(element, context) is VomElement band && !text)   // a card's footer holds its actions (T210)
        {
            return new(1, $"in the footer band {band.Id} of its card");
        }

        return inRow > form.Value
            ? new(inRow, $"in a row with {string.Join(", ", row.Take(4).Select(s => s.Id))}")
            : new(form.Value, form.Detail);
    }
}

/// <summary>
/// <c>buttonEmphasis</c>: what makes a button stand out from its surroundings: a fill that differs from them (ΔE00 2 → 0 to
/// 15 → 1, as <c>fillContrastToParent</c>) or an outline that does (its edge colour, ΔE00 5 → 0 to 15 → 1), whichever is
/// higher; for text (a link-style button), an accent colour (chroma 15 → 0 to 30 → 1).
/// </summary>
public sealed class ButtonEmphasisFeature : IFeatureExtractor
{
    private static readonly FillContrastToParentFeature Fill = new();

    /// <inheritdoc />
    public string Name => "buttonEmphasis";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (IsText(element))
        {
            double chroma = element.Fill is Color ink ? HueOf(ink).Chroma : 0;
            return new(Ramp(chroma, 15, 30), $"text colour {element.Fill} (chroma {F(chroma)})");
        }

        Color around = Around(element, context);
        FeatureValue fill = Fill.Evaluate(element, context, parameters);   // minDeltaE / fullDeltaE (T210)
        Color? edge = element.Border?.Color ?? EdgeColour(element, context);
        double outline = edge is Color k ? Ramp(Distance(k, around), 5, 15) : 0;
        return outline > fill.Value
            ? new(outline, $"outline {edge} against {around}")
            : new(fill.Value, fill.Detail);
    }
}

/// <summary>
/// <c>buttonVariant</c>: whether the element looks like the variant named by the <c>variant</c> param (FR-065): <c>primary</c>
/// (a chromatic fill, chroma ≥ 30, not red), <c>danger</c> (a red fill), <c>secondary</c> (a grey fill, chroma &lt; 15),
/// <c>outlined</c> (no fill of its own, an outline that stands out, a caption), <c>icon-only</c> (no fill of its own, about
/// square, marks inside but no caption) or <c>link-style</c> (text in an accent colour, chroma ≥ 30, with no box). 1 or 0.
/// </summary>
public sealed class ButtonVariantFeature : IFeatureExtractor
{
    private static readonly CaptionInsideFeature Caption = new();

    /// <inheritdoc />
    public string Name => "buttonVariant";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        string variant = parameters.GetString("variant", "primary");
        if (IsText(element))
        {
            double inkChroma = element.Fill is Color ink ? HueOf(ink).Chroma : 0;
            return new(variant == "link-style" && inkChroma >= 30 ? 1 : 0, $"text colour {element.Fill} (chroma {F(inkChroma)})");
        }

        Color around = Around(element, context);
        Color? fill = EffectiveFill(element, context) ?? element.Fill;
        bool filled = fill is Color f && Distance(f, around) >= 15;
        (double hue, double chroma) = fill is Color k ? HueOf(k) : (0, 0);
        bool red = chroma >= 25 && (hue >= 345 || hue <= 45);
        bool caption = Caption.Evaluate(element, context, FeatureParameters.Empty).Value > 0;
        Color? edge = element.Border?.Color ?? EdgeColour(element, context);
        bool outline = edge is Color e && Distance(e, around) >= 15;
        double aspect = element.Bounds.Width / (double)element.Bounds.Height;
        bool matches = variant switch
        {
            "primary" => filled && chroma >= 30 && !red,
            "danger" => filled && red,
            "secondary" => filled && chroma < 15,
            "outlined" => !filled && outline && caption,
            "icon-only" => !filled && !caption && aspect is >= 0.8 and <= 1.25 && ContentUnion(element, context) is not null,
            _ => false,
        };
        return new(matches ? 1 : 0, $"{variant}: fill {fill} ({(filled ? "filled" : "unfilled")}, hue {F(hue)}°, chroma {F(chroma)}), outline {edge}, {(caption ? "caption" : "no caption")}");
    }
}
