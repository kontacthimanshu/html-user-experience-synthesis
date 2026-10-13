using Uxc.Core.Ids;

namespace Uxc.Semantic.Model;

/// <summary>
/// The framework-neutral Semantic UI Model of one mock-up (data-model §9): controls, containers, layout, patterns,
/// text, accessibility relations, style references, design tokens and preserved unknown regions. It holds no HTML
/// tag names, CSS text or Bootstrap class names (FR-121, SC-008).
/// </summary>
public sealed record SemanticUiModel
{
    /// <summary>The model id.</summary>
    public required string Id { get; init; }

    /// <summary>The mock-up it describes (its input digest).</summary>
    public required string MockupId { get; init; }

    /// <summary>The root container, of type <see cref="ContainerType.Page"/>; also listed in <see cref="Containers"/>.</summary>
    public required SemanticContainer Page { get; init; }

    /// <summary>Controls, in id order.</summary>
    public IReadOnlyList<SemanticControl> Controls { get; init; } = [];

    /// <summary>Containers, in id order, the page included.</summary>
    public IReadOnlyList<SemanticContainer> Containers { get; init; } = [];

    /// <summary>Layout nodes, in id order.</summary>
    public IReadOnlyList<LayoutNode> Layout { get; init; } = [];

    /// <summary>Pattern groups.</summary>
    public IReadOnlyList<PatternGroup> Patterns { get; init; } = [];

    /// <summary>Text regions' content.</summary>
    public IReadOnlyList<TextContent> TextContent { get; init; } = [];

    /// <summary>The page title: the most prominent heading's text, else <c>Untitled</c> (tasks.md T136); null when not inferred.</summary>
    public string? Title { get; init; }

    /// <summary>Label links and accessibility properties.</summary>
    public AccessibilityInfo Accessibility { get; init; } = AccessibilityInfo.None;

    /// <summary>Style references.</summary>
    public IReadOnlyList<StyleRef> StyleRefs { get; init; } = [];

    /// <summary>Design tokens, when generated.</summary>
    public DesignTokenSet? DesignTokens { get; init; }

    /// <summary>Regions preserved without classification.</summary>
    public IReadOnlyList<UnknownRegion> UnknownRegions { get; init; } = [];

    /// <summary>Manual overrides applied.</summary>
    public IReadOnlyList<AppliedOverride> OverridesApplied { get; init; } = [];

    /// <summary>
    /// Every structural problem: ids in the wrong stage or repeated, references that do not resolve, a page that is not
    /// the <see cref="ContainerType.Page"/> root, and layout-derived containers without a layout node and geometry.
    /// Empty when the model is consistent.
    /// </summary>
    public IReadOnlyList<string> Problems()
    {
        List<string> problems = [];
        HashSet<ElementId> semantic = [];
        foreach (ElementId id in Controls.Select(c => c.Id).Concat(Containers.Select(c => c.Id)))
        {
            if (id.Stage != IdStage.Sem)
            {
                problems.Add($"{id}: semantic ids must be sem:");
            }

            if (!semantic.Add(id))
            {
                problems.Add($"{id}: duplicate semantic id");
            }
        }

        HashSet<ElementId> layout = [];
        foreach (LayoutNode node in Layout)
        {
            if (node.Id.Stage != IdStage.Lay)
            {
                problems.Add($"{node.Id}: layout ids must be lay:");
            }

            if (!layout.Add(node.Id))
            {
                problems.Add($"{node.Id}: duplicate layout id");
            }
        }

        void Resolves(ElementId owner, string field, ElementId? target, HashSet<ElementId> pool)
        {
            if (target is ElementId t && !pool.Contains(t))
            {
                problems.Add($"{owner}.{field}: {t} does not resolve");
            }
        }

        if (Page.Type != ContainerType.Page)
        {
            problems.Add($"{Page.Id}: the page must be of type Page, not {Page.Type}");
        }

        if (!Containers.Any(c => c.Id == Page.Id))
        {
            problems.Add($"{Page.Id}: the page must be listed among the containers");
        }

        foreach (SemanticControl c in Controls)
        {
            Resolves(c.Id, "labelFor", c.LabelFor, semantic);
            foreach (ElementId r in c.Relations.All())
            {
                Resolves(c.Id, "relations", r, semantic);
            }
        }

        foreach (SemanticContainer c in Containers)
        {
            foreach (ElementId child in c.ChildIds)
            {
                Resolves(c.Id, "childIds", child, semantic);
            }

            Resolves(c.Id, "title", c.Title, semantic);
            Resolves(c.Id, "layoutNodeId", c.LayoutNodeId, layout);
            if (SemanticTypeFacts.LayoutDerived.Contains(c.Type) && (c.LayoutNodeId is null || c.SourceGeometry is null))
            {
                problems.Add($"{c.Id}: a {c.Type} exists only as a layout projection and needs layoutNodeId and sourceGeometry");
            }
        }

        foreach (LayoutNode node in Layout)
        {
            Resolves(node.Id, "containerId", node.ContainerId, semantic);
        }

        foreach (LabelLink link in Accessibility.LabelLinks)
        {
            Resolves(link.LabelId, "labelLink.label", link.LabelId, semantic);
            Resolves(link.LabelId, "labelLink.control", link.ControlId, semantic);
        }

        return problems;
    }
}
