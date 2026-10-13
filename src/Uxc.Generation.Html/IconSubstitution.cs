using System.Globalization;
using System.Text.Json;
using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;

namespace Uxc.Generation.Html;

/// <summary>One rasterised Bootstrap Icons glyph (<c>vendor/bootstrap-icons/raster-index.json</c>).</summary>
/// <param name="Name">The icon name: its class is <c>bi-</c> + name.</param>
/// <param name="Codepoint">The font code point, hex.</param>
/// <param name="Ink">The ink box at <see cref="IconRasterIndex.EmPx"/>, relative to the pen origin on the baseline.</param>
/// <param name="Coverage">Coverage over <paramref name="Ink"/>, row-major, 0 to 1.</param>
public sealed record IconGlyph(string Name, string Codepoint, Box Ink, IReadOnlyList<double> Coverage);

/// <summary>The raster index of the vendored Bootstrap Icons (built once by <c>tools/build-icon-index.ps1</c>, tasks.md T160).</summary>
public sealed class IconRasterIndex
{
    /// <summary>The index file, under <c>vendor/</c>.</summary>
    public const string VendorPath = "bootstrap-icons/raster-index.json";

    private IconRasterIndex(string version, int emPx, double ascent, double descent, IReadOnlyList<IconGlyph> glyphs)
    {
        Version = version;
        EmPx = emPx;
        Ascent = ascent;
        Descent = descent;
        Glyphs = glyphs;
    }

    /// <summary>The Bootstrap Icons release the index was drawn from.</summary>
    public string Version { get; }

    /// <summary>The font size the glyphs were drawn at, in px.</summary>
    public int EmPx { get; }

    /// <summary>The font's ascent, as a share of the em.</summary>
    public double Ascent { get; }

    /// <summary>The font's descent, as a share of the em.</summary>
    public double Descent { get; }

    /// <summary>Every glyph, in name order.</summary>
    public IReadOnlyList<IconGlyph> Glyphs { get; }

    /// <summary>Reads the index at <paramref name="path"/>.</summary>
    public static IconRasterIndex Load(string path)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        JsonElement r = doc.RootElement;
        List<IconGlyph> glyphs = [];
        foreach (JsonElement g in r.GetProperty("icons").EnumerateArray())
        {
            string mask = g.GetProperty("mask").GetString()!;
            double[] coverage = [.. mask.Select(c => Convert.ToInt32(c.ToString(), 16) / 15.0)];
            glyphs.Add(new IconGlyph(g.GetProperty("name").GetString()!, g.GetProperty("codepoint").GetString()!,
                new Box(g.GetProperty("x").GetInt32(), g.GetProperty("y").GetInt32(), g.GetProperty("w").GetInt32(), g.GetProperty("h").GetInt32()), coverage));
        }

        return new IconRasterIndex(r.GetProperty("version").GetString()!, r.GetProperty("emPx").GetInt32(),
            r.GetProperty("ascent").GetDouble(), r.GetProperty("descent").GetDouble(), [.. glyphs.OrderBy(g => g.Name, StringComparer.Ordinal)]);
    }
}

/// <summary>Whether an icon is drawn with a Bootstrap Icons glyph, and how.</summary>
/// <param name="Substituted">The glyph reproduces the crop within the thresholds; otherwise the crop is kept (FR-101).</param>
/// <param name="Glyph">The closest glyph by mask IoU, if any glyph has the icon's proportions.</param>
/// <param name="MaskIoU">Its ink-mask IoU with the crop, on a common grid.</param>
/// <param name="MeanDeltaE">The mean ΔE00 between the crop and the glyph drawn in the icon's ink over its background, per pixel.</param>
/// <param name="FontSize">The font size that draws the glyph at the crop's ink size, in px.</param>
/// <param name="Offset">Where the glyph's em box starts relative to the crop's top-left corner, in px (for CSS margins).</param>
/// <param name="Ink">The icon's ink colour (the glyph's CSS colour), fitted to the crop through the glyph's coverage.</param>
/// <param name="Reason">Why it is, or is not, substituted.</param>
public sealed record IconDecision(bool Substituted, IconGlyph? Glyph, double MaskIoU, double MeanDeltaE, double FontSize, (double X, double Y) Offset, Color Ink, string Reason);

