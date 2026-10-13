using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Text.Effects;

namespace Uxc.Validation;

/// <summary>
/// The glyph error of a rendering against its source crop, as the text-effect and font verifications measure it (T189): the
/// error model's glyph-mask agreement, the two aligned on their ink.
/// </summary>
internal static class GlyphError
{
    // The error model's glyph-mask comparison of the two crops (1 − ErrorModel.GlyphAgreement with `slack` px of tolerance),
    // aligned on the top-left of their ink at the best of ±1 px: sub-pixel placement and LCD anti-aliasing differ between two
    // renders of the same text. The text-effect verification allows a pixel of slack (the same text, placed apart); the font
    // verification none (with a pixel, nearly any face of the same size agrees). 1 when either has no ink.
    public static double Aligned(PixelMatrix source, Box sourceBox, PixelMatrix render, Box renderBox, int slack = 1)
    {
        if (InkBox(source, sourceBox) is not Box a || InkBox(render, renderBox) is not Box b)
        {
            return 1;
        }

        int width = Math.Max(a.Width, b.Width) + 2, height = Math.Max(a.Height, b.Height) + 2;
        PixelMatrix s = Crop(source, a.X - 1, a.Y - 1, width, height);
        double best = 0;
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                PixelMatrix r = Crop(render, b.X - 1 + dx, b.Y - 1 + dy, width, height);
                best = Math.Max(best, ErrorModel.GlyphAgreement(s, r, new Box(0, 0, width, height), ErrorModel.InkDeltaE, slack));
            }
        }

        return Math.Round(1 - best, 6);
    }

    /// <summary>
    /// The coverage error of a rendering against its source crop: each pixel's ink share (0 the background, 1 the ink colour, by
    /// luminance between the two), compared as Σ|a − b| ÷ Σ max(a, b) with the two aligned on the top-left of their ink at the best
    /// of ±2 px. Unlike a binary mask it sees what anti-aliasing carries: a heavier weight or a larger size changes the coverage,
    /// not only which pixels count as ink. 1 when either has no ink.
    /// </summary>
    public static double Coverage(PixelMatrix source, Box sourceBox, PixelMatrix render, Box renderBox)
    {
        if (InkBox(source, sourceBox) is not Box a || InkBox(render, renderBox) is not Box b)
        {
            return 1;
        }

        const int Reach = 2;
        int width = Math.Max(a.Width, b.Width) + (2 * Reach), height = Math.Max(a.Height, b.Height) + (2 * Reach);
        double[] s = Shares(Crop(source, a.X - Reach, a.Y - Reach, width, height));
        double best = 1;
        for (int dy = -Reach; dy <= Reach; dy++)
        {
            for (int dx = -Reach; dx <= Reach; dx++)
            {
                double[] r = Shares(Crop(render, b.X - Reach + dx, b.Y - Reach + dy, width, height));
                double diff = 0, total = 0;
                for (int i = 0; i < s.Length; i++)
                {
                    diff += Math.Abs(s[i] - r[i]);
                    total += Math.Max(s[i], r[i]);
                }

                best = Math.Min(best, total <= 0 ? 1 : diff / total);
            }
        }

        return Math.Round(best, 6);
    }

    // Each pixel's ink share: its luminance between the background's (the window's commonest colour) and the ink's (the
    // pixel furthest from it), clamped to [0, 1].
    private static double[] Shares(PixelMatrix m)
    {
        double[] lum = new double[m.Width * m.Height];
        Dictionary<uint, int> counts = [];
        for (int y = 0; y < m.Height; y++)
        {
            for (int x = 0; x < m.Width; x++)
            {
                Rgba p = m[x, y];
                lum[(y * m.Width) + x] = (0.2126 * p.R) + (0.7152 * p.G) + (0.0722 * p.B);
                uint key = ((uint)p.R << 16) | ((uint)p.G << 8) | p.B;
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        }

        uint bg = counts.OrderByDescending(c => c.Value).ThenBy(c => c.Key).First().Key;
        double back = (0.2126 * (bg >> 16)) + (0.7152 * ((bg >> 8) & 0xFF)) + (0.0722 * (bg & 0xFF));
        double ink = lum.OrderByDescending(l => Math.Abs(l - back)).First();
        double span = ink - back;
        return [.. lum.Select(l => Math.Abs(span) < 1 ? 0 : Math.Clamp((l - back) / span, 0, 1))];
    }

    public static Box? InkBox(PixelMatrix m, Box region)
    {
        if (region.Intersect(new Box(0, 0, m.Width, m.Height)) is not Box r || TextEffectDetector.Background(m, r) is not Color bg)
        {
            return null;
        }

        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        for (int y = r.Y; y < r.Bottom; y++)
        {
            for (int x = r.X; x < r.Right; x++)
            {
                Rgba p = m[x, y];
                if (Math.Abs(p.R - bg.R) + Math.Abs(p.G - bg.G) + Math.Abs(p.B - bg.B) >= 60)
                {
                    (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
                }
            }
        }

        return x1 < 0 ? null : new Box(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    // A width × height window of `m` from (x, y), padded with the window's corner colour where it leaves the matrix.
    private static PixelMatrix Crop(PixelMatrix m, int x, int y, int width, int height)
    {
        Rgba pad = m[Math.Clamp(x, 0, m.Width - 1), Math.Clamp(y, 0, m.Height - 1)];   // the background just outside the ink
        Rgba[] pixels = new Rgba[width * height];
        for (int j = 0; j < height; j++)
        {
            for (int i = 0; i < width; i++)
            {
                int sx = x + i, sy = y + j;
                pixels[(j * width) + i] = sx >= 0 && sy >= 0 && sx < m.Width && sy < m.Height ? m[sx, sy] : pad;
            }
        }

        return new PixelMatrix(width, height, pixels, "sha256:" + new string('0', 64), "uxc-validation/glyph-cell");
    }
}
