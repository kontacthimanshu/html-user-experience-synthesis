using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Primitives.Shapes;
using Uxc.Vom;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Controls;

/// <summary>A connected group of mark pixels (8-connectivity), in device px.</summary>
/// <param name="X">Left.</param>
/// <param name="Y">Top.</param>
/// <param name="Width">Width.</param>
/// <param name="Height">Height.</param>
/// <param name="Area">Number of pixels.</param>
internal readonly record struct Blob(int X, int Y, int Width, int Height, int Area)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;

    public double CenterX => X + (Width / 2.0);

    public double CenterY => Y + (Height / 2.0);

    /// <summary>Shorter side ÷ longer side.</summary>
    public double Squareness => Math.Min(Width, Height) / (double)Math.Max(Width, Height);

    /// <summary>Pixels ÷ bounding-box area.</summary>
    public double Fill => Area / (double)(Width * Height);

    public override string ToString() => $"{Width}×{Height}px at ({X}, {Y})";
}

/// <summary>
/// An element's interior as pixels: the region inside its shape (rounded rectangle or circle) inset past its border and
/// anti-aliased edge, the background (the most frequent colour along its inner edge) and the <em>marks</em>, the pixels that differ from
/// that background by at least <see cref="ControlPixels.MarkDeltaE"/> ΔE00 (dots, checks, knobs, glyphs, highlights).
/// </summary>
internal sealed class Interior
{
    private readonly bool[] _mark;
    private readonly bool[] _inside;
    private readonly Lazy<(bool[] Mask, IReadOnlyList<Blob> Blobs)> _cores;

    internal Interior(Box region, Color background, bool[] inside, bool[] mark, IReadOnlyList<Blob> blobs, Color[] rowBackground, int[] rowInk, Func<(bool[], IReadOnlyList<Blob>)> cores)
    {
        _cores = new(cores);
        Region = region;
        Background = background;
        _inside = inside;
        _mark = mark;
        Blobs = blobs;
        RowBackground = rowBackground;
        RowInk = rowInk;
    }

    /// <summary>The inset region, device px.</summary>
    public Box Region { get; }

    /// <summary>The interior's dominant colour.</summary>
    public Color Background { get; }

    /// <summary>Mark blobs, largest first (then top, then left).</summary>
    public IReadOnlyList<Blob> Blobs { get; }

    /// <summary>
    /// Blobs of the marks' <em>cores</em>: the pixels at least <see cref="ControlPixels.CoreDeltaL"/> CIELAB lightness from the
    /// background. Subpixel (LCD) anti-aliasing tints the rims of small dark marks yellow and cyan, which pass the ΔE00 mark
    /// test and bridge neighbouring marks 1–2 px apart (login-basic's password dots); their lightness stays near the background's.
    /// </summary>
    public IReadOnlyList<Blob> CoreBlobs => _cores.Value.Blobs;

    /// <summary>Whether absolute pixel (<paramref name="x"/>, <paramref name="y"/>) belongs to a mark's core.</summary>
    public bool IsCore(int x, int y) =>
        Region.Contains(x, y) && _cores.Value.Mask[((y - Region.Y) * Region.Width) + (x - Region.X)];

    /// <summary>Per row of the region: the row's dominant colour over its left 85 % (clear of any scrollbar).</summary>
    public Color[] RowBackground { get; }

    /// <summary>Per row: the number of pixels over its left 85 % that differ from the row's own dominant colour (ink).</summary>
    public int[] RowInk { get; }

    /// <summary>Whether absolute pixel (<paramref name="x"/>, <paramref name="y"/>) is a mark.</summary>
    public bool IsMark(int x, int y) =>
        Region.Contains(x, y) && _mark[((y - Region.Y) * Region.Width) + (x - Region.X)];

    /// <summary>Whether absolute pixel (<paramref name="x"/>, <paramref name="y"/>) lies inside the shape (within its rounded corners).</summary>
    public bool IsInside(int x, int y) =>
        Region.Contains(x, y) && _inside[((y - Region.Y) * Region.Width) + (x - Region.X)];

    /// <summary>The number of marks inside <paramref name="box"/>.</summary>
    public int MarksIn(Box box)
    {
        int n = 0;
        if (box.Intersect(Region) is not Box b)
        {
            return 0;
        }

        for (int y = b.Y; y < b.Bottom; y++)
        {
            for (int x = b.X; x < b.Right; x++)
            {
                n += IsMark(x, y) ? 1 : 0;
            }
        }

        return n;
    }

