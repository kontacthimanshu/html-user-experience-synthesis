using System.Globalization;
using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Ledger;

namespace Uxc.Primitives.Segmentation;

/// <summary>A source region after anti-alias resolution: one or more segmented components.</summary>
public sealed class Region
{
    internal Region(ElementId id, IReadOnlyList<ElementId> members, Box bounds, Color meanColor, int pixelCount, int edgePixelCount, IReadOnlyList<PixelRun> runs)
    {
        Id = id;
        Members = members;
        Bounds = bounds;
        MeanColor = meanColor;
        PixelCount = pixelCount;
        EdgePixelCount = edgePixelCount;
        Runs = runs;
    }

    /// <summary>The lowest id among the region's non-edge components; the other members are ledger-merged into it.</summary>
    public ElementId Id { get; }

    /// <summary>Every component in the region, in id order (includes <see cref="Id"/>).</summary>
    public IReadOnlyList<ElementId> Members { get; }

    /// <summary>The bounding box of all pixels, edge pixels included.</summary>
    public Box Bounds { get; }

    /// <summary>The mean colour of the core (non-edge) pixels, rounded half up.</summary>
    public Color MeanColor { get; }

    /// <summary>All pixels, edge pixels included.</summary>
    public int PixelCount { get; }

    /// <summary>Anti-aliased pixels attached to this region.</summary>
    public int EdgePixelCount { get; }

    /// <summary>The pixel set as row-major runs.</summary>
    public IReadOnlyList<PixelRun> Runs { get; }

    /// <inheritdoc />
    public override string ToString() => $"{Id} {Bounds} {MeanColor} n={PixelCount} edge={EdgePixelCount} members={Members.Count}";
}

/// <summary>The resolved regions of a matrix, with per-pixel lookup and edge-pixel flags.</summary>
public sealed class RegionMap
{
    private readonly int[] _regionOf;
    private readonly bool[] _edge;

    internal RegionMap(int width, int height, int[] regionOf, bool[] edge, IReadOnlyList<Region> regions, IReadOnlySet<ElementId>? separators = null)
    {
        Width = width;
        Height = height;
        _regionOf = regionOf;
        _edge = edge;
        Regions = regions;
        _separators = separators ?? new HashSet<ElementId>();
    }

    private readonly IReadOnlySet<ElementId> _separators;

    /// <summary>True when the region is a latent separator cut out by a split (T106): a nested structure's faint border.</summary>
    public bool IsSeparator(ElementId regionId) => _separators.Contains(regionId);

    /// <summary>Matrix width.</summary>
    public int Width { get; }

    /// <summary>Matrix height.</summary>
    public int Height { get; }

    /// <summary>The regions in id order.</summary>
    public IReadOnlyList<Region> Regions { get; }

    /// <summary>The region covering pixel (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public Region RegionAt(int x, int y) => Regions[_regionOf[Index(x, y)]];

    /// <summary>The index into <see cref="Regions"/> of the region covering the pixel.</summary>
    internal int RegionIndexAt(int x, int y) => _regionOf[Index(x, y)];

    /// <summary>True when the pixel was an anti-aliased edge pixel attached to its region.</summary>
    public bool IsEdgePixel(int x, int y) => _edge[Index(x, y)];

    private int Index(int x, int y)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height)
        {
            throw new ArgumentOutOfRangeException(nameof(x), $"({x}, {y}) is outside the {Width}×{Height} matrix.");
        }

        return (y * Width) + x;
    }
}

