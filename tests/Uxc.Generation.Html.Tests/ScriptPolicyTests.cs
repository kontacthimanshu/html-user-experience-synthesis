using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Semantic.Model;

namespace Uxc.Generation.Html.Tests;

// ScriptPolicy (tasks.md T137; FR-205–FR-207): the Bootstrap bundle only with --interactive and a modal, accordion or tabs.
public sealed class ScriptPolicyTests
{
    private static readonly Confidence Sure = new(0.9, ConfidenceState.Confirmed);

    private static SemanticContainer Container(int n, ContainerType type, params int[] children) => new()
    {
        Id = new ElementId(IdStage.Sem, n), VomId = new ElementId(IdStage.Vom, n), Type = type,
        ChildIds = [.. children.Select(c => new ElementId(IdStage.Sem, c))], Confidence = Sure,
    };

    private static SemanticUiModel Model(params ContainerType[] inner)
    {
        SemanticContainer page = Container(0, ContainerType.Page, [.. Enumerable.Range(1, inner.Length)]);
        return new()
        {
            Id = "model", MockupId = "sha256:" + new string('0', 64), Page = page,
            Containers = [page, .. inner.Select((t, i) => Container(i + 1, t))],
        };
    }

    [Theory]
    [InlineData(ContainerType.Modal)]
    [InlineData(ContainerType.Accordion)]
    [InlineData(ContainerType.Tabs)]
    public void A_component_with_bootstrap_behaviour_needs_the_bundle_when_interactive(ContainerType type)
    {
        SemanticUiModel model = Model(ContainerType.Form, type);
        Assert.True(ScriptPolicy.Needs(model));
        Assert.True(ScriptPolicy.IncludeBundle(interactive: true, model));
        Assert.False(ScriptPolicy.IncludeBundle(interactive: false, model));
    }

    [Theory]
    [InlineData(ContainerType.Form)]
    [InlineData(ContainerType.Dialog)]
    [InlineData(ContainerType.Navbar)]
    [InlineData(ContainerType.Table)]
    public void Other_containers_never_link_the_bundle(ContainerType type)
    {
        SemanticUiModel model = Model(type, ContainerType.Card);
        Assert.False(ScriptPolicy.Needs(model));
        Assert.False(ScriptPolicy.IncludeBundle(interactive: true, model));
    }
}
