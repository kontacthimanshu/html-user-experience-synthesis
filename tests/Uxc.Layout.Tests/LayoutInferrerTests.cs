using System.Reflection;
using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Ingestion;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Spatial;
using Uxc.Testing;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Layout.Tests;

// LayoutInferrer (tasks.md T119 → T120; FR-081–FR-086) on synthetic scenes at 1× and 2×: each layout kind (horizontal,
// vertical, grid with tracks, flow, absolute overlay, nested), tolerance handling (sub-tolerance jitter is the same layout,
// irregular spacing lowers the confidence, the tolerance scales), a grid drawn with intentionally unequal spacing keeping its
// gaps, and a deterministic choice between grid and flex. Written first: these fail until T120 (LayoutInferrer is a declared
// stub). Story=US5; run the rest with --filter "Story!=US1&Story!=US2&Story!=US3&Story!=US4&Story!=US5".
[Trait("Story", "US5")]
public sealed class LayoutInferrerTests
{
    public static TheoryData<int> Scales => [1, 2];

    private static readonly Box Frame = new(20, 20, 500, 340);   // IoU with the 600 x 400 page below 0.8

    private static readonly Rgba Red = MatrixBuilder.Hex("#DC3545");

    private sealed record Scene(Uxc.Vom.Vom Vom, SpatialGraph Graph, int S)
    {
        private readonly Lazy<LayoutTree> _layout = new(() => new LayoutInferrer().Infer(Vom, Graph));

        public LayoutTree Layout => _layout.Value;

        public VomElement At(Box css) => Vom.Elements.Single(e => e.Bounds.IoU(Px(css)) >= 0.8);

        public Box Px(Box css) => new(css.X * S, css.Y * S, css.Width * S, css.Height * S);

        public LayoutGroup Of(Box css) => Layout.Of(At(css).Id) ?? throw new InvalidOperationException($"{css} has no layout group");

        public ElementId[] Ids(IEnumerable<Box> boxes) => [.. boxes.Select(b => At(b).Id)];
    }