/// <summary>
/// Resolves anti-aliasing after <see cref="ToleranceSegmenter"/> (research R-005 step 1; tasks.md T029).
/// </summary>
/// <remarks>
/// <para>
/// <b>Candidates and anchors.</b> A component is an edge candidate when it is smaller than
/// <c>segmentation.minRegionArea</c> or one pixel thick (no 2×2 block). Anchors are the colours edge pixels blend
/// between: every solid component, and any component of at least <see cref="AnchorPixels"/> pixels (a 1 px
/// border run is structure, not anti-aliasing). Candidates connected to each other, including diagonally, form
/// clusters (a rounded corner's anti-aliasing is one), whose anchors are pooled. Diagonal contact counts because a thin
/// curve rasterises as a diagonal chain of blend pixels: at 1× a faint 1 px pill outline has no solid pixel on its ends,
/// and only the chain reaches the straight runs that anchor its colour.
/// </para>
/// <para>
/// <b>Attachment</b>, per candidate, in order:
/// <list type="number">
/// <item>Same material: within the tolerance of an adjacent anchor, or of a thin anchor of its cluster (a stroke
/// run), it joins the closest one as a solid part. The segmenter's anti-aliasing guard had separated them.</item>
/// <item>Two-colour blend: its colour lies strictly between two distinct anchors of its cluster (the best linear
/// blend is within the tolerance). It joins the foreground (the smaller anchor) from
/// <see cref="ForegroundCoverage"/> coverage, else the background, as an edge pixel. When fits are equal, the pair
/// touching it wins. Failing the cluster's anchors, any immediate neighbours are tried and it joins the closer.</item>
/// <item>Three-colour blend: a small candidate touching two or more anchors, within <see cref="ThreeWayLimit"/> ×
/// tolerance of the closest, joins it as an edge pixel (a border drawn over its own anti-aliased background).</item>
/// </list>
/// Candidates nothing explains, such as a full-colour dot or a thin rule, are left alone.
/// </para>
/// <para>
/// <b>Reconnecting strokes.</b> Anti-aliasing breaks thin strokes apart, so pieces are rejoined three ways:
/// <list type="bullet">
/// <item>Thin anchors of one colour around one cluster are runs of the same stroke and are joined.</item>
/// <item>Foreground-attached edge pixels bridge to every same-coloured piece they touch. Background-attached ones
/// never bridge, so the page and a control's interior cannot meet through their border's anti-aliasing.</item>
/// <item>In a 2×2 block, two regions of one colour on a diagonal are joined when the crossing diagonal holds an
/// edge pixel, both crossing pixels differ in colour from the diagonal, and the crossing diagonal does not itself
/// qualify (if both qualify, neither is joined).</item>
/// </list>
/// Page and interior are never thin, never foreground of their border's blends, and never cross a stroke of
/// their own colour, so none of these joins them.
/// </para>
/// <para>
/// A region's colour comes from its largest non-edge member and the members within tolerance of it. Each absorbed
/// component gets exactly one <see cref="Disposition.Merged"/> ledger entry, into its region's id, with the reason.
/// The scan order is fixed, so the result depends only on the pixels. The rule test matrix (tasks.md T034) covers
/// 1×/2×, border or none, radii 0/4/12/pill, two palettes and white-on-white.
/// </para>
/// </remarks>
public sealed class AntiAliasResolver
{
    private IReadOnlySet<ElementId> _separators = new HashSet<ElementId>();

    /// <summary>How far, in multiples of the tolerance, a three-colour edge pixel may be from the anchor it joins.</summary>
    public const double ThreeWayLimit = 3;

    /// <summary>The largest cluster of edge candidates whose surrounding anchors are pooled.</summary>
    public const int MaxCluster = 512;

    /// <summary>The smallest component that anchors a blend even when one pixel thick.</summary>
    public const int AnchorPixels = 16;

    /// <summary>
    /// The coverage of the foreground (the smaller of the two blended regions) from which an edge pixel joins it. Below
    /// 0.5 so that a thin anti-aliased stroke, whose coverage spreads over neighbouring pixels on curves, stays whole.
    /// </summary>
    public const double ForegroundCoverage = 0.25;

    private readonly double _tolerance;
    private readonly int _minRegionArea;

    /// <summary>Creates a resolver from the segmentation settings.</summary>
    public AntiAliasResolver(SegmentationConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _tolerance = config.DeltaE00Tolerance;
        _minRegionArea = config.MinRegionArea;
    }

