using Uxc.Core.Geometry;
using Uxc.Vom;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Controls;

/// <summary>
/// <c>sameSizeSiblings</c>: non-text siblings of the element's width and height (each within 10%, at least one device
/// pixel) that share its left edge (a vertical group) or its top edge (a horizontal group), within a quarter of its size.
/// One scores 0.75, two or more 1. Unlike <c>repeatedSibling</c> it ignores colour, so a group mixing ticked and empty
/// boxes, or selected and unselected circles, still counts as one group (tasks.md T088).
/// </summary>
public sealed class SameSizeSiblingsFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "sameSizeSiblings";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        Box b = element.Bounds;
        double size = Math.Max(context.Vom.ScaleFactor, 0.1 * Math.Max(b.Width, b.Height));
        double align = Math.Max(context.Vom.ScaleFactor, 0.25 * Math.Min(b.Width, b.Height));
        VomElement[] same = [.. context.Siblings(element).Where(s => !IsText(s)
            && Math.Abs(s.Bounds.Width - b.Width) <= size && Math.Abs(s.Bounds.Height - b.Height) <= size
            && (Math.Abs(s.Bounds.X - b.X) <= align || Math.Abs(s.Bounds.Y - b.Y) <= align))];
        double value = same.Length switch { 0 => 0, 1 => 0.75, _ => 1 };
        return new(value, same.Length == 0
            ? $"no aligned sibling {b.Width}x{b.Height}"
            : $"{same.Length} aligned siblings {b.Width}x{b.Height}: {string.Join(", ", same.Take(4).Select(s => s.Id))}");
    }
}
