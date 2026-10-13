using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Primitives;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Spatial.Tests;

// SpatialGraphBuilder portion of tasks.md T038 (written first, for T036).
public sealed class SpatialGraphBuilderTests
{
    private static readonly Rgba White = MatrixBuilder.White;
    private static readonly Rgba Orange = MatrixBuilder.Hex("#FF6500");
    private static readonly Rgba Grey = MatrixBuilder.Hex("#CECECE");

    private static (Uxc.Vom.Vom Vom, SpatialGraph Graph) Build(PixelMatrix m, double scale = 1)
    {
        PrimitiveDetection detection = new PrimitiveDetector(new SegmentationConfig(), scale).Detect(m, new RegionLedger());
        Uxc.Vom.Vom vom = new VomBuilder().Build(detection, scale);
        return (vom, new SpatialGraphBuilder().Build(vom));
    }

    private static VomElement At(Uxc.Vom.Vom vom, int x, int y) =>
        vom.Elements.Where(e => e.Bounds.Contains(x, y)).OrderBy(e => e.Bounds.Area).ThenBy(e => e.Id).First();

    // Three bordered inputs stacked in a column; the middle one is shifted right by `shift` px, the last is narrower.
    private static PixelMatrix Column(int s, int shift)
    {
        MatrixBuilder b = new(300 * s, 260 * s, White);
        foreach ((int y, int x, int w) in new[] { (20, 20, 200), (90, 20 + shift, 200), (160, 20, 120) })
        {
            b.Fill(x * s, y * s, w * s, 40 * s, White).Border(x * s, y * s, w * s, 40 * s, Orange, 2 * s);
        }

        return b.Build();
    }

    [Fact]
    public void Stacked_boxes_are_above_and_below_each_other_with_the_gap_as_measure()
    {
        (Uxc.Vom.Vom vom, SpatialGraph graph) = Build(Column(1, 0));
        VomElement first = At(vom, 21, 40), second = At(vom, 21, 110);

        SpatialRelationship above = graph.Find(first.Id, RelationKind.Above, second.Id)!;
        Assert.Equal(30, above.Measure);   // 60 → 90
        Assert.NotNull(graph.Find(second.Id, RelationKind.Below, first.Id));
        Assert.Null(graph.Find(first.Id, RelationKind.LeftOf, second.Id));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(3, true)]     // within 0.2 × 40 px = 8 px
    [InlineData(12, false)]   // beyond it
    public void Left_alignment_is_judged_with_a_tolerance_relative_to_the_local_scale(int shift, bool aligned)
    {
        (Uxc.Vom.Vom vom, SpatialGraph graph) = Build(Column(1, shift));
        VomElement first = At(vom, 21, 40), second = At(vom, 21 + shift, 110);

        SpatialRelationship? edge = graph.Find(first.Id, RelationKind.AlignedLeftWith, second.Id);

        Assert.Equal(aligned, edge is not null);
        if (edge is not null)
        {
            Assert.Equal(shift, edge.Measure);
            Assert.Equal(8, edge.Tolerance);
        }
    }

    [Fact]
    public void Tolerances_scale_with_a_2x_export()
    {
        // The same 3 CSS px shift is 6 device px at 2×; it is still aligned because the tolerance doubles too.
        (Uxc.Vom.Vom vom, SpatialGraph graph) = Build(Column(2, 3), scale: 2);
        VomElement first = At(vom, 42, 80), second = At(vom, 48, 220);

        SpatialRelationship edge = graph.Find(first.Id, RelationKind.AlignedLeftWith, second.Id)!;
        Assert.Equal(6, edge.Measure);
        Assert.Equal(16, edge.Tolerance);
    }

    [Fact]
    public void Same_width_and_repetition_are_found_for_identical_siblings_only()
    {
        (Uxc.Vom.Vom vom, SpatialGraph graph) = Build(Column(1, 0));
        VomElement first = At(vom, 21, 40), second = At(vom, 21, 110), narrow = At(vom, 21, 180);

        Assert.NotNull(graph.Find(first.Id, RelationKind.SameWidthAs, second.Id));
        Assert.NotNull(graph.Find(first.Id, RelationKind.SameHeightAs, narrow.Id));
        Assert.Null(graph.Find(first.Id, RelationKind.SameWidthAs, narrow.Id));
        Assert.NotNull(graph.Find(first.Id, RelationKind.RepeatedWith, second.Id));
        Assert.Null(graph.Find(first.Id, RelationKind.RepeatedWith, narrow.Id));
    }