    /// <summary>The marks of row <paramref name="y"/> of <paramref name="blob"/>: its leftmost-to-rightmost extent in that row.</summary>
    public int RowWidth(Blob blob, int y)
    {
        int left = -1, right = -1;
        for (int x = blob.X; x < blob.Right; x++)
        {
            if (IsMark(x, y))
            {
                left = left < 0 ? x : left;
                right = x;
            }
        }

        return left < 0 ? 0 : right - left + 1;
    }
}

/// <summary>A horizontal track found by scanning the pixels along an element's centre row.</summary>
/// <param name="Left">First track column.</param>
/// <param name="Right">Last track column.</param>
/// <param name="Row">The scanned row.</param>
/// <param name="Thickness">The track's thickness: the lower quartile of the column extents (clear of any thumb).</param>
/// <param name="Top">Per column from <paramref name="Left"/>: the topmost non-background row of the run through <paramref name="Row"/>.</param>
/// <param name="Bottom">Per column: the bottommost such row.</param>
/// <param name="Background">The colour around the track.</param>
internal sealed record Track(int Left, int Right, int Row, int Thickness, int[] Top, int[] Bottom, Color Background)
{
    public int Length => Right - Left + 1;

    public int Extent(int x) => Bottom[x - Left] - Top[x - Left] + 1;
}

/// <summary>
/// Pixel measurements behind the control features (tasks.md T083). Every result is deterministic and cached per
/// context and element; without <see cref="InferenceContext.Pixels"/> they report nothing.
/// </summary>
internal static class ControlPixels
{
    /// <summary>The ΔE00 from the background from which a pixel is a mark.</summary>
    public const double MarkDeltaE = 12;

    /// <summary>The CIELAB lightness difference from the background from which a mark pixel belongs to its core.</summary>
    public const double CoreDeltaL = 20;

    /// <summary>The ΔE00 from the surroundings from which a pixel belongs to a track: tracks are often a faint grey.</summary>
    public const double TrackDeltaE = 3;

    private static readonly ConditionalWeakTable<InferenceContext, ConcurrentDictionary<(ElementId, int), Interior?>> Interiors = [];

    private static readonly ConditionalWeakTable<InferenceContext, ConcurrentDictionary<ElementId, Track?>> Tracks = [];

    private static readonly ConcurrentDictionary<uint, Lab> LabCache = new();

    /// <summary>A pixel as a colour (alpha dropped).</summary>
    public static Color At(PixelMatrix m, int x, int y)
    {
        Rgba p = m[x, y];
        return new Color(p.R, p.G, p.B);
    }

    /// <summary>CIEDE2000 between two colours, with a cache of Lab values.</summary>
    public static double Distance(Color a, Color b) =>
        a == b ? 0 : DeltaE.Ciede2000(Lab(a), Lab(b));

    private static Lab Lab(Color c) => LabCache.GetOrAdd(((uint)c.R << 16) | ((uint)c.G << 8) | c.B, _ => c.ToLab());

    /// <summary>The WCAG relative luminance of a colour (0 black – 1 white).</summary>
    public static double Luminance(Color c)
    {
        static double Ch(byte v)
        {
            double s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Ch(c.R)) + (0.7152 * Ch(c.G)) + (0.0722 * Ch(c.B));
    }

    /// <summary>The Lab hue of <paramref name="colour"/> in degrees (0–360) and its chroma.</summary>
    public static (double Hue, double Chroma) HueOf(Color colour)
    {
        Lab lab = colour.ToLab();
        double hue = Math.Atan2(lab.B, lab.A) * 180 / Math.PI;
        return (hue < 0 ? hue + 360 : hue, Math.Sqrt((lab.A * lab.A) + (lab.B * lab.B)));
    }

    /// <summary>
    /// The colour of <paramref name="e"/>'s edge: the commonest first hit of <see cref="EdgeRays"/> (its outline, or its fill
    /// when it has no outline), null when every ray runs out.
    /// </summary>
    public static Color? EdgeColour(VomElement e, InferenceContext c)
    {
        Dictionary<Color, int> counts = [];
        foreach ((Color colour, _) in EdgeRays(e, c).Where(r => r.Depth >= 0))
        {
            counts[colour] = counts.GetValueOrDefault(colour) + 1;
        }

        return counts.Count == 0 ? null : Mode(counts);
    }

