using System.Globalization;
using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Content;
using Uxc.Primitives.Segmentation;

namespace Uxc.Primitives.Background;

/// <summary>What a large uniform region is (constitution § Background Recognition; FR-040).</summary>
public enum BackgroundRole
{
    /// <summary>The page itself: the region the image frame shows. Suppressed as background (FR-042).</summary>
    PageBackground,

    /// <summary>The fill of a container holding several things, inset from its edges. Suppressed as background.</summary>
    ContainerBackground,

    /// <summary>The inside of a control: a control-sized region holding at most one thing. Never suppressed.</summary>
    ControlInterior,

    /// <summary>A region holding nothing that is no control interior either. Never suppressed (it may be a text area).</summary>
    EmptyRegion,
}

/// <summary>How a nested structure is told apart from the equal fill around it.</summary>
public enum SeparatorKind
{
    /// <summary>A soft drop shadow: a ramp at least three pixels wide, darkest at the structure's edge.</summary>
    Shadow,

    /// <summary>A faint line one or two pixels wide, within the segmentation tolerance of the fill (a ΔE00 1.6 border).</summary>
    FaintBorder,
}

/// <summary>
/// A structure of the same fill nested in a large uniform region and told apart from it only by a latent separator
/// (tasks.md T105), which segmentation chained into the region: the box it encloses, and what separates it.
/// </summary>
/// <param name="Bounds">The structure's box (for a faint border, the border included; for a shadow, the box inside it).</param>
/// <param name="Separator">What tells it apart.</param>
/// <param name="Sides">How many of the four sides show the separator (3 or 4).</param>
/// <param name="Items">The things it holds (text lines, icons or images, boxes).</param>
/// <param name="Thickness">The separator's median thickness in pixels (a faint border's width; a shadow's ramp).</param>
public sealed record NestedStructure(Box Bounds, SeparatorKind Separator, int Sides, int Items, int Thickness);

/// <summary>The classification of one large uniform region (FR-040–FR-042).</summary>
/// <param name="RegionId">The region (its <c>px:</c> id).</param>
/// <param name="Bounds">The region's bounds.</param>
/// <param name="Fill">Its commonest colour.</param>
/// <param name="Role">What it is.</param>
/// <param name="Reason">Why, with the evidence measured; the ledger reason when it is suppressed.</param>
/// <param name="Nested">Equal-fill structures inside it, outermost first; only page and container backgrounds have any.</param>
public sealed record BackgroundClassification(ElementId RegionId, Box Bounds, Color Fill, BackgroundRole Role, string Reason, IReadOnlyList<NestedStructure> Nested)
{
    /// <summary>True for page and container backgrounds: the only roles recorded as <c>SuppressedBackground</c>.</summary>
    public bool Suppressed => Role is BackgroundRole.PageBackground or BackgroundRole.ContainerBackground;
}

