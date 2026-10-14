using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Primitives;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Segmentation;
using Uxc.Primitives.Shapes;

namespace Uxc.Vom;

/// <summary>What the builder keeps to place inferred elements later: silhouettes and pixel ownership.</summary>
internal sealed class VomContext
{
    public required RegionMap Regions { get; init; }

    public required Dictionary<ElementId, ElementId> ElementOfRegion { get; init; }

    public required Dictionary<ElementId, Dictionary<int, (int Min, int Max)>> Silhouettes { get; init; }

    public required List<VomElement> Nodes { get; init; }
}

/// <summary>
/// Builds the VOM from the primitive stage (data-model §4; tasks.md T035).
/// </summary>
/// <remarks>
/// <para>
/// <b>Containment.</b> An element's parent is the smallest other element that encloses it, in two senses. Its
/// bounds contain the child's bounds. Its silhouette (per row, the span of its pixels, so holes and the inside of a
/// ring count) covers the child on every row: a dot in a circle's bounding-box corner, outside the circle, belongs
/// to the page. Elements are ranked by (area, id) and a parent must rank above its child, so the tree has no
/// cycles. Children and siblings are ordered by (y, x).
/// </para>
/// <para>
/// <b>Overlaps and z-order.</b> Two elements overlap when their bounds intersect and neither is an ancestor of the
/// other. The z-order is the paint order of a depth-first walk, so children paint above their parent; several roots (a page
/// split into bands by full-width rules) are ordered as siblings are. Among
/// overlapping siblings, the one that owns more pixels of the intersection (itself or its descendants) paints
/// later; on a tie, an element with a drop shadow paints later (it floats); otherwise (y, x) order holds.
/// </para>
/// <para>
/// <b>Ids.</b> Elements keep their primitives' <c>vom:</c> ids; <see cref="AddInferred"/> gives a latent element
/// the next free ordinal and rebuilds the relations, re-parenting what it encloses.
/// </para>
/// </remarks>
public sealed class VomBuilder
{
    /// <summary>Pixels a child may stick out of a parent's silhouette on a row (anti-aliasing).</summary>
    public const int SilhouetteSlack = 1;

    /// <summary>The largest share of an element's area a geometric child may cover and still be a foreground mark.</summary>
    public const double MarkAreaShare = 0.25;

    /// <summary>Builds the VOM from <paramref name="detection"/>.</summary>
    public Vom Build(PrimitiveDetection detection, double scaleFactor)
    {
        ArgumentNullException.ThrowIfNull(detection);

        Dictionary<ElementId, Region> regionById = detection.Regions.Regions.ToDictionary(r => r.Id);
        Dictionary<ElementId, ElementId> elementOfRegion = [];
        Dictionary<ElementId, Dictionary<int, (int Min, int Max)>> silhouettes = [];
        List<VomElement> nodes = [];
        foreach (VisualPrimitive p in detection.Primitives)
        {
            Dictionary<int, (int Min, int Max)> rows = [];
            foreach (ElementId px in p.SourceRegions)
            {
                elementOfRegion[px] = p.Id;
                foreach (PixelRun run in regionById[px].Runs)
                {
                    int end = run.X + run.Length - 1;
                    rows[run.Y] = rows.TryGetValue(run.Y, out (int Min, int Max) span) ? (Math.Min(span.Min, run.X), Math.Max(span.Max, end)) : (run.X, end);
                }
            }

            silhouettes[p.Id] = rows;
            nodes.Add(new VomElement
            {
                Id = p.Id,
                PrimitiveType = p.PrimitiveType,
                Bounds = p.Bounds,
                Fill = p.Fill,
                Gradient = p.Gradient,
                Border = p.Border,
                Radius = p.Radius,
                Opacity = p.Opacity,
                Shadow = p.Shadow,
                Edges = p.Edges,
                BoundaryKind = p.BoundaryKind,
                Confidence = p.Confidence,
                SourceRegions = p.SourceRegions,
                PixelSetDigest = p.PixelSetDigest,
                Hollow = p.Hollow,
                Text = p.Text,
                Media = p.Media?.Kind,
                ForegroundRegions = [],
                ParentId = null,
                ChildIds = [],
                SiblingIds = [],
                ZOrder = 0,
                Overlaps = [],
            });
        }

        VomContext context = new() { Regions = detection.Regions, ElementOfRegion = elementOfRegion, Silhouettes = silhouettes, Nodes = nodes };
        Vom vom = Assemble(detection.Regions.Width, detection.Regions.Height, scaleFactor, context);
        return WithPage(vom);
    }

