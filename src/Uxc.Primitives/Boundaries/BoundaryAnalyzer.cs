using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Primitives.Segmentation;
using Uxc.Core.Serialization;

namespace Uxc.Primitives.Boundaries;

/// <summary>The kinds of evidence that a region has a visible edge (data-model §4 <c>edges.kinds</c>).</summary>
public enum EdgeKind
{
    /// <summary>A 1–3 px ring of a distinct colour.</summary>
    Border,

    /// <summary>The fill differs from the parent by more than the tolerance.</summary>
    Contrast,

    /// <summary>A thin line primitive (set by shape fitting).</summary>
    Line,

    /// <summary>An outer colour ramp.</summary>
    Shadow,

    /// <summary>An outline drawn outside the box (set by later stages).</summary>
    Outline,

    /// <summary>A smooth inner colour ramp.</summary>
    Gradient,
}

/// <summary>Per-side lengths in pixels.</summary>
public readonly record struct Sides([property: System.Text.Json.Serialization.JsonConverter(typeof(GeometryDoubleConverter))] double Top, [property: System.Text.Json.Serialization.JsonConverter(typeof(GeometryDoubleConverter))] double Right, [property: System.Text.Json.Serialization.JsonConverter(typeof(GeometryDoubleConverter))] double Bottom, [property: System.Text.Json.Serialization.JsonConverter(typeof(GeometryDoubleConverter))] double Left);

/// <summary>An explicit border: the ring region, its colour and per-side widths.</summary>
public sealed record BorderInfo(Color Color, Sides Widths, string Style, ElementId RingId)
{
    /// <summary>
    /// True when the ring was read from pixels, its pixels belonging to <see cref="RingId"/>, the region beyond (segmentation
    /// chained a faint border into the page through a soft shadow): the box's bounds then lie outside its region by the widths.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Shared { get; init; }
}

/// <summary>A drop shadow, in CSS <c>box-shadow</c> terms.</summary>
public sealed record ShadowInfo([property: System.Text.Json.Serialization.JsonConverter(typeof(GeometryDoubleConverter))] double Dx, [property: System.Text.Json.Serialization.JsonConverter(typeof(GeometryDoubleConverter))] double Dy, [property: System.Text.Json.Serialization.JsonConverter(typeof(GeometryDoubleConverter))] double Blur, [property: System.Text.Json.Serialization.JsonConverter(typeof(GeometryDoubleConverter))] double Spread, Color Color);

/// <summary>Linear or radial.</summary>
public enum GradientKind
{
    /// <summary>A CSS <c>linear-gradient</c>.</summary>
    Linear,

    /// <summary>A CSS <c>radial-gradient</c> (ellipse, farthest corner, centred).</summary>
    Radial,
}

/// <summary>One colour stop; <see cref="Offset"/> is in [0, 1].</summary>
public sealed record GradientStop(double Offset, Color Color);

/// <summary>A smooth fill, in CSS gradient terms. <see cref="Angle"/> is the CSS angle in degrees (linear only).</summary>
public sealed record GradientInfo(GradientKind Kind, double Angle, IReadOnlyList<GradientStop> Stops);

/// <summary>Edge evidence: whether the region has an explicit visible boundary, and of which kinds.</summary>
public sealed record EdgeInfo(bool Explicit, IReadOnlyList<EdgeKind> Kinds);

/// <summary>The boundary evidence for one region.</summary>
public sealed record BoundaryAnalysis
{
    /// <summary>The region analysed.</summary>
    public required ElementId RegionId { get; init; }

    /// <summary>The surrounding region (beyond the border, if any), or <see langword="null"/> at the page level.</summary>
    public required ElementId? ParentId { get; init; }

    /// <summary>ΔE00 between the region's fill and its parent's fill (0 without a parent).</summary>
    public required double ParentContrast { get; init; }

    /// <summary>True when <see cref="ParentContrast"/> is within the tolerance: a white-on-white fill.</summary>
    public required bool FillMatchesParent { get; init; }

    /// <summary>The border ring, if one encloses the region.</summary>
    public required BorderInfo? Border { get; init; }

    /// <summary>Drop shadows (at most one is detected).</summary>
    public required IReadOnlyList<ShadowInfo> Shadows { get; init; }

    /// <summary>A smooth fill, if the region is one.</summary>
    public required GradientInfo? Gradient { get; init; }

    /// <summary>The region this one is the border ring of, if any.</summary>
    public ElementId? BorderOf { get; init; }

    /// <summary>Whether the boundary is explicit (a border, or contrast to the parent) and which evidence was found.</summary>
    public required EdgeInfo Edges { get; init; }
}

