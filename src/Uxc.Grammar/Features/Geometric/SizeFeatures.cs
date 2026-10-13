using Uxc.Vom;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Geometric;

// Size features divide a length by the element's local scale for the rule's resolution (fontXHeight, siblingMedian,
// pageWidth or localDensity), so the same control scores the same at 1× and 2× (FR-114–FR-116). Each has a default
// full-score band per reference, overridable with the params minRatio / maxRatio. Where a CSS-px band is given it is
// secondary evidence only, and is dropped when the rule sets allowAbsolutePx false (FR-117).

/// <summary><c>smallRelativeSize</c>: the longer side is small against the local scale (checkbox, radio, dot, icon).</summary>
public sealed class SmallRelativeSizeFeature : IFeatureExtractor
{
    private static readonly ScaledBand Small = new(
        new(0.5, 2.5, 0.3, 2),
        new(0.3, 1.3, 0.2, 0.9),
        new(0.004, 0.03, 0.003, 0.03),
        new(0.2, 1.5, 0.15, 1.5));

    private static readonly Band SmallCssPx = Absolute.AbsoluteSmallSizeFeature.Band;

    /// <inheritdoc />
    public string Name => "smallRelativeSize";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double size = Math.Max(element.Bounds.Width, element.Bounds.Height), scale = Scale(element, context, parameters);
        double ratio = size / scale;
        Band band = Small.For(parameters);
        double value = WithAbsolute(band.Score(ratio), SmallCssPx.Score(CssPx(size, context)), parameters);
        return new(value, $"size {F(size)}px = {F(ratio)}× {Unit(parameters)} (small: {band})");
    }
}

/// <summary>
/// <c>singleLineHeight</c>: the height of one line of text plus padding, against the local scale; contained text in
/// more than one row lowers it. A text element is one line and scores 1.
/// </summary>
public sealed class SingleLineHeightFeature : IFeatureExtractor
{
    private static readonly ScaledBand Height = new(
        new(2.5, 7.5, 1, 2),
        new(0.7, 3.5, 0.3, 1),
        new(0.015, 0.12, 0.008, 0.06),
        new(0.25, 5, 0.2, 2));

    private static readonly Band HeightCssPx = Absolute.AbsoluteControlHeightFeature.Band;

    /// <inheritdoc />
    public string Name => "singleLineHeight";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (IsText(element))
        {
            return new(1, "a text line: one line by definition");   // a link-style button's caption (T093)
        }

        double height = element.Bounds.Height, scale = Scale(element, context, parameters), ratio = height / scale;
        Band band = Height.For(parameters);
        int rows = TextRows(InnerText(element, context));
        double value = WithAbsolute(band.Score(ratio), HeightCssPx.Score(CssPx(height, context)), parameters) * (rows > 1 ? 0.3 : 1);
        string text = rows > 1 ? $", {rows} text rows inside" : string.Empty;
        return new(value, $"height {F(height)}px = {F(ratio)}× {Unit(parameters)} (single line: {band}){text}");
    }
}

/// <summary>
/// <c>multiLineGeometry</c>: taller than a single line — several lines of height against the local scale — or holding
/// two or more rows of text.
/// </summary>
public sealed class MultiLineGeometryFeature : IFeatureExtractor
{
    private static readonly ScaledBand Height = new(
        new(10, double.PositiveInfinity, 3, 0),
        new(4.5, double.PositiveInfinity, 1.5, 0),
        new(0.16, double.PositiveInfinity, 0.04, 0),
        new(5, double.PositiveInfinity, 2, 0));

    /// <inheritdoc />
    public string Name => "multiLineGeometry";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (IsText(element))
        {
            return new(1, "a text line: one line by definition");   // a link-style button's caption (T093)
        }

        double height = element.Bounds.Height, scale = Scale(element, context, parameters), ratio = height / scale;
        Band band = Height.For(parameters);
        int rows = TextRows(InnerText(element, context));
        double value = Math.Max(band.Score(ratio), rows >= 2 ? 1 : 0);
        return new(value, $"height {F(height)}px = {F(ratio)}× {Unit(parameters)} (multi-line: {band}), {rows} text rows inside");
    }
}
