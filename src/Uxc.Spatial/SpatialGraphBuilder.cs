using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Vom;

namespace Uxc.Spatial;

/// <summary>
/// Builds the spatial graph over a VOM (data-model §5; FR-026, FR-114; tasks.md T036).
/// </summary>
/// <remarks>
/// <para>
/// <b>Pairs.</b> Edges are materialised only between parent and child, between siblings (each element's
/// <see cref="NearestNeighbours"/> nearest siblings), and between each element and its <see cref="NearestNeighbours"/>
/// nearest elements overall, so the graph stays O(n). Ancestor–descendant pairs other than parent–child get no edge:
/// the tree already says one encloses the other.
/// </para>
/// <para>
/// <b>Scale-relative tolerance.</b> An element's local scale is its text x-height when it is text, otherwise the
/// median height of it and its siblings. A pair uses the smaller of its two scales, and its tolerance is
/// max(scale factor, <see cref="ToleranceFactor"/> × scale) px, so alignment is judged as strictly for small text
/// as for large boxes, and identically at 1× and 2×.
/// </para>
/// <para>
/// <b>Kinds.</b> Parent–child pairs get <c>Contains</c>/<c>ContainedBy</c>, and <c>CenteredWith</c> when concentric.
/// Other pairs get <c>Above</c>/<c>Below</c> (with overlapping horizontal extents) or <c>LeftOf</c>/<c>RightOf</c>
/// (with overlapping vertical extents), the four alignments, <c>CenteredWith</c>, <c>SameWidthAs</c>,
/// <c>SameHeightAs</c>, <c>Overlaps</c>, <c>Touches</c> (≤ 1 px apart), <c>Near</c> (closer than one local scale),
/// and <c>RepeatedWith</c> (same type and size, colours within ΔE00 2, radius within tolerance). Repetition is
/// checked across all same-type siblings, not only near ones, since it describes a whole group (FR-099). Symmetric
/// kinds are emitted in both directions. Edges are ordered by (from, kind, to).
/// </para>
/// </remarks>
public sealed class SpatialGraphBuilder
{
    /// <summary>How many nearest siblings and nearest elements each element is related to.</summary>
    public const int NearestNeighbours = 8;

    /// <summary>The tolerance as a share of the local scale.</summary>
    public const double ToleranceFactor = 0.2;

    /// <summary>The colour tolerance (ΔE00) for repetition.</summary>
    public const double ColourTolerance = 2.0;