    [Fact]
    public void Side_by_side_boxes_are_left_and_right_of_each_other_and_top_aligned()
    {
        PixelMatrix m = new MatrixBuilder(400, 100, White)
            .Fill(20, 20, 150, 40, White).Border(20, 20, 150, 40, Orange, 2)
            .Fill(200, 20, 150, 40, White).Border(200, 20, 150, 40, Orange, 2)
            .Build();
        (Uxc.Vom.Vom vom, SpatialGraph graph) = Build(m);
        VomElement left = At(vom, 21, 40), right = At(vom, 201, 40);

        Assert.Equal(30, graph.Find(left.Id, RelationKind.LeftOf, right.Id)!.Measure);
        Assert.NotNull(graph.Find(right.Id, RelationKind.RightOf, left.Id));
        Assert.NotNull(graph.Find(left.Id, RelationKind.AlignedTopWith, right.Id));
        Assert.NotNull(graph.Find(left.Id, RelationKind.AlignedBottomWith, right.Id));
    }

    [Fact]
    public void Containment_touching_overlap_and_centring_are_recorded()
    {
        PixelMatrix m = new MatrixBuilder(300, 160, White)
            .Fill(20, 20, 120, 80, Grey).Fill(60, 40, 40, 40, Orange)       // a centred square inside a panel
            .Fill(140, 20, 60, 40, Orange)                                      // touching the panel's right edge
            .Build();
        (Uxc.Vom.Vom vom, SpatialGraph graph) = Build(m);
        VomElement panel = At(vom, 25, 25), square = At(vom, 80, 60), touching = At(vom, 170, 40);

        Assert.NotNull(graph.Find(panel.Id, RelationKind.Contains, square.Id));
        Assert.NotNull(graph.Find(square.Id, RelationKind.ContainedBy, panel.Id));
        Assert.NotNull(graph.Find(square.Id, RelationKind.CenteredWith, panel.Id));
        Assert.NotNull(graph.Find(panel.Id, RelationKind.Touches, touching.Id));
        Assert.Null(graph.Find(panel.Id, RelationKind.Near, touching.Id));
    }

    [Fact]
    public void Lookup_by_source_and_local_scales_are_exposed()
    {
        (Uxc.Vom.Vom vom, SpatialGraph graph) = Build(Column(1, 0));
        VomElement first = At(vom, 21, 40);

        Assert.Equal(graph.Edges.Where(e => e.From == first.Id), graph.EdgesFrom(first.Id));
        Assert.Equal(40, graph.LocalScale[first.Id]);   // median height of the three 40 px inputs
        Assert.Empty(graph.EdgesFrom(new Uxc.Core.Ids.ElementId(Uxc.Core.Ids.IdStage.Vom, 9999)));
    }

    [Fact]
    public void Only_parent_child_pairs_relate_across_levels()
    {
        // Page > grey panel > orange square > navy dot: the dot and the panel are grandchild and grandparent.
        PixelMatrix m = new MatrixBuilder(300, 200, White).Fill(20, 20, 200, 150, Grey).Fill(60, 50, 100, 80, Orange)
            .Fill(100, 85, 10, 10, MatrixBuilder.Hex("#1B1B34")).Build();
        (Uxc.Vom.Vom vom, SpatialGraph graph) = Build(m);
        VomElement panel = At(vom, 25, 25), square = At(vom, 65, 55), dot = At(vom, 104, 89);

        Assert.Equal(square.Id, dot.ParentId);
        Assert.Equal(panel.Id, square.ParentId);
        Assert.DoesNotContain(graph.EdgesFrom(dot.Id), e => e.To == panel.Id);
        Assert.DoesNotContain(graph.EdgesFrom(panel.Id), e => e.To == dot.Id);
    }

    [Fact]
    public void Edges_are_ordered_and_deterministic_and_symmetric_kinds_go_both_ways()
    {
        PixelMatrix m = Column(1, 0);
        SpatialGraph a = Build(m).Graph, b = Build(m).Graph;

        Assert.Equal(a.Edges, b.Edges);
        Assert.Equal(a.Edges.OrderBy(e => e.From).ThenBy(e => e.Kind).ThenBy(e => e.To), a.Edges);
        Assert.All(a.Edges.Where(e => e.Kind is RelationKind.AlignedLeftWith or RelationKind.SameWidthAs or RelationKind.RepeatedWith),
            e => Assert.NotNull(a.Find(e.To, e.Kind, e.From)));
    }
}
