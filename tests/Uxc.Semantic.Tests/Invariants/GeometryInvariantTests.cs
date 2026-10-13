using Uxc.Core.Errors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Semantic.Invariants;
using Uxc.Semantic.Model;
using Uxc.Semantic.Tests.Builder;

namespace Uxc.Semantic.Tests.Invariants;

// GeometryInvariant (tasks.md T127; FR-087, FR-089, SC-010) on the login golden's model: the builder's model keeps every
// source box, and each way of losing one is reported (and is an internal error).
public sealed class GeometryInvariantTests
{
    private static SemanticPipeline.Run Login => SemanticPipeline.For("synthetic/login-basic/mockup.png", ocr: false);

    private static Uxc.Vom.Vom Vom => Login.Inputs.Context.Vom;

    [Fact]
    public void The_built_model_keeps_every_source_box()
    {
        SemanticUiModel model = Login.Model;

        Assert.Empty(GeometryInvariant.Problems(model, Vom));
        Assert.All(model.Controls, c => Assert.Equal(Vom[c.VomId].Bounds, c.SourceGeometry));
        Assert.All(model.Layout.SelectMany(n => n.SourceGeometry).Where(g => g.VomId is not null), g => Assert.Equal(Vom[g.VomId!.Value].Bounds, g.Box));
    }

    [Fact]
    public void A_control_without_its_box_or_with_another_box_is_reported()
    {
        SemanticUiModel model = Login.Model;
        SemanticControl first = model.Controls[0], second = model.Controls[1];
        SemanticUiModel broken = model with
        {
            Controls = [first with { SourceGeometry = null }, second with { SourceGeometry = new Box(0, 0, 1, 1) }, .. model.Controls.Skip(2)],
        };

        IReadOnlyList<string> problems = GeometryInvariant.Problems(broken, Vom);
        Assert.Contains($"{first.Id}: no sourceGeometry", problems);
        Assert.Contains(problems, p => p.StartsWith($"{second.Id}: sourceGeometry", StringComparison.Ordinal));
        GeometryInvariantException x = Assert.Throws<GeometryInvariantException>(() => GeometryInvariant.Assert(broken, Vom));
        Assert.Equal(ExitCode.InternalError, x.ExitCode);
    }

    [Fact]
    public void A_control_whose_vom_element_is_gone_and_a_bare_derived_container_are_reported()
    {
        SemanticUiModel model = Login.Model;
        SemanticControl first = model.Controls[0];
        SemanticContainer bare = new() { Id = new ElementId(IdStage.Sem, 99_999), Type = ContainerType.Row, Confidence = model.Page.Confidence };
        SemanticUiModel broken = model with
        {
            Controls = [first with { VomId = new ElementId(IdStage.Vom, 99_998) }, .. model.Controls.Skip(1)],
            Containers = [.. model.Containers, bare],
        };

        IReadOnlyList<string> problems = GeometryInvariant.Problems(broken, Vom);
        Assert.Contains($"{first.Id}: vom:99998 is not in the VOM", problems);
        Assert.Contains(problems, p => p.StartsWith("sem:99999: a container without a VOM element", StringComparison.Ordinal));
    }

    [Fact]
    public void A_layout_child_whose_box_drifted_is_reported()
    {
        SemanticUiModel model = Login.Model;
        LayoutNode node = model.Layout.First(n => n.SourceGeometry.Any(g => g.VomId is not null));
        ChildGeometry child = node.SourceGeometry.First(g => g.VomId is not null);
        LayoutNode drifted = node with { SourceGeometry = [.. node.SourceGeometry.Select(g => g == child ? g with { Box = new Box(g.Box.X + 1, g.Box.Y, g.Box.Width, g.Box.Height) } : g)] };

        Assert.Contains(GeometryInvariant.Problems(model with { Layout = [.. model.Layout.Select(n => n == node ? drifted : n)] }, Vom),
            p => p.StartsWith($"{node.Id}: child {child.Id}'s box", StringComparison.Ordinal));
    }
}