    // A screen tiled by surfaces of different colours side by side (a sidebar beside a content area, under a navbar) has no
    // region spanning it, so its largest surface would be taken for the page and the others laid out inside it, pushed
    // off-screen by negative margins. Then the page is inferred: a latent element over the whole image, painted in the
    // largest surface's fill, that adopts every root. Roots that are full-width bands, or that overlap one another (a modal
    // over a page split into bands), already stack and layer as siblings and are left as they are, as is a VOM whose
    // largest root spans the image.
    private Vom WithPage(Vom vom)
    {
        VomElement[] roots = [.. vom.Elements.Where(e => e.ParentId is null)];
        if (roots.Length < 2 || vom.Root.Bounds == new Box(0, 0, vom.Width, vom.Height)
            || !roots.Any(r => r.Bounds.Width < vom.Width && r.Overlaps.Count == 0))
        {
            return vom;
        }

        return AddInferred(vom, new InferredElement(PrimitiveType.Rectangle, new Box(0, 0, vom.Width, vom.Height), vom.Root.Fill,
            new Confidence(1, ConfidenceState.Confirmed)));
    }

    /// <summary>
    /// Returns a new VOM with <paramref name="inferred"/> added as a <see cref="BoundaryKind.Latent"/> element with the
    /// next free <c>vom:</c> id; relations are rebuilt, so it adopts the elements it encloses. <paramref name="vom"/>
    /// is not changed.
    /// </summary>
    public Vom AddInferred(Vom vom, InferredElement inferred)
    {
        ArgumentNullException.ThrowIfNull(vom);
        ArgumentNullException.ThrowIfNull(inferred);

        ElementId id = new(IdStage.Vom, vom.Elements.Max(e => e.Id.Ordinal) + 1);
        Box b = inferred.Bounds;
        Dictionary<int, (int Min, int Max)> rows = [];
        for (int y = b.Y; y < b.Bottom; y++)
        {
            rows[y] = (b.X, b.Right - 1);
        }

        List<VomElement> nodes = [.. vom.RequireContext().Nodes, new VomElement
        {
            Id = id,
            PrimitiveType = inferred.Type,
            Bounds = b,
            Fill = inferred.Fill,
            Radius = default,
            Opacity = 1,
            Shadow = [],
            Edges = new EdgeInfo(false, []),
            BoundaryKind = BoundaryKind.Latent,
            Confidence = inferred.Confidence,
            SourceRegions = [],
            PixelSetDigest = null,
            Hollow = false,
            ForegroundRegions = [],
            ParentId = null,
            ChildIds = [],
            SiblingIds = [],
            ZOrder = 0,
            Overlaps = [],
        }];

        VomContext context = new()
        {
            Regions = vom.RequireContext().Regions,
            ElementOfRegion = vom.RequireContext().ElementOfRegion,
            Silhouettes = new Dictionary<ElementId, Dictionary<int, (int Min, int Max)>>(vom.RequireContext().Silhouettes) { [id] = rows },
            Nodes = nodes,
        };
        return Assemble(vom.Width, vom.Height, vom.ScaleFactor, context);
    }

