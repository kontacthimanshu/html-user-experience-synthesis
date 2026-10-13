using Uxc.Containers.Model;
using Uxc.Core.Ids;
using Uxc.Semantic.Model;

namespace Uxc.Semantic.Containers;

/// <summary>
/// Maps the container hierarchy (<see cref="ContainerNode"/>, owned by <c>Uxc.Containers</c>) onto the Semantic UI Model
/// (tasks.md T114; data-model §8): each node becomes the <see cref="SemanticContainer"/> of its VOM element, keeping its
/// type, confidence, state and node id. Containers stay below the semantic layer: this is the only place the two meet.
/// </summary>
public static class ContainerMapper
{
    /// <summary>
    /// The semantic container type of <paramref name="node"/>: its type when it names a <see cref="ContainerType"/> (Page,
    /// Card, FormGroup, Table, …), <see cref="ContainerType.Unknown"/> for an Unknown Container, or null when the type is not
    /// a container type of the model (a breadcrumb, pagination, alert or tooltip-like element is a control there).
    /// </summary>
    public static ContainerType? TypeOf(ContainerNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return Enum.TryParse(node.Type, ignoreCase: false, out ContainerType type) ? type : null;
    }

    /// <summary>
    /// The visually grounded state of <paramref name="node"/> (FR-102): the active item (a tab, a navigation entry, an
    /// accordion's open body) by its semantic id (the semantic element of a VOM element has its ordinal, data-model §8); an
    /// accordion is <c>Open</c> when an item is open and not when all are collapsed.
    /// </summary>
    public static ContainerState StateOf(ContainerNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        ElementId? Item(string state) => node.State.TryGetValue(state, out string? v) && ElementId.TryParse(v, out ElementId vom) && vom.Stage == IdStage.Vom
            ? new ElementId(IdStage.Sem, vom.Ordinal) : null;
        if (node.Type == nameof(ContainerType.Accordion))
        {
            return new ContainerState { Open = node.State.ContainsKey("openItem"), ActiveItem = Item("openItem") };
        }

        return (Item("activeItem") ?? Item("currentItem")) is ElementId active ? new ContainerState { ActiveItem = active } : ContainerState.None;
    }
}