    private static Scene Run(PixelMatrix matrix, int s)
    {
        Uxc.Vom.Vom vom = new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig(), s).Detect(matrix, new RegionLedger()), s);
        return new Scene(vom, new SpatialGraphBuilder().Build(vom), s);
    }

    // A bordered frame with filled, bordered boxes inside it (CSS px), plus any extra drawing.
    private static Scene Panel(int s, IEnumerable<Box> boxes, Action<MatrixBuilder>? extra = null, params Box[] frames)
    {
        MatrixStyle style = MatrixStyle.Default with { Scale = s };
        MatrixBuilder b = MatrixBuilder.For(style, 600, 400);
        foreach (Box f in frames.Length > 0 ? frames : [Frame])
        {
            b.Border(f.X * s, f.Y * s, f.Width * s, f.Height * s, style.BorderColor, s);
        }

        foreach (Box box in boxes)
        {
            b.Box(style with { FillEqualsParent = false }, box.X, box.Y, box.Width, box.Height);
        }

        extra?.Invoke(b);
        return Run(b.Build(), s);
    }

    // ---- horizontal and vertical -----------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Scales))]
    public void Similar_y_consistent_gaps_and_comparable_heights_are_horizontal(int s)
    {
        Box[] boxes = [new(160, 60, 80, 40), new(40, 60, 100, 40), new(260, 60, 60, 40)];
        Scene scene = Panel(s, boxes);
        LayoutGroup g = scene.Of(Frame);

        Assert.Equal(LayoutGroupKind.Horizontal, g.Kind);
        Assert.Equal(scene.Ids(boxes.OrderBy(b => b.X)), g.Items.Select(i => i.ElementId!.Value));
        Assert.Equal(20 * s, g.Gap);
        Assert.Equal(ConfidenceState.Confirmed, g.Confidence.State);
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Incomparable_heights_weaken_a_horizontal_layout(int s)
    {
        Scene comparable = Panel(s, [new(40, 60, 100, 40), new(160, 60, 100, 40), new(280, 60, 100, 40)]);
        Scene unequal = Panel(s, [new(40, 60, 100, 40), new(160, 60, 100, 40), new(280, 60, 100, 200)]);

        double a = comparable.Of(Frame).Confidence.Score, b = unequal.Of(Frame).Confidence.Score;
        Assert.True(b < a, $"unequal heights {b}, comparable {a}");
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Similar_x_and_consistent_gaps_are_vertical(int s)
    {
        Box[] boxes = [new(40, 40, 200, 30), new(40, 90, 300, 30), new(40, 140, 120, 30)];
        Scene scene = Panel(s, boxes);
        LayoutGroup g = scene.Of(Frame);

        Assert.Equal(LayoutGroupKind.Vertical, g.Kind);
        Assert.Equal(scene.Ids(boxes), g.Items.Select(i => i.ElementId!.Value));
        Assert.Equal(20 * s, g.Gap);
        Assert.Equal(CrossAlignment.Start, g.Cross);
        Assert.Equal(ConfidenceState.Confirmed, g.Confidence.State);
    }

    // ---- tolerance -------------------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Scales))]
    public void Jitter_within_the_tolerance_is_the_same_layout(int s)
    {
        // Tops 1–2 px apart and gaps of 20 and 21 px: within a quarter of the 40 px items' scale, so still one confirmed row.
        Box[] boxes = [new(40, 60, 100, 40), new(160, 61, 100, 40), new(281, 62, 100, 40)];
        Scene scene = Panel(s, boxes);
        LayoutGroup g = scene.Of(Frame);

        Assert.Equal(LayoutGroupKind.Horizontal, g.Kind);
        Assert.Equal(scene.Ids(boxes), g.Items.Select(i => i.ElementId!.Value));
        Assert.Equal(ConfidenceState.Confirmed, g.Confidence.State);
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Spacing_beyond_the_tolerance_lowers_the_confidence(int s)
    {
        Scene regular = Panel(s, [new(40, 40, 200, 30), new(40, 90, 200, 30), new(40, 140, 200, 30)]);
        Scene irregular = Panel(s, [new(40, 40, 200, 30), new(40, 80, 200, 30), new(40, 230, 200, 30)]);

        double a = regular.Of(Frame).Confidence.Score, b = irregular.Of(Frame).Confidence.Score;
        Assert.True(b < a, $"irregular {b}, regular {a}");
        Assert.Equal(LayoutGroupKind.Vertical, irregular.Of(Frame).Kind);
    }

    [Fact]
    public void The_same_drawing_at_2x_is_laid_out_the_same_way()
    {
        Box[] boxes = [new(40, 40, 120, 60), new(184, 40, 120, 60), new(328, 40, 120, 60), new(40, 124, 120, 60), new(184, 124, 120, 60), new(328, 124, 120, 60)];
        Scene one = Panel(1, boxes), two = Panel(2, boxes);
        LayoutGroup a = one.Of(Frame), b = two.Of(Frame);

        Assert.Equal(a.Kind, b.Kind);
        Assert.Equal(a.Items.Count, b.Items.Count);
        Assert.Equal(a.Confidence.State, b.Confidence.State);
        Assert.Equal(a.Grid!.ColumnGaps.Select(g => g * 2), b.Grid!.ColumnGaps);
    }

    // ---- grid ------------------------------------------------------------------------------------------------------------

    private static readonly Box[] Cards =
    [
        new(40, 40, 120, 60), new(184, 40, 120, 60), new(328, 40, 120, 60),
        new(40, 124, 120, 60), new(184, 124, 120, 60), new(328, 124, 120, 60),
    ];

    [Theory]
    [MemberData(nameof(Scales))]
    public void Aligned_rows_and_columns_of_repeated_boxes_are_a_grid_with_tracks(int s)
    {
        Scene scene = Panel(s, Cards);
        LayoutGroup g = scene.Of(Frame);

        Assert.Equal(LayoutGroupKind.Grid, g.Kind);
        Assert.Equal(scene.Ids(Cards), g.Items.Select(i => i.ElementId!.Value));   // row-major
        Assert.NotNull(g.Grid);
        Assert.Equal([120.0 * s, 120.0 * s, 120.0 * s], g.Grid!.Columns);
        Assert.Equal([60.0 * s, 60.0 * s], g.Grid.Rows);
        Assert.Equal([24.0 * s, 24.0 * s], g.Grid.ColumnGaps);
        Assert.Equal([24.0 * s], g.Grid.RowGaps);
        Assert.Equal(ConfidenceState.Confirmed, g.Confidence.State);
        Assert.DoesNotContain(scene.Layout.Groups, x => x.ParentGroupId == g.Id);   // no derived rows in place of the grid
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Intentionally_unequal_grid_spacing_is_kept_not_forced_uniform(int s)
    {
        // Column gaps of 16 and 48 px, repeated identically on both rows: intentional, so the grid keeps them (not 32 and 32).
        Box[] boxes = [new(40, 40, 120, 60), new(176, 40, 120, 60), new(344, 40, 120, 60), new(40, 124, 120, 60), new(176, 124, 120, 60), new(344, 124, 120, 60)];
        Scene scene = Panel(s, boxes);
        LayoutGroup g = scene.Of(Frame);

        Assert.Equal(LayoutGroupKind.Grid, g.Kind);
        Assert.Equal([16.0 * s, 48.0 * s], g.Grid!.ColumnGaps);
        Assert.Equal(ConfidenceState.Confirmed, g.Confidence.State);   // repeated row to row: regular, not noise
        Assert.Equal(LayoutRealisation.CssGrid, g.Choice!.Realisation);   // Bootstrap's uniform gutters cannot keep them
    }

    // ---- flow ------------------------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Scales))]
    public void Wrapping_rows_of_similar_items_whose_columns_do_not_align_are_a_flow(int s)
    {
        // Chips of one height and varied widths, 12 px apart, wrapping onto a second row that starts at the same left edge.
        Box[] row1 = [new(40, 40, 80, 30), new(132, 40, 120, 30), new(264, 40, 60, 30), new(336, 40, 100, 30)];
        Box[] row2 = [new(40, 82, 140, 30), new(192, 82, 70, 30), new(274, 82, 90, 30)];
        Scene scene = Panel(s, [.. row1, .. row2]);
        LayoutGroup g = scene.Of(Frame);

        Assert.Equal(LayoutGroupKind.Flow, g.Kind);
        Assert.Equal(scene.Ids([.. row1, .. row2]), g.Items.Select(i => i.ElementId!.Value));   // reading order
        Assert.Equal(12 * s, g.Gap);
        Assert.Null(g.Grid);
    }

    // ---- absolute overlay ------------------------------------------------------------------------------------------------

    private static readonly Box[] Stack = [new(40, 40, 300, 60), new(40, 120, 300, 60), new(40, 200, 300, 60)];

    private static readonly Box Badge = new(320, 30, 40, 20);

    private static Scene Overlaid(int s) => Panel(s, Stack, b => b.Fill(Badge.X * s, Badge.Y * s, Badge.Width * s, Badge.Height * s, Red));

    [Theory]
    [MemberData(nameof(Scales))]
    public void An_element_straddling_a_sibling_is_an_absolute_overlay_and_the_rest_stays_in_flow(int s)
    {
        Scene scene = Overlaid(s);
        Assert.Contains(scene.At(Stack[0]).Id, scene.At(Badge).Overlaps);   // the scene: the badge is detected straddling the first box
        LayoutGroup flow = scene.Of(Frame);
        LayoutGroup overlay = Assert.Single(scene.Layout.Groups, g => g.Kind == LayoutGroupKind.AbsoluteOverlay);

        Assert.Equal(LayoutGroupKind.Vertical, flow.Kind);
        Assert.Equal(scene.Ids(Stack), flow.Items.Select(i => i.ElementId!.Value));   // the badge is not in the flow
        Assert.Equal(ConfidenceState.Confirmed, flow.Confidence.State);
        Assert.Equal([scene.At(Badge).Id], overlay.Items.Select(i => i.ElementId!.Value));
        Assert.Equal(scene.At(Stack[0]).Id, overlay.AnchorId);
        Assert.Equal(scene.Px(Badge), overlay.Items[0].Box);
    }

    [Fact]
    public void A_button_crossing_a_rule_is_the_overlay_not_the_rule()
    {
        // overlay-heavy's floating button over the last row's divider: the rule is the anchor although its area is the smaller.
        // (Synthetic pixels cannot stage this: segmentation folds a short stub of rule into the button.)
        Scene scene = Run(new ImageIngestor().Ingest(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "overlay-heavy", "mockup.png")).Matrix, 1);
        VomElement fab = scene.At(new Box(1176, 600, 56, 56));
        LayoutGroup overlay = Assert.Single(scene.Layout.Groups, g => g.Kind == LayoutGroupKind.AbsoluteOverlay && g.Items[0].ElementId == fab.Id);

        Assert.Equal(PrimitiveType.Line, scene.Vom[overlay.AnchorId!.Value].PrimitiveType);
        Assert.DoesNotContain(scene.Layout.Groups, g => g.Kind == LayoutGroupKind.AbsoluteOverlay && scene.Vom[g.Items[0].ElementId!.Value].PrimitiveType == PrimitiveType.Line);
    }

    [Fact]
    public void A_corner_ribbon_inside_a_card_bodys_box_is_an_overlay_of_the_body()
    {
        // styled-text-gallery's ribbon (T215): its box lies inside the card body's box, in the notch its band cuts out of the body
        // (so not the body's child), and the two boxes cannot both flow. Its lettering's region inside it, text, stays out.
        Scene scene = Run(new ImageIngestor().Ingest(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "styled-text-gallery", "mockup.png")).Matrix, 1);
        VomElement ribbon = scene.At(new Box(550, 113, 85, 85));
        LayoutGroup overlay = Assert.Single(scene.Layout.Groups, g => g.Kind == LayoutGroupKind.AbsoluteOverlay && g.Items[0].ElementId == ribbon.Id);

        Assert.Equal(new Box(97, 113, 538, 239), scene.Vom[overlay.AnchorId!.Value].Bounds);
        Assert.DoesNotContain(scene.Layout.Groups, g => g.Kind == LayoutGroupKind.AbsoluteOverlay && scene.Vom[g.Items[0].ElementId!.Value].PrimitiveType == PrimitiveType.TextRegion
            && ribbon.Bounds.Contains(scene.Vom[g.Items[0].ElementId!.Value].Bounds));
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void An_item_flush_with_a_stacks_trailing_edge_is_a_row_placed_at_its_end(int s)
    {
        // Three left-aligned fields and a button under them, flush with their right edge: the button's row is placed at the end.
        Box[] fields = [new(40, 40, 300, 30), new(40, 90, 300, 30), new(40, 140, 300, 30)];
        Box button = new(240, 190, 100, 30);
        Scene scene = Panel(s, [.. fields, button]);
        LayoutGroup stack = scene.Of(Frame);
        LayoutGroup row = scene.Layout[stack.Items[^1].GroupId!.Value];

        Assert.Equal(LayoutGroupKind.Vertical, stack.Kind);
        Assert.Equal(scene.Ids(fields), stack.Items.Take(3).Select(i => i.ElementId!.Value));
        Assert.Equal(LayoutGroupKind.Horizontal, row.Kind);
        Assert.Equal(CrossAlignment.End, row.Main);
        Assert.Equal([scene.At(button).Id], row.Items.Select(i => i.ElementId!.Value));
        Assert.Equal(stack.Id, row.ParentGroupId);
    }

    [Fact]
    public void A_page_without_overlapping_siblings_has_no_overlay()
    {
        Scene scene = Panel(1, Stack);
        Assert.DoesNotContain(scene.Layout.Groups, g => g.Kind == LayoutGroupKind.AbsoluteOverlay);
    }

    // ---- nested ----------------------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Scales))]
    public void Containers_inside_a_layout_are_laid_out_in_their_own_right(int s)
    {
        Box left = new(40, 40, 220, 300), right = new(280, 40, 220, 300);
        Box[] leftBoxes = [new(60, 60, 180, 40), new(60, 120, 180, 40), new(60, 180, 180, 40)];
        Box[] rightBoxes = [new(300, 60, 180, 40), new(300, 120, 180, 40)];
        Scene scene = Panel(s, [.. leftBoxes, .. rightBoxes], frames: [Frame, left, right]);
        LayoutGroup outer = scene.Of(Frame);

        Assert.Equal(LayoutGroupKind.Horizontal, outer.Kind);
        Assert.Equal(scene.Ids([left, right]), outer.Items.Select(i => i.ElementId!.Value));
        Assert.Equal(LayoutGroupKind.Vertical, scene.Of(left).Kind);
        Assert.Equal(scene.Ids(leftBoxes), scene.Of(left).Items.Select(i => i.ElementId!.Value));
        Assert.Equal(LayoutGroupKind.Vertical, scene.Of(right).Kind);
    }

    // ---- grid versus flex ------------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Scales))]
    public void One_row_of_equal_boxes_is_a_flex_row_never_a_one_row_grid(int s)
    {
        // Valid as a 1 × 3 grid and as a flex row: the inferrer takes the row, and records the flex realisation.
        Scene scene = Panel(s, Cards[..3]);
        LayoutGroup g = scene.Of(Frame);

        Assert.Equal(LayoutGroupKind.Horizontal, g.Kind);
        Assert.Null(g.Grid);
        Assert.Equal(LayoutRealisation.Flex, (g.Choice ?? new LayoutChoicePolicy().Choose(g)).Realisation);
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void A_grid_whose_tracks_fit_twelve_columns_records_the_bootstrap_choice(int s)
    {
        LayoutGroup g = Panel(s, Cards).Of(Frame);

        Assert.NotNull(g.Choice);
        Assert.Equal(LayoutRealisation.BootstrapColumns, g.Choice!.Realisation);
        Assert.Equal([4, 4, 4], g.Choice.Spans);
        Assert.False(string.IsNullOrWhiteSpace(g.Choice.Reason));
    }

    [Fact]
    public void Inference_and_its_choices_are_deterministic()
    {
        Scene a = Panel(1, [.. Cards, new(40, 220, 300, 40)]), b = Panel(1, [.. Cards, new(40, 220, 300, 40)]);
        static string Describe(LayoutTree t) => string.Join("\n", t.Groups.Select(g =>
            $"{g.Id} {g.ContainerId} {g.Kind} [{string.Join(",", g.Items.Select(i => i.ElementId?.ToString() ?? i.GroupId.ToString()))}] {g.Gap} " +
            $"{(g.Grid is null ? "-" : string.Join(",", g.Grid.Columns.Concat(g.Grid.ColumnGaps)))} {g.Choice?.Realisation} {g.Choice?.Reason} {g.Confidence.Score}"));

        Assert.Equal(Describe(a.Layout), Describe(b.Layout));
        Assert.Equal(Describe(a.Layout), Describe(new Scene(a.Vom, a.Graph, 1).Layout));
    }

    // ---- invariants ------------------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Scales))]
    public void Every_item_keeps_its_absolute_box(int s)
    {
        Scene scene = Overlaid(s);
        Assert.All(scene.Layout.Groups.SelectMany(g => g.Items).Where(i => i.ElementId is not null),
            i => Assert.Equal(scene.Vom[i.ElementId!.Value].Bounds, i.Box));
    }

    [Fact]
    public void Layout_reads_only_the_vom_and_the_spatial_graph()
    {
        // FR-081: no control type, no semantic model.
        MethodInfo infer = typeof(LayoutInferrer).GetMethod(nameof(LayoutInferrer.Infer))!;
        Assert.Equal([typeof(Uxc.Vom.Vom), typeof(SpatialGraph)], infer.GetParameters().Select(p => p.ParameterType));
    }
}