    /// <summary>Builds the graph for <paramref name="vom"/>.</summary>
    public SpatialGraph Build(Uxc.Vom.Vom vom)
    {
        ArgumentNullException.ThrowIfNull(vom);

        IReadOnlyList<VomElement> elements = vom.Elements;
        Dictionary<ElementId, double> scale = [];
        foreach (VomElement e in elements)
        {
            scale[e.Id] = e.Text is { XHeight: > 0 } text ? text.XHeight : MedianSiblingHeight(vom, e);
        }

        // Candidate pairs, unordered, keyed by (lower id, higher id).
        SortedSet<(ElementId A, ElementId B)> pairs = [];
        void Pair(ElementId a, ElementId b)
        {
            if (a != b)
            {
                pairs.Add(a.CompareTo(b) < 0 ? (a, b) : (b, a));
            }
        }

        foreach (VomElement e in elements)
        {
            foreach (ElementId child in e.ChildIds)
            {
                Pair(e.Id, child);
            }

            foreach (VomElement s in Nearest(e, e.SiblingIds.Select(id => vom[id])))
            {
                Pair(e.Id, s.Id);
            }

            foreach (VomElement other in Nearest(e, elements.Where(o => o.Id != e.Id && !vom.IsDescendantOf(o.Id, e.Id) && !vom.IsDescendantOf(e.Id, o.Id))))
            {
                Pair(e.Id, other.Id);
            }
        }

        List<SpatialRelationship> edges = [];
        foreach ((ElementId ida, ElementId idb) in pairs)
        {
            VomElement a = vom[ida], b = vom[idb];
            double tolerance = Math.Max(vom.ScaleFactor, ToleranceFactor * Math.Min(scale[ida], scale[idb]));
            if (b.ParentId == a.Id || a.ParentId == b.Id)
            {
                (VomElement parent, VomElement child) = b.ParentId == a.Id ? (a, b) : (b, a);
                edges.Add(new(parent.Id, child.Id, RelationKind.Contains, 0, tolerance));
                edges.Add(new(child.Id, parent.Id, RelationKind.ContainedBy, 0, tolerance));
                AddCentred(edges, a, b, tolerance);
                continue;
            }

            if (vom.IsDescendantOf(ida, idb) || vom.IsDescendantOf(idb, ida))
            {
                continue;
            }

            Relate(edges, a, b, tolerance, Math.Min(scale[ida], scale[idb]));
        }

        // Repetition is a property of a whole sibling group (FR-099), so it is checked across all same-type siblings,
        // not only between near neighbours: the first and last of three identical inputs repeat each other too.
        foreach (VomElement parent in elements)
        {
            foreach (IGrouping<Uxc.Primitives.Shapes.PrimitiveType, VomElement> group in parent.ChildIds.Select(id => vom[id]).GroupBy(c => c.PrimitiveType))
            {
                VomElement[] members = [.. group.OrderBy(c => c.Id)];
                for (int i = 0; i < members.Length; i++)
                {
                    for (int j = i + 1; j < members.Length; j++)
                    {
                        double tolerance = Math.Max(vom.ScaleFactor, ToleranceFactor * Math.Min(scale[members[i].Id], scale[members[j].Id]));
                        AddRepeated(edges, members[i], members[j], tolerance);
                    }
                }
            }
        }

        edges.Sort((x, y) => x.From != y.From ? x.From.CompareTo(y.From) : x.Kind != y.Kind ? x.Kind.CompareTo(y.Kind) : x.To.CompareTo(y.To));
        return new SpatialGraph(edges, scale);
    }

    private static double MedianSiblingHeight(Uxc.Vom.Vom vom, VomElement e)
    {
        double[] heights = [.. e.SiblingIds.Select(id => (double)vom[id].Bounds.Height).Append(e.Bounds.Height).Order()];
        return heights.Length % 2 == 1 ? heights[heights.Length / 2] : (heights[(heights.Length / 2) - 1] + heights[heights.Length / 2]) / 2;
    }

    // The k elements of `pool` with the smallest gap to e (ties by id).
    private static IEnumerable<VomElement> Nearest(VomElement e, IEnumerable<VomElement> pool) =>
        pool.OrderBy(o => Gap(e.Bounds, o.Bounds)).ThenBy(o => o.Id).Take(NearestNeighbours);

    // Euclidean distance between two boxes (0 when they touch or overlap).
    private static double Gap(Box a, Box b)
    {
        int dx = Math.Max(0, Math.Max(b.X - a.Right, a.X - b.Right));
        int dy = Math.Max(0, Math.Max(b.Y - a.Bottom, a.Y - b.Bottom));
        return Math.Sqrt((dx * (double)dx) + (dy * (double)dy));
    }

    private static void Both(List<SpatialRelationship> edges, VomElement a, VomElement b, RelationKind kind, double measure, double tolerance)
    {
        edges.Add(new(a.Id, b.Id, kind, measure, tolerance));
        edges.Add(new(b.Id, a.Id, kind, measure, tolerance));
    }

    private static void AddCentred(List<SpatialRelationship> edges, VomElement a, VomElement b, double tolerance)
    {
        double dx = Math.Abs((a.Bounds.X + (a.Bounds.Width / 2.0)) - (b.Bounds.X + (b.Bounds.Width / 2.0)));
        double dy = Math.Abs((a.Bounds.Y + (a.Bounds.Height / 2.0)) - (b.Bounds.Y + (b.Bounds.Height / 2.0)));
        if (dx <= tolerance && dy <= tolerance)
        {
            Both(edges, a, b, RelationKind.CenteredWith, Math.Max(dx, dy), tolerance);
        }
    }