/// <summary>
/// Classifies the large uniform regions of a page (tasks.md T105; constitution § Background Recognition; FR-040–FR-042) as
/// page background, container background, control interior or empty region, from what they hold, their boundaries, the
/// whitespace structure inside them, their layout and their repetition. The largest white region is never assumed to be the
/// only background: equal-fill structures nested in it are traced and reported.
/// </summary>
/// <remarks>
/// <para>
/// <b>Candidates.</b> A region at least 16 × 16 px (at 1×; lengths scale with the scale factor) whose commonest colour covers
/// at least 80 % of its non-edge pixels and that is no gradient.
/// </para>
/// <para>
/// <b>Items.</b> What a region holds directly: the regions whose surrounding region (<see cref="BoundaryAnalysis.ParentId"/>)
/// it is, counted as one item per text line, per icon or image blob, and per box (a border ring counts with its box).
/// </para>
/// <para>
/// <b>Roles</b>, in order:
/// <list type="number">
/// <item><b>Page background</b>: it shows in at least half of the image frame, or in a quarter while covering a fifth of the
/// image (content may cover most of a page; a page below a header shows in less of the frame).
/// More than one region can qualify (a split page); the largest one is not assumed to be the only one.</item>
/// <item><b>Control interior</b>: control-sized (at most 64 px tall, at least as wide as tall) holding one to four items (a
/// button's icon and label, a field's icon, value and indicator; a run of identical items on one row, such as a password's
/// mask dots, counts once); or holding nothing, when bordered or repeated (other
/// candidates of its size and fill). A bar holding more is a container (a toolbar).</item>
/// <item><b>Container background</b>: holding two or more items, all inset at least 8 px from its edges.</item>
/// <item><b>Empty region</b>: holding nothing. Otherwise (items not inset, or one item in a tall region) it is classified a
/// control interior, which is not suppressed: the grammar decides.</item>
/// </list>
/// Only page and container backgrounds are suppressed, and their reason states the evidence (FR-042).
/// </para>
/// <para>
/// <b>Nested equal-fill structures</b>, inside page and container backgrounds: the region's own pixels that differ from its
/// fill by ΔE00 ≥ 0.5 (anti-aliased edge pixels excluded) are labelled into connected sets. A set is a separator when it is a
/// hollow ring at least 16 × 16 px: three or four of its sides show it on at least 80 % of the rows (columns) across their
/// middle 60 %, and its interior is clear of it. A ring one or two pixels thick is a faint border, and the structure includes
/// it; a wider one is a shadow, and the structure is the box on its sharper side (a drop shadow is darkest, and steepest,
/// against its box). A structure must be mostly the region's own pixels (else it is another region, already separate, whose
/// shadow fades into this one) and hold at least one item.
/// </para>
/// <para>Deterministic: regions are taken in id order, rings in (top, left) order, and every measurement is exact.</para>
/// </remarks>
public sealed class BackgroundClassifier
{
    /// <summary>The smallest candidate side at 1×.</summary>
    public const int MinSide = 16;

    /// <summary>The tallest control interior at 1×.</summary>
    public const int ControlMaxHeight = 64;

    /// <summary>The most items a control interior holds (an icon, a value or placeholder, an indicator, a clear mark).</summary>
    public const int ControlMaxItems = 4;

    /// <summary>
    /// The padding a container keeps around what it holds, at 1× (cards and panels keep 12–40 px; a list box's scroll marks or
    /// a field's icon sit within 4 px of its edge).
    /// </summary>
    public const int ContainerPadding = 8;

    /// <summary>The ΔE00 from the fill above which a region's pixel can belong to a latent separator.</summary>
    public const double SeparatorDeltaE = 0.5;

    private readonly double _tolerance;
    private readonly double _scale;

    /// <summary>Creates the classifier from the segmentation settings and the mock-up's scale factor.</summary>
    public BackgroundClassifier(SegmentationConfig config, double scaleFactor = 1)
    {
        ArgumentNullException.ThrowIfNull(config);
        _tolerance = config.DeltaE00Tolerance;
        _scale = scaleFactor;
    }

    /// <summary>Classifies every large uniform region of <paramref name="map"/>, in region id order.</summary>
    public IReadOnlyList<BackgroundClassification> Classify(PixelMatrix matrix, RegionMap map, IReadOnlyList<BoundaryAnalysis> boundaries, ContentClassification content)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(boundaries);
        ArgumentNullException.ThrowIfNull(content);

        Dictionary<ElementId, BoundaryAnalysis> analysis = boundaries.ToDictionary(a => a.RegionId);
        Dictionary<ElementId, string> itemKey = ItemKeys(map, analysis, content);
        Dictionary<ElementId, int> index = [];
        for (int i = 0; i < map.Regions.Count; i++)
        {
            index[map.Regions[i].Id] = i;
        }

        // The items each region holds directly: (key, bounds) per item.
        Dictionary<ElementId, Dictionary<string, Box>> held = [];
        foreach (Region r in map.Regions)
        {
            if (analysis[r.Id].ParentId is ElementId parent && itemKey.TryGetValue(r.Id, out string? key))
            {
                Dictionary<string, Box> items = held.TryGetValue(parent, out Dictionary<string, Box>? found) ? found : held[parent] = [];
                items[key] = items.TryGetValue(key, out Box b) ? b.Union(r.Bounds) : r.Bounds;
            }
        }

        int min = Px(MinSide);
        List<(Region Region, Color Fill)> candidates = [];
        foreach (Region r in map.Regions)
        {
            if (r.Bounds.Width >= min && r.Bounds.Height >= min && analysis[r.Id].Gradient is null && analysis[r.Id].BorderOf is null
                && Mode(matrix, map, r, index[r.Id]) is (Color fill, double share) && share >= 0.8)
            {
                candidates.Add((r, fill));
            }
        }