    /// <summary>Resolves edge pixels and diagonal joins, recording merges in <paramref name="ledger"/>.</summary>
    public RegionMap Resolve(PixelMatrix matrix, SegmentationResult segments, RegionLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(ledger);
        if (matrix.Width != segments.Width || matrix.Height != segments.Height)
        {
            throw new ArgumentException("The segmentation does not belong to this matrix.", nameof(segments));
        }

        int width = segments.Width;
        int height = segments.Height;
        ReadOnlySpan<int> labels = segments.Labels;
        IReadOnlyList<Component> components = segments.Components;
        int n = components.Count;

        _separators = segments.Separators;
        (bool[] candidate, bool[] thin) = FindCandidates(labels, width, height, components);
        SortedSet<int>[] neighbours = Neighbours(labels, width, height, candidate, n);

        // Anchors are the colours edge pixels blend between: every solid component, and any component of at least
        // AnchorPixels pixels even when one pixel thick (a 1 px border run is structure, not anti-aliasing).
        bool[] anchor = new bool[n];
        for (int c = 0; c < n; c++)
        {
            anchor[c] = !candidate[c] || components[c].PixelCount >= AnchorPixels;
        }

        // 1. Attach blended edge components to a neighbour.
        SortedSet<int>[] clusterAnchors = ClusterAnchors(neighbours, DiagonalCandidateLinks(labels, width, height, candidate), candidate, anchor, n);
        Dictionary<int, Color>[] local = LocalColours(matrix, labels, width, height, candidate, n);
        int[] attachedTo = new int[n];
        string?[] attachReason = new string?[n];
        bool[] towardForeground = new bool[n];
        int[] sameMaterialAs = new int[n];
        Array.Fill(attachedTo, -1);
        Array.Fill(sameMaterialAs, -1);
        for (int c = 0; c < n; c++)
        {
            if (!candidate[c])
            {
                continue;
            }

            // A candidate within tolerance of an adjacent anchor (judged by the anchor's colour next to it, so a piece of a
            // shadow matches the shadowed page around it) is that material, split from it only by the
            // segmenter's anti-aliasing guard: it joins the closest such anchor as a solid part, not as an edge.
            // Failing an adjacent one, a thin anchor (a stroke run) around the same anti-aliased cluster will do: the
            // high-coverage middle of a curved stroke touches only its own anti-aliasing.
            Color own = components[c].MeanColor;
            int Closest(IEnumerable<int> pool) => pool.Where(a => a != c && anchor[a])
                .Select(a => (Anchor: a, Distance: DeltaE.Ciede2000(own, local[c].TryGetValue(a, out Color near) ? near : components[a].MeanColor)))
                .Where(t => t.Distance <= _tolerance)
                .OrderBy(t => t.Distance).ThenBy(t => t.Anchor)
                .Select(t => t.Anchor).DefaultIfEmpty(-1).First();
            int same = Closest(neighbours[c]);
            if (same < 0)
            {
                same = Closest(clusterAnchors[c].Where(a => thin[a]));
            }
            if (same >= 0)
            {
                sameMaterialAs[c] = same;
            }
            else if (Explain(c, neighbours, clusterAnchors[c], anchor, components, local[c]) is (int target, string reason, bool foreground))
            {
                attachedTo[c] = target;
                attachReason[c] = reason;
                towardForeground[c] = foreground;
            }
        }

        int[] parent = new int[n];
        for (int i = 0; i < n; i++)
        {
            parent[i] = i;
        }

        for (int c = 0; c < n; c++)
        {
            if (attachedTo[c] >= 0)
            {
                Union(parent, c, attachedTo[c]);
            }

            if (sameMaterialAs[c] >= 0)
            {
                Union(parent, c, sameMaterialAs[c]);
            }
        }

        // Thin same-coloured anchors around one anti-aliased cluster are pieces of one stroke (the runs of a 1–3 px
        // border meeting at a rounded corner). Page and interior are never thin, so they are never joined this way.
        bool[] strokeJoined = new bool[n];
        foreach (SortedSet<int> anchors in clusterAnchors.Distinct(ReferenceEqualityComparer.Instance).Cast<SortedSet<int>>())
        {
            int[] pieces = [.. anchors.Where(a => thin[a])];
            for (int i = 0; i < pieces.Length; i++)
            {
                for (int j = i + 1; j < pieces.Length; j++)
                {
                    if (Find(parent, pieces[i]) != Find(parent, pieces[j])
                        && DeltaE.Ciede2000(components[pieces[i]].MeanColor, components[pieces[j]].MeanColor) <= _tolerance)
                    {
                        Union(parent, pieces[i], pieces[j]);
                        strokeJoined[pieces[i]] = strokeJoined[pieces[j]] = true;
                    }
                }
            }
        }

        // A group made only of attached components (two edge pixels choosing each other) keeps its pixels as core.
        bool[] isEdge = new bool[n];
        Dictionary<int, bool> groupHasCore = [];
        for (int c = 0; c < n; c++)
        {
            int root = Find(parent, c);
            groupHasCore[root] = (groupHasCore.TryGetValue(root, out bool has) && has) || attachedTo[c] < 0;
        }

        for (int c = 0; c < n; c++)
        {
            isEdge[c] = attachedTo[c] >= 0 && groupHasCore[Find(parent, c)];
        }

        // 2. Join stroke pieces through their own anti-aliasing, then across diagonal steps.
        bool[] bridged = new bool[n];
        Bridge(labels, width, height, components, attachedTo, isEdge, towardForeground, parent, bridged);
        bool[] diagonalJoined = new bool[n];
        JoinDiagonals(labels, width, height, components, attachedTo, isEdge, parent, diagonalJoined);

        // 3. Build regions; the id is the lowest non-edge member.
        Dictionary<int, List<int>> groups = [];
        for (int c = 0; c < n; c++)
        {
            int root = Find(parent, c);
            if (!groups.TryGetValue(root, out List<int>? members))
            {
                members = [];
                groups.Add(root, members);
            }

            members.Add(c);   // ascending, since c ascends
        }

        List<(int Representative, List<int> Members)> ordered = [.. groups.Values
            .Select(m => (Representative: m.First(c => !isEdge[c]), Members: m))
            .OrderBy(g => g.Representative)];

        int[] regionOfComponent = new int[n];
        for (int r = 0; r < ordered.Count; r++)
        {
            foreach (int c in ordered[r].Members)
            {
                regionOfComponent[c] = r;
            }
        }

        // Ledger: every non-representative member is merged into its region's id, once.
        foreach ((int rep, List<int> members) in ordered)
        {
            foreach (int c in members.Where(c => c != rep))
            {
                string reason = isEdge[c] ? attachReason[c]!
                    : sameMaterialAs[c] >= 0 ? $"same colour as {components[sameMaterialAs[c]].Id}, separated from it only by anti-aliasing"
                    : strokeJoined[c] ? $"same colour as {components[rep].Id}, another run of the same thin stroke around an anti-aliased corner"
                    : diagonalJoined[c] ? $"same colour as {components[rep].Id}, joined across an anti-aliased diagonal step"
                    : $"same colour as {components[rep].Id}, joined through the anti-aliased pixels of one stroke";
                ledger.Merge(components[c].Id, components[rep].Id, reason, "primitives");
            }
        }

        // A region's colour comes from its largest non-edge member and the members within tolerance of it, so that
        // high-coverage curve pieces joined to a stroke do not tint it.
        bool[] colourCore = new bool[n];
        foreach ((int _, List<int> members) in ordered)
        {
            int dominant = members.Where(c => !isEdge[c]).OrderByDescending(c => components[c].PixelCount).ThenBy(c => c).First();
            foreach (int c in members)
            {
                colourCore[c] = !isEdge[c] && DeltaE.Ciede2000(components[c].MeanColor, components[dominant].MeanColor) <= _tolerance;
            }
        }

        return Build(matrix, labels, width, height, components, ordered, regionOfComponent, isEdge, colourCore);
    }