    private static void Relate(List<SpatialRelationship> edges, VomElement a, VomElement b, double tolerance, double localScale)
    {
        Box x = a.Bounds, y = b.Bounds;
        bool horizontalOverlap = Math.Min(x.Right, y.Right) > Math.Max(x.X, y.X);
        bool verticalOverlap = Math.Min(x.Bottom, y.Bottom) > Math.Max(x.Y, y.Y);

        // Above / Below and LeftOf / RightOf.
        if (horizontalOverlap && !verticalOverlap)
        {
            (VomElement top, VomElement bottom) = x.Bottom <= y.Y ? (a, b) : (b, a);
            double gap = bottom.Bounds.Y - top.Bounds.Bottom;
            edges.Add(new(top.Id, bottom.Id, RelationKind.Above, gap, tolerance));
            edges.Add(new(bottom.Id, top.Id, RelationKind.Below, gap, tolerance));
        }

        if (verticalOverlap && !horizontalOverlap)
        {
            (VomElement left, VomElement right) = x.Right <= y.X ? (a, b) : (b, a);
            double gap = right.Bounds.X - left.Bounds.Right;
            edges.Add(new(left.Id, right.Id, RelationKind.LeftOf, gap, tolerance));
            edges.Add(new(right.Id, left.Id, RelationKind.RightOf, gap, tolerance));
        }

        // Alignments, centring and sizes.
        void Aligned(RelationKind kind, int delta)
        {
            if (Math.Abs(delta) <= tolerance)
            {
                Both(edges, a, b, kind, Math.Abs(delta), tolerance);
            }
        }

        Aligned(RelationKind.AlignedLeftWith, x.X - y.X);
        Aligned(RelationKind.AlignedRightWith, x.Right - y.Right);
        Aligned(RelationKind.AlignedTopWith, x.Y - y.Y);
        Aligned(RelationKind.AlignedBottomWith, x.Bottom - y.Bottom);
        AddCentred(edges, a, b, tolerance);
        Aligned(RelationKind.SameWidthAs, x.Width - y.Width);
        Aligned(RelationKind.SameHeightAs, x.Height - y.Height);

        // Overlap, touching, nearness.
        if (x.Intersect(y) is Box overlap && overlap.Area > 0)
        {
            Both(edges, a, b, RelationKind.Overlaps, overlap.Area, tolerance);
        }
        else
        {
            double gap = Gap(x, y);
            if (gap <= 1)
            {
                Both(edges, a, b, RelationKind.Touches, gap, tolerance);
            }
            else if (gap < localScale)
            {
                Both(edges, a, b, RelationKind.Near, Math.Round(gap, 4), tolerance);
            }
        }

    }

    private static void AddRepeated(List<SpatialRelationship> edges, VomElement a, VomElement b, double tolerance)
    {
        Box x = a.Bounds, y = b.Bounds;
        if (a.PrimitiveType == b.PrimitiveType
            && Math.Abs(x.Width - y.Width) <= tolerance && Math.Abs(x.Height - y.Height) <= tolerance
            && SameColour(a.Fill, b.Fill) && SameColour(a.Border?.Color, b.Border?.Color)
            && a.Radius.All.Zip(b.Radius.All).All(r => Math.Abs(r.First - r.Second) <= tolerance))
        {
            double similarity = 1 - ((Math.Abs(x.Width - y.Width) + Math.Abs(x.Height - y.Height)) / (2.0 * Math.Max(1, Math.Max(x.Width, x.Height))));
            Both(edges, a, b, RelationKind.RepeatedWith, Math.Round(similarity, 4), tolerance);
        }
    }

    private static bool SameColour(Color? a, Color? b) =>
        a is null ? b is null : b is not null && DeltaE.Ciede2000(a.Value, b.Value) <= ColourTolerance;
}
