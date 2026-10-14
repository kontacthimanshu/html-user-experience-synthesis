using System.Globalization;
using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Primitives.Shapes;
using Uxc.Validation.Matching;
using Uxc.Vom;

namespace Uxc.Validation;

/// <summary>What the error model measured for one render.</summary>
/// <param name="Components">The error components; those not measured yet are 0.</param>
/// <param name="Weights">The weights E was computed with (0 for unmeasured components).</param>
/// <param name="Error">The weighted error E.</param>
/// <param name="HardGateFailures">Meaningful source regions without a render match, in id order.</param>
/// <param name="Differences">Per-element differences with <c>diff:</c> ids, ordered by source element then category.</param>
public sealed record ErrorMeasurement(
    ErrorComponents Components,
    ErrorComponents Weights,
    double Error,
    IReadOnlyList<HardGateFailure> HardGateFailures,
    IReadOnlyList<VisualDifference> Differences)
{
    /// <summary><c>1 − E</c>.</summary>
    public double VisualSimilarity => 1 - Error;
}

/// <summary>
/// The visual error model (research R-011; tasks.md T075, T148): seven components, each in [0, 1], their weighted mean E and
/// the hard gate.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>ColorError</b>: mean over pixels of <c>min(ΔE00, 20) / 20</c>, where a ΔE00 below <c>aaFloorDeltaE</c> counts
/// as 0 (anti-aliasing). A pixel present in only one matrix counts as 1.</item>
/// <item><b>PositionError</b>: source-area-weighted mean over matched pairs of centroid offset / source diagonal, each
/// capped at 1.</item>
/// <item><b>SizeError</b>: source-area-weighted mean of <c>(|Δw|/w + |Δh|/h) / 2</c>, each capped at 1.</item>
/// <item><b>BoundaryError</b>: the share of matched pairs whose border differs — one has a border and the other none, its
/// colour differs by ΔE00 ≥ <see cref="BorderColourDeltaE"/>, a side's width by ≥ 1 px, or a corner's radius by ≥
/// <see cref="BorderRadiusPx"/>.</item>
/// <item><b>TextError</b>: 1 − the mean glyph-mask IoU over matched pairs whose source is a text region. A glyph mask is the
/// pixels of the pair's union box that differ from that box's commonest colour (its background) by ΔE00 ≥
/// <see cref="InkDeltaE"/>, in each matrix; two empty masks agree.</item>
/// <item><b>MissingRegionError</b>: unmatched meaningful source area / meaningful source area.</item>
/// <item><b>UnexpectedRegionError</b>: the area covered by unmatched meaningful render elements (their union) / page area.</item>
/// </list>
/// A meaningful element is a comparable one (<see cref="VomMatcher.Comparable"/>) whose area is at least
/// <c>minRegionArea · scale²</c> (research R-015). <c>E = Σ wₖ·Eₖ / Σ wₖ</c> with the configured weights; when they are all
/// 0 the seven are weighted equally instead, and the report shows the weights used.
/// </remarks>
public sealed class ErrorModel
{
    private readonly ValidationConfig _validation;
    private readonly SegmentationConfig _segmentation;

    /// <summary>Creates the model from the run configuration.</summary>
    public ErrorModel(UxcConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _validation = config.Validation;
        _segmentation = config.Segmentation;
    }