    /// <summary>
    /// Rays cast inward from twelve points on <paramref name="e"/>'s bounds (the middle and the quarters of each side), each
    /// stopping at the first pixel that differs from the colour around it (ΔE00 ≥ 5) within a quarter of its size: that
    /// pixel's colour and its depth in px, or depth -1 when the ray runs out. Rays reach the shape's edge whatever its
    /// corners: a circle touches its bounds only at the middles of the sides. Empty without pixels.
    /// </summary>
    public static IReadOnlyList<(Color Colour, int Depth)> EdgeRays(VomElement e, InferenceContext c)
    {
        if (c.Pixels is not PixelMatrix m)
        {
            return [];
        }

        Box b = e.Bounds;
        Color around = Around(e, c);
        List<(Color, int)> rays = [];
        void Ray(int x, int y, int dx, int dy, int length)
        {
            for (int k = 0; k < length; k++, x += dx, y += dy)
            {
                if (x < 0 || y < 0 || x >= m.Width || y >= m.Height)
                {
                    break;
                }

                Color p = At(m, x, y);
                if (Distance(p, around) >= 5)
                {
                    rays.Add((p, k));
                    return;
                }
            }

            rays.Add((around, -1));
        }

        int reachX = Math.Max(1, b.Width / 4), reachY = Math.Max(1, b.Height / 4);
        foreach (double f in new[] { 0.25, 0.5, 0.75 })
        {
            int x = b.X + (int)(f * b.Width), y = b.Y + (int)(f * b.Height);
            Ray(x, b.Y, 0, 1, reachY);
            Ray(x, b.Bottom - 1, 0, -1, reachY);
            Ray(b.X, y, 1, 0, reachX);
            Ray(b.Right - 1, y, -1, 0, reachX);
        }

        return rays;
    }

    /// <summary>The WCAG contrast ratio of two colours (1–21).</summary>
    public static double ContrastRatio(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>The colour around <paramref name="e"/>: its parent's effective fill, else the commonest colour just outside it.</summary>
    public static Color Around(VomElement e, InferenceContext c)
    {
        if (c.Pixels is not PixelMatrix m)
        {
            return EffectiveFill(e, c) ?? new Color(255, 255, 255);
        }

        if (c.Parent(e) is VomElement parent && EffectiveFill(parent, c) is Color fill)
        {
            return fill;
        }

        Dictionary<Color, int> counts = [];
        Box b = e.Bounds;
        void Add(int x, int y)
        {
            if (m.Contains(x, y))
            {
                Color k = At(m, x, y);
                counts[k] = counts.GetValueOrDefault(k) + 1;
            }
        }

        for (int x = b.X - 1; x <= b.Right; x++)
        {
            Add(x, b.Y - 1);
            Add(x, b.Bottom);
        }

        for (int y = b.Y; y < b.Bottom; y++)
        {
            Add(b.X - 1, y);
            Add(b.Right, y);
        }

        return counts.Count == 0 ? new Color(255, 255, 255) : Mode(counts);
    }

    /// <summary>
    /// The corner radius to mask <paramref name="e"/>'s interior with: the shape's own (circles: half the shorter side). For an
    /// opaque region the detector gave no radius (an icon, unknown or composite region), it is estimated from how far the
    /// corner's diagonal shows the surroundings. Rectangles and inferred (latent) boxes have square corners.
    /// </summary>
    public static double ShapeRadius(VomElement e, InferenceContext c)
    {
        Box b = e.Bounds;
        double half = Math.Min(b.Width, b.Height) / 2.0;
        switch (e.PrimitiveType)
        {
            case PrimitiveType.Circle or PrimitiveType.Ellipse:
                return half;
            case PrimitiveType.RoundedRectangle:
                return Math.Min(MaxRadius(e), half);
            case PrimitiveType.Rectangle or PrimitiveType.Line:
                return 0;
        }

        if (e.BoundaryKind == Primitives.BoundaryKind.Latent)
        {
            return 0;   // an inferred white-on-white box: its corners show nothing to measure
        }

        if (c.Pixels is not PixelMatrix m)
        {
            return 0;
        }

        // Walk the diagonal in from the top-left corner while it shows the surroundings: a circular corner of radius r
        // leaves r·(1 − 1/√2) of the diagonal outside the shape.
        Color around = Around(e, c);
        int k = 0;
        while (k < half && Distance(At(m, b.X + k, b.Y + k), around) < 5)
        {
            k++;
        }

        return k == 0 ? 0 : Math.Min(half, k / (1 - (1 / Math.Sqrt(2))));
    }

    /// <summary>
    /// The interior of <paramref name="e"/> inset by <paramref name="inset"/> device px (at least its border and one pixel of
    /// anti-aliasing), or <see langword="null"/> without pixels or when nothing is left.
    /// </summary>
    public static Interior? Inside(VomElement e, InferenceContext c, double inset)
    {
        if (c.Pixels is null)
        {
            return null;
        }

        int key = (int)Math.Round(inset * 4);
        return Interiors.GetValue(c, _ => new()).GetOrAdd((e.Id, key), _ => Build(e, c, inset));
    }

    /// <summary>The standard inset: the border plus one device pixel per CSS px of scale.</summary>
    public static double EdgeInset(VomElement e, InferenceContext c) =>
        (e.Border?.Widths is Primitives.Boundaries.Sides w ? Math.Max(Math.Max(w.Top, w.Bottom), Math.Max(w.Left, w.Right)) : 0) + c.Vom.ScaleFactor;

    private static Interior? Build(VomElement e, InferenceContext c, double inset)
    {
        PixelMatrix m = c.Pixels!;
        Box b = e.Bounds;
        int i = (int)Math.Ceiling(inset);
        int w = b.Width - (2 * i), h = b.Height - (2 * i);
        if (w < 2 || h < 2)
        {
            return null;
        }

        Box region = new(b.X + i, b.Y + i, w, h);
        double radius = Math.Max(0, ShapeRadius(e, c) - i);
        bool Inside(int x, int y)
        {
            double px = x + 0.5, py = y + 0.5;
            double cx = Math.Clamp(px, region.X + radius, region.Right - radius), cy = Math.Clamp(py, region.Y + radius, region.Bottom - radius);
            return Math.Pow(px - cx, 2) + Math.Pow(py - cy, 2) <= radius * radius;
        }

        bool[] inside = new bool[w * h];
        Dictionary<Color, int> counts = [];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (Inside(region.X + x, region.Y + y))
                {
                    inside[(y * w) + x] = true;
                    Color k = At(m, region.X + x, region.Y + y);
                    counts[k] = counts.GetValueOrDefault(k) + 1;
                }
            }
        }