    private (bool[] Candidate, bool[] Thin) FindCandidates(ReadOnlySpan<int> labels, int width, int height, IReadOnlyList<Component> components)
    {
        bool[] has2x2 = new bool[components.Count];
        bool[] has4x4 = new bool[components.Count];
        for (int y = 0; y + 3 < height; y++)
        {
            for (int x = 0; x + 3 < width; x++)
            {
                int l = labels[(y * width) + x];
                if (has4x4[l])
                {
                    continue;
                }

                bool solid = true;
                for (int dy = 0; dy < 4 && solid; dy++)
                {
                    for (int dx = 0; dx < 4 && solid; dx++)
                    {
                        solid = labels[((y + dy) * width) + x + dx] == l;
                    }
                }

                has4x4[l] = solid;
            }
        }

        for (int y = 0; y + 1 < height; y++)
        {
            for (int x = 0; x + 1 < width; x++)
            {
                int i = (y * width) + x;
                int l = labels[i];
                if (labels[i + 1] == l && labels[i + width] == l && labels[i + width + 1] == l)
                {
                    has2x2[l] = true;
                }
            }
        }

        bool[] candidate = new bool[components.Count];
        bool[] thin = new bool[components.Count];
        for (int c = 0; c < components.Count; c++)
        {
            candidate[c] = (components[c].PixelCount < _minRegionArea || !has2x2[c]) && !_separators.Contains(components[c].Id);   // a cut faint border is structure (T106)
            thin[c] = !has4x4[c];
        }

        return (candidate, thin);
    }

    private static SortedSet<int>[] Neighbours(ReadOnlySpan<int> labels, int width, int height, bool[] candidate, int n)
    {
        SortedSet<int>[] neighbours = new SortedSet<int>[n];
        void Link(int a, int b)
        {
            if (a != b)
            {
                if (candidate[a])
                {
                    (neighbours[a] ??= []).Add(b);
                }

                if (candidate[b])
                {
                    (neighbours[b] ??= []).Add(a);
                }
            }
        }

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width) + x;
                if (x + 1 < width)
                {
                    Link(labels[i], labels[i + 1]);
                }