    /// <summary>Measures <paramref name="render"/> against <paramref name="source"/>.</summary>
    /// <param name="source">The source matrix.</param>
    /// <param name="render">The render matrix.</param>
    /// <param name="sourceVom">The source VOM.</param>
    /// <param name="matching">The source-to-render element matching.</param>
    /// <param name="targets">Where corrections apply (the semantic model), so each difference carries its correction target (T149).</param>
    public ErrorMeasurement Measure(PixelMatrix source, PixelMatrix render, Uxc.Vom.Vom sourceVom, VomMatching matching, SemanticTargets? targets = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(render);
        ArgumentNullException.ThrowIfNull(sourceVom);
        ArgumentNullException.ThrowIfNull(matching);

        double minArea = _segmentation.MinRegionArea * sourceVom.ScaleFactor * sourceVom.ScaleFactor;
        bool Meaningful(VomElement e) => e.Bounds.Area >= minArea;

        double color = ColorError(source, render, _validation.AaFloorDeltaE);
        (double position, double size) = GeometryErrors(matching.Pairs);

        double meaningfulArea = VomMatcher.Comparable(sourceVom).Where(Meaningful).Sum(e => (double)e.Bounds.Area);
        VomElement[] missing = [.. matching.UnmatchedSource.Where(Meaningful).Where(e => !Reproduced(source, render, e.Bounds, _validation.AaFloorDeltaE))];
        double missingRegion = meaningfulArea > 0 ? Math.Min(1, missing.Sum(e => (double)e.Bounds.Area) / meaningfulArea) : 0;

        double boundary = BoundaryError(matching.Pairs);
        double text = TextError(source, render, matching.Pairs, _validation.AaFloorDeltaE);
        VomElement[] extra = [.. matching.UnmatchedRender.Where(Meaningful)];
        double unexpected = CoveredShare(extra, source.Width, source.Height);

        ErrorComponents components = new(color, position, size, boundary, text, missingRegion, unexpected);
        ErrorWeights w = _validation.Weights;
        ErrorComponents weights = new(w.Color, w.Position, w.Size, w.Boundary, w.Text, w.MissingRegion, w.UnexpectedRegion);
        double total = weights.Color + weights.Position + weights.Size + weights.Boundary + weights.Text + weights.MissingRegion + weights.UnexpectedRegion;
        if (total <= 0)
        {
            const double Equal = 1.0 / 7;
            weights = new(Equal, Equal, Equal, Equal, Equal, Equal, Equal);
            total = 7 * Equal;
        }

        double error = ((weights.Color * color) + (weights.Position * position) + (weights.Size * size) + (weights.Boundary * boundary)
            + (weights.Text * text) + (weights.MissingRegion * missingRegion) + (weights.UnexpectedRegion * unexpected)) / total;
        HardGateFailure[] hardGate = [.. missing.Select(e => new HardGateFailure(e.Id, e.PrimitiveType, e.Bounds))];
        return new ErrorMeasurement(components, weights, Math.Clamp(error, 0, 1), hardGate,
            DifferenceExtractor.Extract(source, render, matching, missing, extra, _validation.AaFloorDeltaE, targets));
    }

    /// <summary>
    /// The most pixels of an unmatched source element's box, as a share of its perimeter, that the render may change past the
    /// anti-aliasing floor for the element still to count as drawn.
    /// </summary>
    public const double ReproducedPerimeterShare = 0.02;

    /// <summary>
    /// Whether the render draws <paramref name="box"/> as the source does although no render element matched it: at most
    /// <see cref="ReproducedPerimeterShare"/> of its perimeter in pixels differ by more than <paramref name="aaFloorDeltaE"/>.
    /// The render's own segmentation can join a region to a neighbour through a corner pixel a level or two off (a table's
    /// last row ran into the page through its rounded corner with 13 pixels changed of 68 324), and such a region is not
    /// missing. Dropped content always changes more: text its glyphs, a faint box its whole border, a small icon any pixel.
    /// </summary>
    public static bool Reproduced(PixelMatrix source, PixelMatrix render, Box box, double aaFloorDeltaE)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(render);

        if (box.X < 0 || box.Y < 0 || box.Right > Math.Min(source.Width, render.Width) || box.Bottom > Math.Min(source.Height, render.Height))
        {
            return false;
        }

        double allowed = ReproducedPerimeterShare * 2 * (box.Width + box.Height);
        int changed = 0;
        for (int y = box.Y; y < box.Bottom; y++)
        {
            ReadOnlySpan<Rgba> a = source.GetRow(y), b = render.GetRow(y);
            for (int x = box.X; x < box.Right; x++)
            {
                Rgba p = a[x], q = b[x];
                if ((p.R != q.R || p.G != q.G || p.B != q.B)
                    && DeltaE.Ciede2000(Lab.FromSrgb(p.R, p.G, p.B), Lab.FromSrgb(q.R, q.G, q.B)) > aaFloorDeltaE && ++changed > allowed)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>ColorError over two matrices, aligned at the top-left.</summary>
    public static double ColorError(PixelMatrix source, PixelMatrix render, double aaFloorDeltaE)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(render);

        int width = Math.Min(source.Width, render.Width), height = Math.Min(source.Height, render.Height);
        long all = (long)Math.Max(source.Width, render.Width) * Math.Max(source.Height, render.Height);
        double sum = all - ((long)width * height);   // pixels present in only one matrix
        Dictionary<uint, Lab> lab = [];
        Lab LabOf(Rgba p)
        {
            if (!lab.TryGetValue(p.Packed, out Lab value))
            {
                value = Lab.FromSrgb(p.R, p.G, p.B);
                lab[p.Packed] = value;
            }

            return value;
        }

        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<Rgba> a = source.GetRow(y)[..width], b = render.GetRow(y)[..width];
            for (int x = 0; x < width; x++)
            {
                Rgba p = a[x], q = b[x];
                if (p.R == q.R && p.G == q.G && p.B == q.B)
                {
                    continue;
                }

                double deltaE = DeltaE.Ciede2000(LabOf(p), LabOf(q));
                if (deltaE >= aaFloorDeltaE)
                {
                    sum += Math.Min(deltaE, VomMatcher.ColorCap) / VomMatcher.ColorCap;
                }
            }
        }

        return all > 0 ? sum / all : 0;
    }

