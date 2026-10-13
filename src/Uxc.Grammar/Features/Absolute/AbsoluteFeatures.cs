using Uxc.Grammar.Features.Geometric;
using Uxc.Vom;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Absolute;

// Absolute-pixel features (tasks.md T180; FR-115–FR-117). Recognition must not depend solely on fixed pixel sizes, so these
// are secondary evidence only (SecondaryOnly): RuleValidator warns when a rule requires one or weighs one above 0.15. They
// expose, as features a rule can weigh explicitly, the CSS-px bands that smallRelativeSize and singleLineHeight already blend
// in at a 15 % share; lengths are in CSS px (device px / scale factor), so they read the same at 1× and 2×. A rule with
// resolution.allowAbsolutePx false gets 0 from them.

/// <summary><c>absoluteSmallSize</c>: the longer side is 8–24 CSS px (a checkbox, radio, dot or icon at common sizes).</summary>
public sealed class AbsoluteSmallSizeFeature : IFeatureExtractor
{
    /// <summary>The full-score band in CSS px, with its soft edges (shared with <c>smallRelativeSize</c>).</summary>
    internal static readonly Band Band = new(8, 24, 4, 16);

    /// <inheritdoc />
    public string Name => "absoluteSmallSize";

    /// <inheritdoc />
    public bool SecondaryOnly => true;

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(parameters);
        if (!parameters.AllowAbsolutePx)
        {
            return new(0, "absolute px disallowed by the rule (resolution.allowAbsolutePx false)");
        }

        double css = CssPx(Math.Max(element.Bounds.Width, element.Bounds.Height), context);
        return new(Band.Score(css), $"size {F(css)} CSS px (small: {Band} CSS px)");
    }
}

/// <summary><c>absoluteControlHeight</c>: the height is 24–72 CSS px (a single-line control at common sizes).</summary>
public sealed class AbsoluteControlHeightFeature : IFeatureExtractor
{
    /// <summary>The full-score band in CSS px, with its soft edges (shared with <c>singleLineHeight</c>).</summary>
    internal static readonly Band Band = new(24, 72, 8, 24);

    /// <inheritdoc />
    public string Name => "absoluteControlHeight";

    /// <inheritdoc />
    public bool SecondaryOnly => true;

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(parameters);
        if (!parameters.AllowAbsolutePx)
        {
            return new(0, "absolute px disallowed by the rule (resolution.allowAbsolutePx false)");
        }

        double css = CssPx(element.Bounds.Height, context);
        return new(Band.Score(css), $"height {F(css)} CSS px (control: {Band} CSS px)");
    }
}