/// <summary>
/// Icon substitution (tasks.md T160; FR-100, FR-101): an icon crop is drawn with a Bootstrap Icons glyph only when the glyph
/// reproduces it, else the crop is kept.
/// </summary>
/// <remarks>
/// <para>
/// <b>Coverage.</b> Each crop pixel's coverage is where its colour lies between the background (the median of the ring of
/// pixels around the crop) and the ink (the mean of the pixels at least 90 % of the way from the background to the farthest
/// one), projected on that line and clamped to [0, 1].
/// </para>
/// <para>
/// <b>Shape.</b> Glyphs whose ink box proportions differ from the crop's by more than <see cref="MaxAspectDifference"/> (in
/// log ratio) are skipped. The crop's and each remaining glyph's coverage are resampled from their ink boxes onto a
/// <see cref="Grid"/> × <see cref="Grid"/> grid (area averaging) and 3×3 box-blurred, so a sub-pixel phase difference in a
/// one-pixel stroke does not count as a different shape; the mask IoU is the soft IoU, Σ min over Σ max of the coverages. The best
/// glyph has the highest IoU (then the first name).
/// </para>
/// <para>
/// <b>Colour.</b> The best glyph is then drawn at the crop's ink size — its coverage resampled onto the crop's pixels, at the
/// best of nine half-pixel shifts, and blended between background and ink — the crop's darkest pixels, or an ink fitted by
/// least squares through that coverage (thin strokes never reach full ink), whichever reproduces the crop better — and compared with the crop pixel by pixel, both 3×3 box-blurred: a one-pixel
/// tolerance, as for the shape. It substitutes only with an IoU of at
/// least <see cref="MinMaskIoU"/> and a mean ΔE00 of at most <see cref="MaxMeanDeltaE"/>.
/// </para>
/// </remarks>
public sealed class IconSubstitution
{
    /// <summary>The least mask IoU of a substitution.</summary>
    public const double MinMaskIoU = 0.7;

    /// <summary>The largest mean per-pixel ΔE00 of a substitution.</summary>
    public const double MaxMeanDeltaE = 6.5;

    /// <summary>The largest difference between the crop's and a glyph's ink proportions, as |ln(aspect ratio)|.</summary>
    public const double MaxAspectDifference = 0.2;

    /// <summary>The side of the common comparison grid, in cells.</summary>
    public const int Grid = 24;

    private readonly IconRasterIndex _index;
    private readonly Dictionary<string, double[]> _grids;

    /// <summary>Creates the substitution over <paramref name="index"/>.</summary>
    public IconSubstitution(IconRasterIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        _index = index;
        _grids = index.Glyphs.Where(g => g.Ink.Width > 0).ToDictionary(g => g.Name, g => Blur(Resample(g.Coverage, g.Ink.Width, g.Ink.Height, Grid, Grid), Grid, Grid), StringComparer.Ordinal);
    }

    /// <summary>The decision for the icon whose ink box in <paramref name="matrix"/> is <paramref name="crop"/>.</summary>
    public IconDecision Decide(PixelMatrix matrix, Box crop)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        Color background = Ring(matrix, crop);
        Color ink = InkOf(matrix, crop, background);
        double[] coverage = Coverage(matrix, crop, background, ink);
        double[] grid = Blur(Resample(coverage, crop.Width, crop.Height, Grid, Grid), Grid, Grid);
        double aspect = Math.Log((double)crop.Width / crop.Height);

        IconGlyph? best = null;
        double bestIoU = -1;
        foreach (IconGlyph g in _index.Glyphs)
        {
            if (g.Ink.Width == 0 || Math.Abs(Math.Log((double)g.Ink.Width / g.Ink.Height) - aspect) > MaxAspectDifference)
            {
                continue;
            }

            double iou = IoU(grid, _grids[g.Name]);
            if (iou > bestIoU)
            {
                (best, bestIoU) = (g, iou);
            }
        }

        if (best is null)
        {
            return new IconDecision(false, null, 0, double.PositiveInfinity, 0, default, ink, $"no Bootstrap Icons glyph has the proportions of {crop.Width}×{crop.Height}");
        }

        double scale = (double)crop.Height / best.Ink.Height;
        double fontSize = Math.Round(_index.EmPx * scale, 2);
        (double X, double Y) offset = (Math.Round(-best.Ink.X * scale, 2), Math.Round(-((_index.Ascent * _index.EmPx) + best.Ink.Y) * scale, 2));
        Color[] seen = BlurColours(matrix, crop);
        double deltaE = double.PositiveInfinity;
        Color fitted = ink;
        foreach (double dy in Shifts)
        {
            foreach (double dx in Shifts)
            {
                double[] coverageAt = Draw(best, crop.Width, crop.Height, dx, dy);
                double[] drawn = Blur(coverageAt, crop.Width, crop.Height);
                foreach (Color candidate in (Color[])[ink, FitInk(matrix, crop, background, coverageAt) ?? ink])
                {
                    double sum = 0;
                    for (int i = 0; i < crop.Area; i++)
                    {
                        sum += DeltaE.Ciede2000(seen[i], Blend(background, candidate, drawn[i]));
                    }

                    if (sum / crop.Area < deltaE)
                    {
                        (deltaE, fitted) = (sum / crop.Area, candidate);
                    }
                }
            }
        }