                if (y + 1 < height)
                {
                    Link(labels[i], labels[i + width]);
                }
            }
        }

        for (int c = 0; c < n; c++)
        {
            neighbours[c] ??= [];
        }

        return neighbours;
    }

    // For each candidate, the mean colour of each neighbouring component's pixels that touch it (4-adjacency).
    private static Dictionary<int, Color>[] LocalColours(PixelMatrix matrix, ReadOnlySpan<int> labels, int width, int height, bool[] candidate, int n)
    {
        Dictionary<int, (long R, long G, long B, long A, int N)>[] sums = new Dictionary<int, (long, long, long, long, int)>[n];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int c = labels[(y * width) + x];
                if (!candidate[c])
                {
                    continue;
                }

                foreach ((int dx, int dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int nx = x + dx, ny = y + dy;
                    if ((uint)nx >= (uint)width || (uint)ny >= (uint)height)
                    {
                        continue;
                    }

                    int d = labels[(ny * width) + nx];
                    if (d == c)
                    {
                        continue;
                    }

                    Rgba p = matrix[nx, ny];
                    Dictionary<int, (long R, long G, long B, long A, int N)> map = sums[c] ??= [];
                    (long r, long g, long b, long a, int k) = map.TryGetValue(d, out var acc) ? acc : default;
                    map[d] = (r + p.R, g + p.G, b + p.B, a + p.A, k + 1);
                }
            }
        }

        Dictionary<int, Color>[] result = new Dictionary<int, Color>[n];
        for (int c = 0; c < n; c++)
        {
            result[c] = sums[c] is null ? [] : sums[c].ToDictionary(kv => kv.Key, kv =>
            {
                (long r, long g, long b, long a, int k) = kv.Value;
                return new Color((byte)(((2 * r) + k) / (2 * k)), (byte)(((2 * g) + k) / (2 * k)), (byte)(((2 * b) + k) / (2 * k)), (byte)(((2 * a) + k) / (2 * k)));
            });
        }

        return result;
    }

    // The anchors touching each candidate's cluster: the connected group of edge candidates it belongs to. A
    // rounded anti-aliased corner is such a cluster, and its anchors are the straight border runs at both ends of
    // the arc plus what lies inside and outside. Clusters larger than MaxCluster (photos, noise) use the anchors
    // within two steps instead, to bound the cost.
    // Pairs of distinct candidate components that touch only diagonally somewhere (8-adjacency beyond 4-adjacency).
    private static List<(int A, int B)> DiagonalCandidateLinks(ReadOnlySpan<int> labels, int width, int height, bool[] candidate)
    {
        List<(int, int)> links = [];
        for (int y = 0; y + 1 < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int a = labels[(y * width) + x];
                if (!candidate[a])
                {
                    continue;
                }

                foreach (int dx in new[] { -1, 1 })
                {
                    if (x + dx >= 0 && x + dx < width)
                    {
                        int b = labels[((y + 1) * width) + x + dx];
                        if (b != a && candidate[b])
                        {
                            links.Add((a, b));
                        }
                    }
                }
            }
        }

        return links;
    }

    private static SortedSet<int>[] ClusterAnchors(SortedSet<int>[] neighbours, List<(int A, int B)> diagonal, bool[] candidate, bool[] anchor, int n)
    {
        int[] parent = new int[n];
        for (int i = 0; i < n; i++)
        {
            parent[i] = i;
        }

        foreach ((int a, int b) in diagonal)
        {
            Union(parent, a, b);
        }

        for (int c = 0; c < n; c++)
        {
            if (candidate[c])
            {
                foreach (int nb in neighbours[c])
                {
                    if (candidate[nb])
                    {
                        Union(parent, c, nb);
                    }
                }
            }
        }

        Dictionary<int, List<int>> clusters = [];
        for (int c = 0; c < n; c++)
        {
            if (candidate[c])
            {
                int root = Find(parent, c);
                if (!clusters.TryGetValue(root, out List<int>? list))
                {
                    list = [];
                    clusters.Add(root, list);
                }

                list.Add(c);
            }
        }

        SortedSet<int>[] result = new SortedSet<int>[n];
        foreach (List<int> members in clusters.Values)
        {
            if (members.Count <= MaxCluster)
            {
                SortedSet<int> anchors = [.. members.SelectMany(m => neighbours[m]).Where(nb => anchor[nb])];
                foreach (int m in members)
                {
                    result[m] = anchors;
                }
            }
            else
            {
                foreach (int m in members)
                {
                    SortedSet<int> near = [.. neighbours[m].Where(nb => anchor[nb])];
                    foreach (int nb in neighbours[m].Where(nb => candidate[nb]))
                    {
                        near.UnionWith(neighbours[nb].Where(far => far != m && anchor[far]));
                    }

                    result[m] = near;
                }
            }
        }

        for (int c = 0; c < n; c++)
        {
            result[c] ??= [];
        }

        return result;
    }

    // Finds the pair of colours whose blend best explains c's colour. The anchors around c's cluster are tried first:
    // c joins the foreground (the smaller anchor) from ForegroundCoverage, else the background. Failing that,
    // immediate neighbours of any kind are tried and c joins the closer one.
    private (int Target, string Reason, bool Foreground)? Explain(
        int c, SortedSet<int>[] neighbours, SortedSet<int> anchors, bool[] anchor, IReadOnlyList<Component> components, Dictionary<int, Color> local)
    {
        // A touching anchor is judged by its colour next to the candidate, not its overall mean: an edge drawn over a
        // shadow or gradient blends with the local background, which can be far from the page's mean.
        Color ColourOf(int a) => local.TryGetValue(a, out Color near) ? near : components[a].MeanColor;
        anchors = [.. anchors.Where(a => a != c && anchor[a])];

        Color own = components[c].MeanColor;
        if (BestPair([.. anchors], own, ColourOf, neighbours[c]) is (int pa, int pb))
        {
            (int fg, int bg) = components[pa].PixelCount < components[pb].PixelCount
                || (components[pa].PixelCount == components[pb].PixelCount && pa < pb) ? (pa, pb) : (pb, pa);
            double t = Coverage(own, ColourOf(fg), ColourOf(bg));
            bool foreground = t >= ForegroundCoverage;
            return (foreground ? fg : bg, Reason(own, pa, pb, components), foreground);
        }

        if (BestPair([.. neighbours[c]], own, ColourOf, neighbours[c]) is (int qa, int qb))
        {
            double da = DeltaE.Ciede2000(own, ColourOf(qa));
            double db = DeltaE.Ciede2000(own, ColourOf(qb));
            return (db < da ? qb : qa, Reason(own, qa, qb, components), false);
        }

        // A three-colour blend: at a rounded corner a box's own anti-aliased background shows under its border, so
        // outer edge pixels mix page, fill and border. No pair explains them; a small one touching two or more anchors
        // joins the closest-coloured of them, provided it is within ThreeWayLimit × tolerance (a real dot is not).
        int[] touching = [.. neighbours[c].Where(a => anchor[a])];
        if (components[c].PixelCount < _minRegionArea && touching.Length >= 2)
        {
            (int Anchor, double Distance) closest = touching
                .Select(a => (Anchor: a, Distance: DeltaE.Ciede2000(own, components[a].MeanColor)))
                .OrderBy(t => t.Distance).ThenBy(t => t.Anchor).First();
            if (closest.Distance <= ThreeWayLimit * _tolerance)
            {
                return (closest.Anchor, string.Create(CultureInfo.InvariantCulture,
                    $"anti-aliased edge pixels ({own.ToHex()}) mixing three colours, closest to {components[closest.Anchor].MeanColor.ToHex()} ({components[closest.Anchor].Id})"), false);
            }
        }

        return null;
    }

    // The best-fitting pair; among equally good pairs (two anchors of one colour, such as a page and a white interior)
    // the one with more members touching the component wins, so inner anti-aliasing joins the inside, not the page.
    private (int A, int B)? BestPair(int[] pool, Color own, Func<int, Color> colourOf, SortedSet<int> touching)
    {
        (int A, int B, double Fit, int Touching)? best = null;
        for (int i = 0; i < pool.Length; i++)
        {
            for (int j = i + 1; j < pool.Length; j++)
            {
                Color a = colourOf(pool[i]);
                Color b = colourOf(pool[j]);

                // A blend lies strictly between two distinct colours; a component that already is one of them is not one.
                if (DeltaE.Ciede2000(a, b) <= _tolerance || DeltaE.Ciede2000(own, a) <= _tolerance || DeltaE.Ciede2000(own, b) <= _tolerance)
                {
                    continue;
                }

                double fit = BlendFit(own, a, b);
                int touch = (touching.Contains(pool[i]) ? 1 : 0) + (touching.Contains(pool[j]) ? 1 : 0);
                if (fit <= _tolerance && (best is null || fit < best.Value.Fit - 1e-9
                    || (Math.Abs(fit - best.Value.Fit) <= 1e-9 && touch > best.Value.Touching)))
                {
                    best = (pool[i], pool[j], fit, touch);
                }
            }
        }

        return best is (int x, int y, _, _) ? (x, y) : null;
    }

    private static string Reason(Color own, int a, int b, IReadOnlyList<Component> components) => string.Create(CultureInfo.InvariantCulture,
        $"anti-aliased edge pixels ({own.ToHex()}) blending {components[a].MeanColor.ToHex()} ({components[a].Id}) and {components[b].MeanColor.ToHex()} ({components[b].Id})");

    // Position of c on the sRGB segment from background (0) to foreground (1).
    private static double Coverage(Color c, Color foreground, Color background)
    {
        double dr = foreground.R - background.R, dg = foreground.G - background.G, db = foreground.B - background.B;
        double norm = (dr * dr) + (dg * dg) + (db * db);
        return norm == 0 ? 0 : Math.Clamp((((c.R - background.R) * dr) + ((c.G - background.G) * dg) + ((c.B - background.B) * db)) / norm, 0, 1);
    }

    // Edge pixels attached to a stroke join every piece of that stroke they touch: two 4-adjacent pixels in different
    // groups are united when at least one is a foreground-attached edge pixel and their colours (an edge pixel stands
    // for the colour it was attached to) agree. Background-attached edge pixels never bridge, so the page and a
    // control's interior cannot meet through the anti-aliasing of the border between them.
    private void Bridge(
        ReadOnlySpan<int> labels, int width, int height, IReadOnlyList<Component> components,
        int[] attachedTo, bool[] isEdge, bool[] towardForeground, int[] parent, bool[] bridged)
    {
        Color ColourOf(int component) => isEdge[component] ? components[attachedTo[component]].MeanColor : components[component].MeanColor;
        bool Bridges(int component) => isEdge[component] && towardForeground[component];

        void Try(int a, int b)
        {
            if (a == b || !(Bridges(a) || Bridges(b)) || Find(parent, a) == Find(parent, b))
            {
                return;
            }

            if (isEdge[a] && !Bridges(a) || isEdge[b] && !Bridges(b))
            {
                return;   // a background-attached edge pixel takes no part in bridging
            }

            if (DeltaE.Ciede2000(ColourOf(a), ColourOf(b)) <= _tolerance)
            {
                Union(parent, a, b);
                bridged[a] = bridged[b] = true;
            }
        }

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width) + x;
                if (x + 1 < width)
                {
                    Try(labels[i], labels[i + 1]);
                }

                if (y + 1 < height)
                {
                    Try(labels[i], labels[i + width]);
                }
            }
        }
    }

    // ΔE00 between c and the closest point on the sRGB segment a–b (least-squares coverage t in [0, 1]).
    private static double BlendFit(Color c, Color a, Color b)
    {
        double dr = a.R - b.R, dg = a.G - b.G, db = a.B - b.B;
        double t = (((c.R - b.R) * dr) + ((c.G - b.G) * dg) + ((c.B - b.B) * db)) / ((dr * dr) + (dg * dg) + (db * db));
        t = Math.Clamp(t, 0, 1);
        Color blend = new(
            (byte)Math.Round(b.R + (t * dr)),
            (byte)Math.Round(b.G + (t * dg)),
            (byte)Math.Round(b.B + (t * db)));
        return DeltaE.Ciede2000(c, blend);
    }

    private void JoinDiagonals(
        ReadOnlySpan<int> labels, int width, int height, IReadOnlyList<Component> components,
        int[] attachedTo, bool[] isEdge, int[] parent, bool[] joined)
    {
        // The colour a pixel stands for: its component's, or for an edge pixel the colour it was attached to.
        Color ColourOf(int component) => isEdge[component] ? components[attachedTo[component]].MeanColor : components[component].MeanColor;

        bool Eligible(int d0, int d1, int c0, int c1)
        {
            int r0 = Find(parent, d0), r1 = Find(parent, d1);
            Color colour = ColourOf(d0);
            return r0 != r1
                && (isEdge[c0] || isEdge[c1])
                && Find(parent, c0) is int q0 && q0 != r0 && q0 != r1
                && Find(parent, c1) is int q1 && q1 != r0 && q1 != r1
                && DeltaE.Ciede2000(colour, ColourOf(d1)) <= _tolerance
                && DeltaE.Ciede2000(colour, ColourOf(c0)) > _tolerance
                && DeltaE.Ciede2000(colour, ColourOf(c1)) > _tolerance;   // the diagonal crosses a different-coloured stroke
        }

        for (int y = 0; y + 1 < height; y++)
        {
            for (int x = 0; x + 1 < width; x++)
            {
                int i = (y * width) + x;
                int p00 = labels[i], p10 = labels[i + 1], p01 = labels[i + width], p11 = labels[i + width + 1];
                bool first = Eligible(p00, p11, p10, p01);
                bool second = Eligible(p10, p01, p00, p11);
                if (first && !second)
                {
                    Union(parent, p00, p11);
                    joined[p00] = joined[p11] = true;
                }
                else if (second && !first)
                {
                    Union(parent, p10, p01);
                    joined[p10] = joined[p01] = true;
                }
            }
        }
    }

    private RegionMap Build(
        PixelMatrix matrix, ReadOnlySpan<int> labels, int width, int height, IReadOnlyList<Component> components,
        List<(int Representative, List<int> Members)> ordered, int[] regionOfComponent, bool[] isEdge, bool[] colourCore)
    {
        int count = ordered.Count;
        int[] regionOf = new int[labels.Length];
        bool[] edge = new bool[labels.Length];
        long[] r = new long[count], g = new long[count], b = new long[count], a = new long[count];
        int[] core = new int[count], total = new int[count], edges = new int[count];
        int[] minX = new int[count], minY = new int[count], maxX = new int[count], maxY = new int[count];
        Array.Fill(minX, int.MaxValue);
        Array.Fill(minY, int.MaxValue);
        Array.Fill(maxX, -1);
        Array.Fill(maxY, -1);
        List<PixelRun>[] runs = new List<PixelRun>[count];
        for (int k = 0; k < count; k++)
        {
            runs[k] = [];
        }

        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<Rgba> row = matrix.GetRow(y);
            int runStart = 0;
            for (int x = 0; x < width; x++)
            {
                int i = (y * width) + x;
                int component = labels[i];
                int k = regionOfComponent[component];
                regionOf[i] = k;
                edge[i] = isEdge[component];
                total[k]++;
                if (edge[i])
                {
                    edges[k]++;
                }
                else if (colourCore[component])
                {
                    core[k]++;
                    r[k] += row[x].R;
                    g[k] += row[x].G;
                    b[k] += row[x].B;
                    a[k] += row[x].A;
                }

                minX[k] = Math.Min(minX[k], x);
                minY[k] = Math.Min(minY[k], y);
                maxX[k] = Math.Max(maxX[k], x);
                maxY[k] = Math.Max(maxY[k], y);

                if (x == width - 1 || regionOfComponent[labels[i + 1]] != k)
                {
                    runs[k].Add(new PixelRun(y, runStart, x - runStart + 1));
                    runStart = x + 1;
                }
            }
        }

        byte Round(long sum, int n) => (byte)(((2 * sum) + n) / (2L * n));

        Region[] regions = new Region[count];
        for (int k = 0; k < count; k++)
        {
            regions[k] = new Region(
                components[ordered[k].Representative].Id,
                [.. ordered[k].Members.Select(c => components[c].Id)],
                new Box(minX[k], minY[k], maxX[k] - minX[k] + 1, maxY[k] - minY[k] + 1),
                new Color(Round(r[k], core[k]), Round(g[k], core[k]), Round(b[k], core[k]), Round(a[k], core[k])),
                total[k],
                edges[k],
                runs[k].AsReadOnly());
        }

        return new RegionMap(width, height, regionOf, edge, regions,
            new HashSet<ElementId>(regions.Where(r => r.Members.Any(_separators.Contains)).Select(r => r.Id)));
    }

    private static int Find(int[] parent, int i)
    {
        while (parent[i] != i)
        {
            parent[i] = parent[parent[i]];
            i = parent[i];
        }

        return i;
    }

    private static void Union(int[] parent, int a, int b)
    {
        int ra = Find(parent, a);
        int rb = Find(parent, b);
        if (ra != rb)
        {
            if (ra < rb)
            {
                parent[rb] = ra;
            }
            else
            {
                parent[ra] = rb;
            }
        }
    }
}
