using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Ledger;

namespace Uxc.Primitives.Segmentation;

/// <summary>A horizontal run of pixels in one row: <c>[X, X + Length)</c> at <c>Y</c>.</summary>
public readonly record struct PixelRun(int Y, int X, int Length);

/// <summary>One connected region of similar colour (a <c>px:</c> source region).</summary>
public sealed class Component
{
    internal Component(ElementId id, Box bounds, Color meanColor, int pixelCount, IReadOnlyList<PixelRun> runs)
    {
        Id = id;
        Bounds = bounds;
        MeanColor = meanColor;
        PixelCount = pixelCount;
        Runs = runs;
    }

    /// <summary>The source-region id, assigned in (top, left, area) order.</summary>
    public ElementId Id { get; }

    /// <summary>The bounding box of the pixel set.</summary>
    public Box Bounds { get; }

    /// <summary>The per-channel mean colour, rounded half up.</summary>
    public Color MeanColor { get; }

    /// <summary>How many pixels the region covers.</summary>
    public int PixelCount { get; }

    /// <summary>The pixel set as runs, row-major (by Y, then X).</summary>
    public IReadOnlyList<PixelRun> Runs { get; }

    /// <inheritdoc />
    public override string ToString() => $"{Id} {Bounds} {MeanColor} n={PixelCount}";
}

/// <summary>The components of one matrix, in id order, plus the per-pixel lookup later stages need.</summary>
public sealed class SegmentationResult
{
    private readonly int[] _labels;

    internal SegmentationResult(int width, int height, int[] labels, IReadOnlyList<Component> components, IReadOnlySet<ElementId>? separators = null)
    {
        Width = width;
        Height = height;
        _labels = labels;
        Components = components;
        Separators = separators ?? new HashSet<ElementId>();
    }

    /// <summary>
    /// The components that are latent separators cut out by <see cref="ToleranceSegmenter.Split"/>: the faint borders of
    /// nested structures. Anti-aliasing never absorbs them and the boundary analyser accepts them as borders although their
    /// colour is within the tolerance of what they separate (T106).
    /// </summary>
    public IReadOnlySet<ElementId> Separators { get; }

    /// <summary>Matrix width.</summary>
    public int Width { get; }

    /// <summary>Matrix height.</summary>
    public int Height { get; }

    /// <summary>The component index of each pixel, row-major (index == <c>Id.Ordinal</c>).</summary>
    internal ReadOnlySpan<int> Labels => _labels;

    /// <summary>All components; <c>Components[i].Id.Ordinal == i</c>.</summary>
    public IReadOnlyList<Component> Components { get; }

    /// <summary>The component covering pixel (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public Component ComponentAt(int x, int y)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height)
        {
            throw new ArgumentOutOfRangeException(nameof(x), $"({x}, {y}) is outside the {Width}×{Height} matrix.");
        }

        return Components[_labels[(y * Width) + x]];
    }
}

/// <summary>
/// A cut along a latent separator (tasks.md T106): the pixels of <paramref name="Component"/> inside
/// <paramref name="Bounds"/> are an equal-fill structure nested in it, told apart only by a separator segmentation chained
/// into it.
/// </summary>
/// <param name="Component">The component to cut.</param>
/// <param name="Bounds">The nested structure's box.</param>
/// <param name="Ring">The width of the structure's own faint border (its pixels within this distance of the box's edge that
/// are not the component's fill become a ring of their own), or 0 when the separator lies outside the box (a shadow).</param>
/// <param name="Reason">Why, for the ledger's split entry.</param>
public sealed record LatentCut(ElementId Component, Box Bounds, int Ring, string Reason);