        ink = fitted;

        deltaE = Math.Round(deltaE, 2);
        double maskIoU = Math.Round(bestIoU, 3);
        bool substituted = maskIoU >= MinMaskIoU && deltaE <= MaxMeanDeltaE;
        string measures = string.Create(CultureInfo.InvariantCulture, $"bi-{best.Name}: mask IoU {maskIoU:0.000}, mean ΔE00 {deltaE:0.00}");
        string reason = substituted
            ? $"{measures} (thresholds {MinMaskIoU.ToString(CultureInfo.InvariantCulture)} / {MaxMeanDeltaE.ToString(CultureInfo.InvariantCulture)})"
            : $"crop kept, the closest glyph would reduce fidelity: {measures}";
        return new IconDecision(substituted, best, maskIoU, deltaE, fontSize, offset, ink, reason);
    }

    // The ink that best explains the crop as the glyph drawn over the background, by least squares per channel: each pixel is
    // background + coverage × (ink − background). Thin strokes never reach full coverage, so the crop's darkest pixels alone
    // underestimate the ink. Null when the glyph covers nothing.
    private static Color? FitInk(PixelMatrix m, Box b, Color background, double[] coverage)
    {
        double dd = 0, r = 0, g = 0, bl = 0;
        for (int y = 0; y < b.Height; y++)
        {
            for (int x = 0; x < b.Width; x++)
            {
                double d = coverage[(y * b.Width) + x];
                Rgba p = m[b.X + x, b.Y + y];
                dd += d * d;
                (r, g, bl) = (r + (d * (p.R - background.R)), g + (d * (p.G - background.G)), bl + (d * (p.B - background.B)));
            }
        }

        if (dd < 1e-9)
        {
            return null;
        }

        static byte Channel(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
        return new Color(Channel(background.R + (r / dd)), Channel(background.G + (g / dd)), Channel(background.B + (bl / dd)));
    }

    private static Color Blend(Color background, Color ink, double t) => new(
        (byte)Math.Round(background.R + ((ink.R - background.R) * t)),
        (byte)Math.Round(background.G + ((ink.G - background.G) * t)),
        (byte)Math.Round(background.B + ((ink.B - background.B) * t)));

    // The median colour, per channel, of the one-pixel ring around the box (inside the page).
    private static Color Ring(PixelMatrix m, Box b)
    {
        List<Rgba> ring = [];
        for (int x = b.X - 1; x <= b.Right; x++)
        {
            foreach (int y in (int[])[b.Y - 1, b.Bottom])
            {
                if (m.Contains(x, y))
                {
                    ring.Add(m[x, y]);
                }
            }
        }

        for (int y = b.Y; y < b.Bottom; y++)
        {
            foreach (int x in (int[])[b.X - 1, b.Right])
            {
                if (m.Contains(x, y))
                {
                    ring.Add(m[x, y]);
                }
            }
        }

        if (ring.Count == 0)
        {
            return new Color(255, 255, 255);
        }

        static byte Median(IEnumerable<byte> v)
        {
            byte[] s = [.. v.Order()];
            return s[s.Length / 2];
        }

        return new Color(Median(ring.Select(p => p.R)), Median(ring.Select(p => p.G)), Median(ring.Select(p => p.B)));
    }

    // The mean of the pixels at least 90 % as far from the background as the farthest one.
    private static Color InkOf(PixelMatrix m, Box b, Color background)
    {
        List<(Rgba P, double D)> pixels = [];
        for (int y = b.Y; y < b.Bottom; y++)
        {
            for (int x = b.X; x < b.Right; x++)
            {
                Rgba p = m[x, y];
                pixels.Add((p, Distance(p, background)));
            }
        }

        double far = pixels.Max(p => p.D);
        Rgba[] ink = [.. pixels.Where(p => p.D >= 0.9 * far).Select(p => p.P)];
        return new Color((byte)Math.Round(ink.Average(p => p.R)), (byte)Math.Round(ink.Average(p => p.G)), (byte)Math.Round(ink.Average(p => p.B)));
    }

    private static double Distance(Rgba p, Color c) => Math.Sqrt(Math.Pow(p.R - c.R, 2) + Math.Pow(p.G - c.G, 2) + Math.Pow(p.B - c.B, 2));

    // Each pixel's position between background and ink, projected on that line, in [0, 1].
    private static double[] Coverage(PixelMatrix m, Box b, Color background, Color ink)
    {
        double dr = ink.R - background.R, dg = ink.G - background.G, db = ink.B - background.B;
        double length = (dr * dr) + (dg * dg) + (db * db);
        double[] coverage = new double[b.Area];
        for (int y = 0; y < b.Height; y++)
        {
            for (int x = 0; x < b.Width; x++)
            {
                Rgba p = m[b.X + x, b.Y + y];
                double t = length == 0 ? 0 : (((p.R - background.R) * dr) + ((p.G - background.G) * dg) + ((p.B - background.B) * db)) / length;
                coverage[(y * b.Width) + x] = Math.Clamp(t, 0, 1);
            }
        }

        return coverage;
    }

    // Area-averaging resample of a w×h coverage map onto tw×th.
    private static double[] Resample(IReadOnlyList<double> source, int w, int h, int tw, int th)
    {
        double[] target = new double[tw * th];
        double sx = (double)w / tw, sy = (double)h / th;
        for (int ty = 0; ty < th; ty++)
        {
            double y0 = ty * sy, y1 = y0 + sy;
            for (int tx = 0; tx < tw; tx++)
            {
                double x0 = tx * sx, x1 = x0 + sx, sum = 0, area = 0;
                for (int y = (int)Math.Floor(y0); y < Math.Min(h, (int)Math.Ceiling(y1)); y++)
                {
                    double fy = Math.Min(y1, y + 1) - Math.Max(y0, y);
                    for (int x = (int)Math.Floor(x0); x < Math.Min(w, (int)Math.Ceiling(x1)); x++)
                    {
                        double f = fy * (Math.Min(x1, x + 1) - Math.Max(x0, x));
                        sum += source[(y * w) + x] * f;
                        area += f;
                    }
                }

                target[(ty * tw) + tx] = area == 0 ? 0 : sum / area;
            }
        }

        return target;
    }

    // The soft IoU of two coverage grids: Σ min over Σ max.
    private static double IoU(double[] a, double[] b)
    {
        double both = 0, either = 0;
        for (int i = 0; i < a.Length; i++)
        {
            both += Math.Min(a[i], b[i]);
            either += Math.Max(a[i], b[i]);
        }

        return either == 0 ? 0 : both / either;
    }

    // A 3×3 box blur (edges clamped): a one-cell tolerance for sub-pixel phase.
    private static double[] Blur(double[] g, int w, int h)
    {
        double[] r = new double[g.Length];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                double sum = 0;
                for (int j = -1; j <= 1; j++)
                {
                    for (int i = -1; i <= 1; i++)
                    {
                        sum += g[(Math.Clamp(y + j, 0, h - 1) * w) + Math.Clamp(x + i, 0, w - 1)];
                    }
                }

                r[(y * w) + x] = sum / 9;
            }
        }

        return r;
    }

    private static readonly double[] Shifts = [-0.5, 0, 0.5];

    // The crop's pixels, 3×3 box-blurred within the crop (edges clamped): the same one-pixel tolerance as the shape.
    private static Color[] BlurColours(PixelMatrix m, Box b)
    {
        double[] r = new double[b.Area], g = new double[b.Area], bl = new double[b.Area];
        for (int y = 0; y < b.Height; y++)
        {
            for (int x = 0; x < b.Width; x++)
            {
                Rgba p = m[b.X + x, b.Y + y];
                (r[(y * b.Width) + x], g[(y * b.Width) + x], bl[(y * b.Width) + x]) = (p.R, p.G, p.B);
            }
        }

        double[] rr = Blur(r, b.Width, b.Height), gg = Blur(g, b.Width, b.Height), bb = Blur(bl, b.Width, b.Height);
        return [.. Enumerable.Range(0, checked((int)b.Area)).Select(i => new Color((byte)Math.Round(rr[i]), (byte)Math.Round(gg[i]), (byte)Math.Round(bb[i])))];
    }

    // The glyph's coverage on a w×h pixel grid over its ink box, shifted by (dx, dy) target pixels.
    private static double[] Draw(IconGlyph g, int w, int h, double dx, double dy)
    {
        double sx = (double)g.Ink.Width / w, sy = (double)g.Ink.Height / h;
        double[] target = new double[w * h];
        for (int ty = 0; ty < h; ty++)
        {
            double y0 = (ty - dy) * sy, y1 = y0 + sy;
            for (int tx = 0; tx < w; tx++)
            {
                double x0 = (tx - dx) * sx, x1 = x0 + sx, sum = 0, area = sx * sy;
                for (int y = Math.Max(0, (int)Math.Floor(y0)); y < Math.Min(g.Ink.Height, (int)Math.Ceiling(y1)); y++)
                {
                    double fy = Math.Min(y1, y + 1) - Math.Max(y0, y);
                    for (int x = Math.Max(0, (int)Math.Floor(x0)); x < Math.Min(g.Ink.Width, (int)Math.Ceiling(x1)); x++)
                    {
                        sum += g.Coverage[(y * g.Ink.Width) + x] * fy * (Math.Min(x1, x + 1) - Math.Max(x0, x));
                    }
                }

                target[(ty * w) + tx] = sum / area;
            }
        }

        return target;
    }
}