    /// <summary>The colour difference (ΔE00) from which two borders differ.</summary>
    public const double BorderColourDeltaE = 5;

    /// <summary>The radius difference, in px, from which two corners differ.</summary>
    public const double BorderRadiusPx = 2;

    /// <summary>The colour difference (ΔE00) from its background from which a pixel is glyph ink, never below the anti-aliasing floor.</summary>
    public const double InkDeltaE = 10;

    /// <summary>BoundaryError: the share of matched pairs whose borders differ.</summary>
    public static double BoundaryError(IReadOnlyList<VomPair> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        return pairs.Count == 0 ? 0 : pairs.Count(p => BordersDiffer(p.Source, p.Render)) / (double)pairs.Count;
    }

    /// <summary>Whether two elements' borders differ: presence, colour, any side's width or any corner's radius.</summary>
    public static bool BordersDiffer(VomElement source, VomElement render)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(render);
        if (source.Border is null != render.Border is null)
        {
            return true;
        }

        if (source.Border is { } s && render.Border is { } r)
        {
            if (DeltaE.Ciede2000(s.Color, r.Color) >= BorderColourDeltaE)
            {
                return true;
            }

            double[] sw = [s.Widths.Top, s.Widths.Right, s.Widths.Bottom, s.Widths.Left], rw = [r.Widths.Top, r.Widths.Right, r.Widths.Bottom, r.Widths.Left];
            if (sw.Zip(rw).Any(x => Math.Abs(x.First - x.Second) >= 1))
            {
                return true;
            }
        }

