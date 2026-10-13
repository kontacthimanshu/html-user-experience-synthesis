using Uxc.Core.Ids;
using Uxc.Spatial;
using Uxc.Vom;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Geometric;

// Structure features look at the element's sibling group: repetition, shared widths, alignment and labelled controls
// (FR-052, FR-099). Widths are compared within the rule's 'width' tolerance in scale units (default 0.2).

/// <summary>
/// <c>repeatedSibling</c>: siblings repeating the element (same type, size, colours and radius; the spatial graph's
/// <c>RepeatedWith</c>): one repeat scores 0.75, two or more 1, times the mean similarity.
/// </summary>
public sealed class RepeatedSiblingFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "repeatedSibling";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        SpatialRelationship[] repeats = [.. context.Graph.EdgesFrom(element.Id).Where(r => r.Kind == RelationKind.RepeatedWith)];
        if (repeats.Length == 0)
        {
            return new(0, "no repeated sibling");
        }

        double similarity = repeats.Average(r => r.Measure);
        double value = (repeats.Length >= 2 ? 1 : 0.75) * similarity;
        return new(value, $"repeated by {string.Join(", ", repeats.Select(r => r.To))} (mean similarity {F(similarity)})");
    }
}

/// <summary>
/// <c>sameWidthAsSiblings</c>: other box-shaped siblings with the element's width (within tolerance): one scores 0.75,
/// two or more 1.
/// </summary>
public sealed class SameWidthAsSiblingsFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "sameWidthAsSiblings";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double tolerance = Math.Max(context.Vom.ScaleFactor, parameters.Tolerance("width", 0.2) * Scale(element, context, parameters));
        ElementId[] same = [.. context.Siblings(element).Where(s => IsBox(s) && Math.Abs(s.Bounds.Width - element.Bounds.Width) <= tolerance).Select(s => s.Id)];
        double value = same.Length switch { 0 => 0, 1 => 0.75, _ => 1 };
        return new(value, same.Length == 0
            ? $"no box sibling {F(element.Bounds.Width)}px wide (±{F(tolerance)}px)"
            : $"{same.Length} box siblings {F(element.Bounds.Width)}px wide (±{F(tolerance)}px): {string.Join(", ", same)}");
    }
}

/// <summary>
/// <c>alignedFormStructure</c>: the element belongs to a left- (or right-) aligned sibling column that mixes text and
/// boxes, as label/control stacks do. The score grows with the column's size (2 → 0 to 5 → 1), is 0.6× when the
/// column has no text or no other box, and rewards a regular vertical rhythm between its boxes. A lone box labelled right
/// above (<c>labelAbove</c> ≥ 0.5) is a stack by itself: neither factor applies.
/// </summary>
public sealed class AlignedFormStructureFeature : IFeatureExtractor
{
    private static readonly LabelAboveFeature Label = new();

    /// <inheritdoc />
    public string Name => "alignedFormStructure";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        ElementGeometry geometry = context.Geometry[element.Id];
        (double value, string detail) best = (0, "not in an aligned column");
        foreach (AlignmentEdge edge in new[] { AlignmentEdge.Left, AlignmentEdge.Right })
        {
            if (!geometry.AlignedWith.TryGetValue(edge, out IReadOnlyList<ElementId>? group))
            {
                continue;
            }

            VomElement[] members = [.. group.Select(id => context.Vom[id])];
            int texts = members.Count(IsText), boxes = members.Count(m => m.Id != element.Id && IsBox(m));
            // A lone box with its own label right above it in the column is a label/control stack by itself (a single field:
            // a search box, a newsletter signup): no other box is needed, and one stack has no rhythm to break.
            bool stack = boxes == 0 && IsBox(element) && Label.Evaluate(element, context, FeatureParameters.Empty).Value >= 0.5;
            double mixed = (texts > 0 && boxes > 0) || stack ? 1 : 0.6;
            double rhythm = stack ? 1 : Rhythm([.. members.Where(IsBox).OrderBy(m => m.Bounds.Y).ThenBy(m => m.Id)]);
            double value = Ramp(members.Length, 2, 5) * mixed * (0.6 + (0.4 * rhythm));
            if (value > best.value)
            {
                best = (value, $"{edge.ToString().ToLowerInvariant()}-aligned column of {members.Length} ({texts} text, {boxes} other boxes), rhythm {F(rhythm)}");
            }
        }

        return new(best.value, best.detail);
    }

    // How even the vertical gaps between consecutive boxes are: coefficient of variation 0.5 → 0 to 0.15 → 1; fewer than
    // two gaps is indeterminate (0.5).
    private static double Rhythm(VomElement[] boxes)
    {
        double[] gaps = [.. boxes.Zip(boxes.Skip(1), (a, b) => (double)(b.Bounds.Y - a.Bounds.Bottom)).Where(g => g >= 0)];
        if (gaps.Length < 2)
        {
            return 0.5;
        }

        double mean = gaps.Average();
        if (mean <= 0)
        {
            return 0;
        }

        double sd = Math.Sqrt(gaps.Average(g => (g - mean) * (g - mean)));
        return Ramp(sd / mean, 0.5, 0.15);
    }
}

/// <summary>
/// <c>insideForm</c>: the element sits among labelled controls: box-shaped siblings with a label above or to the left
/// (<c>labelAbove</c> or <c>labelLeft</c> ≥ 0.5). One such sibling scores 0.6, two or more 1.
/// </summary>
public sealed class InsideFormFeature : IFeatureExtractor
{
    private static readonly LabelAboveFeature Above = new();
    private static readonly LabelLeftFeature Left = new();

    /// <inheritdoc />
    public string Name => "insideForm";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        // The label features see the rule's resolution and tolerances, not this reference's params.
        FeatureParameters labels = parameters with { Params = FeatureParameters.Empty.Params };
        ElementId[] labelled = [.. context.Siblings(element)
            .Where(s => IsBox(s) && Math.Max(Above.Evaluate(s, context, labels).Value, Left.Evaluate(s, context, labels).Value) >= 0.5)
            .Select(s => s.Id)];
        double value = labelled.Length switch { 0 => 0, 1 => 0.6, _ => 1 };
        return new(value, labelled.Length == 0 ? "no labelled control among siblings" : $"{labelled.Length} labelled controls among siblings: {string.Join(", ", labelled)}");
    }
}
