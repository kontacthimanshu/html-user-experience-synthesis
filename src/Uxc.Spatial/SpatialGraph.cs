using Uxc.Core.Ids;

namespace Uxc.Spatial;

/// <summary>The relationship kinds of data-model §5 (FR-026).</summary>
public enum RelationKind
{
    /// <summary>The source is the target's parent.</summary>
    Contains,

    /// <summary>The source is the target's child.</summary>
    ContainedBy,

    /// <summary>The source lies above the target, with overlapping horizontal extents; measure = vertical gap.</summary>
    Above,

    /// <summary>The source lies below the target; measure = vertical gap.</summary>
    Below,

    /// <summary>The source lies left of the target, with overlapping vertical extents; measure = horizontal gap.</summary>
    LeftOf,

    /// <summary>The source lies right of the target; measure = horizontal gap.</summary>
    RightOf,

    /// <summary>Left edges within tolerance; measure = |Δx|.</summary>
    AlignedLeftWith,

    /// <summary>Right edges within tolerance.</summary>
    AlignedRightWith,

    /// <summary>Top edges within tolerance.</summary>
    AlignedTopWith,

    /// <summary>Bottom edges within tolerance.</summary>
    AlignedBottomWith,

    /// <summary>Centres coincide on both axes within tolerance (text in a button, a dot in a radio).</summary>
    CenteredWith,

    /// <summary>Widths within tolerance; measure = |Δw|.</summary>
    SameWidthAs,

    /// <summary>Heights within tolerance; measure = |Δh|.</summary>
    SameHeightAs,

    /// <summary>Bounds intersect and neither contains the other; measure = intersection area.</summary>
    Overlaps,

    /// <summary>Bounds are at most 1 px apart without overlapping; measure = gap.</summary>
    Touches,

    /// <summary>Bounds are closer than one local scale; measure = gap.</summary>
    Near,

    /// <summary>Same type, size, colours and radius within tolerance: a repeated structure; measure = similarity in [0, 1].</summary>
    RepeatedWith,
}

/// <summary>A directed relationship between two VOM elements.</summary>
/// <param name="From">The source element.</param>
/// <param name="To">The target element.</param>
/// <param name="Kind">The relationship.</param>
/// <param name="Measure">Gap in px, alignment delta in px, or similarity, by kind.</param>
/// <param name="Tolerance">The tolerance used, in px, relative to the local scale (FR-114).</param>
public sealed record SpatialRelationship(ElementId From, ElementId To, RelationKind Kind, double Measure, double Tolerance);

/// <summary>The spatial graph: ordered edges with lookup by source and by (source, kind, target).</summary>
public sealed class SpatialGraph
{
    private readonly Dictionary<ElementId, List<SpatialRelationship>> _from = [];
    private readonly Dictionary<(ElementId, RelationKind, ElementId), SpatialRelationship> _exact = [];

    internal SpatialGraph(IReadOnlyList<SpatialRelationship> edges, IReadOnlyDictionary<ElementId, double> localScale)
    {
        Edges = edges;
        LocalScale = localScale;
        foreach (SpatialRelationship e in edges)
        {
            if (!_from.TryGetValue(e.From, out List<SpatialRelationship>? list))
            {
                list = [];
                _from.Add(e.From, list);
            }

            list.Add(e);
            _exact[(e.From, e.Kind, e.To)] = e;
        }
    }

    /// <summary>All edges, ordered by (from, kind, to).</summary>
    public IReadOnlyList<SpatialRelationship> Edges { get; }

    /// <summary>Each element's local scale in px: text x-height, or the median height of it and its siblings.</summary>
    public IReadOnlyDictionary<ElementId, double> LocalScale { get; }

    /// <summary>The edges leaving <paramref name="from"/>, in order.</summary>
    public IReadOnlyList<SpatialRelationship> EdgesFrom(ElementId from) => _from.TryGetValue(from, out List<SpatialRelationship>? list) ? list : [];

    /// <summary>The edge (<paramref name="from"/>, <paramref name="kind"/>, <paramref name="to"/>), or <see langword="null"/>.</summary>
    public SpatialRelationship? Find(ElementId from, RelationKind kind, ElementId to) =>
        _exact.TryGetValue((from, kind, to), out SpatialRelationship? e) ? e : null;
}
