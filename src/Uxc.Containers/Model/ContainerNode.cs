using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Grammar.Features;
using Uxc.Grammar.Scoring;

namespace Uxc.Containers.Model;

/// <summary>
/// One node of the framework-neutral container hierarchy (data-model §8, <c>ContainerNode</c>; tasks.md T114), owned by
/// <c>Uxc.Containers</c>: the VOM element it stands for, its container type, the candidate and confidence that decided it,
/// the container nodes nested in it, and its visually grounded state. <c>Uxc.Semantic</c> maps each node 1:1 to a
/// <c>SemanticContainer</c>; downstream analysis (<c>Uxc.Layout</c>) consumes nodes, never semantic types.
/// </summary>
/// <param name="Id">The node id (<c>ctr:</c>), in the order of the VOM elements they stand for.</param>
/// <param name="VomId">The VOM element: a drawn container, an inferred group (T114), or the page.</param>
/// <param name="Type">
/// The container type: the winning container rule's target (<c>Card</c>, <c>FormGroup</c>, <c>Table</c>, …), <c>Page</c> for the
/// root, or <c>Unknown</c> for a structural group no container rule confirmed (an Unknown Container, FR-074).
/// </param>
/// <param name="Candidate">The container candidate that decided the type, if any.</param>
/// <param name="Confidence">How sure the type is.</param>
/// <param name="ChildIds">The container nodes directly below this one in the VOM, in node id order.</param>
/// <param name="State">
/// The winning rule's states that hold, by name (FR-102): <c>activeItem</c>, <c>openItem</c>, <c>currentItem</c>, each valued
/// with the <c>vom:</c> id of the item it names (the active tab, the open body, the current crumb), else the declared value.
/// </param>
/// <param name="Inferred">True when the VOM element is a group the inferrer inserted (it has no pixels of its own).</param>
public sealed record ContainerNode(
    ElementId Id, ElementId VomId, string Type, SemanticCandidate? Candidate, Confidence Confidence, IReadOnlyList<ElementId> ChildIds,
    IReadOnlyDictionary<string, string> State, bool Inferred);

/// <summary>
/// The evidence for one proposed structural group (tasks.md T114): its box, how it was proposed, the best container reading
/// and what became of it (inserted as an inferred group, or kept as evidence only).
/// </summary>
/// <param name="Bounds">The proposed box.</param>
/// <param name="Generator">What proposed it (pair, form, row, stack, text grid, box grid).</param>
/// <param name="CandidateType">The best container reading's type, or null when no container rule applied.</param>
/// <param name="Score">The best reading's score.</param>
/// <param name="VomId">The inserted group, when it was kept.</param>
/// <param name="Outcome">Why it was kept or not.</param>
public sealed record GroupEvidence(Box Bounds, string Generator, string? CandidateType, double Score, ElementId? VomId, string Outcome);

/// <summary>The result of container inference: the context with the inserted groups, the hierarchy and the scoring.</summary>
/// <param name="Context">The inference context over the VOM with the inserted groups, graph and geometry rebuilt.</param>
/// <param name="Scoring">The candidate scoring of every element of that context with the whole rule set.</param>
/// <param name="Nodes">The container nodes, in id order; the first is the page.</param>
/// <param name="Groups">The evidence for every proposed group, in proposal order.</param>
public sealed record ContainerHierarchy(InferenceContext Context, CandidateScoring Scoring, IReadOnlyList<ContainerNode> Nodes, IReadOnlyList<GroupEvidence> Groups)
{
    private readonly Dictionary<ElementId, ContainerNode> _byVom = Nodes.ToDictionary(n => n.VomId);

    /// <summary>The node standing for VOM element <paramref name="vomId"/>, if any.</summary>
    public ContainerNode? NodeOf(ElementId vomId) => _byVom.GetValueOrDefault(vomId);
}
