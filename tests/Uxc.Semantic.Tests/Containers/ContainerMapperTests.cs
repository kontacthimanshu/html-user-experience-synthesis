using Uxc.Containers.Model;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Semantic.Containers;
using Uxc.Semantic.Model;

namespace Uxc.Semantic.Tests.Containers;

// ContainerMapper.StateOf (tasks.md T116): an item state names its item by VOM id, and the semantic state names the same
// ordinal's semantic element; an accordion is open with its open body as the active item.
public sealed class ContainerMapperTests
{
    private static ContainerNode Node(string type, params (string State, string Value)[] states) =>
        new(new ElementId(IdStage.Ctr, 1), new ElementId(IdStage.Vom, 7), type, null, new Confidence(0.9, ConfidenceState.Confirmed), [],
            states.ToDictionary(s => s.State, s => s.Value), Inferred: false);

    [Fact]
    public void The_active_item_is_the_semantic_element_of_the_named_vom_element()
    {
        Assert.Equal(new ElementId(IdStage.Sem, 12), ContainerMapper.StateOf(Node("Tabs", ("activeItem", "vom:00012"))).ActiveItem);
        Assert.Equal(new ElementId(IdStage.Sem, 3), ContainerMapper.StateOf(Node("Navbar", ("currentItem", "vom:00003"))).ActiveItem);
        Assert.Null(ContainerMapper.StateOf(Node("Navbar")).ActiveItem);
        Assert.Null(ContainerMapper.StateOf(Node("Tabs", ("activeItem", "true"))).ActiveItem);   // a declared value names no item
    }

    [Fact]
    public void An_accordion_is_open_with_its_open_body_or_collapsed()
    {
        ContainerState open = ContainerMapper.StateOf(Node("Accordion", ("openItem", "vom:00020")));
        ContainerState closed = ContainerMapper.StateOf(Node("Accordion"));

        Assert.True(open.Open);
        Assert.Equal(new ElementId(IdStage.Sem, 20), open.ActiveItem);
        Assert.False(closed.Open);
        Assert.Null(closed.ActiveItem);
    }
}
