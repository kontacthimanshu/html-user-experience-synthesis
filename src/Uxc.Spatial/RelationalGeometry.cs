using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Primitives.Boundaries;
using Uxc.Vom;

namespace Uxc.Spatial;

/// <summary>An edge along which elements can be aligned.</summary>
public enum AlignmentEdge
{
    /// <summary>Left edges.</summary>
    Left,

    /// <summary>Right edges.</summary>
    Right,

    /// <summary>Top edges.</summary>
    Top,

    /// <summary>Bottom edges.</summary>
    Bottom,
}

/// <summary>Spacing between an element's children: the median vertical gap between stacked children and the median horizontal gap between side-by-side ones.</summary>
public sealed record GapInfo(double? Row, double? Column);

/// <summary>An element's relational geometry (FR-088).</summary>
/// <param name="Id">The element.</param>
/// <param name="Padding">Insets from its content box (inside any border) to the union of its children; null without children.</param>
/// <param name="Margin">Distances to the nearest sibling on each side, or to the parent's content edge; zero for the root.</param>
/// <param name="Gap">Spacing between its children; null without children.</param>
/// <param name="AlignedWith">Per edge, the sibling group aligned on it (sorted ids, itself included), when larger than one.</param>
public sealed record ElementGeometry(ElementId Id, Sides? Padding, Sides Margin, GapInfo? Gap, IReadOnlyDictionary<AlignmentEdge, IReadOnlyList<ElementId>> AlignedWith);

/// <summary>The relational geometry of every element of a VOM.</summary>
public sealed class RelationalGeometry
{
    private readonly Dictionary<ElementId, ElementGeometry> _byId;

    internal RelationalGeometry(IReadOnlyList<ElementGeometry> elements)
    {
        Elements = elements;
        _byId = elements.ToDictionary(e => e.Id);
    }

    /// <summary>All elements, in id order.</summary>
    public IReadOnlyList<ElementGeometry> Elements { get; }

    /// <summary>The geometry of element <paramref name="id"/>.</summary>
    public ElementGeometry this[ElementId id] => _byId[id];
}

/// <summary>
/// Derives Gap, Padding, Margin and AlignedWith groups per element (FR-088; data-model §5; tasks.md T037). Absolute
/// geometry stays on the VOM (FR-087, FR-089); this adds the relations layout inference and CSS generation use.
/// </summary>
/// <remarks>
/// <para>
/// <b>Padding</b> is measured from the content box, the bounds less any border widths, to the union of the children.
/// <b>Margin</b> on each side is the distance to the nearest sibling on that side whose extent overlaps on the other
/// axis, or else to the parent's content edge.
/// <b>Gap</b> is the median distance between consecutive children stacked vertically (row) and side by side
/// (column).
/// </para>
/// <para>
/// <b>AlignedWith</b> groups are the connected components of the spatial graph's alignment edges among siblings. The
/// graph relates only near neighbours, so the components also join elements aligned through intermediate ones.
/// </para>
/// </remarks>
public sealed class RelationalGeometryBuilder
{
    /// <summary>Computes the relational geometry of <paramref name="vom"/> using <paramref name="graph"/>'s alignment edges.</summary>
    public RelationalGeometry Build(Uxc.Vom.Vom vom, SpatialGraph graph)
    {
        ArgumentNullException.ThrowIfNull(vom);
        ArgumentNullException.ThrowIfNull(graph);

        Dictionary<AlignmentEdge, Dictionary<ElementId, IReadOnlyList<ElementId>>> groups = new()
        {
            [AlignmentEdge.Left] = Components(vom, graph, RelationKind.AlignedLeftWith),
            [AlignmentEdge.Right] = Components(vom, graph, RelationKind.AlignedRightWith),
            [AlignmentEdge.Top] = Components(vom, graph, RelationKind.AlignedTopWith),
            [AlignmentEdge.Bottom] = Components(vom, graph, RelationKind.AlignedBottomWith),
        };

        List<ElementGeometry> result = [];
        foreach (VomElement e in vom.Elements)
        {
            VomElement[] children = [.. e.ChildIds.Select(id => vom[id])];
            Dictionary<AlignmentEdge, IReadOnlyList<ElementId>> aligned = [];
            foreach ((AlignmentEdge edge, Dictionary<ElementId, IReadOnlyList<ElementId>> byElement) in groups)
            {
                if (byElement.TryGetValue(e.Id, out IReadOnlyList<ElementId>? group) && group.Count > 1)
                {
                    aligned[edge] = group;
                }
            }

            result.Add(new ElementGeometry(e.Id, Padding(e, children), Margin(vom, e), Gap(children), aligned));
        }

        return new RelationalGeometry(result);
    }

    private static Box Content(VomElement e)
    {
        Sides w = e.Border?.Widths ?? new Sides(0, 0, 0, 0);
        return new Box(e.Bounds.X + (int)w.Left, e.Bounds.Y + (int)w.Top,
            Math.Max(0, e.Bounds.Width - (int)(w.Left + w.Right)), Math.Max(0, e.Bounds.Height - (int)(w.Top + w.Bottom)));
    }