        return source.Radius.All.Zip(render.Radius.All).Any(x => Math.Abs(x.First - x.Second) >= BorderRadiusPx);
    }

    /// <summary>TextError: 1 − the mean glyph-mask IoU of the matched text pairs (0 without any).</summary>
    public static double TextError(PixelMatrix source, PixelMatrix render, IReadOnlyList<VomPair> pairs, double aaFloorDeltaE)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(render);
        ArgumentNullException.ThrowIfNull(pairs);
        VomPair[] text = [.. pairs.Where(p => p.Source.PrimitiveType == PrimitiveType.TextRegion)];
        if (text.Length == 0)
        {
            return 0;
        }

        double ink = Math.Max(InkDeltaE, aaFloorDeltaE);
        double iou = 0;
        foreach (VomPair pair in text)
        {
            Box box = Clip(pair.Source.Bounds.Union(pair.Render.Bounds), Math.Min(source.Width, render.Width), Math.Min(source.Height, render.Height));
            iou += GlyphIoU(source, render, box, ink);
        }

        return Math.Clamp(1 - (iou / text.Length), 0, 1);
    }

    // The IoU of the two matrices' glyph masks over `box`: ink is what differs from the box's commonest colour in each.
    internal static double GlyphIoU(PixelMatrix source, PixelMatrix render, Box box, double ink)
    {
        if (box.Width <= 0 || box.Height <= 0)
        {
            return 1;
        }

        bool[] a = Mask(source, box, ink), b = Mask(render, box, ink);
        int both = 0, either = 0;
        for (int i = 0; i < a.Length; i++)
        {
            both += a[i] && b[i] ? 1 : 0;
            either += a[i] || b[i] ? 1 : 0;
        }

        return either == 0 ? 1 : (double)both / either;
    }

    /// <summary>
    /// The agreement of the two matrices' glyph masks over <paramref name="box"/> with <paramref name="slack"/> px of tolerance:
    /// the share of each mask's ink that has ink of the other within the slack, the two shares averaged (1 for two empty masks).
    /// The text-effect verifier's measure (T189): two renders of the same text differ by sub-pixel placement, which costs thin
    /// strokes most of their exact IoU.
    /// </summary>
    internal static double GlyphAgreement(PixelMatrix source, PixelMatrix render, Box box, double ink, int slack)
    {
        if (box.Width <= 0 || box.Height <= 0)
        {
            return 1;
        }

        bool[] a = Mask(source, box, ink), b = Mask(render, box, ink);
        bool Near(bool[] mask, int x, int y)
        {
            for (int dy = -slack; dy <= slack; dy++)
            {
                for (int dx = -slack; dx <= slack; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx >= 0 && ny >= 0 && nx < box.Width && ny < box.Height && mask[(ny * box.Width) + nx])
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        int inkA = 0, inkB = 0, metA = 0, metB = 0;
        for (int y = 0; y < box.Height; y++)
        {
            for (int x = 0; x < box.Width; x++)
            {
                int i = (y * box.Width) + x;
                if (a[i])
                {
                    inkA++;
                    metA += Near(b, x, y) ? 1 : 0;
                }

                if (b[i])
                {
                    inkB++;
                    metB += Near(a, x, y) ? 1 : 0;
                }
            }
        }

        return inkA + inkB == 0 ? 1 : inkA == 0 || inkB == 0 ? 0 : ((metA / (double)inkA) + (metB / (double)inkB)) / 2;
    }

    private static bool[] Mask(PixelMatrix m, Box box, double ink)
    {
        Dictionary<uint, int> counts = [];
        for (int y = box.Y; y < box.Bottom; y++)
        {
            ReadOnlySpan<Rgba> row = m.GetRow(y);
            for (int x = box.X; x < box.Right; x++)
            {
                counts[row[x].Packed] = counts.GetValueOrDefault(row[x].Packed) + 1;
            }
        }

        uint background = counts.OrderByDescending(c => c.Value).ThenBy(c => c.Key).First().Key;
        Rgba back = Find(m, box, background);
        Color behind = new(back.R, back.G, back.B);
        bool[] mask = new bool[box.Width * box.Height];
        Dictionary<uint, bool> isInk = [];
        for (int y = box.Y; y < box.Bottom; y++)
        {
            ReadOnlySpan<Rgba> row = m.GetRow(y);
            for (int x = box.X; x < box.Right; x++)
            {
                Rgba p = row[x];
                if (p.Packed == background)
                {
                    continue;
                }

                if (!isInk.TryGetValue(p.Packed, out bool inked))
                {
                    inked = DeltaE.Ciede2000(new Color(p.R, p.G, p.B), behind) >= ink;
                    isInk[p.Packed] = inked;
                }

                mask[((y - box.Y) * box.Width) + (x - box.X)] = inked;
            }
        }

        return mask;
    }

    private static Rgba Find(PixelMatrix m, Box box, uint packed)
    {
        for (int y = box.Y; y < box.Bottom; y++)
        {
            ReadOnlySpan<Rgba> row = m.GetRow(y);
            for (int x = box.X; x < box.Right; x++)
            {
                if (row[x].Packed == packed)
                {
                    return row[x];
                }
            }
        }

        return default;
    }

    private static Box Clip(Box b, int width, int height)
    {
        int x = Math.Max(0, b.X), y = Math.Max(0, b.Y);
        return new Box(x, y, Math.Max(0, Math.Min(width, b.Right) - x), Math.Max(0, Math.Min(height, b.Bottom) - y));
    }

    /// <summary>The share of a <paramref name="width"/>×<paramref name="height"/> page covered by the union of <paramref name="elements"/>.</summary>
    public static double CoveredShare(IEnumerable<VomElement> elements, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(elements);
        if (width <= 0 || height <= 0)
        {
            return 0;
        }

        bool[] covered = new bool[width * height];
        long count = 0;
        foreach (VomElement e in elements)
        {
            Box b = Clip(e.Bounds, width, height);
            for (int y = b.Y; y < b.Bottom; y++)
            {
                for (int x = b.X; x < b.Right; x++)
                {
                    int i = (y * width) + x;
                    if (!covered[i])
                    {
                        covered[i] = true;
                        count++;
                    }
                }
            }
        }

        return Math.Min(1, count / ((double)width * height));
    }

    private static (double Position, double Size) GeometryErrors(IReadOnlyList<VomPair> pairs)
    {
        double weight = 0, position = 0, size = 0;
        foreach (VomPair pair in pairs)
        {
            double area = pair.Source.Bounds.Area;
            weight += area;
            position += area * PositionOf(pair);
            size += area * SizeOf(pair);
        }

        return weight > 0 ? (position / weight, size / weight) : (0, 0);
    }

    private static (double X, double Y) Centre(Box b) => (b.X + b.SubPixel.Dx + ((b.Width + b.SubPixel.Dw) / 2.0), b.Y + b.SubPixel.Dy + ((b.Height + b.SubPixel.Dh) / 2.0));

    private static double Offset(VomPair pair)
    {
        (double sx, double sy) = Centre(pair.Source.Bounds);
        (double rx, double ry) = Centre(pair.Render.Bounds);
        return Math.Sqrt(((rx - sx) * (rx - sx)) + ((ry - sy) * (ry - sy)));
    }

    private static double PositionOf(VomPair pair)
    {
        Box s = pair.Source.Bounds;
        double diagonal = Math.Sqrt(((double)s.Width * s.Width) + ((double)s.Height * s.Height));
        return Math.Min(1, Offset(pair) / diagonal);
    }

    private static double SizeOf(VomPair pair)
    {
        Box s = pair.Source.Bounds, r = pair.Render.Bounds;
        return Math.Min(1, ((Math.Abs(r.Width - s.Width) / (double)s.Width) + (Math.Abs(r.Height - s.Height) / (double)s.Height)) / 2);
    }
}
