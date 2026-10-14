using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Generation.Css;
using Uxc.Primitives.Boundaries;
using Uxc.Semantic.Model;
using Uxc.Validation;
using Uxc.Validation.Matching;

namespace Uxc.Correction.Mappings;

/// <summary>
/// Maps Boundary, Text, MissingRegion and UnexpectedRegion differences to style corrections (research R-012; tasks.md T150).
/// </summary>
/// <remarks>
/// Each difference that carries a correction target (T149) becomes one correction on that element, citing it:
/// <list type="bullet">
/// <item><b>Boundary</b> → the source's border: <c>border-color</c> (its colour), <c>border-width</c> or <c>border-style</c> (its
/// widths and colour, or none), <c>border-radius</c> (its radii). Needs the matched pair.</item>
/// <item><b>Text</b> → <c>font-size</c> (scaled by the ink height ratio), <c>line-height</c> (changed by twice the vertical ink
/// offset, which moves a single line by the offset) or <c>text-align</c> (a text indent against the horizontal offset). Needs the
/// matched pair; a correction that would change nothing is not made, nor one along an axis on which the geometry corrections
/// already close the element's offset (its own <c>padding</c> or <c>gap</c>, or its reference's move): both would move the line twice.</item>
/// <item><b>MissingRegion</b> → <c>emit-generic</c>: the element is drawn with its measured appearance, visibly.</item>
/// <item><b>UnexpectedRegion</b> → <c>remove</c> (hidden, keeping its place in the flow), only when the target has no source
/// match and no link to the source: a layout-derived container (no VOM element, so no ledger regions) whose box matches no
/// source element. Anything linked to the source is never removed: its regions are accounted for.</item>
/// </list>
/// </remarks>
public static class AppearanceMapping
{
    /// <summary>The corrections for <paramref name="evaluation"/>'s Boundary, Text, MissingRegion and UnexpectedRegion differences.</summary>
    /// <param name="model">The semantic model.</param>
    /// <param name="evaluation">The pass whose differences are mapped.</param>
    /// <param name="placed">The source VOM elements and axes whose offsets the same pass's geometry corrections close (<see cref="GeometryMapping.Plan(SemanticUiModel, ValidationEvaluation, out IReadOnlySet{ValueTuple{ElementId, bool}})"/>): text offsets defer to them.</param>
    public static IReadOnlyList<AppliedCorrection> Plan(SemanticUiModel model, ValidationEvaluation evaluation, IReadOnlySet<(ElementId Id, bool Vertical)>? placed = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(evaluation);
        IReadOnlySet<(ElementId, bool)> moved = placed ?? new HashSet<(ElementId, bool)>();
        Dictionary<ElementId, VomPair> pairOf = evaluation.Matching.Pairs.ToDictionary(p => p.Source.Id);
        Dictionary<ElementId, SemanticContainer> containers = model.Containers.ToDictionary(c => c.Id);
        // An element setting several lines (a list box's rows): one line-height, size or indent cannot close each line's own
        // offset, and one correction per line compounded on the element (a list box took three line-heights and a font size).
        HashSet<ElementId> multiline = [.. model.TextContent.GroupBy(t => t.SemanticId).Where(g => g.Count() > 1).Select(g => g.Key)];
        List<AppliedCorrection> plan = [];
        foreach (VisualDifference d in evaluation.Measurement.Differences)
        {
            if (d.CorrectionTarget is not CorrectionTarget target)
            {
                continue;
            }

            VomPair? pair = d.SourceVomId is ElementId v && pairOf.TryGetValue(v, out VomPair? p) ? p : null;
            StyleAdjustment? change = d.Category switch
            {
                DifferenceCategory.Boundary when pair is not null => Border(target.Property, pair),
                DifferenceCategory.Text when pair is not null && !multiline.Contains(target.SemanticId) && !Moved(target.Property, pair.Source.Id, moved) => Text(target.Property, pair),
                DifferenceCategory.MissingRegion => new StyleAdjustment { EmitGeneric = true },
                DifferenceCategory.UnexpectedRegion when Removable(target.SemanticId, d.Region, containers, evaluation.Matching) => new StyleAdjustment { Hidden = true },
                _ => null,
            };
            if (change is not null)
            {
                plan.Add(new AppliedCorrection(d.Id, target.SemanticId, target.Property, 0) { Adjustment = change });
            }
        }

        return plan;
    }

    private static StyleAdjustment Border(string property, VomPair pair)
    {
        BorderInfo? source = pair.Source.Border;
        return property switch
        {
            "border-radius" => new StyleAdjustment { BorderRadius = pair.Source.Radius },
            "border-color" when source is not null => new StyleAdjustment { BorderColor = source.Color },
            _ => source is null
                ? new StyleAdjustment { BorderWidths = new Sides(0, 0, 0, 0) }
                : new StyleAdjustment { BorderWidths = source.Widths, BorderColor = source.Color },
        };
    }

    private static StyleAdjustment? Text(string property, VomPair pair)
    {
        Box s = pair.Source.Bounds, r = pair.Render.Bounds;
        StyleAdjustment change = property switch
        {
            // The width ratio: across a whole line it resolves the size far finer than a glyph's 10 to 20 rows of height. Only for
            // ink taller and wider (or shorter and narrower) together: a line wider at the same height is spaced or placed
            // differently, not set at another size.
            "font-size" when r.Width > 0 && s.Height != r.Height && Math.Sign(s.Height - r.Height) == Math.Sign(s.Width - r.Width)
                => new StyleAdjustment { FontScale = s.Width / (double)r.Width },
            "line-height" => new StyleAdjustment { LineHeight = -2.0 * (r.Y - s.Y) },
            "text-align" => new StyleAdjustment { TextIndent = -(r.X - s.X) },
            _ => StyleAdjustment.None,
        };
        return change.FontScale == 1 && change.LineHeight == 0 && change.TextIndent == 0 ? null : change;
    }

    // A text offset correction (line-height vertically, text-align horizontally) for a source element whose offset the geometry
    // corrections already close along that axis.
    private static bool Moved(string property, ElementId sourceVom, IReadOnlySet<(ElementId, bool)> moved) => property switch
    {
        "line-height" => moved.Contains((sourceVom, true)),
        "text-align" => moved.Contains((sourceVom, false)),
        _ => false,
    };

    // Removal is safe only for an element the source does not account for: a layout-derived container (no VOM element, no
    // ledger regions) whose box matches no source element.
    private static bool Removable(ElementId target, Box region, Dictionary<ElementId, SemanticContainer> containers, VomMatching matching) =>
        containers.TryGetValue(target, out SemanticContainer? c) && c.VomId is null
        && !matching.Pairs.Any(p => p.Source.Bounds.IoU(c.SourceGeometry ?? region) >= 0.7);
}