/// <summary>
/// Tolerant colour segmentation (research R-005 step 1; FR-009–FR-014): deterministic connected-component
/// labelling of a <see cref="PixelMatrix"/> over 4-connectivity.
/// </summary>
/// <remarks>
/// <para>
/// Two 4-adjacent pixels join one component when they are <em>similar</em>: CIEDE2000 ΔE between their sRGB
/// colours is at most the tolerance (<c>segmentation.deltaE00Tolerance</c>), and their alpha agrees (both
/// fully transparent, or both visible with alpha within <see cref="AlphaTolerance"/>). Fully transparent
/// pixels are similar to each other whatever their RGB, because invisible colour carries no information.
/// </para>
/// <para>
/// Similarity is tested between neighbours, so it chains: a smooth gradient whose steps are each within the
/// tolerance stays one component, which the boundary analyser (T030) then reads as a gradient. Chaining must not
/// run through anti-aliasing, though, or a low-contrast box (#E9ECEF on white) leaks into the page through its
/// corners. A pixel on a short ramp between two flat areas, or on a ridge standing out from flat surroundings (a
/// thin stroke), is a transition and chains only to identical colours. <c>AntiAliasResolver</c> (T029) then
/// attaches such pixels to the right side.
/// </para>
/// <para>
/// Ids are <c>px:</c> ordinals assigned in (top y, left x, pixel count, first pixel in row-major order) order,
/// so they depend only on the pixels. Each component is registered in the <see cref="RegionLedger"/>.
/// </para>
/// <para>
/// <b>Splitting</b> (tasks.md T106). Tolerance chaining joins a white panel to the white page through its soft shadow, and a
/// white field to its panel through a border within the tolerance (ΔE00 1.6). When the background classification finds such
/// nested equal-fill structures, <see cref="Split"/> cuts the component along them: each pixel goes to the innermost
/// structure holding it, a faint border's pixels (those not of the component's fill) to a ring of their own, and every
/// 4-connected part becomes a component. The part outside every structure with the most pixels keeps the component's id;
/// the others get new ids after the last, in (top, left, pixel count, first pixel) order, each registered with a
/// <see cref="Disposition.Split"/> entry naming the component and the reason. A faint border's ring is a
/// <see cref="SegmentationResult.Separators">separator</see>: anti-aliasing never absorbs it, and it is read as the
/// structure's border. Anti-alias merges are computed afterwards, on the split result.
/// </para>
/// </remarks>
public sealed class ToleranceSegmenter
{
    /// <summary>The largest alpha difference between two visible pixels that still counts as similar.</summary>
    public const int AlphaTolerance = 2;

    private readonly double _tolerance;

    /// <summary>Creates a segmenter with the given CIEDE2000 tolerance (≥ 0).</summary>
    public ToleranceSegmenter(double deltaE00Tolerance)
    {
        if (!(deltaE00Tolerance >= 0) || !double.IsFinite(deltaE00Tolerance))
        {
            throw new ArgumentOutOfRangeException(nameof(deltaE00Tolerance), deltaE00Tolerance, "The tolerance must be a finite number ≥ 0.");
        }

        _tolerance = deltaE00Tolerance;
    }

    /// <summary>Segments <paramref name="matrix"/> and registers every component in <paramref name="ledger"/>.</summary>
    public SegmentationResult Segment(PixelMatrix matrix, RegionLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(ledger);

        int width = matrix.Width;
        int height = matrix.Height;
        int[] parent = Label(matrix, width, height);

        // Collect statistics per root, in row-major order of first appearance.
        Dictionary<int, Accumulator> byRoot = [];
        List<Accumulator> inScanOrder = [];
        int[] labels = new int[parent.Length];
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<Rgba> row = matrix.GetRow(y);
            int runStart = 0;
            for (int x = 0; x < width; x++)
            {
                int i = (y * width) + x;
                int root = Find(parent, i);
                if (!byRoot.TryGetValue(root, out Accumulator? acc))
                {
                    acc = new Accumulator(inScanOrder.Count, x, y);
                    byRoot.Add(root, acc);
                    inScanOrder.Add(acc);
                }

                acc.Add(x, y, row[x]);
                labels[i] = acc.ScanIndex;

                bool runEnds = x == width - 1 || Find(parent, i + 1) != root;
                if (runEnds)
                {
                    acc.Runs.Add(new PixelRun(y, runStart, x - runStart + 1));
                    runStart = x + 1;
                }
            }
        }