        List<BackgroundClassification> result = [];
        foreach ((Region r, Color fill) in candidates)
        {
            Dictionary<string, Box> items = held.GetValueOrDefault(r.Id) ?? [];
            BoundaryAnalysis a = analysis[r.Id];
            int repeats = candidates.Count(o => o.Region.Id != r.Id && Near(o.Region.Bounds.Width, r.Bounds.Width) && Near(o.Region.Bounds.Height, r.Bounds.Height)
                && DeltaE.Ciede2000(o.Fill, fill) <= _tolerance);
            (BackgroundRole role, string reason) = Role(map, r, a, items, repeats);
            IReadOnlyList<NestedStructure> nested = role is BackgroundRole.PageBackground or BackgroundRole.ContainerBackground
                ? Nested(matrix, map, r, index[r.Id], fill, held, itemKey)
                : [];
            if (nested.Count > 0)
            {
                reason += string.Create(CultureInfo.InvariantCulture, $"; {nested.Count} nested equal-fill structure{(nested.Count == 1 ? "" : "s")} ({string.Join(", ", nested.Select(n => $"{n.Separator} {n.Bounds}"))})");
            }

            result.Add(new BackgroundClassification(r.Id, r.Bounds, fill, role, reason, nested));
        }

        return result;
    }

    private int Px(int cssPx) => (int)Math.Round(cssPx * _scale);

    private static bool Near(int a, int b) => Math.Abs(a - b) <= Math.Max(2, 0.05 * Math.Max(a, b));

    private (BackgroundRole Role, string Reason) Role(RegionMap map, Region r, BoundaryAnalysis a, Dictionary<string, Box> items, int repeats)
    {
        Box b = r.Bounds;
        string held = items.Count == 1 ? "1 item" : $"{items.Count} items";
        string bordered = a.Border is not null ? "bordered" : "unbordered";
        string repeated = repeats > 0 ? $"repeated ×{repeats + 1}" : "not repeated";

        // Page: what the image frame shows.
        double frame = FrameShare(map, r), area = r.PixelCount / ((double)map.Width * map.Height);
        if (frame >= 0.5 || (frame >= 0.25 && area >= 0.2))
        {
            return (BackgroundRole.PageBackground, Invariant($"page-background: shows in {frame * 100:0}% of the image frame and covers {area * 100:0}% of the image; holds {held}"));
        }

        bool controlSized = b.Height <= Px(ControlMaxHeight) && b.Width >= b.Height;
        int distinct = Runs(items.Values);
        if (controlSized && ((distinct is >= 1 and <= ControlMaxItems) || (items.Count == 0 && (a.Border is not null || repeats > 0))))
        {
            return (BackgroundRole.ControlInterior, Invariant($"control-interior: {b.Width}×{b.Height}px, control-sized; holds {held}; {bordered}; {repeated}"));
        }

        if (items.Count >= 2)
        {
            Box content = items.Values.Aggregate((x, y) => x.Union(y));
            int inset = Math.Min(Math.Min(content.X - b.X, content.Y - b.Y), Math.Min(b.Right - content.Right, b.Bottom - content.Bottom));
            if (inset >= Px(ContainerPadding))
            {
                string shadow = a.Shadows.Count > 0 ? "shadowed" : "no shadow";
                return (BackgroundRole.ContainerBackground, Invariant($"container-background: holds {held} inset {inset}px or more from every edge; {bordered}; {shadow}; {repeated}"));
            }

            return (BackgroundRole.ControlInterior, Invariant($"control-interior: holds {held} reaching within {Math.Max(0, inset)}px of its edge (no container padding); {bordered}"));
        }

        return items.Count == 0
            ? (BackgroundRole.EmptyRegion, Invariant($"empty-region: {b.Width}×{b.Height}px holding nothing; {bordered}; {repeated}"))
            : (BackgroundRole.ControlInterior, Invariant($"control-interior: {b.Width}×{b.Height}px holding {held}; {bordered}"));
    }

    // Items, with each run of identical items on one row (a password's mask dots, a rating's stars) counted once.
    private int Runs(IEnumerable<Box> items)
    {
        int tolerance = Px(1);
        List<Box> firsts = [];
        foreach (Box i in items.OrderBy(i => i.Y).ThenBy(i => i.X))
        {
            if (!firsts.Any(f => Math.Abs(f.Width - i.Width) <= tolerance && Math.Abs(f.Height - i.Height) <= tolerance && Math.Abs(f.Y - i.Y) <= tolerance))
            {
                firsts.Add(i);
            }
        }

        return firsts.Count;
    }

    private static string Invariant(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    // The share of the image's outermost pixels that are the region's.
    private static double FrameShare(RegionMap map, Region r)
    {
        Box b = r.Bounds;
        if (b.X > 0 && b.Y > 0 && b.Right < map.Width && b.Bottom < map.Height)
        {
            return 0;
        }

        int hits = 0, total = 0;
        void At(int x, int y)
        {
            total++;
            hits += map.RegionAt(x, y).Id == r.Id ? 1 : 0;
        }

        for (int x = 0; x < map.Width; x++)
        {
            At(x, 0);
            At(x, map.Height - 1);
        }

        for (int y = 1; y < map.Height - 1; y++)
        {
            At(0, y);
            At(map.Width - 1, y);
        }

        return total == 0 ? 0 : hits / (double)total;
    }

    // One key per item: a text line, an icon or image blob, or a box (a ring counts with the box it borders).
    private static Dictionary<ElementId, string> ItemKeys(RegionMap map, Dictionary<ElementId, BoundaryAnalysis> analysis, ContentClassification content)
    {
        Dictionary<ElementId, string> keys = [];
        foreach (TextLine line in content.Lines)
        {
            foreach (ElementId m in line.Members)
            {
                keys[m] = "line " + line.Index.ToString(CultureInfo.InvariantCulture);
            }
        }

        foreach (ContentBlob blob in content.Blobs.Where(b => b.Kind is ContentKind.Icon or ContentKind.Image))
        {
            foreach (ElementId m in blob.Members)
            {
                keys.TryAdd(m, "blob " + blob.Index.ToString(CultureInfo.InvariantCulture));
            }
        }

        foreach (Region r in map.Regions)
        {
            keys.TryAdd(r.Id, "box " + (analysis[r.Id].BorderOf ?? r.Id).ToString());
        }

        return keys;
    }

    // The region's commonest non-edge colour and its share of the non-edge pixels (sampled on a grid for large regions).
    private static (Color Fill, double Share)? Mode(PixelMatrix m, RegionMap map, Region r, int index)
    {
        int step = Math.Max(1, (int)Math.Sqrt(r.PixelCount / 40_000.0));
        Dictionary<Color, int> counts = [];
        int total = 0;
        foreach (PixelRun run in r.Runs)
        {
            if (run.Y % step != 0)
            {
                continue;
            }

            for (int x = run.X; x < run.X + run.Length; x++)
            {
                if (x % step != 0 || map.IsEdgePixel(x, run.Y) || map.RegionIndexAt(x, run.Y) != index)
                {
                    continue;
                }

                Rgba p = m[x, run.Y];
                Color c = new(p.R, p.G, p.B);
                counts[c] = counts.GetValueOrDefault(c) + 1;
                total++;
            }
        }

        if (total == 0)
        {
            return null;
        }

        KeyValuePair<Color, int> top = counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key.R).ThenBy(kv => kv.Key.G).ThenBy(kv => kv.Key.B).First();
        return (top.Key, top.Value / (double)total);
    }

    // Equal-fill structures nested in the region, told apart by a latent separator chained into it.
    private List<NestedStructure> Nested(PixelMatrix m, RegionMap map, Region r, int index, Color fill, Dictionary<ElementId, Dictionary<string, Box>> held, Dictionary<ElementId, string> itemKey)
    {
        Box b = r.Bounds;
        int w = b.Width, h = b.Height;
        bool[] mask = new bool[w * h];
        Dictionary<Color, bool> differs = [];
        foreach (PixelRun run in r.Runs)
        {
            for (int x = run.X; x < run.X + run.Length; x++)
            {
                if (map.IsEdgePixel(x, run.Y) || map.RegionIndexAt(x, run.Y) != index)
                {
                    continue;
                }

                Rgba p = m[x, run.Y];
                Color c = new(p.R, p.G, p.B);
                if (!differs.TryGetValue(c, out bool d))
                {
                    differs[c] = d = DeltaE.Ciede2000(c, fill) >= SeparatorDeltaE;
                }

                mask[((run.Y - b.Y) * w) + (x - b.X)] = d;
            }
        }

        // Connected sets (8-connectivity), in scan order.
        int[] label = new int[w * h];
        List<(Box Bounds, int Count)> sets = [];
        Queue<int> queue = new();
        for (int i = 0; i < mask.Length; i++)
        {
            if (!mask[i] || label[i] != 0)
            {
                continue;
            }

            int id = sets.Count + 1, minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1, count = 0;
            label[i] = id;
            queue.Enqueue(i);
            while (queue.TryDequeue(out int k))
            {
                int x = k % w, y = k / w;
                count++;
                (minX, minY, maxX, maxY) = (Math.Min(minX, x), Math.Min(minY, y), Math.Max(maxX, x), Math.Max(maxY, y));
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if ((uint)nx < (uint)w && (uint)ny < (uint)h && mask[(ny * w) + nx] && label[(ny * w) + nx] == 0)
                        {
                            label[(ny * w) + nx] = id;
                            queue.Enqueue((ny * w) + nx);
                        }
                    }
                }
            }

            sets.Add((new Box(b.X + minX, b.Y + minY, maxX - minX + 1, maxY - minY + 1), count));
        }

        // Every region's items, for what a structure holds (any depth: the structure is not a region of its own yet).
        (string Key, Box Bounds)[] everything = [.. map.Regions.Where(o => o.Id != r.Id && itemKey.ContainsKey(o.Id)).Select(o => (itemKey[o.Id], o.Bounds))];
        List<NestedStructure> found = [];
        int min = Px(MinSide);
        for (int s = 0; s < sets.Count; s++)
        {
            Box ring = sets[s].Bounds;
            if (ring.Width < min || ring.Height < min)
            {
                continue;
            }

            if (Ring(m, label, s + 1, b, ring) is not (Box box, SeparatorKind kind, int sides, int thickness))
            {
                continue;
            }

            int items = everything.Where(e => box.Contains(e.Bounds)).Select(e => e.Key).Distinct(StringComparer.Ordinal).Count();
            if (items > 0 && OwnShare(map, index, box) >= 0.5)
            {
                found.Add(new NestedStructure(box, kind, sides, items, thickness));
            }
        }

        return [.. found.OrderBy(n => n.Bounds.Y).ThenBy(n => n.Bounds.X).ThenByDescending(n => n.Bounds.Area)];
    }

    // The share of the box's pixels (on a grid) that are region `index`'s.
    private static double OwnShare(RegionMap map, int index, Box box)
    {
        int step = Math.Max(1, (int)Math.Sqrt(box.Area / 10_000.0)), own = 0, total = 0;
        for (int y = box.Y; y < box.Bottom; y += step)
        {
            for (int x = box.X; x < box.Right; x += step)
            {
                total++;
                own += map.RegionIndexAt(x, y) == index ? 1 : 0;
            }
        }

        return total == 0 ? 0 : own / (double)total;
    }

    // Whether set `id` is a hollow ring around `ring`, and the structure it separates.
    private static (Box Box, SeparatorKind Kind, int Sides, int Thickness)? Ring(PixelMatrix m, int[] label, int id, Box region, Box ring)
    {
        int w = region.Width;
        bool In(int x, int y) => region.Contains(x, y) && label[((y - region.Y) * w) + (x - region.X)] == id;
        int bandX = Math.Max(1, ring.Width / 4), bandY = Math.Max(1, ring.Height / 4);

        // Per side: over the middle 60 %, the outermost and innermost set pixel within the band, and the steps at both.
        int Sample(int length) => Math.Max(3, Math.Min(25, length / 4));
        (int Covered, List<int> Outer, List<int> Inner, double OuterStep, double InnerStep) Side(bool vertical, bool far)
        {
            int length = vertical ? ring.Height : ring.Width, n = Sample(length), covered = 0;
            List<int> outer = [], inner = [];
            double outerStep = 0, innerStep = 0;
            for (int k = 0; k < n; k++)
            {
                int along = (vertical ? ring.Y : ring.X) + (int)(length * (0.2 + (0.6 * k / Math.Max(1, n - 1))));
                int band = vertical ? bandX : bandY;
                int start = vertical ? (far ? ring.Right - 1 : ring.X) : (far ? ring.Bottom - 1 : ring.Y), dir = far ? -1 : 1;
                int? first = null, last = null;
                for (int t = 0; t < band; t++)
                {
                    int across = start + (dir * t);
                    (int x, int y) = vertical ? (across, along) : (along, across);
                    if (In(x, y))
                    {
                        first ??= across;
                        last = across;
                    }
                    else if (last is not null)
                    {
                        break;   // the band ends at the first gap after the ring
                    }
                }

                if (first is int o && last is int i)
                {
                    covered++;
                    outer.Add(o);
                    inner.Add(i);
                    outerStep += Step(m, vertical, along, o, o - dir);
                    innerStep += Step(m, vertical, along, i, i + dir);
                }
            }

            return (covered * 5 >= n * 4 ? 1 : 0, outer, inner, outerStep, innerStep);
        }

        var left = Side(true, false);
        var right = Side(true, true);
        var top = Side(false, false);
        var bottom = Side(false, true);
        int sides = left.Covered + right.Covered + top.Covered + bottom.Covered;
        if (sides < 3)
        {
            return null;
        }

        // Hollow: the inside of the ring (a quarter in from every side) holds none of it.
        Box inside = new(ring.X + bandX, ring.Y + bandY, Math.Max(1, ring.Width - (2 * bandX)), Math.Max(1, ring.Height - (2 * bandY)));
        for (int y = inside.Y; y < inside.Bottom; y += Math.Max(1, inside.Height / 16))
        {
            for (int x = inside.X; x < inside.Right; x++)
            {
                if (In(x, y))
                {
                    return null;
                }
            }
        }

        // Thickness: a faint border is 1–2 px; anything wider is a shadow.
        var all = new[] { left, right, top, bottom }.Where(s => s.Covered == 1).ToArray();
        int thickness = Median([.. all.SelectMany(s => s.Outer.Zip(s.Inner, (o, i) => Math.Abs(i - o) + 1))]);
        SeparatorKind kind = thickness <= 2 ? SeparatorKind.FaintBorder : SeparatorKind.Shadow;

        // The structure's edge per side: a faint border is part of it (the outer edge); a shadow lies on the gentler side
        // of the steeper step, so the structure is beyond the steeper one. A side without the separator keeps the ring's edge.
        int Edge((int Covered, List<int> Outer, List<int> Inner, double OuterStep, double InnerStep) s, int ringEdge, int dir)
        {
            if (s.Covered == 0)
            {
                return ringEdge;
            }

            return kind == SeparatorKind.FaintBorder || s.OuterStep > s.InnerStep ? Median([.. s.Outer]) : Median([.. s.Inner]) + dir;
        }

        int x0 = Edge(left, ring.X, 1), x1 = Edge(right, ring.Right - 1, -1), y0 = Edge(top, ring.Y, 1), y1 = Edge(bottom, ring.Bottom - 1, -1);
        return x1 > x0 && y1 > y0 ? (new Box(x0, y0, x1 - x0 + 1, y1 - y0 + 1), kind, sides, thickness) : null;
    }

    // ΔE00 between the pixel at `a` and the one at `b` across the side (`along` fixed).
    private static double Step(PixelMatrix m, bool vertical, int along, int a, int b)
    {
        (int ax, int ay) = vertical ? (a, along) : (along, a);
        (int bx, int by) = vertical ? (b, along) : (along, b);
        if ((uint)bx >= (uint)m.Width || (uint)by >= (uint)m.Height)
        {
            return 0;
        }

        Rgba p = m[ax, ay], q = m[bx, by];
        return DeltaE.Ciede2000(new Color(p.R, p.G, p.B), new Color(q.R, q.G, q.B));
    }

    private static int Median(int[] values)
    {
        if (values.Length == 0)
        {
            return 0;
        }

        Array.Sort(values);
        return values[values.Length / 2];
    }
}
