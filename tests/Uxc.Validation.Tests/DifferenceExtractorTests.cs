using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Primitives;
using Uxc.Semantic.Model;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Validation.Tests;

// DifferenceExtractor (tasks.md T149; data-model §13; research R-012, R-014): one VisualDifference per differing aspect of each
// matched pair and per missing or unexpected region, with category, region, magnitude, source and generated values and — when
// the semantic model is given — the correction target (semantic element and property).
public sealed class DifferenceExtractorTests
{
    private static readonly Rgba White = MatrixBuilder.White, Blue = MatrixBuilder.Hex("#336699"), Grey = MatrixBuilder.Hex("#ADB5BD"),
        Red = MatrixBuilder.Hex("#DC3545"), Green = MatrixBuilder.Hex("#198754");

    private static readonly Confidence Sure = new(1, ConfidenceState.Confirmed);

    private static PixelMatrix Page(params (int X, int Y, int W, int H, Rgba Fill, Rgba? Border)[] boxes)
    {
        MatrixBuilder b = new(400, 240, White);
        foreach ((int x, int y, int w, int h, Rgba fill, Rgba? border) in boxes)
        {
            b.Fill(x, y, w, h, fill);
            if (border is Rgba edge)
            {
                b.Border(x, y, w, h, edge, 2);
            }
        }

        return b.Build();
    }

