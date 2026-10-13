using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Generation.Html;
using Uxc.Semantic.Model;

namespace Uxc.Generation.Bootstrap.Tests;

/// <summary>
/// A layout node's own responsive hints in <see cref="BootstrapMapper"/> (tasks.md T197; US14 scenario 4): a horizontal row's columns
/// stack below the node's breakpoint (a reviewer's responsive override, in px) and take its spans when it has one per child;
/// without hints, the configured policy decides, as before.
/// </summary>
public sealed class ResponsiveHintsMappingTests
{
    private static readonly Confidence Sure = new(0.9, ConfidenceState.Confirmed);

    private static ElementId Sem(int n) => new(IdStage.Sem, n);

    private static string Map(ResponsiveHints hints)
    {
        SemanticControl a = new() { Id = Sem(2), VomId = new ElementId(IdStage.Vom, 2), Type = ControlType.Label, Text = "Name", TextRecognized = true, Confidence = Sure };
        SemanticControl b = new() { Id = Sem(3), VomId = new ElementId(IdStage.Vom, 3), Type = ControlType.TextInput, Confidence = Sure };
        SemanticContainer row = new() { Id = Sem(1), VomId = new ElementId(IdStage.Vom, 1), Type = ContainerType.FormGroup, ChildIds = [Sem(2), Sem(3)], Confidence = Sure };
        SemanticContainer page = new() { Id = Sem(0), VomId = new ElementId(IdStage.Vom, 0), Type = ContainerType.Page, ChildIds = [Sem(1)], Confidence = Sure };
        LayoutNode node = new()
        {
            Id = new ElementId(IdStage.Lay, 1), ContainerId = Sem(1), Kind = LayoutKind.Horizontal, OrderedChildren = [Sem(2), Sem(3)],
            SourceGeometry = [new ChildGeometry(Sem(2), new Box(0, 0, 100, 20)), new ChildGeometry(Sem(3), new Box(110, 0, 300, 40))],
            ResponsiveHints = hints, Confidence = Sure,
        };
        SemanticUiModel model = new() { Id = "m", MockupId = "sha256:" + new string('0', 64), Page = page, Controls = [a, b], Containers = [page, row], Layout = [node] };
        return string.Concat(new BootstrapMapper().Map(model).Body.Select(HtmlEmitter.Fragment));
    }

    [Fact]
    public void Without_hints_the_configured_breakpoint_applies() =>
        Assert.Contains("col-12 col-md-", Map(ResponsiveHints.None), StringComparison.Ordinal);

    [Fact]
    public void A_nodes_own_breakpoint_and_spans_apply()
    {
        string html = Map(new ResponsiveHints { StackBelow = 992, Spans = [new ResponsiveSpan(992, 4), new ResponsiveSpan(992, 8)] });
        Assert.Contains("class=\"col-12 col-lg-4\"", html, StringComparison.Ordinal);
        Assert.Contains("class=\"col-12 col-lg-8\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("col-md-", html, StringComparison.Ordinal);
    }
}