        // Deterministic id order: top, left, area, then first pixel (unique).
        Accumulator[] ordered = [.. inScanOrder
            .OrderBy(a => a.MinY).ThenBy(a => a.MinX).ThenBy(a => a.Count).ThenBy(a => a.ScanIndex)];

        int[] scanToId = new int[ordered.Length];
        Component[] components = new Component[ordered.Length];
        for (int id = 0; id < ordered.Length; id++)
        {
            Accumulator a = ordered[id];
            scanToId[a.ScanIndex] = id;
            ElementId elementId = new(IdStage.Px, id);
            components[id] = new Component(elementId, a.Bounds, a.Mean, a.Count, a.Runs.AsReadOnly());
            ledger.Register(elementId);
        }

        for (int i = 0; i < labels.Length; i++)
        {
            labels[i] = scanToId[labels[i]];
        }

        return new SegmentationResult(width, height, labels, components);
    }

    /// <summary>
    /// Cuts components of <paramref name="segments"/> along <paramref name="cuts"/>, registering each new part in
    /// <paramref name="ledger"/> with a split entry recorded at <paramref name="stage"/> (see the remarks).
    /// </summary>
    public static SegmentationResult Split(PixelMatrix matrix, SegmentationResult segments, IReadOnlyList<LatentCut> cuts, RegionLedger ledger, string stage)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(cuts);
        ArgumentNullException.ThrowIfNull(ledger);
        if (cuts.Count == 0)
        {
            return segments;
        }

        int width = segments.Width;
        int[] labels = segments.Labels.ToArray();
        List<Component> components = [.. segments.Components];
        List<(Component Piece, ElementId From, string Reason, bool Separator)> added = [];
        foreach (IGrouping<ElementId, LatentCut> group in cuts.GroupBy(c => c.Component).OrderBy(g => g.Key))
        {
            Component original = segments.Components[group.Key.Ordinal];
            LatentCut[] inner = [.. group.OrderBy(c => c.Bounds.Area).ThenBy(c => c.Bounds.Y).ThenBy(c => c.Bounds.X)];   // innermost first
            Box frame = original.Bounds;
            Rgba fill = Mode(matrix, original);

            // Each pixel's class: 0 outside every cut; 2k + 1 inside cut k; 2k + 2 on cut k's own faint border; -1 not ours.
            int[] cls = new int[frame.Width * frame.Height];
            Array.Fill(cls, -1);
            foreach (PixelRun run in original.Runs)
            {
                for (int x = run.X; x < run.X + run.Length; x++)
                {
                    int k = Array.FindIndex(inner, c => c.Bounds.Contains(x, run.Y));
                    int c = 0;
                    if (k >= 0)
                    {
                        Box cb = inner[k].Bounds;
                        int edge = Math.Min(Math.Min(x - cb.X, run.Y - cb.Y), Math.Min(cb.Right - 1 - x, cb.Bottom - 1 - run.Y));
                        c = edge < inner[k].Ring && matrix[x, run.Y] != fill ? (2 * k) + 2 : (2 * k) + 1;
                    }

                    cls[((run.Y - frame.Y) * frame.Width) + (x - frame.X)] = c;
                }
            }

            List<(int Class, List<int> Pixels)> parts = Parts(cls, frame.Width, frame.Height);
            if (parts.Count <= 1)
            {
                continue;
            }

            int keep = Enumerable.Range(0, parts.Count).OrderByDescending(i => parts[i].Class == 0).ThenByDescending(i => parts[i].Pixels.Count).ThenBy(i => i).First();
            for (int i = 0; i < parts.Count; i++)
            {
                if (i == keep)
                {
                    components[original.Id.Ordinal] = Build(matrix, frame, parts[i].Pixels, original.Id);
                    continue;
                }

                int cls0 = parts[i].Class;
                string reason = cls0 == 0
                    ? "cut off from the rest of the region by nested equal-fill structures"
                    : cls0 % 2 == 0 ? $"the faint border of {inner[(cls0 - 2) / 2].Reason}" : inner[(cls0 - 1) / 2].Reason;
                added.Add((Build(matrix, frame, parts[i].Pixels, default), original.Id, reason, cls0 > 0 && cls0 % 2 == 0));
            }
        }

        // New ids after the last, in (top, left, pixel count, first pixel) order.
        int next = components.Count;
        HashSet<ElementId> separators = [.. segments.Separators];
        foreach ((Component piece, ElementId from, string reason, bool separator) in added
            .OrderBy(a => a.Piece.Bounds.Y).ThenBy(a => a.Piece.Bounds.X).ThenBy(a => a.Piece.PixelCount).ThenBy(a => a.Piece.Runs[0].Y).ThenBy(a => a.Piece.Runs[0].X))
        {
            ElementId id = new(IdStage.Px, next++);
            components.Add(new Component(id, piece.Bounds, piece.MeanColor, piece.PixelCount, piece.Runs));
            ledger.Split(id, from, reason, stage);
            if (separator)
            {
                separators.Add(id);
            }
        }

        for (int i = 0; i < components.Count; i++)
        {
            foreach (PixelRun run in components[i].Runs)
            {
                Array.Fill(labels, i, (run.Y * width) + run.X, run.Length);
            }
        }

        return new SegmentationResult(width, segments.Height, labels, components, separators);
    }

    // The 4-connected parts of each class (classes < 0 are ignored), in scan order of their first pixel.
    private static List<(int Class, List<int> Pixels)> Parts(int[] cls, int w, int h)
    {
        int[] part = new int[cls.Length];
        Array.Fill(part, -1);
        List<(int Class, List<int> Pixels)> parts = [];
        Stack<int> stack = new();
        for (int i = 0; i < cls.Length; i++)
        {
            if (cls[i] < 0 || part[i] >= 0)
            {
                continue;
            }

            List<int> pixels = [];
            part[i] = parts.Count;
            stack.Push(i);
            while (stack.TryPop(out int p))
            {
                pixels.Add(p);
                int x = p % w, y = p / w;
                void Visit(int q)
                {
                    if (part[q] < 0 && cls[q] == cls[i])
                    {
                        part[q] = parts.Count;
                        stack.Push(q);
                    }
                }

                if (x > 0)
                {
                    Visit(p - 1);
                }

                if (x < w - 1)
                {
                    Visit(p + 1);
                }

                if (y > 0)
                {
                    Visit(p - w);
                }

                if (y < h - 1)
                {
                    Visit(p + w);
                }
            }

            parts.Add((cls[i], pixels));
        }

        return parts;
    }

    // The component made of pixel offsets within `frame`, with id `id`.
    private static Component Build(PixelMatrix matrix, Box frame, List<int> pixels, ElementId id)
    {
        pixels.Sort();
        Accumulator? acc = null;
        int runStart = -1, previous = -2;
        foreach (int p in pixels)
        {
            int x = frame.X + (p % frame.Width), y = frame.Y + (p / frame.Width);
            acc ??= new Accumulator(0, x, y);
            acc.Add(x, y, matrix[x, y]);
            if (p != previous + 1 || p % frame.Width == 0)
            {
                Flush();
                runStart = p;
            }

            previous = p;
        }

        Flush();
        return new Component(id, acc!.Bounds, acc.Mean, acc.Count, acc.Runs.AsReadOnly());

        void Flush()
        {
            if (runStart >= 0)
            {
                acc!.Runs.Add(new PixelRun(frame.Y + (runStart / frame.Width), frame.X + (runStart % frame.Width), previous - runStart + 1));
            }
        }
    }

    // The component's commonest colour (sampled on a grid for large components).
    private static Rgba Mode(PixelMatrix matrix, Component c)
    {
        Dictionary<Rgba, int> counts = [];
        int step = Math.Max(1, (int)Math.Sqrt(c.PixelCount / 40_000.0));
        foreach (PixelRun run in c.Runs.Where(r => r.Y % step == 0))
        {
            for (int x = run.X; x < run.X + run.Length; x += step)
            {
                Rgba p = matrix[x, run.Y];
                counts[p] = counts.GetValueOrDefault(p) + 1;
            }
        }

        return counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key.R).ThenBy(kv => kv.Key.G).ThenBy(kv => kv.Key.B).ThenBy(kv => kv.Key.A).First().Key;
    }

    // Union-find over pixels: each pixel is joined to its left and upper neighbours when similar.
    private int[] Label(PixelMatrix matrix, int width, int height)
    {
        int[] parent = new int[width * height];
        for (int i = 0; i < parent.Length; i++)
        {
            parent[i] = i;
        }

        SimilarityCache similar = new(_tolerance);
        bool[] transitional = FindTransitions(matrix, width, height, similar);

        // Transition pixels chain only to identical colours, so a low-contrast anti-aliased edge cannot bridge two flats.
        bool Joins(int a, int b, Rgba ca, Rgba cb) =>
            (transitional[a] || transitional[b]) ? ca == cb : similar.Test(ca, cb);

        ReadOnlySpan<Rgba> previous = default;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<Rgba> row = matrix.GetRow(y);
            for (int x = 0; x < width; x++)
            {
                int i = (y * width) + x;
                if (x > 0 && Joins(i - 1, i, row[x - 1], row[x]))
                {
                    Union(parent, i - 1, i);
                }

                if (y > 0 && Joins(i - width, i, previous[x], row[x]))
                {
                    Union(parent, i - width, i);
                }
            }

            previous = row;
        }

        return parent;
    }

    // A pixel is a transition (anti-aliasing) when, along some axis, the pixels two steps away on either side are
    // flat (within min(1, step ÷ 10) ΔE00 of the pixel one step further out) and the step is larger than the
    // tolerance. The step is the larger of the jump between the two sides (a short ramp between two plateaus) and
    // how far the pixel stands out from both (a ridge: the cross-section of a thin stroke, whose anti-aliasing
    // would otherwise chain the two sides together). A smooth gradient changes as much per step on the plateau side
    // as anywhere else, so it is not a transition.
    private bool[] FindTransitions(PixelMatrix matrix, int width, int height, SimilarityCache similar)
    {
        bool[] transitional = new bool[width * height];
        (int Dx, int Dy)[] axes = [(1, 0), (0, 1), (1, 1), (1, -1)];
        Rgba At(int x, int y) => matrix[x, y];
        bool In(int x, int y) => (uint)x < (uint)width && (uint)y < (uint)height;

        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<Rgba> row = matrix.GetRow(y);
            for (int x = 0; x < width; x++)
            {
                Rgba p = row[x];
                foreach ((int dx, int dy) in axes)
                {
                    if (!In(x - (3 * dx), y - (3 * dy)) || !In(x + (3 * dx), y + (3 * dy)))
                    {
                        continue;
                    }

                    Rgba before = At(x - dx, y - dy), after = At(x + dx, y + dy);
                    if (p == before && p == after)
                    {
                        continue;   // flat here: the common case, decided without any ΔE
                    }

                    Rgba a = At(x - (2 * dx), y - (2 * dy)), a2 = At(x - (3 * dx), y - (3 * dy));
                    Rgba b = At(x + (2 * dx), y + (2 * dy)), b2 = At(x + (3 * dx), y + (3 * dy));
                    // A ramp between two different plateaus, or a ridge (a thin stroke) standing out from both sides.
                    double jump = similar.Distance(a, b);
                    double ridge = Math.Min(similar.Distance(p, a), similar.Distance(p, b));
                    double step = Math.Max(jump, ridge);
                    double flat = Math.Min(1.0, 0.1 * step);
                    if (step > _tolerance && similar.Distance(a, a2) <= flat && similar.Distance(b, b2) <= flat)
                    {
                        transitional[(y * width) + x] = true;
                        break;
                    }
                }
            }
        }

        return transitional;
    }

    private static int Find(int[] parent, int i)
    {
        while (parent[i] != i)
        {
            parent[i] = parent[parent[i]];   // path halving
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
            // Smaller index becomes the root: the outcome is a function of the pixels alone.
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

    // ΔE00 is costly and real mock-ups repeat a small palette, so verdicts are cached per colour pair.
    private sealed class SimilarityCache(double tolerance)
    {
        private readonly Dictionary<ulong, bool> _verdicts = [];
        private readonly Dictionary<uint, Lab> _labs = [];

        public bool Test(Rgba a, Rgba b)
        {
            uint pa = Pack(a);
            uint pb = Pack(b);
            if (pa == pb)
            {
                return true;
            }

            if (a.A == 0 || b.A == 0)
            {
                return a.A == 0 && b.A == 0;
            }

            if (Math.Abs(a.A - b.A) > AlphaTolerance)
            {
                return false;
            }

            ulong key = pa < pb ? ((ulong)pa << 32) | pb : ((ulong)pb << 32) | pa;
            if (!_verdicts.TryGetValue(key, out bool verdict))
            {
                verdict = DeltaE.Ciede2000(LabOf(pa, a), LabOf(pb, b)) <= tolerance;
                _verdicts.Add(key, verdict);
            }

            return verdict;
        }

        private readonly Dictionary<ulong, double> _distances = [];

        // ΔE00 between two colours (alpha ignored; transparency is handled by Test), cached per pair.
        public double Distance(Rgba a, Rgba b)
        {
            uint pa = Pack(a), pb = Pack(b);
            if (pa == pb)
            {
                return 0;
            }

            ulong key = pa < pb ? ((ulong)pa << 32) | pb : ((ulong)pb << 32) | pa;
            if (!_distances.TryGetValue(key, out double d))
            {
                d = DeltaE.Ciede2000(LabOf(pa, a), LabOf(pb, b));
                _distances.Add(key, d);
            }

            return d;
        }

        private static uint Pack(Rgba c) => ((uint)c.R << 24) | ((uint)c.G << 16) | ((uint)c.B << 8) | c.A;

        private Lab LabOf(uint packed, Rgba c)
        {
            if (!_labs.TryGetValue(packed, out Lab lab))
            {
                lab = Lab.FromSrgb(c.R, c.G, c.B);
                _labs.Add(packed, lab);
            }

            return lab;
        }
    }

    private sealed class Accumulator(int scanIndex, int x, int y)
    {
        private long _r;
        private long _g;
        private long _b;
        private long _a;
        private int _maxX = x;
        private int _maxY = y;

        public int ScanIndex { get; } = scanIndex;

        public int MinX { get; private set; } = x;

        public int MinY { get; } = y;

        public int Count { get; private set; }

        public List<PixelRun> Runs { get; } = [];

        public Box Bounds => new(MinX, MinY, _maxX - MinX + 1, _maxY - MinY + 1);

        public Color Mean => new(Round(_r), Round(_g), Round(_b), Round(_a));

        public void Add(int x, int y, Rgba c)
        {
            Count++;
            _r += c.R;
            _g += c.G;
            _b += c.B;
            _a += c.A;
            MinX = Math.Min(MinX, x);
            _maxX = Math.Max(_maxX, x);
            _maxY = Math.Max(_maxY, y);
        }

        // Half up, in integers: floor((2·sum + n) / 2n).
        private byte Round(long sum) => (byte)(((2 * sum) + Count) / (2L * Count));
    }
}