    private static Uxc.Vom.Vom VomOf(PixelMatrix m) => new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(m, new RegionLedger()), 1);

    // A model with one Unknown control per top-level source element, children of the page.
    private static SemanticUiModel ModelOf(Uxc.Vom.Vom vom)
    {
        VomElement[] tops = [.. vom.Elements.Where(e => e.ParentId == vom.Root.Id)];
        ElementId page = vom.Root.Id.WithStage(IdStage.Sem);
        SemanticContainer root = new() { Id = page, VomId = vom.Root.Id, Type = ContainerType.Page, ChildIds = [.. tops.Select(t => t.Id.WithStage(IdStage.Sem))], Confidence = Sure };
        return new SemanticUiModel
        {
            Id = "m", MockupId = "x", Page = root, Containers = [root],
            Controls = [.. tops.Select(t => new SemanticControl { Id = t.Id.WithStage(IdStage.Sem), VomId = t.Id, Type = ControlType.Unknown, Confidence = Sure })],
        };
    }

    private static (Uxc.Vom.Vom Vom, IReadOnlyList<VisualDifference> Differences) Diff(PixelMatrix source, PixelMatrix render, bool withModel = true)
    {
        Uxc.Vom.Vom vom = VomOf(source);
        ValidationEvaluation e = new ValidationEngine(UxcConfig.Default).Evaluate(source, vom, render, withModel ? ModelOf(vom) : null);
        return (vom, e.Measurement.Differences);
    }

    private static ElementId SemAt(Uxc.Vom.Vom vom, Core.Geometry.Box box) =>
        vom.Elements.Where(e => e.ParentId == vom.Root.Id && e.Bounds.IoU(box) >= 0.8).Single().Id.WithStage(IdStage.Sem);

    [Fact]
    public void A_moved_and_resized_element_has_position_and_size_differences_targeting_margin_and_width()
    {
        (Uxc.Vom.Vom vom, IReadOnlyList<VisualDifference> d) = Diff(Page((40, 40, 120, 60, Blue, null)), Page((49, 40, 150, 60, Blue, null)));
        ElementId sem = SemAt(vom, new(40, 40, 120, 60));

        VisualDifference position = Assert.Single(d, x => x.Category == DifferenceCategory.Position);
        VisualDifference size = Assert.Single(d, x => x.Category == DifferenceCategory.Size);
        Assert.Equal(new CorrectionTarget(sem, "margin"), position.CorrectionTarget);
        Assert.Equal(new CorrectionTarget(sem, "width"), size.CorrectionTarget);
        Assert.Equal("w=120 h=60", size.SourceValue);
        Assert.Equal("w=150 h=60", size.GeneratedValue);
        Assert.InRange(position.Magnitude, 0, 1);
        Assert.All(d, x => Assert.False(x.Resolved));
    }

    [Fact]
    public void A_recoloured_fill_is_a_color_difference_targeting_the_background()
    {
        (Uxc.Vom.Vom vom, IReadOnlyList<VisualDifference> d) = Diff(Page((40, 40, 120, 60, Blue, null)), Page((40, 40, 120, 60, Green, null)));

        VisualDifference colour = Assert.Single(d, x => x.Category == DifferenceCategory.Color);
        Assert.Equal(new CorrectionTarget(SemAt(vom, new(40, 40, 120, 60)), "background-color"), colour.CorrectionTarget);
        Assert.Equal("#336699", colour.SourceValue);
        Assert.Equal("#198754", colour.GeneratedValue);
    }

    [Fact]
    public void A_recoloured_border_is_a_boundary_difference_targeting_the_border_colour()
    {
        (Uxc.Vom.Vom vom, IReadOnlyList<VisualDifference> d) = Diff(Page((40, 40, 120, 60, White, Grey)), Page((40, 40, 120, 60, White, Red)));

        VisualDifference boundary = Assert.Single(d, x => x.Category == DifferenceCategory.Boundary);
        Assert.Equal(new CorrectionTarget(SemAt(vom, new(40, 40, 120, 60)), "border-color"), boundary.CorrectionTarget);
    }

    [Fact]
    public void A_missing_element_targets_its_semantic_element_for_generic_re_emission()
    {
        (Uxc.Vom.Vom vom, IReadOnlyList<VisualDifference> d) = Diff(Page((40, 40, 120, 60, Blue, null), (220, 120, 120, 60, Blue, null)), Page((40, 40, 120, 60, Blue, null)));

        VisualDifference missing = Assert.Single(d, x => x.Category == DifferenceCategory.MissingRegion);
        Assert.Equal(new CorrectionTarget(SemAt(vom, new(220, 120, 120, 60)), "emit-generic"), missing.CorrectionTarget);
        Assert.Null(missing.RenderVomId);
        Assert.Equal(1, missing.Magnitude);
    }

    [Fact]
    public void An_unexpected_element_targets_what_covers_it_for_removal_and_comes_last()
    {
        (Uxc.Vom.Vom vom, IReadOnlyList<VisualDifference> d) = Diff(Page((40, 40, 120, 60, Blue, null)), Page((49, 40, 120, 60, Blue, null), (220, 120, 100, 50, Red, null)));

        VisualDifference extra = Assert.Single(d, x => x.Category == DifferenceCategory.UnexpectedRegion);
        Assert.Null(extra.SourceVomId);
        Assert.NotNull(extra.RenderVomId);
        Assert.Equal(new CorrectionTarget(vom.Root.Id.WithStage(IdStage.Sem), "remove"), extra.CorrectionTarget);   // only the page covers it
        Assert.Equal("none", extra.SourceValue);
        Assert.Same(extra, d[^1]);
    }

    [Fact]
    public void Ids_follow_source_order_then_category_and_are_sequential()
    {
        (_, IReadOnlyList<VisualDifference> d) = Diff(Page((40, 40, 120, 60, Blue, Grey), (220, 120, 120, 60, Blue, null)),
            Page((49, 40, 150, 60, Green, Red), (229, 120, 120, 60, Blue, null)));

        Assert.Equal(Enumerable.Range(0, d.Count).Select(i => new ElementId(IdStage.Diff, i)), d.Select(x => x.Id));
        VisualDifference[] sourced = [.. d.Where(x => x.SourceVomId is not null)];
        Assert.Equal(sourced.OrderBy(x => x.SourceVomId).ThenBy(x => x.Category).Select(x => x.Id), sourced.Select(x => x.Id));
    }

    [Fact]
    public void Without_the_semantic_model_differences_have_no_correction_target()
    {
        (_, IReadOnlyList<VisualDifference> d) = Diff(Page((40, 40, 120, 60, Blue, null)), Page((49, 40, 150, 60, Green, null)), withModel: false);

        Assert.NotEmpty(d);
        Assert.All(d, x => Assert.Null(x.CorrectionTarget));
    }
}