/// <summary>
/// Boundary evidence per region (research R-005 step 2; tasks.md T030): border rings, drop shadows, inner
/// gradients, and whether the boundary is explicit at all.
/// </summary>
/// <remarks>
/// <para>
/// <b>Rays.</b> Each side of a region is sampled at up to <see cref="SamplesPerSide"/> positions across its
/// middle 60 % (rounded corners are avoided). From the region's outermost pixel at that position a ray walks
/// outwards. Per side, the median over the rays is used.
/// </para>
/// <para>
/// <b>Border.</b> The ray's first foreign region is a border ring when, on every side, a clear majority of
/// rays cross the same region for 1–3 px before reaching a further region, the ring's colour differs from
/// both the region and what lies beyond it, and the ring hugs the region (its bounds lie within 4 px of
/// the region's). The widths are the per-side medians; the parent is the region beyond the ring.
/// Otherwise the parent is the first foreign region.
/// A latent separator cut out by a split (T106), a nested structure's faint border, need only differ by
/// <see cref="SeparatorContrast"/>: it was cut out precisely because it lies within the tolerance.
/// </para>
/// <para>
/// <b>Explicit boundary.</b> True with a border, or when the fill differs from the parent by more than
/// <c>deltaE00Tolerance</c>. A fill within the tolerance of its parent and without a border has no explicit
/// boundary: the white-on-white case latent-boundary inference (R-006) reasons about.
/// </para>
/// <para>
/// <b>Shadow.</b> Read from raw pixels, because a soft shadow chains into the page region during segmentation.
/// Beyond the outer edge (past the border) a ray continues while it gets lighter in small steps; pixels
/// more than 1 ΔE00 from where it settles form the ramp. A shadow needs a ramp of at least 3 px on some side:
/// The region must be at least 8×8 px with three rays per side, and at least half the rays on the strongest
/// side must show the ramp, so glyph fragments and sub-pixel text fringes never read as shadows.
/// <c>dx</c>, <c>dy</c> are half the right−left and bottom−top extent differences, <c>blur</c> the mean
/// extent, and the colour is black with the alpha implied by the darkest pixel (an unspread shadow shows about
/// half its opacity at the box edge).
/// </para>
/// <para>
/// <b>Gradient.</b> The core pixels' colour is fitted against position, linearly along the luminance gradient
/// (CSS angle, two stops at the gradient line's ends) and radially from the centre. The better fit is
/// reported when its RMS error is within the tolerance and the stops differ by at least twice the tolerance.
/// </para>
/// </remarks>
public sealed class BoundaryAnalyzer
{
    /// <summary>Rays per side.</summary>
    public const int SamplesPerSide = 9;

    /// <summary>The widest ring still taken as a border.</summary>
    public const int MaxBorderWidth = 3;

    private const int MaxShadowRay = 32;
    private const int MinShadowExtent = 3;

    // The widest blur (CSS px) and the largest offset (px) a shadow fit tries.
    private const double MaxShadowBlur = 40;
    private const double MaxShadowOffset = 8;

    // A shadow belongs to a box: tiny regions (glyph fragments, sub-pixel colour fringes of text) are never asked.
    private const int MinShadowBoxSide = 8;

    private readonly double _tolerance;

    /// <summary>
    /// The ΔE00 a latent separator's colour must keep from both sides to be read as a border (T106): it was cut out because
    /// it is within the tolerance (a ΔE00 1.6 border), so only a visible difference is required.
    /// </summary>
    public const double SeparatorContrast = 0.5;

    /// <summary>Creates an analyser using <c>segmentation.deltaE00Tolerance</c>.</summary>
    public BoundaryAnalyzer(SegmentationConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _tolerance = config.DeltaE00Tolerance;
    }

    private enum Side
    {
        Top,
        Right,
        Bottom,
        Left,
    }

    /// <summary>Analyses every region of <paramref name="map"/>, in region order.</summary>
    public IReadOnlyList<BoundaryAnalysis> Analyze(PixelMatrix matrix, RegionMap map)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(map);

        IReadOnlyList<Region> regions = map.Regions;
        BoundaryAnalysis[] results = new BoundaryAnalysis[regions.Count];
        Dictionary<ElementId, ElementId> borderOf = [];
        for (int i = 0; i < regions.Count; i++)
        {
            results[i] = AnalyzeOne(matrix, map, i);
            if (results[i].Border is BorderInfo { Shared: false } border)
            {
                borderOf.TryAdd(border.RingId, results[i].RegionId);
            }
        }

        for (int i = 0; i < results.Length; i++)
        {
            if (borderOf.TryGetValue(results[i].RegionId, out ElementId inner))
            {
                results[i] = results[i] with { BorderOf = inner };
            }
        }

