using System.Reflection;
using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Ingestion;
using Uxc.Primitives;
using Uxc.Spatial;
using Uxc.Testing;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Layout.Tests;

/// <summary>
/// The US1 baseline behaviours (tasks.md T069), kept through <see cref="LayoutInferrer"/> (T120): vertical and horizontal arrangements from geometry and the
/// spatial graph alone, at 1× and 2×, with every item's absolute box kept.
/// </summary>
public sealed class LayoutInferrerBaselineTests
{
    public static TheoryData<int> Scales => [1, 2];

    private sealed record Scene(Uxc.Vom.Vom Vom, LayoutTree Layout)
    {
        public VomElement At(Box css, int s) => Vom.Elements.Single(e => e.Bounds.IoU(new Box(css.X * s, css.Y * s, css.Width * s, css.Height * s)) >= 0.8);
    }

    private static Scene Run(PixelMatrix matrix, double scale)
    {
        Uxc.Vom.Vom vom = new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig(), scale).Detect(matrix, new RegionLedger()), scale);
        SpatialGraph graph = new SpatialGraphBuilder().Build(vom);
        return new Scene(vom, new LayoutInferrer().Infer(vom, graph));
    }

    // A bordered panel with boxes inside it, at CSS px.
    private static Scene Panel(int s, Box panel, params Box[] boxes)
    {
        MatrixStyle style = MatrixStyle.Default with { Scale = s };
        MatrixBuilder b = MatrixBuilder.For(style, 600, 400).Border(panel.X * s, panel.Y * s, panel.Width * s, panel.Height * s, style.BorderColor, s);
        foreach (Box box in boxes)
        {
            b.Box(style with { FillEqualsParent = false }, box.X, box.Y, box.Width, box.Height);
        }

        return Run(b.Build(), s);
    }

    private static readonly Box Frame = new(20, 20, 400, 300);

    [Theory]
    [MemberData(nameof(Scales))]
    public void Boxes_sharing_a_column_with_equal_gaps_stack_vertically(int s)
    {
        Box[] boxes = [new(40, 40, 200, 30), new(40, 90, 300, 30), new(40, 140, 120, 30)];
        Scene scene = Panel(s, Frame, boxes);
        LayoutGroup group = scene.Layout.Of(scene.At(Frame, s).Id)!;

        Assert.Equal(LayoutDirection.Vertical, group.Direction);
        Assert.Equal(boxes.Select(b => scene.At(b, s).Id), group.Items.Select(i => i.ElementId!.Value));
        Assert.Equal(20 * s, group.Gap);
        Assert.Equal(CrossAlignment.Start, group.Cross);
        Assert.Equal(ConfidenceState.Confirmed, group.Confidence.State);
        Assert.Equal((20 * s, 80 * s, 150 * s, 20 * s), (group.Padding.Top, group.Padding.Right, group.Padding.Bottom, group.Padding.Left));
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Boxes_sharing_a_row_with_equal_gaps_lie_side_by_side(int s)
    {
        Box[] boxes = [new(260, 60, 60, 40), new(40, 60, 100, 40), new(160, 60, 80, 40)];
        Scene scene = Panel(s, Frame, boxes);
        LayoutGroup group = scene.Layout.Of(scene.At(Frame, s).Id)!;

        Assert.Equal(LayoutDirection.Horizontal, group.Direction);
        Assert.Equal(boxes.OrderBy(b => b.X).Select(b => scene.At(b, s).Id), group.Items.Select(i => i.ElementId!.Value));
        Assert.Equal(20 * s, group.Gap);
        Assert.Equal(CrossAlignment.Stretch, group.Cross);
        Assert.Equal(ConfidenceState.Confirmed, group.Confidence.State);
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Irregular_gaps_lower_the_confidence(int s)
    {
        Scene regular = Panel(s, Frame, new(40, 40, 200, 30), new(40, 90, 200, 30), new(40, 140, 200, 30));
        Scene irregular = Panel(s, Frame, new(40, 40, 200, 30), new(40, 80, 200, 30), new(40, 230, 200, 30));

        double a = regular.Layout.Of(regular.At(Frame, s).Id)!.Confidence.Score, b = irregular.Layout.Of(irregular.At(Frame, s).Id)!.Confidence.Score;

        Assert.True(b < a, $"irregular {b}, regular {a}");
        Assert.Equal(LayoutDirection.Vertical, irregular.Layout.Of(irregular.At(Frame, s).Id)!.Direction);
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void A_grid_of_two_columns_becomes_a_column_of_derived_rows(int s)
    {
        // A two-column form: two boxes per row, three rows, the right column's widths unequal (a label and its field per
        // row): aligned columns without repeated widths are no grid (T120), so the rows are derived.
        Box[] left = [new(40, 40, 160, 30), new(40, 90, 160, 30), new(40, 140, 160, 30)];
        Box[] right = [new(220, 40, 160, 30), new(220, 90, 120, 30), new(220, 140, 80, 30)];
        Scene scene = Panel(s, Frame, [.. left, .. right]);
        LayoutGroup column = scene.Layout.Of(scene.At(Frame, s).Id)!;

        Assert.Equal(LayoutDirection.Vertical, column.Direction);
        Assert.Equal(3, column.Items.Count);
        Assert.All(column.Items, i => Assert.Null(i.ElementId));
        for (int r = 0; r < 3; r++)
        {
            LayoutGroup row = scene.Layout[column.Items[r].GroupId!.Value];
            Assert.Null(row.ContainerId);
            Assert.Equal(column.Id, row.ParentGroupId);
            Assert.Equal(LayoutDirection.Horizontal, row.Direction);
            Assert.Equal([scene.At(left[r], s).Id, scene.At(right[r], s).Id], row.Items.Select(i => i.ElementId!.Value));
            Assert.Equal(row.Bounds, column.Items[r].Box);
            Assert.True(row.Id > column.Id);
        }
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Every_item_keeps_its_absolute_box(int s)
    {
        Scene scene = Panel(s, Frame, new(40, 40, 200, 30), new(40, 90, 300, 30), new(220, 140, 160, 30), new(40, 140, 160, 30));

        Assert.All(scene.Layout.Groups.SelectMany(g => g.Items).Where(i => i.ElementId is not null),
            i => Assert.Equal(scene.Vom[i.ElementId!.Value].Bounds, i.Box));
        Assert.All(scene.Layout.Groups, g => Assert.Equal(g.Items.Skip(1).Aggregate(g.Items[0].Box, (u, i) => u.Union(i.Box)), g.Bounds));
    }

    [Fact]
    public void One_child_is_a_vertical_stack_of_one()
    {
        Scene scene = Panel(1, Frame, new Box(40, 40, 200, 30));
        LayoutGroup group = scene.Layout.Of(scene.At(Frame, 1).Id)!;

        Assert.Equal(LayoutDirection.Vertical, group.Direction);
        Assert.Single(group.Items);
        Assert.Equal(0, group.Gap);
    }

    [Fact]
    public void Ids_are_layout_ids_in_container_order_and_inference_is_deterministic()
    {
        Box[] boxes = [new(40, 40, 160, 30), new(220, 40, 160, 30), new(40, 90, 160, 30), new(220, 90, 160, 30)];
        Scene first = Panel(1, Frame, boxes), second = Panel(1, Frame, boxes);

        Assert.All(first.Layout.Groups, g => Assert.Equal(IdStage.Lay, g.Id.Stage));
        Assert.Equal(first.Layout.Groups.Select(g => g.Id.Ordinal), Enumerable.Range(0, first.Layout.Groups.Count));
        Assert.Equal(first.Layout.Groups.Select(Describe), second.Layout.Groups.Select(Describe));
    }

    [Fact]
    public void Layout_reads_only_the_vom_and_the_spatial_graph()
    {
        // FR-081: layout never depends on a control type, so its only inputs are geometry and spatial relations.
        ParameterInfo[] inputs = typeof(LayoutInferrer).GetMethod(nameof(LayoutInferrer.Infer))!.GetParameters();

        Assert.Equal([typeof(Uxc.Vom.Vom), typeof(SpatialGraph)], inputs.Select(p => p.ParameterType));
    }

    [Fact]
    public void The_login_card_stacks_its_content_vertically()
    {
        Scene scene = Golden("synthetic/login-basic/mockup.png");
        VomElement card = scene.Vom.Elements.Single(e => e.Bounds.IoU(new Box(430, 150, 420, 480)) >= 0.9);
        LayoutGroup group = scene.Layout.Of(card.Id)!;

        Assert.Equal(LayoutDirection.Vertical, group.Direction);
        Assert.True(group.Items.Count == 7, string.Join("; ", group.Items.Select(i => $"{i.ElementId}{i.GroupId} {i.Box}")));
        // Each item an element, or (T120) a derived row of one placing an element off the leading edge (the right-aligned link).
        Assert.All(group.Items, i => Assert.True(i.ElementId is not null || (scene.Layout[i.GroupId!.Value] is { Items.Count: 1, Main: not CrossAlignment.Start })));
        Assert.Equal(CrossAlignment.Start, group.Cross);
        Assert.Equal(ConfidenceState.Confirmed, group.Confidence.State);
    }

    [Fact]
    public void The_desktop_panels_sit_side_by_side_and_the_profile_fields_form_rows()
    {
        Scene scene = Golden("synthetic/desktop-mixed/mockup.png");
        LayoutGroup page = scene.Layout.Of(scene.Vom.Root.Id)!;
        VomElement profile = scene.Vom.Elements.Single(e => e.Bounds.IoU(new Box(40, 104, 820, 560)) >= 0.9);
        LayoutGroup fields = scene.Layout.Of(profile.Id)!;

        Assert.Equal(LayoutDirection.Horizontal, page.Direction);
        Assert.Equal(2, page.Items.Count);
        Assert.Equal(LayoutDirection.Vertical, fields.Direction);
        LayoutGroup[] rows = [.. fields.Items.Where(i => i.GroupId is not null).Select(i => scene.Layout[i.GroupId!.Value])];
        Assert.Contains(rows, r => r.Items.Count == 2 && r.Bounds.Y == 197);
        Assert.Contains(rows, r => r.Items.Count == 2 && r.Bounds.Y == 217);
    }

    private static Scene Golden(string mockup) =>
        Run(new ImageIngestor().Ingest(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", mockup)).Matrix, 1);

    private static string Describe(LayoutGroup g) =>
        $"{g.Id} {g.ContainerId} {g.ParentGroupId} {g.Direction} {string.Join(",", g.Items.Select(i => $"{i.ElementId}{i.GroupId}{i.Box}"))} {g.Gap} {g.Padding} {g.Cross} {g.Confidence}";
}
