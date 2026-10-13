using Uxc.Primitives.Shapes;
using Uxc.Vom;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Controls;

/// <summary>
/// <c>containsChildControls</c>: the element holds control-like boxes of its own: children that are boxes (rectangles,
/// rounded rectangles, latent boundaries) or circles at least 1.2 local scale units in both directions. Text, a resize
/// grip, a scrollbar thumb and anti-aliasing specks are too small or not boxes and do not count. One such child scores
/// 0.5, two or more 1. Counter-evidence for fields that are really containers (a card of inputs, a list of highlighted rows)
/// (tasks.md T085).
/// </summary>
public sealed class ContainsChildControlsFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "containsChildControls";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double min = 1.2 * Scale(element, context, parameters);
        VomElement[] boxes = [.. context.Children(element).Where(c => !IsEdgeArtefact(element, c) && !IsText(c)
            && (IsBox(c) || c.PrimitiveType is PrimitiveType.Circle or PrimitiveType.Ellipse)
            && c.Bounds.Width >= min && c.Bounds.Height >= min)];
        return new(Ramp(boxes.Length, 0, 2), boxes.Length == 0
            ? "no control-like child"
            : $"{boxes.Length} control-like children: {string.Join(", ", boxes.Take(4).Select(b => $"{b.Id} {b.PrimitiveType} {b.Bounds}"))}");
    }
}