    private static Sides? Padding(VomElement e, VomElement[] children)
    {
        if (children.Length == 0)
        {
            return null;
        }

        Box content = Content(e);
        Box union = children.Skip(1).Aggregate(children[0].Bounds, (acc, c) => acc.Union(c.Bounds));
        return new Sides(union.Y - content.Y, content.Right - union.Right, content.Bottom - union.Bottom, union.X - content.X);
    }

    private static Sides Margin(Uxc.Vom.Vom vom, VomElement e)
    {
        if (e.ParentId is not ElementId parentId)
        {
            return new Sides(0, 0, 0, 0);
        }

        Box b = e.Bounds, parent = Content(vom[parentId]);
        VomElement[] siblings = [.. e.SiblingIds.Select(id => vom[id])];
        bool OverlapX(Box o) => Math.Min(o.Right, b.Right) > Math.Max(o.X, b.X);
        bool OverlapY(Box o) => Math.Min(o.Bottom, b.Bottom) > Math.Max(o.Y, b.Y);

        double top = siblings.Select(s => s.Bounds).Where(o => OverlapX(o) && o.Bottom <= b.Y).Select(o => (double)(b.Y - o.Bottom)).DefaultIfEmpty(b.Y - parent.Y).Min();
        double bottom = siblings.Select(s => s.Bounds).Where(o => OverlapX(o) && o.Y >= b.Bottom).Select(o => (double)(o.Y - b.Bottom)).DefaultIfEmpty(parent.Bottom - b.Bottom).Min();
        double left = siblings.Select(s => s.Bounds).Where(o => OverlapY(o) && o.Right <= b.X).Select(o => (double)(b.X - o.Right)).DefaultIfEmpty(b.X - parent.X).Min();
        double right = siblings.Select(s => s.Bounds).Where(o => OverlapY(o) && o.X >= b.Right).Select(o => (double)(o.X - b.Right)).DefaultIfEmpty(parent.Right - b.Right).Min();
        return new Sides(top, right, bottom, left);
    }

    private static GapInfo? Gap(VomElement[] children)
    {
        if (children.Length == 0)
        {
            return null;
        }

        // Each child's nearest follower below (overlapping horizontally) and to the right (overlapping vertically).
        List<double> rows = [], columns = [];
        foreach (VomElement c in children)
        {
            Box b = c.Bounds;
            double? below = children.Where(o => o.Id != c.Id && o.Bounds.Y >= b.Bottom && Math.Min(o.Bounds.Right, b.Right) > Math.Max(o.Bounds.X, b.X))
                .Select(o => (double?)(o.Bounds.Y - b.Bottom)).Min();
            double? right = children.Where(o => o.Id != c.Id && o.Bounds.X >= b.Right && Math.Min(o.Bounds.Bottom, b.Bottom) > Math.Max(o.Bounds.Y, b.Y))
                .Select(o => (double?)(o.Bounds.X - b.Right)).Min();
            if (below is double r)
            {
                rows.Add(r);
            }

            if (right is double col)
            {
                columns.Add(col);
            }
        }

        return new GapInfo(Median(rows), Median(columns));
    }

    private static double? Median(List<double> values)
    {
        if (values.Count == 0)
        {
            return null;
        }

        values.Sort();
        return values.Count % 2 == 1 ? values[values.Count / 2] : (values[(values.Count / 2) - 1] + values[values.Count / 2]) / 2;
    }

    // Connected components of `kind` edges between siblings; each member maps to its sorted group.
    private static Dictionary<ElementId, IReadOnlyList<ElementId>> Components(Uxc.Vom.Vom vom, SpatialGraph graph, RelationKind kind)
    {
        Dictionary<ElementId, ElementId> parent = [];
        ElementId Find(ElementId x)
        {
            while (parent.TryGetValue(x, out ElementId p) && p != x)
            {
                ElementId grand = parent.TryGetValue(p, out ElementId g) ? g : p;
                parent[x] = grand;
                x = grand;
            }

            return x;
        }

        foreach (SpatialRelationship edge in graph.Edges.Where(e => e.Kind == kind))
        {
            if (vom[edge.From].ParentId != vom[edge.To].ParentId)
            {
                continue;   // groups are among siblings
            }

            parent.TryAdd(edge.From, edge.From);
            parent.TryAdd(edge.To, edge.To);
            ElementId a = Find(edge.From), b = Find(edge.To);
            if (a != b)
            {
                if (a.CompareTo(b) < 0)
                {
                    parent[b] = a;
                }
                else
                {
                    parent[a] = b;
                }
            }
        }

        Dictionary<ElementId, IReadOnlyList<ElementId>> result = [];
        foreach (IGrouping<ElementId, ElementId> group in parent.Keys.GroupBy(Find))
        {
            ElementId[] members = [.. group.Order()];
            foreach (ElementId m in members)
            {
                result[m] = members;
            }
        }

        return result;
    }
}