    private static Vom Assemble(int width, int height, double scale, VomContext context)
    {
        List<VomElement> nodes = context.Nodes;
        int n = nodes.Count;
        Dictionary<ElementId, int> index = [];
        for (int i = 0; i < n; i++)
        {
            index[nodes[i].Id] = i;
        }

        // Containment: candidates ranked by (area, id); each child takes the smallest enclosing element above it.
        int[] byRank = [.. Enumerable.Range(0, n).OrderBy(i => nodes[i].Bounds.Area).ThenBy(i => nodes[i].Id)];
        int[] rank = new int[n];
        for (int r = 0; r < n; r++)
        {
            rank[byRank[r]] = r;
        }

        int[] parent = new int[n];
        Array.Fill(parent, -1);
        for (int c = 0; c < n; c++)
        {
            for (int r = rank[c] + 1; r < n; r++)
            {
                int p = byRank[r];
                if (nodes[p].Bounds.Contains(nodes[c].Bounds) && Encloses(context.Silhouettes[nodes[p].Id], context.Silhouettes[nodes[c].Id], nodes[c].Bounds))
                {
                    parent[c] = p;
                    break;
                }
            }
        }

        List<int>[] children = new List<int>[n];
        for (int i = 0; i < n; i++)
        {
            children[i] = [];
        }

        for (int c = 0; c < n; c++)
        {
            if (parent[c] >= 0)
            {
                children[parent[c]].Add(c);
            }
        }

        int YX(int a, int b) => nodes[a].Bounds.Y != nodes[b].Bounds.Y ? nodes[a].Bounds.Y.CompareTo(nodes[b].Bounds.Y)
            : nodes[a].Bounds.X != nodes[b].Bounds.X ? nodes[a].Bounds.X.CompareTo(nodes[b].Bounds.X)
            : nodes[a].Id.CompareTo(nodes[b].Id);
        foreach (List<int> list in children)
        {
            list.Sort(YX);
        }

        bool Ancestor(int a, int of)
        {
            for (int p = parent[of]; p >= 0; p = parent[p])
            {
                if (p == a)
                {
                    return true;
                }
            }

            return false;
        }

        // Overlaps: intersecting bounds, neither an ancestor of the other (sweep in x order).
        List<int>[] overlaps = new List<int>[n];
        for (int i = 0; i < n; i++)
        {
            overlaps[i] = [];
        }

        int[] byX = [.. Enumerable.Range(0, n).OrderBy(i => nodes[i].Bounds.X).ThenBy(i => nodes[i].Id)];
        for (int p = 0; p < n; p++)
        {
            Box a = nodes[byX[p]].Bounds;
            for (int q = p + 1; q < n && nodes[byX[q]].Bounds.X < a.Right; q++)
            {
                int i = byX[p], j = byX[q];
                if (nodes[i].Bounds.Intersect(nodes[j].Bounds) is Box overlap && overlap.Area > 0 && !Ancestor(i, j) && !Ancestor(j, i))
                {
                    overlaps[i].Add(j);
                    overlaps[j].Add(i);
                }
            }
        }

        // Paint order: depth-first; overlapping siblings ordered by occlusion, then shadow, then (y, x).
        int[] z = new int[n];
        int next = 0;
        // Roots are painted as siblings are: by occlusion, then (y, x). A page split into bands by full-width rules has several
        // roots, and a band painted later than an overlay nested in an earlier one would cover it.
        int[] roots = [.. Enumerable.Range(0, n).Where(i => parent[i] < 0)];
        List<int> rootOrder = PaintOrder([.. roots], overlaps, nodes, context, parent, YX);
        Stack<int> stack = new();
        for (int k = rootOrder.Count - 1; k >= 0; k--)
        {
            stack.Push(rootOrder[k]);
        }

        while (stack.Count > 0)
        {
            int e = stack.Pop();
            z[e] = next++;
            List<int> order = PaintOrder(children[e], overlaps, nodes, context, parent, YX);
            for (int k = order.Count - 1; k >= 0; k--)
            {
                stack.Push(order[k]);
            }
        }

        // Records.
        List<VomElement> elements = new(n);
        for (int i = 0; i < n; i++)
        {
            VomElement e = nodes[i];
            List<int> siblings = parent[i] >= 0 ? children[parent[i]] : [.. roots.Order().Where(r => r != i)];
            IReadOnlyList<ElementId> foreground = [.. children[i].Where(c => IsMark(nodes[c], e)).Select(c => nodes[c].Id)];
            Corners radius = parent[i] >= 0 ? Nested(e, nodes[parent[i]]) : e.Radius;
            elements.Add(e with
            {
                Radius = radius,
                PrimitiveType = e.PrimitiveType == PrimitiveType.Rectangle && radius.All.Any(r => r > 0) ? PrimitiveType.RoundedRectangle : e.PrimitiveType,
                ParentId = parent[i] >= 0 ? nodes[parent[i]].Id : null,
                ChildIds = [.. children[i].Select(c => nodes[c].Id)],
                SiblingIds = [.. siblings.Where(s => s != i).Select(s => nodes[s].Id)],
                ForegroundRegions = foreground,
                ZOrder = z[i],
                Overlaps = [.. overlaps[i].Select(o => nodes[o].Id).Order()],
            });
        }

        elements.Sort((a, b) => a.Id.CompareTo(b.Id));
        return new Vom(width, height, scale, elements, context);
    }

    // A surface tucked into a rounded parent's corner (inset by less than the parent's radius on both sides) is drawn inside
    // the parent's curve: its corner is at least the parent's radius less the smaller inset, as CSS rounds an inner border
    // edge. A tighter reading (a table's white header row inside its card read 5.75 px where the card's inner curve is 7)
    // bulges past the parent's edge when drawn, and the child runs into the page beyond it.
    private static Corners Nested(VomElement child, VomElement parent)
    {
        if (child.PrimitiveType is not (PrimitiveType.Rectangle or PrimitiveType.RoundedRectangle) || parent.Radius.All.All(r => r <= 0))
        {
            return child.Radius;
        }

        Box c = child.Bounds, p = parent.Bounds;
        double largest = parent.Radius.All.Max();
        if (c.Width < 2 * largest || c.Height < 2 * largest)   // a mark in the corner, not a surface following its curve
        {
            return child.Radius;
        }

        int left = c.X - p.X, top = c.Y - p.Y, right = p.Right - c.Right, bottom = p.Bottom - c.Bottom;
        static double Corner(double own, double outer, int h, int v) =>
            outer > 0 && h >= 0 && v >= 0 && h < outer && v < outer ? Math.Max(own, outer - Math.Min(h, v)) : own;
        return new Corners(
            Corner(child.Radius.TopLeft, parent.Radius.TopLeft, left, top),
            Corner(child.Radius.TopRight, parent.Radius.TopRight, right, top),
            Corner(child.Radius.BottomRight, parent.Radius.BottomRight, right, bottom),
            Corner(child.Radius.BottomLeft, parent.Radius.BottomLeft, left, bottom));
    }