        return results;
    }

    private BoundaryAnalysis AnalyzeOne(PixelMatrix matrix, RegionMap map, int index)
    {
        Region region = map.Regions[index];
        Dictionary<Side, List<Ray>> rays = [];
        foreach (Side side in Enum.GetValues<Side>())
        {
            rays[side] = [.. Positions(region.Bounds, side).Select(p => CastRay(matrix, map, index, region.Bounds, side, p)).OfType<Ray>()];
        }

        BorderInfo? border = FindBorder(map, region, rays, out int? beyondRing) ?? SharedBorder(matrix, map, region, rays);
        int? parent = beyondRing ?? Majority(rays.Values.SelectMany(r => r).Select(r => (int?)r.First));
        double contrast = parent is int p ? DeltaE.Ciede2000(region.MeanColor, map.Regions[p].MeanColor) : 0;
        bool matches = parent is not null && contrast <= _tolerance;

        ShadowInfo? shadow = region.Bounds.Width >= MinShadowBoxSide && region.Bounds.Height >= MinShadowBoxSide
            ? FindShadow(matrix, map, rays, border, Rounded(map, index, region.Bounds))
            : null;
        GradientInfo? gradient = FindGradient(matrix, map, region);

        List<EdgeKind> kinds = [];
        if (border is not null)
        {
            kinds.Add(EdgeKind.Border);
        }

        if (parent is not null && !matches)
        {
            kinds.Add(EdgeKind.Contrast);
        }

        if (shadow is not null)
        {
            kinds.Add(EdgeKind.Shadow);
        }

        if (gradient is not null)
        {
            kinds.Add(EdgeKind.Gradient);
        }

        return new BoundaryAnalysis
        {
            RegionId = region.Id,
            ParentId = parent is int pi ? map.Regions[pi].Id : null,
            ParentContrast = Math.Round(contrast, 4),
            FillMatchesParent = matches,
            Border = border,
            Shadows = shadow is null ? [] : [shadow],
            Gradient = gradient,
            Edges = new EdgeInfo(border is not null || (parent is not null && !matches), kinds),
        };
    }

    // ---- rays ---------------------------------------------------------------------------------------------

    // A ray from the region's outermost pixel outwards: the first foreign region and its run length, the region
    // after it, and the start of the outward walk (just outside the region).
    // FirstCover is the stroke's coverage along the run: 1 per solid pixel, and an edge pixel's position between the
    // stroke colour and the colour on either side of it. Pixel counts alone would widen a curved, anti-aliased border.
    private readonly record struct Ray(Side Side, int Position, int First, int FirstRun, double FirstCover, int? Second, int OutX, int OutY);

    private static IEnumerable<int> Positions(Box b, Side side)
    {
        int length = side is Side.Top or Side.Bottom ? b.Width : b.Height;
        int origin = side is Side.Top or Side.Bottom ? b.X : b.Y;
        int from = origin + (int)Math.Floor(length * 0.2);
        int to = origin + (int)Math.Ceiling(length * 0.8) - 1;
        if (to < from)
        {
            (from, to) = (origin, origin + length - 1);
        }

        int count = Math.Min(SamplesPerSide, to - from + 1);
        for (int k = 0; k < count; k++)
        {
            yield return count == 1 ? from : from + (int)Math.Round(k * (to - from) / (double)(count - 1));
        }
    }

    private static Ray? CastRay(PixelMatrix matrix, RegionMap map, int index, Box b, Side side, int position)
    {
        (int dx, int dy) = Direction(side);

        // Find the region's outermost pixel on this line (the region need not be convex).
        int x, y;
        switch (side)
        {
            case Side.Top: x = position; y = b.Y; break;
            case Side.Bottom: x = position; y = b.Bottom - 1; break;
            case Side.Left: x = b.X; y = position; break;
            default: x = b.Right - 1; y = position; break;
        }

        int limit = side is Side.Top or Side.Bottom ? b.Height : b.Width;
        int steps = 0;
        while (map.RegionIndexAt(x, y) != index)
        {
            x -= dx;
            y -= dy;
            if (++steps >= limit)
            {
                return null;
            }
        }

        int ox = x + dx, oy = y + dy;
        if (!Inside(map, ox, oy))
        {
            return null;
        }

        int first = map.RegionIndexAt(ox, oy);
        int run = 0, cx = ox, cy = oy;
        List<(int X, int Y)> edges = [];
        double cover = 0;
        while (Inside(map, cx, cy) && map.RegionIndexAt(cx, cy) == first && run <= MaxBorderWidth)
        {
            run++;
            if (map.IsEdgePixel(cx, cy))
            {
                edges.Add((cx, cy));
            }
            else
            {
                cover++;
            }

            cx += dx;
            cy += dy;
        }

        int? second = null;
        if (run <= MaxBorderWidth && Inside(map, cx, cy))
        {
            second = map.RegionIndexAt(cx, cy);
        }

        Color stroke = map.Regions[first].MeanColor, inside = map.Regions[index].MeanColor;
        Color outside = second is int o ? map.Regions[o].MeanColor : inside;
        foreach ((int ex, int ey) in edges)
        {
            Rgba p = matrix[ex, ey];
            Color c = new(p.R, p.G, p.B);
            cover += Math.Max(Toward(c, stroke, inside), Toward(c, stroke, outside));
        }

        return new Ray(side, position, first, run, cover, second, ox, oy);
    }

    private static (int Dx, int Dy) Direction(Side side) => side switch
    {
        Side.Top => (0, -1),
        Side.Bottom => (0, 1),
        Side.Left => (-1, 0),
        _ => (1, 0),
    };

    private static bool Inside(RegionMap map, int x, int y) => (uint)x < (uint)map.Width && (uint)y < (uint)map.Height;

    // Position of c on the sRGB segment from `from` (0) to `to` (1), clamped.
    private static double Toward(Color c, Color to, Color from)
    {
        double dr = to.R - from.R, dg = to.G - from.G, db = to.B - from.B;
        double norm = (dr * dr) + (dg * dg) + (db * db);
        return norm == 0 ? 0 : Math.Clamp((((c.R - from.R) * dr) + ((c.G - from.G) * dg) + ((c.B - from.B) * db)) / norm, 0, 1);
    }

    private static int? Majority(IEnumerable<int?> values)
    {
        var counts = values.Where(v => v is not null).GroupBy(v => v!.Value).Select(g => (Value: g.Key, Count: g.Count())).ToList();
        return counts.Count == 0 ? null : counts.OrderByDescending(c => c.Count).ThenBy(c => c.Value).First().Value;
    }

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = [.. values.Order()];
        return sorted.Length == 0 ? 0 : sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2;
    }

    // ---- border -------------------------------------------------------------------------------------------

    private BorderInfo? FindBorder(RegionMap map, Region region, Dictionary<Side, List<Ray>> rays, out int? beyond)
    {
        beyond = null;
        int? ring = null;
        Dictionary<Side, double> widths = [];
        List<int> beyondVotes = [];
        foreach ((Side side, List<Ray> sideRays) in rays)
        {
            List<Ray> thin = [.. sideRays.Where(r => r.FirstRun <= MaxBorderWidth && r.Second is not null)];
            int? candidate = Majority(thin.Select(r => (int?)r.First));
            if (candidate is not int c || sideRays.Count == 0 || thin.Count(r => r.First == c) * 3 < sideRays.Count * 2)
            {
                return null;   // this side has no clear ring
            }

            if (ring is null)
            {
                ring = c;
            }
            else if (ring != c)
            {
                return null;   // the sides disagree
            }

            List<Ray> agreeing = [.. thin.Where(r => r.First == c)];
            // From the three rays nearest the side's middle: on a fully curved side (a pill's ends) the stroke is crossed
            // square-on only there. Straight sides give the same coverage on every ray.
            double middle = side is Side.Top or Side.Bottom ? region.Bounds.X + (region.Bounds.Width / 2.0) : region.Bounds.Y + (region.Bounds.Height / 2.0);
            widths[side] = Math.Max(1, Math.Round(Median(agreeing.OrderBy(r => Math.Abs(r.Position - middle)).ThenBy(r => r.Position).Take(3).Select(r => r.FirstCover))));
            beyondVotes.AddRange(agreeing.Select(r => r.Second!.Value));
        }

        if (ring is not int ringIndex)
        {
            return null;
        }

        int? parent = Majority(beyondVotes.Select(v => (int?)v));
        Region ringRegion = map.Regions[ringIndex];
        Box rb = ringRegion.Bounds, b = region.Bounds;
        bool hugs = rb.X >= b.X - MaxBorderWidth - 1 && rb.Y >= b.Y - MaxBorderWidth - 1
            && rb.Right <= b.Right + MaxBorderWidth + 1 && rb.Bottom <= b.Bottom + MaxBorderWidth + 1;
        double distinct = map.IsSeparator(ringRegion.Id) ? SeparatorContrast : _tolerance;   // a cut faint border (T106)
        if (parent is not int p || p == ringIndex || !hugs
            || DeltaE.Ciede2000(ringRegion.MeanColor, region.MeanColor) <= distinct
            || DeltaE.Ciede2000(ringRegion.MeanColor, map.Regions[p].MeanColor) <= distinct)
        {
            return null;
        }

        beyond = p;
        return new BorderInfo(ringRegion.MeanColor, new Sides(widths[Side.Top], widths[Side.Right], widths[Side.Bottom], widths[Side.Left]),
            "solid", ringRegion.Id);
    }

    /// <summary>
    /// The ΔE00 within which a shared border's pixels are one colour, along a ray and across the sides; the pixel after it
    /// differs by more.
    /// </summary>
    public const double SharedRingSpread = 1;

    // A border whose ring segmentation chained into the region beyond (a faint 1 px border beside a soft shadow's ramp, all
    // within the tolerance step by step; on each ray the ring's pixels and the next one belong to one region): read from the pixels. On every side a clear majority of rays cross 1–3 px of one
    // colour, which then changes; the four sides agree on that colour, though a shadow beyond them is darker on its offset
    // side (so a drop shadow's own first pixels never agree); and it is not a blend of the fill and what lies beyond on
    // every side (an anti-aliased edge). Large boxes only.
    private BorderInfo? SharedBorder(PixelMatrix matrix, RegionMap map, Region region, Dictionary<Side, List<Ray>> rays)
    {
        if (region.Bounds.Width < MinShadowBoxSide || region.Bounds.Height < MinShadowBoxSide)
        {
            return null;
        }

        Dictionary<Side, (int Width, Color Colour, Color Beyond)> sides = [];
        foreach ((Side side, List<Ray> sideRays) in rays)
        {
            if (sideRays.Count < 3)
            {
                return null;
            }

            (int dx, int dy) = Direction(side);
            List<(int Width, Color Colour, Color Beyond)> runs = [];
            foreach (Ray ray in sideRays)
            {
                if (!Inside(map, ray.OutX + (dx * (MaxBorderWidth + 1)), ray.OutY + (dy * (MaxBorderWidth + 1))))
                {
                    continue;
                }

                Color At(int k)
                {
                    Rgba p = matrix[ray.OutX + (dx * k), ray.OutY + (dy * k)];
                    return new Color(p.R, p.G, p.B);
                }

                Color first = At(0);
                int width = 1;
                while (width <= MaxBorderWidth && DeltaE.Ciede2000(At(width), first) <= SharedRingSpread)
                {
                    width++;
                }

                // Only a ring segmentation chained into what lies beyond it: a ring region of its own (a card's ring around its
                // split body) is the region-based border's, or another box's.
                int ringRegion = map.RegionIndexAt(ray.OutX, ray.OutY);
                if (width <= MaxBorderWidth && map.RegionIndexAt(ray.OutX + (dx * width), ray.OutY + (dy * width)) == ringRegion)
                {
                    runs.Add((width, first, At(width)));
                }
            }

            IGrouping<int, (int Width, Color Colour, Color Beyond)>? common = runs.GroupBy(r => r.Width)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).FirstOrDefault();
            if (common is null || common.Count() * 3 < sideRays.Count * 2)
            {
                return null;
            }

            (int Width, Color Colour, Color Beyond)[] agreeing = [.. common];
            Color colour = agreeing.OrderBy(r => r.Colour.R + r.Colour.G + r.Colour.B).ThenBy(r => r.Colour.ToHex(), StringComparer.Ordinal)
                .ElementAt(agreeing.Length / 2).Colour;
            if (agreeing.Count(r => DeltaE.Ciede2000(r.Colour, colour) <= SharedRingSpread) * 3 < sideRays.Count * 2)
            {
                return null;
            }

            Color beyondColour = agreeing.OrderBy(r => r.Beyond.R + r.Beyond.G + r.Beyond.B).ThenBy(r => r.Beyond.ToHex(), StringComparer.Ordinal)
                .ElementAt(agreeing.Length / 2).Beyond;
            sides[side] = (common.Key, colour, beyondColour);
        }

        Color ring = sides[Side.Top].Colour;
        Color fill = region.MeanColor;
        // A blend on every side is an anti-aliased edge; on one side it can be chance (a dark shadow's offset side, darker
        // than the border, puts the border between it and the fill).
        if (sides.Values.Any(v => DeltaE.Ciede2000(v.Colour, ring) > SharedRingSpread || DeltaE.Ciede2000(v.Colour, fill) <= _tolerance)
            || sides.Values.All(v => Between(v.Colour, fill, v.Beyond)))
        {
            return null;
        }

        if (Majority(rays.Values.SelectMany(r => r).Select(r => (int?)r.First)) is not int beyond)
        {
            return null;
        }

        return new BorderInfo(ring, new Sides(sides[Side.Top].Width, sides[Side.Right].Width, sides[Side.Bottom].Width, sides[Side.Left].Width),
            "solid", map.Regions[beyond].Id)
        {
            Shared = true,
        };
    }

    // Channel by channel between a and b (with a level of slack): a blend of the two, as an anti-aliased edge is.
    private static bool Between(Color c, Color a, Color b)
    {
        static bool Channel(byte v, byte x, byte y) => v >= Math.Min(x, y) - 1 && v <= Math.Max(x, y) + 1;
        return Channel(c.R, a.R, b.R) && Channel(c.G, a.G, b.G) && Channel(c.B, a.B, b.B);
    }

    // ---- shadow -------------------------------------------------------------------------------------------

    // A rounded box: its region misses a corner of its bounds.
    private static bool Rounded(RegionMap map, int index, Box b) =>
        map.RegionIndexAt(b.X, b.Y) != index || map.RegionIndexAt(b.Right - 1, b.Y) != index
        || map.RegionIndexAt(b.X, b.Bottom - 1) != index || map.RegionIndexAt(b.Right - 1, b.Bottom - 1) != index;

    private ShadowInfo? FindShadow(PixelMatrix matrix, RegionMap map, Dictionary<Side, List<Ray>> rays, BorderInfo? border, bool rounded)
    {
        Dictionary<Side, double> extents = [];
        Dictionary<Side, (Color Darkest, Color Settled)> darkest = [];
        Dictionary<Side, double> rampShare = [];
        foreach ((Side side, List<Ray> sideRays) in rays)
        {
            if (sideRays.Count < 3)
            {
                return null;   // too few rays on a side to tell a ramp from a coincidence
            }

            List<(int Extent, Color First, Color Settled)> profiles = [];
            foreach (Ray ray in sideRays)
            {
                int skip = border is null ? 0 : (int)Math.Round(side switch
                {
                    Side.Top => border.Widths.Top,
                    Side.Right => border.Widths.Right,
                    Side.Bottom => border.Widths.Bottom,
                    _ => border.Widths.Left,
                });
                profiles.Add(Profile(matrix, map, ray, skip));
            }

            extents[side] = Median(profiles.Select(p => (double)p.Extent));
            rampShare[side] = profiles.Count(p => p.Extent >= MinShadowExtent) / (double)profiles.Count;
            if (profiles.Count > 0)
            {
                (int _, Color first, Color settled) = profiles.OrderByDescending(p => p.Extent).First();
                darkest[side] = (first, settled);
            }
        }

        double max = extents.Values.DefaultIfEmpty(0).Max();
        if (max < MinShadowExtent)
        {
            return null;
        }

        Side strongest = extents.OrderByDescending(e => e.Value).ThenBy(e => e.Key).First().Key;
        if (rampShare[strongest] < 0.5)
        {
            return null;
        }

        return FitShadow(matrix, rays, border, darkest, rounded);
    }

    // The CSS shadow that draws the measured ramps, by the model of how Blink paints it (Skia, measured against renders):
    // - The shadow is the border box offset by (dx, dy) and blurred. A square box's blur is an exact Gaussian of σ = 0.52·blur
    //   (renders of 4 to 24 px blurs fit 0.517 to 0.537, pixel for pixel);
    //   a rounded box's is three box blurs of width w = ⌊0.94·blur + 0.5⌋ (Skia's 3·√(2π)/4·σ), whose tails end abruptly.
    // - It is composited in 8 bits: the blurred coverage c as an 8-bit mask m = round(255·c), the colour's integer alpha A
    //   scaled by it rounding down, α = ⌊A·m / 255⌋, and the pixel rounded down: v = ⌊v_bg·(255 − α) / 255⌋ (this reproduces
    //   login-basic's shadow pixel for pixel). At a low alpha that drops the faint tail entirely: its 20/255 shadow fitted a
    //   sixth too narrow as a smooth Gaussian.
    // Straight out from a side, t px beyond the border box, c = 1 − F((t − o)), F the blur's distribution function and o the
    // offset towards that side. Both blur models are fitted to the four sides' median pixels: first by least squares on the
    // smooth darkening over a coarse grid, then exactly, pixel level by pixel level, around each one's best, A tried at the
    // integers about its least-squares value. The better model wins, the box's own (a rounded box's three box blurs, a square
    // one's Gaussian) on a tie; a box blur's width stands for a range of blurs, of which the whole pixel nearest its middle is
    // taken. Large blurs on rounded boxes fit Skia less closely (a 24 px one reads about 23). Null when the fit draws nothing.
    private static ShadowInfo? FitShadow(PixelMatrix matrix, Dictionary<Side, List<Ray>> rays, BorderInfo? border, Dictionary<Side, (Color Darkest, Color Settled)> settled, bool rounded)
    {
        const int Samples = 32;
        Dictionary<Side, (double[][] Pixels, double[] Background)> profile = [];
        foreach ((Side side, List<Ray> sideRays) in rays)
        {
            (int dx, int dy) = Direction(side);
            int skip = border is null ? 0 : (int)Math.Round(side switch
            {
                Side.Top => border.Widths.Top,
                Side.Right => border.Widths.Right,
                Side.Bottom => border.Widths.Bottom,
                _ => border.Widths.Left,
            });
            Color bg = settled[side].Settled;
            double[][] pixels = new double[Samples][];
            for (int k = 0; k < Samples; k++)
            {
                List<Rgba> at = [];
                foreach (Ray ray in sideRays)
                {
                    int x = ray.OutX + (dx * (skip + k)), y = ray.OutY + (dy * (skip + k));
                    if ((uint)x < (uint)matrix.Width && (uint)y < (uint)matrix.Height)
                    {
                        at.Add(matrix[x, y]);
                    }
                }

                pixels[k] = at.Count == 0 ? [] : [Median(at.Select(p => (double)p.R)), Median(at.Select(p => (double)p.G)), Median(at.Select(p => (double)p.B))];
            }

            profile[side] = (pixels, [bg.R, bg.G, bg.B]);
        }

        static double Offset(Side side, double ox, double oy) => side switch { Side.Top => -oy, Side.Bottom => oy, Side.Left => -ox, _ => ox };

        // The blurred coverage t px beyond a side whose shadow edge is `offset` px out, for a blur model and CSS blur.
        static double Coverage(bool box, double blur, double t, double offset)
        {
            if (box)
            {
                int w = BoxWidth(blur);
                return 1 - IrwinHall3(((t - offset) / w) + 1.5);
            }

            return 1 - Phi((t - offset) / (GaussianSigmaPerBlur * blur));
        }

        // The smooth least-squares fit: the residual and the alpha, against each pixel's darkening 1 − v / v_bg.
        (double Error, double Alpha) Smooth(bool box, double blur, double ox, double oy)
        {
            double dc = 0, cc = 0, dd = 0;
            foreach ((Side side, (double[][] pixels, double[] bg)) in profile)
            {
                double offset = Offset(side, ox, oy);
                for (int k = 0; k < Samples; k++)
                {
                    if (pixels[k].Length == 0)
                    {
                        continue;
                    }

                    double c = Coverage(box, blur, k + 0.5, offset);
                    for (int ch = 0; ch < 3; ch++)
                    {
                        double d = bg[ch] <= 0 ? 0 : Math.Max(0, 1 - (pixels[k][ch] / bg[ch]));
                        dc += d * c;
                        cc += c * c;
                        dd += d * d;
                    }
                }
            }

            return cc <= 0 || dc <= 0 ? (double.MaxValue, 0) : (dd - (dc * dc / cc), dc / cc);
        }

        // The exact fit: the squared pixel-level residual of the 8-bit composite, at the best integer alpha near `seed`.
        (double Error, int Alpha) Exact(bool box, double blur, double ox, double oy, double seed)
        {
            (double Error, int Alpha) found = (double.MaxValue, 0);
            int centre = (int)Math.Round(seed * 255);
            for (int a = Math.Max(1, centre - 2); a <= Math.Min(255, centre + 2); a++)
            {
                double error = 0;
                foreach ((Side side, (double[][] pixels, double[] bg)) in profile)
                {
                    double offset = Offset(side, ox, oy);
                    for (int k = 0; k < Samples; k++)
                    {
                        if (pixels[k].Length == 0)
                        {
                            continue;
                        }

                        int mask = (int)Math.Round(255 * Coverage(box, blur, k + 0.5, offset), MidpointRounding.AwayFromZero);
                        int alpha = a * mask / 255;
                        for (int ch = 0; ch < 3; ch++)
                        {
                            double predicted = Math.Floor(bg[ch] * (255 - alpha) / 255);
                            error += (predicted - pixels[k][ch]) * (predicted - pixels[k][ch]);
                        }
                    }
                }

                if (error < found.Error - 1e-9)
                {
                    found = (error, a);
                }
            }

            return found;
        }

        (double Error, bool Box, double Blur, double Dx, double Dy, int Alpha) best = (double.MaxValue, false, 0, 0, 0, 0);
        // The box's own model first, so it wins a tie: at a low alpha whole levels leave several blurs drawing alike.
        foreach (bool box in rounded ? (bool[])[true, false] : [false, true])
        {
            (double Error, double Blur, double Dx, double Dy) coarse = (double.MaxValue, 0, 0, 0);
            for (double blur = 1; blur <= MaxShadowBlur + 1e-9; blur += 1)
            {
                if (box && BoxWidth(blur) < 2)
                {
                    continue;
                }

                for (double ox = -MaxShadowOffset; ox <= MaxShadowOffset + 1e-9; ox += 1)
                {
                    for (double oy = -MaxShadowOffset; oy <= MaxShadowOffset + 1e-9; oy += 1)
                    {
                        (double error, _) = Smooth(box, blur, ox, oy);
                        if (error < coarse.Error - 1e-12)
                        {
                            coarse = (error, blur, ox, oy);
                        }
                    }
                }
            }

            if (coarse.Error == double.MaxValue)
            {
                continue;
            }

            for (double blur = Math.Max(0.5, coarse.Blur - 2.5); blur <= coarse.Blur + 2.5 + 1e-9; blur += 0.25)
            {
                if (box && BoxWidth(blur) < 2)
                {
                    continue;
                }

                for (double ox = coarse.Dx - 1; ox <= coarse.Dx + 1 + 1e-9; ox += 0.5)
                {
                    for (double oy = coarse.Dy - 1; oy <= coarse.Dy + 1 + 1e-9; oy += 0.5)
                    {
                        (double smooth, double seed) = Smooth(box, blur, ox, oy);
                        if (smooth == double.MaxValue)
                        {
                            continue;
                        }

                        (double error, int alpha) = Exact(box, blur, ox, oy, seed);
                        if (error < best.Error - 1e-9)
                        {
                            best = (error, box, blur, ox, oy, alpha);
                        }
                    }
                }
            }
        }

        if (best.Error == double.MaxValue || best.Alpha < 3)
        {
            return null;
        }

        double cssBlur = best.Blur;
        if (best.Box)
        {
            // Every blur of this box width paints alike: the whole pixel nearest the middle of their range, else the middle.
            int w = BoxWidth(best.Blur);
            double low = (w - 0.5) / BoxWidthPerBlur, high = (w + 0.5) / BoxWidthPerBlur, middle = (low + high) / 2;
            double whole = Math.Round(middle);
            cssBlur = whole >= low && whole < high ? whole : Math.Round(middle * 2) / 2;
        }

        return new ShadowInfo(Math.Round(best.Dx * 2) / 2, Math.Round(best.Dy * 2) / 2, cssBlur, 0, new Color(0, 0, 0, (byte)best.Alpha));
    }

    // A square box's Gaussian σ per CSS blur px, measured on renders.
    private const double GaussianSigmaPerBlur = 0.52;

    // Skia's box width per CSS blur px: 3·√(2π)/4 per σ, σ being half the blur.
    private const double BoxWidthPerBlur = 0.9399856;

    private static int BoxWidth(double blur) => (int)Math.Floor((BoxWidthPerBlur * blur) + 0.5);

    // The distribution function of the sum of three uniform [0, 1] variables (Irwin–Hall, n = 3): three box blurs of a step.
    private static double IrwinHall3(double x) => x switch
    {
        <= 0 => 0,
        <= 1 => x * x * x / 6,
        <= 2 => ((-2 * x * x * x) + (9 * x * x) - (9 * x) + 3) / 6,
        <= 3 => 1 - ((3 - x) * (3 - x) * (3 - x) / 6),
        _ => 1,
    };

    // The standard normal distribution function (Abramowitz and Stegun 7.1.26, to 1.5e-7).
    private static double Phi(double z)
    {
        double x = Math.Abs(z) / Math.Sqrt(2);
        double t = 1 / (1 + (0.3275911 * x));
        double poly = ((((((((1.061405429 * t) - 1.453152027) * t) + 1.421413741) * t) - 0.284496736) * t) + 0.254829592) * t;
        double erf = 1 - (poly * Math.Exp(-x * x));
        return z >= 0 ? 0.5 * (1 + erf) : 0.5 * (1 - erf);
    }

    // Walks outward from just outside the region (after skipping the border) while the colour lightens in small steps.
    private static (int Extent, Color First, Color Settled) Profile(PixelMatrix matrix, RegionMap map, Ray ray, int skip)
    {
        (int dx, int dy) = Direction(ray.Side);
        int x = ray.OutX + (dx * skip), y = ray.OutY + (dy * skip);

        // Step over the edge's own anti-aliasing (at most two pixels) before reading the ramp.
        for (int k = 0; k < 2 && (uint)x < (uint)matrix.Width && (uint)y < (uint)matrix.Height && map.IsEdgePixel(x, y); k++)
        {
            x += dx;
            y += dy;
        }

        List<Color> walk = [];
        while (walk.Count < MaxShadowRay && (uint)x < (uint)matrix.Width && (uint)y < (uint)matrix.Height)
        {
            Rgba p = matrix[x, y];
            Color c = new(p.R, p.G, p.B, p.A);
            if (walk.Count > 0)
            {
                Color previous = walk[^1];
                double step = DeltaE.Ciede2000(previous, c);
                if (step > 6 || Lightness(c) < Lightness(previous) - 0.5)
                {
                    break;
                }
            }

            walk.Add(c);
            x += dx;
            y += dy;
        }

        if (walk.Count == 0)
        {
            return (0, default, default);
        }

        Color settled = walk[^1];
        int extent = 0;
        while (extent < walk.Count && DeltaE.Ciede2000(walk[extent], settled) > 1.0)
        {
            extent++;
        }

        return (extent, walk[0], settled);
    }

    private static double Lightness(Color c) => c.ToLab().L;

    // ---- gradient -----------------------------------------------------------------------------------------

    private GradientInfo? FindGradient(PixelMatrix matrix, RegionMap map, Region region)
    {
        Box b = region.Bounds;
        int coreCount = region.PixelCount - region.EdgePixelCount;
        // A gradient is a property of a fill: the region must cover at least half its box (sparse sub-pixel text
        // fringes can line up into a smooth-looking ramp).
        if (coreCount < 16 || b.Width < 4 || b.Height < 4 || coreCount < 0.5 * b.Width * b.Height)
        {
            return null;
        }

        // Gather core pixels; skip cheaply when the colour hardly varies.
        List<(double X, double Y, Color C)> pixels = new(coreCount);
        int minR = 255, maxR = 0, minG = 255, maxG = 0, minB = 255, maxB = 0;
        foreach (PixelRun run in region.Runs)
        {
            ReadOnlySpan<Rgba> row = matrix.GetRow(run.Y);
            for (int x = run.X; x < run.X + run.Length; x++)
            {
                if (map.IsEdgePixel(x, run.Y))
                {
                    continue;
                }

                Rgba p = row[x];
                pixels.Add((x + 0.5, run.Y + 0.5, new Color(p.R, p.G, p.B, p.A)));
                minR = Math.Min(minR, p.R); maxR = Math.Max(maxR, p.R);
                minG = Math.Min(minG, p.G); maxG = Math.Max(maxG, p.G);
                minB = Math.Min(minB, p.B); maxB = Math.Max(maxB, p.B);
            }
        }

        if (Math.Max(maxR - minR, Math.Max(maxG - minG, maxB - minB)) < 6 || pixels.Count < 16)
        {
            return null;
        }

        double cx = b.X + (b.Width / 2.0), cy = b.Y + (b.Height / 2.0);

        // Linear: direction of the lightness gradient, from a least-squares plane L* = a + bx + cy.
        (double gx, double gy) = PlaneGradient(pixels, p => p.C.ToLab().L);
        if (Math.Abs(gx) + Math.Abs(gy) < 1e-9)
        {
            (gx, gy) = PlaneGradient(pixels, p => p.C.R + p.C.G + p.C.B);
        }

        GradientInfo? linear = null;
        double linearError = double.MaxValue;
        if (Math.Abs(gx) + Math.Abs(gy) >= 1e-9)
        {
            double angle = NormaliseAngle(Math.Atan2(gx, -gy) * 180 / Math.PI);
            double rad = angle * Math.PI / 180;
            double ux = Math.Sin(rad), uy = -Math.Cos(rad);
            double length = (Math.Abs(b.Width * Math.Sin(rad)) + Math.Abs(b.Height * Math.Cos(rad))) / 1.0;
            (linear, linearError) = FitStops(pixels, p => ((((p.X - cx) * ux) + ((p.Y - cy) * uy)) / length) + 0.5, GradientKind.Linear, angle);
        }

        double rx = b.Width / 2.0 * Math.Sqrt(2), ry = b.Height / 2.0 * Math.Sqrt(2);
        (GradientInfo? radial, double radialError) = FitStops(pixels,
            p => Math.Sqrt(Math.Pow((p.X - cx) / rx, 2) + Math.Pow((p.Y - cy) / ry, 2)), GradientKind.Radial, 0);

        (GradientInfo? best, double error) = radial is not null && radialError < linearError * 0.7 ? (radial, radialError) : (linear, linearError);
        return best is not null && error <= _tolerance
            && DeltaE.Ciede2000(best.Stops[0].Color, best.Stops[^1].Color) >= 2 * _tolerance
            ? best
            : null;
    }

    private static (double Gx, double Gy) PlaneGradient(List<(double X, double Y, Color C)> pixels, Func<(double X, double Y, Color C), double> value)
    {
        // Normal equations for v = a + b·x + c·y, centred for stability.
        double mx = pixels.Average(p => p.X), my = pixels.Average(p => p.Y), mv = pixels.Average(value);
        double sxx = 0, syy = 0, sxy = 0, sxv = 0, syv = 0;
        foreach ((double X, double Y, Color C) p in pixels)
        {
            double x = p.X - mx, y = p.Y - my, v = value(p) - mv;
            sxx += x * x; syy += y * y; sxy += x * y; sxv += x * v; syv += y * v;
        }

        double det = (sxx * syy) - (sxy * sxy);
        if (Math.Abs(det) < 1e-12)
        {
            return (sxx > 0 ? sxv / sxx : 0, syy > 0 ? syv / syy : 0);
        }

        return (((sxv * syy) - (syv * sxy)) / det, ((syv * sxx) - (sxv * sxy)) / det);
    }

    // Regresses each channel on t, giving the colours at t = 0 and t = 1, and the RMS ΔE00 of the fit.
    private static (GradientInfo? Gradient, double RmsError) FitStops(
        List<(double X, double Y, Color C)> pixels, Func<(double X, double Y, Color C), double> position, GradientKind kind, double angle)
    {
        double[] t = [.. pixels.Select(position)];
        double mt = t.Average(), stt = t.Sum(v => (v - mt) * (v - mt));
        if (stt < 1e-12)
        {
            return (null, double.MaxValue);
        }

        (double A, double B) Fit(Func<Color, double> channel)
        {
            double mc = pixels.Average(p => channel(p.C));
            double stc = 0;
            for (int i = 0; i < pixels.Count; i++)
            {
                stc += (t[i] - mt) * (channel(pixels[i].C) - mc);
            }

            double slope = stc / stt;
            return (mc - (slope * mt), slope);
        }

        (double A, double B) r = Fit(c => c.R), g = Fit(c => c.G), bl = Fit(c => c.B);
        static byte Clamp(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
        Color At(double tt) => new(Clamp(r.A + (r.B * tt)), Clamp(g.A + (g.B * tt)), Clamp(bl.A + (bl.B * tt)));

        double sum = 0;
        for (int i = 0; i < pixels.Count; i++)
        {
            double e = DeltaE.Ciede2000(pixels[i].C, At(t[i]));
            sum += e * e;
        }

        double rms = Math.Sqrt(sum / pixels.Count);
        return (new GradientInfo(kind, angle, [new GradientStop(0, At(0)), new GradientStop(1, At(1))]), rms);
    }

    // [0, 360), rounded to 0.1°, snapped to a multiple of 45° when within 2°.
    private static double NormaliseAngle(double degrees)
    {
        double a = ((degrees % 360) + 360) % 360;
        double snapped = Math.Round(a / 45) * 45;
        a = Math.Abs(a - snapped) <= 2 ? snapped : Math.Round(a, 1);
        return a >= 360 ? a - 360 : a;
    }
}
