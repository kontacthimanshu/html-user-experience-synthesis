using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Semantic.Layout;
using Uxc.Semantic.Model;

namespace Uxc.Semantic.Tests.Layout;

// LayoutContainerMapper (tasks.md T122; FR-074): a grid's rows and track cells become Row and Column containers, a flow's
// items one FlexGroup, each recording its lay: node and source geometry; the parent lists them in place of the items, keeps
// its other children, and nothing else changes.
public sealed class LayoutContainerMapperTests
{
    private static readonly Confidence Sure = new(0.9, ConfidenceState.Confirmed);

    private static ElementId Sem(int n) => new(IdStage.Sem, n);

    private static SemanticContainer Container(int n, params int[] children) => new()
    {
        Id = Sem(n), VomId = new ElementId(IdStage.Vom, n), Type = ContainerType.Unknown, ChildIds = [.. children.Select(Sem)], Confidence = Sure,
    };

    private static LayoutNode Node(LayoutKind kind, int container, GridSpec? grid, params (int Id, Box Box)[] items) => new()
    {
        Id = new ElementId(IdStage.Lay, 7), ContainerId = Sem(container), Kind = kind, Grid = grid,
        OrderedChildren = [.. items.Select(i => Sem(i.Id))], SourceGeometry = [.. items.Select(i => new ChildGeometry(Sem(i.Id), i.Box))], Confidence = Sure,
    };

    private static Func<ElementId> Ids(int from) => () => Sem(from++);

    [Fact]
    public void A_grid_becomes_rows_of_columns_each_wrapping_its_cell()
    {
        // A 2 x 2 grid of cells 2, 3 / 4, 5 in container 1, which also holds an overlay 6.
        LayoutNode grid = Node(LayoutKind.Grid, 1, new GridSpec(2, 2, [100, 100]),
            (2, new Box(0, 0, 100, 40)), (3, new Box(120, 0, 100, 40)), (4, new Box(0, 60, 100, 40)), (5, new Box(120, 60, 100, 40)));
        List<SemanticContainer> result = LayoutContainerMapper.Materialise([Container(0, 1), Container(1, 2, 3, 4, 5, 6)], [grid], Ids(100));
        Dictionary<ElementId, SemanticContainer> byId = result.ToDictionary(c => c.Id);

        SemanticContainer parent = byId[Sem(1)];
        Assert.Equal(3, parent.ChildIds.Count);
        Assert.Equal(Sem(6), parent.ChildIds[^1]);   // the other child is kept, after the rows
        SemanticContainer[] rows = [.. parent.ChildIds.Take(2).Select(id => byId[id])];
        Assert.All(rows, r => Assert.Equal(ContainerType.Row, r.Type));
        Assert.Equal(new Box(0, 60, 220, 40), rows[1].SourceGeometry);
        SemanticContainer[] columns = [.. rows.SelectMany(r => r.ChildIds).Select(id => byId[id])];
        Assert.All(columns, c => Assert.Equal(ContainerType.Column, c.Type));
        Assert.Equal([Sem(2), Sem(3), Sem(4), Sem(5)], columns.Select(c => Assert.Single(c.ChildIds)));
        Assert.Equal(new Box(120, 0, 100, 40), columns[1].SourceGeometry);
        Assert.All([.. rows, .. columns], c => Assert.Equal((grid.Id, (ElementId?)null), (c.LayoutNodeId!.Value, c.VomId)));
    }

    [Fact]
    public void A_flow_becomes_one_flex_group_of_its_items()
    {
        LayoutNode flow = Node(LayoutKind.Flow, 1, null, (2, new Box(0, 0, 80, 30)), (3, new Box(92, 0, 120, 30)), (4, new Box(0, 42, 60, 30)));
        List<SemanticContainer> result = LayoutContainerMapper.Materialise([Container(0, 1), Container(1, 2, 3, 4)], [flow], Ids(100));
        Dictionary<ElementId, SemanticContainer> byId = result.ToDictionary(c => c.Id);

        SemanticContainer flex = byId[Assert.Single(byId[Sem(1)].ChildIds)];
        Assert.Equal(ContainerType.FlexGroup, flex.Type);
        Assert.Equal([Sem(2), Sem(3), Sem(4)], flex.ChildIds);
        Assert.Equal(new Box(0, 0, 212, 72), flex.SourceGeometry);
        Assert.Equal(flow.Id, flex.LayoutNodeId);
    }

    [Fact]
    public void Rows_stacks_and_overlays_add_nothing()
    {
        SemanticContainer[] containers = [Container(0, 1), Container(1, 2, 3)];
        LayoutNode row = Node(LayoutKind.Horizontal, 1, null, (2, new Box(0, 0, 50, 20)), (3, new Box(60, 0, 50, 20)));

        Assert.Equal(containers, LayoutContainerMapper.Materialise(containers, [row, row with { Kind = LayoutKind.Vertical }, row with { Kind = LayoutKind.AbsoluteOverlay }], Ids(100)));
    }
}