    // Every row of the child's bounds must lie within the parent's silhouette on that row (± slack).
    private static bool Encloses(Dictionary<int, (int Min, int Max)> parent, Dictionary<int, (int Min, int Max)> child, Box childBounds)
    {
        for (int y = childBounds.Y; y < childBounds.Bottom; y++)
        {
            if (!child.TryGetValue(y, out (int Min, int Max) c))
            {
                continue;
            }

            if (!parent.TryGetValue(y, out (int Min, int Max) p) || c.Min < p.Min - SilhouetteSlack || c.Max > p.Max + SilhouetteSlack)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsMark(VomElement child, VomElement parent) =>
        child.PrimitiveType is PrimitiveType.TextRegion or PrimitiveType.IconRegion
        || (child.PrimitiveType is PrimitiveType.Circle or PrimitiveType.Ellipse or PrimitiveType.Polygon or PrimitiveType.Line
            or PrimitiveType.Rectangle or PrimitiveType.RoundedRectangle
            && child.Bounds.Area <= MarkAreaShare * parent.Bounds.Area);

    // Siblings in (y, x) order, except that of two overlapping siblings the one on top paints later.
    private static List<int> PaintOrder(List<int> siblings, List<int>[] overlaps, List<VomElement> nodes, VomContext context, int[] parent, Comparison<int> yx)
    {
        HashSet<int> set = [.. siblings];
        Dictionary<int, List<int>> after = siblings.ToDictionary(s => s, _ => new List<int>());
        Dictionary<int, int> blockers = siblings.ToDictionary(s => s, _ => 0);
        foreach (int a in siblings)
        {
            foreach (int b in overlaps[a].Where(b => set.Contains(b) && a < b))
            {
                int top = OnTop(a, b, nodes, context, parent, yx);
                int bottom = top == a ? b : a;
                after[bottom].Add(top);
                blockers[top]++;
            }
        }

        // Kahn's algorithm, taking the earliest (y, x) ready sibling each time; a cycle falls back to (y, x).
        List<int> ready = [.. siblings.Where(s => blockers[s] == 0)];
        List<int> order = [];
        HashSet<int> placed = [];
        while (order.Count < siblings.Count)
        {
            if (ready.Count == 0)
            {
                ready.Add(siblings.Where(s => !placed.Contains(s)).OrderBy(s => s, Comparer<int>.Create(yx)).First());
            }

            ready.Sort(yx);
            int s = ready[0];
            ready.RemoveAt(0);
            if (!placed.Add(s))
            {
                continue;
            }

            order.Add(s);
            foreach (int t in after[s])
            {
                if (--blockers[t] == 0 && !placed.Contains(t))
                {
                    ready.Add(t);
                }
            }
        }

        return order;
    }

    // Which of two overlapping siblings is on top: more intersection pixels owned (by it or its descendants), then shadow, then (y, x).
    private static int OnTop(int a, int b, List<VomElement> nodes, VomContext context, int[] parent, Comparison<int> yx)
    {
        Box overlap = nodes[a].Bounds.Intersect(nodes[b].Bounds)!.Value;
        Dictionary<ElementId, int> index = [];
        for (int i = 0; i < nodes.Count; i++)
        {
            index[nodes[i].Id] = i;
        }

        int ownA = 0, ownB = 0;
        for (int y = overlap.Y; y < overlap.Bottom; y++)
        {
            for (int x = overlap.X; x < overlap.Right; x++)
            {
                if (!context.ElementOfRegion.TryGetValue(context.Regions.RegionAt(x, y).Id, out ElementId owner) || !index.TryGetValue(owner, out int o))
                {
                    continue;
                }

                for (int k = o; k >= 0; k = parent[k])
                {
                    if (k == a)
                    {
                        ownA++;
                        break;
                    }

                    if (k == b)
                    {
                        ownB++;
                        break;
                    }
                }
            }
        }

        if (ownA != ownB)
        {
            return ownA > ownB ? a : b;
        }

        bool shadowA = nodes[a].Shadow.Count > 0, shadowB = nodes[b].Shadow.Count > 0;
        if (shadowA != shadowB)
        {
            return shadowA ? a : b;
        }

        return yx(a, b) > 0 ? a : b;
    }
}
