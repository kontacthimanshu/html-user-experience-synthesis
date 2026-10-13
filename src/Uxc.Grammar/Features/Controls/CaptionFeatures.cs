using Uxc.Core.Geometry;
using Uxc.Vom;
using static Uxc.Grammar.Features.Controls.ControlPixels;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Controls;

/// <summary>
/// <c>captionInside</c>: a caption drawn inside the element. A text child scores 1. A small control the detector kept as
/// one opaque region has no text child, so its interior is read instead: two or more glyph-sized marks side by side
/// (each at most 80 % of the interior tall, centres within 30 % of its height, together spanning a quarter of its width),
/// or one word-shaped mark (letters touching through anti-aliasing: at least twice as wide as tall and a third of the
/// interior tall), score 1. A single round knob, a check glyph or a thin indeterminate bar is no caption (tasks.md T092).
/// </summary>
public sealed class CaptionInsideFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "captionInside";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (context.Children(element).FirstOrDefault(IsText) is VomElement text)
        {
            return new(1, $"text {text.Id} inside");
        }

        if (!Analysable(element, context) || IsText(element))
        {
            return new(0, context.Pixels is null ? "no text inside; no pixels" : "no text inside");
        }

        if (Inside(element, context, EdgeInset(element, context)) is not Interior inner)
        {
            return new(0, "no text inside; no interior");
        }

        Box r = inner.Region;
        double minArea = 3 * context.Vom.ScaleFactor * context.Vom.ScaleFactor;
        Blob[] marks = [.. inner.Blobs.Where(b => b.Area >= minArea && b.Height <= 0.8 * r.Height).OrderBy(b => b.X)];
        if (marks.Length == 1 && marks[0] is var word && word.Width >= 2 * word.Height && word.Height >= r.Height / 3.0)
        {
            return new(1, $"a word-shaped mark {word} inside");
        }

        if (marks.Length >= 2)
        {
            double mid = marks.Average(b => b.CenterY);
            int left = marks.Min(b => b.X), right = marks.Max(b => b.Right);
            if (marks.All(b => Math.Abs(b.CenterY - mid) <= 0.3 * r.Height) && right - left >= 0.25 * r.Width)
            {
                return new(1, $"{marks.Length} glyph marks in a row across {right - left}px of {r.Width}px");
            }
        }

        return new(0, $"no caption: {marks.Length} marks inside");
    }
}