        if (counts.Count == 0)
        {
            return null;
        }

        // The background is the commonest colour of a thin ring just inside the interior's edge: a list box can be half
        // highlighted, but its edge shows the box's own colour, as a field's, a track's or a filled control's does.
        int ring = Math.Max(1, (int)Math.Round(1.5 * c.Vom.ScaleFactor));
        bool In(int x, int y) => x >= 0 && y >= 0 && x < w && y < h && inside[(y * w) + x];
        Dictionary<Color, int> edge = [];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (In(x, y) && !(In(x - ring, y) && In(x + ring, y) && In(x, y - ring) && In(x, y + ring)))
                {
                    Color k = At(m, region.X + x, region.Y + y);
                    edge[k] = edge.GetValueOrDefault(k) + 1;
                }
            }
        }

        Color background = Mode(edge.Count > 0 ? edge : counts);
        bool[] mark = new bool[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                mark[(y * w) + x] = inside[(y * w) + x] && Distance(At(m, region.X + x, region.Y + y), background) >= MarkDeltaE;
            }
        }

        // Per-row backgrounds and ink, over the left 85 % (a scrollbar sits at the right).
        int span = Math.Max(1, (int)Math.Round(w * 0.85));
        Color[] rowBackground = new Color[h];
        int[] rowInk = new int[h];
        for (int y = 0; y < h; y++)
        {
            Dictionary<Color, int> row = [];
            for (int x = 0; x < span; x++)
            {
                if (inside[(y * w) + x])
                {
                    Color k = At(m, region.X + x, region.Y + y);
                    row[k] = row.GetValueOrDefault(k) + 1;
                }
            }

            rowBackground[y] = row.Count == 0 ? background : Mode(row);
            for (int x = 0; x < span; x++)
            {
                if (inside[(y * w) + x] && Distance(At(m, region.X + x, region.Y + y), rowBackground[y]) >= 20)
                {
                    rowInk[y]++;
                }
            }
        }

        (bool[], IReadOnlyList<Blob>) Cores()
        {
            double l = Lab(background).L;
            bool[] core = new bool[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    core[(y * w) + x] = mark[(y * w) + x] && Math.Abs(Lab(At(m, region.X + x, region.Y + y)).L - l) >= CoreDeltaL;
                }
            }

            return (core, Components(core, w, h, region));
        }

        return new Interior(region, background, inside, mark, Components(mark, w, h, region), rowBackground, rowInk, Cores);
    }

    private static List<Blob> Components(bool[] mark, int w, int h, Box region)
    {
        int[] label = new int[w * h];
        List<Blob> blobs = [];
        Queue<int> queue = new();
        for (int start = 0; start < mark.Length; start++)
        {
            if (!mark[start] || label[start] != 0)
            {
                continue;
            }

            int id = blobs.Count + 1, minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1, area = 0;
            label[start] = id;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int p = queue.Dequeue(), x = p % w, y = p / w;
                area++;
                (minX, minY, maxX, maxY) = (Math.Min(minX, x), Math.Min(minY, y), Math.Max(maxX, x), Math.Max(maxY, y));
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx >= 0 && ny >= 0 && nx < w && ny < h && mark[(ny * w) + nx] && label[(ny * w) + nx] == 0)
                        {
                            label[(ny * w) + nx] = id;
                            queue.Enqueue((ny * w) + nx);
                        }
                    }
                }
            }

            blobs.Add(new Blob(region.X + minX, region.Y + minY, maxX - minX + 1, maxY - minY + 1, area));
        }

        return [.. blobs.OrderByDescending(b => b.Area).ThenBy(b => b.Y).ThenBy(b => b.X)];
    }

    /// <summary>
    /// The horizontal track through <paramref name="e"/>'s centre row: the run of pixels at least <see cref="TrackDeltaE"/>
    /// ΔE00 from the surroundings along that row, bridging gaps of up to three CSS px (a thumb's ring, a fill edge), and
    /// extended beyond the element so that a track split by a thumb or a fill is measured whole.
    /// </summary>
    public static Track? TrackOf(VomElement e, InferenceContext c)
    {
        if (c.Pixels is null)
        {
            return null;
        }

        return Tracks.GetValue(c, _ => new()).GetOrAdd(e.Id, _ => ScanTrack(e, c));
    }

    private static Track? ScanTrack(VomElement e, InferenceContext c)
    {
        PixelMatrix m = c.Pixels!;
        Color bg = Around(e, c);
        int y = e.Bounds.Y + (e.Bounds.Height / 2);
        bool On(int x, int yy) => m.Contains(x, yy) && Distance(At(m, x, yy), bg) >= TrackDeltaE;
        int bridge = (int)Math.Ceiling(3 * c.Vom.ScaleFactor);   // a thumb's ring or a fill edge leaves gaps of a few pixels
        bool Ahead(int x, int dir) => Enumerable.Range(1, bridge + 1).Any(k => On(x + (dir * k), y));
        int Step(int x, int dir) => Enumerable.Range(1, bridge + 1).First(k => On(x + (dir * k), y));

        int start = -1;
        for (int d = 0; d <= e.Bounds.Width / 2 && start < 0; d++)
        {
            int cx = e.Bounds.X + (e.Bounds.Width / 2);
            start = On(cx - d, y) ? cx - d : On(cx + d, y) ? cx + d : -1;
        }

        if (start < 0)
        {
            return null;
        }

        int left = start, right = start;
        while (Ahead(left, -1))
        {
            left -= Step(left, -1);
        }

        while (Ahead(right, 1))
        {
            right += Step(right, 1);
        }

        int n = right - left + 1;
        int[] top = new int[n], bottom = new int[n];
        for (int i = 0; i < n; i++)
        {
            int x = left + i, t = y, bt = y;
            if (On(x, y))
            {
                while (On(x, t - 1))
                {
                    t--;
                }

                while (On(x, bt + 1))
                {
                    bt++;
                }
            }

            (top[i], bottom[i]) = (t, bt);
        }

        int[] extents = [.. Enumerable.Range(0, n).Select(i => bottom[i] - top[i] + 1).Order()];
        return new Track(left, right, y, extents[extents.Length / 4], top, bottom, bg);
    }

    /// <summary>The colour of greatest ΔE00 from <paramref name="background"/> inside <paramref name="box"/>: the core of the ink.</summary>
    public static Color? InkIn(Box box, Color background, InferenceContext c)
    {
        if (c.Pixels is not PixelMatrix m || box.Intersect(new Box(0, 0, m.Width, m.Height)) is not Box b)
        {
            return null;
        }

        Color? best = null;
        double far = MarkDeltaE;
        for (int y = b.Y; y < b.Bottom; y++)
        {
            for (int x = b.X; x < b.Right; x++)
            {
                Color k = At(m, x, y);
                double d = Distance(k, background);
                if (d > far)
                {
                    (far, best) = (d, k);
                }
            }
        }

        return best;
    }

    /// <summary>
    /// Whether <paramref name="e"/> is small enough for interior analysis to be meaningful: at most half the page (a quarter
    /// until T092, which refused a list box on a small canvas), never the page.
    /// </summary>
    public static bool Analysable(VomElement e, InferenceContext c) =>
        c.Pixels is not null && e.Bounds.Area * 2L <= (long)c.Vom.Width * c.Vom.Height && e.Id != c.Vom.Root.Id;

    private static Color Mode(Dictionary<Color, int> counts) =>
        counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key.R).ThenBy(kv => kv.Key.G).ThenBy(kv => kv.Key.B).First().Key;
}
