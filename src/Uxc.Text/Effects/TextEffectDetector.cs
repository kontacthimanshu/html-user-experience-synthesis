using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;

namespace Uxc.Text.Effects;

/// <summary>
/// Detects the FR-214 text effects of one text region from its pixels (tasks.md T188; research R-021, data-model §8): the glyph
/// mask (pixels that differ from the region's background) and its line geometry. Each effect carries a confidence; every
/// effect is reported reproducible (<see cref="TextEffect.CssReproducible"/>) until <c>TextEffectVerifier</c> (T189) renders it.
/// </summary>
/// <remarks>
/// <para><b>Background and ink.</b> The background is the most frequent colour on the region's border; ink is every pixel at
/// least <see cref="InkDistance"/> (RGB) from it.</para>
/// <para><b>Orientation.</b> The principal axis of the ink. A clearly elongated run of at least three glyphs (or one band
/// carrying lettering, as a ribbon's) whose axis is
/// 10–75° from horizontal is a rotation (clockwise positive, as CSS <c>rotate</c>); within 15° of vertical it is vertical
/// writing (<c>vertical-rl</c>), not a rotation. Rotated and vertical text get no further analysis.</para>
/// <para><b>Decoration.</b> A thin band of rows, clearly more inked than the rows beside it, inked across at least 90 % of the ink's width with a run of at least a quarter
/// of it (a browser breaks an underline at descenders; letter tops and bottoms are many short pieces) and that does not run from one edge of the region to the other (a rule or border behind the
/// text does) or past the glyphs' ends (a field's edge under its label). At or below the baseline (the row most glyph columns end on) it is an underline, above the glyphs an overline, across them a
/// line-through.
/// The band is removed from the mask before the other effects are measured.</para>
/// <para><b>Shadow.</b> A second ink colour that is the main glyph mask offset by (dx, dy): it covers the offset mask where the
/// glyphs do not hide it, lies almost entirely within it, and is offset by at least 2 px (or 8 % of the glyph height: a
/// one-pixel offset, or a horizontal one of two, is LCD anti-aliasing, a coloured fringe beside every stroke), with at least
/// a quarter of it clear of the glyphs (fringes hug the strokes) and not a saturated tint beside neutral text on a
/// neutral background (also a fringe). It is the dominant second colour (the pixels near the commonest one), so
/// the scattered mid-tones of anti-aliased glyph edges are not taken for it.</para>
/// <para><b>Stroke.</b> Outlined glyphs: a good share of the ink's edge borders background the glyphs enclose, and nearly every
/// glyph encloses some, an area at least a third of the ink's, shaped like stroke cores (long and thin, or ring-like) rather
/// than counters (hollow letters); or a second colour
/// ringing the main one, not a blend of it with the background, which then hardly touches the background (at most 10 % of it).</para>
/// <para><b>Gradient fill</b> (looked for first; a gradient rules out a shadow and an outline). The glyph colour changes steadily along x (angle 90°) or y (180°): its two ends differ clearly
/// and the colour correlates with the position.</para>
/// <para><b>Uppercase.</b> At least three glyph blobs, all of one height (no ascender/x-height mix). Lower-case text without
/// ascenders reads as capitals; recognised characters settle it downstream (FR-217).</para>
/// Offsets, thicknesses and widths are in device px of the matrix.
/// </remarks>
public static class TextEffectDetector
{
    /// <summary>
    /// The share of the text's width a decoration line inks: nearly all of it (a browser leaves gaps only at descenders);
    /// the dense bottom row of heavy glyphs stays below it.
    /// </summary>
    public const double LineCoverage = 0.9;

    /// <summary>The RGB distance from the background at which a pixel is ink.</summary>
    public const double InkDistance = 48;

    /// <summary>The RGB distance from the main ink colour at which ink is a second colour (a shadow, a stroke, a gradient).</summary>
    public const double ColourDistance = 40;

    /// <summary>The background of <paramref name="region"/>: the most frequent colour on its border; null when it is empty.</summary>
    public static Color? Background(PixelMatrix matrix, Box region)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if (region.Intersect(new Box(0, 0, matrix.Width, matrix.Height)) is not Box r || r.Width < 3 || r.Height < 3)
        {
            return null;
        }

        Rgba b = new Glyphs(matrix, r).BackgroundColour;
        return new Color(b.R, b.G, b.B);
    }

    /// <summary>The effects of the text in <paramref name="region"/> of <paramref name="matrix"/>; <see cref="TextEffectSet.None"/> when it holds too little ink.</summary>
    public static TextEffectSet Detect(PixelMatrix matrix, Box region)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        Box? clipped = region.Intersect(new Box(0, 0, matrix.Width, matrix.Height));
        if (clipped is not Box r || r.Width < 3 || r.Height < 3)
        {
            return TextEffectSet.None;
        }

        Glyphs g = new(matrix, r);
        if (g.InkCount < 12)
        {
            return TextEffectSet.None;
        }

        // Orientation first: rotated or vertical text is reported as such and not analysed further.
        (double angle, double elongation) = g.Axis();
        double tilt = Math.Abs(angle);
        List<(int X0, int Y0, int X1, int Y1, int Area)> blobs = g.Components(g.Ink);
        bool run = blobs.Count >= 3 || (blobs.Count > 0 && blobs.Max(b => b.Area) >= 0.8 * g.InkCount);   // glyphs, or one band
        if (elongation >= 2.5 && run && tilt >= 10)
        {
            double sure = Ramp(elongation, 2.5, 4);
            return tilt >= 75
                ? new TextEffectSet { WritingMode = new() { Mode = WritingMode.VerticalRl, Confidence = sure * Ramp(tilt, 75, 85), CssReproducible = true } }
                : new TextEffectSet { Rotation = new() { Degrees = Math.Round(angle, 1), Confidence = sure * Math.Min(Ramp(tilt, 10, 20), Ramp(tilt, 75, 65)), CssReproducible = true } };
        }

        DecorationEffect? decoration = g.Decoration();
        // A gradient first: its colour follows the position, which a shadow's or an outline's does not, and its neighbouring
        // colour bands would otherwise pass for an offset copy of the glyphs.
        GradientFillEffect? gradient = g.Gradient();
        TextShadowEffect? shadow = gradient is null ? g.Shadow() : null;
        StrokeEffect? stroke = gradient is null ? g.Stroke() : null;
        UppercaseEffect? uppercase = g.Uppercase(shadow is not null);
        return new TextEffectSet
        {
            Uppercase = uppercase,
            Decoration = decoration,
            Shadows = shadow is null ? [] : [shadow],
            Stroke = stroke,
            GradientFill = gradient,
        };
    }

    private static double Ramp(double v, double from, double to) =>
        from < to ? Math.Clamp((v - from) / (to - from), 0, 1) : Math.Clamp((from - v) / (from - to), 0, 1);

    private static double Distance(Rgba a, Rgba b)
    {
        double dr = a.R - b.R, dg = a.G - b.G, db = a.B - b.B;
        return Math.Sqrt((dr * dr) + (dg * dg) + (db * db));
    }

    private static Color ToColor((double R, double G, double B) c) =>
        new((byte)Math.Round(c.R), (byte)Math.Round(c.G), (byte)Math.Round(c.B));

    /// <summary>The glyph mask of one region and the measurements on it; coordinates are relative to the region.</summary>
    private sealed class Glyphs
    {
        private readonly Rgba[,] _px;
        private readonly int _w, _h;
        private readonly Rgba _background;
        private readonly bool[,] _line;   // ink rows taken by a decoration band

        public Glyphs(PixelMatrix m, Box r)
        {
            (_w, _h) = (r.Width, r.Height);
            _px = new Rgba[_w, _h];
            for (int y = 0; y < _h; y++)
            {
                for (int x = 0; x < _w; x++)
                {
                    _px[x, y] = m[r.X + x, r.Y + y];
                }
            }

            _background = BorderMode();
            Ink = new bool[_w, _h];
            for (int y = 0; y < _h; y++)
            {
                for (int x = 0; x < _w; x++)
                {
                    Ink[x, y] = Distance(_px[x, y], _background) >= InkDistance;
                    InkCount += Ink[x, y] ? 1 : 0;
                }
            }

            _line = new bool[_w, _h];
        }

        public bool[,] Ink { get; }

        public Rgba BackgroundColour => _background;

        public int InkCount { get; }

        private Rgba BorderMode()
        {
            Dictionary<Rgba, int> counts = [];
            void Count(int x, int y) => counts[_px[x, y]] = counts.GetValueOrDefault(_px[x, y]) + 1;
            for (int x = 0; x < _w; x++)
            {
                Count(x, 0);
                Count(x, _h - 1);
            }

            for (int y = 1; y < _h - 1; y++)
            {
                Count(0, y);
                Count(_w - 1, y);
            }

            return counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key.R).ThenBy(p => p.Key.G).ThenBy(p => p.Key.B).First().Key;
        }

        private IEnumerable<(int X, int Y)> Where(bool[,] mask)
        {
            for (int y = 0; y < _h; y++)
            {
                for (int x = 0; x < _w; x++)
                {
                    if (mask[x, y])
                    {
                        yield return (x, y);
                    }
                }
            }
        }

        // The glyph mask without decoration bands.
        private bool[,] Body()
        {
            bool[,] body = new bool[_w, _h];
            foreach ((int x, int y) in Where(Ink))
            {
                body[x, y] = !_line[x, y];
            }

            return body;
        }

        /// <summary>The principal axis of the ink: its angle from horizontal (clockwise positive, in (−90, 90]) and its elongation.</summary>
        public (double Angle, double Elongation) Axis()
        {
            List<(int X, int Y)> ink = [.. Where(Ink)];
            double mx = ink.Average(p => p.X), my = ink.Average(p => p.Y);
            double sxx = ink.Average(p => (p.X - mx) * (p.X - mx)), syy = ink.Average(p => (p.Y - my) * (p.Y - my)), sxy = ink.Average(p => (p.X - mx) * (p.Y - my));
            double angle = 0.5 * Math.Atan2(2 * sxy, sxx - syy) * 180 / Math.PI;
            double spread = Math.Sqrt(((sxx - syy) * (sxx - syy)) + (4 * sxy * sxy));
            double major = (sxx + syy + spread) / 2, minor = Math.Max(1e-9, (sxx + syy - spread) / 2);
            return (angle, Math.Sqrt(major / minor));
        }

        /// <summary>The 8-connected blobs of <paramref name="mask"/> of at least 2 px, as (box, area).</summary>
        public List<(int X0, int Y0, int X1, int Y1, int Area)> Components(bool[,] mask)
        {
            bool[,] seen = new bool[_w, _h];
            List<(int, int, int, int, int)> blobs = [];
            Stack<(int X, int Y)> open = new();
            foreach ((int sx, int sy) in Where(mask))
            {
                if (seen[sx, sy])
                {
                    continue;
                }

                (int x0, int y0, int x1, int y1, int area) = (sx, sy, sx, sy, 0);
                seen[sx, sy] = true;
                open.Push((sx, sy));
                while (open.Count > 0)
                {
                    (int x, int y) = open.Pop();
                    area++;
                    (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx >= 0 && ny >= 0 && nx < _w && ny < _h && mask[nx, ny] && !seen[nx, ny])
                            {
                                seen[nx, ny] = true;
                                open.Push((nx, ny));
                            }
                        }
                    }
                }

                if (area >= 2)
                {
                    blobs.Add((x0, y0, x1, y1, area));
                }
            }

            return blobs;
        }

        public DecorationEffect? Decoration()
        {
            List<(int X, int Y)> ink = [.. Where(Ink)];
            int x0 = ink.Min(p => p.X), x1 = ink.Max(p => p.X), width = x1 - x0 + 1;
            if (width < 8)
            {
                return null;
            }

            // Rows spanned by one unbroken run of ink.
            // A run from one edge of the region to the other is a rule or a border passing behind the text, not a decoration
            // (an underline ends with the glyphs, inside the region's margin).
            // A browser breaks an underline around descenders (text-decoration-skip-ink), so a line is a row inked across most of
            // the text with long runs; letter tops and bottoms are many short pieces.
            double[] share = new double[_h], coverage = new double[_h];
            for (int y = 0; y < _h; y++)
            {
                int run = 0, best = 0, inked = 0;
                for (int x = x0; x <= x1; x++)
                {
                    run = Ink[x, y] ? run + 1 : 0;
                    best = Math.Max(best, run);
                    inked += Ink[x, y] ? 1 : 0;
                }

                bool acrossRegion = x0 == 0 && x1 == _w - 1 && best == width;
                coverage[y] = inked / (double)width;
                share[y] = acrossRegion || best < 0.25 * width ? 0 : coverage[y];
            }

            List<(int Top, int Bottom, double Share)> bands = [];
            for (int y = 0; y < _h; y++)
            {
                if (share[y] < LineCoverage)
                {
                    continue;
                }

                int top = y;
                while (y + 1 < _h && share[y + 1] >= LineCoverage)
                {
                    y++;
                }

                // A line stands out from the rows beside it; the dense bottom row of heavy glyphs does not.
                double beside = Math.Max(top > 0 ? coverage[top - 1] : 0, y + 1 < _h ? coverage[y + 1] : 0);
                if (share[top..(y + 1)].Min() - beside >= 0.2)
                {
                    bands.Add((top, y, share[top..(y + 1)].Min()));
                }
            }

            if (bands.Count == 0)
            {
                return null;
            }

            int[] glyphRows = [.. Enumerable.Range(0, _h).Where(y => share[y] < LineCoverage && Enumerable.Range(x0, width).Any(x => Ink[x, y]))];
            if (glyphRows.Length == 0)
            {
                return null;
            }

            int glyphTop = glyphRows.Min(), glyphBottom = glyphRows.Max();
            double glyphHeight = glyphBottom - glyphTop + 1;
            int[] glyphColumns = [.. Enumerable.Range(x0, width).Where(x => glyphRows.Any(y => Ink[x, y]))];
            if (glyphColumns.Length == 0)
            {
                return null;
            }

            // A decoration ends with the glyphs; a border or rule running well past them (a field's edge under its label) is not one.
            int gx0 = glyphColumns.Min(), gx1 = glyphColumns.Max();
            double overhang = Math.Max(2, 0.3 * glyphHeight);
            bool WithinGlyphs(int top, int bottom)
            {
                int lx0 = int.MaxValue, lx1 = -1;
                for (int y = top; y <= bottom; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        if (Ink[x, y])
                        {
                            (lx0, lx1) = (Math.Min(lx0, x), Math.Max(lx1, x));
                        }
                    }
                }

                return lx0 >= gx0 - overhang && lx1 <= gx1 + overhang;
            }

            // The baseline: the row most glyph columns end on (descenders, which reach below an underline, are a minority).
            Dictionary<int, int> ends = [];
            for (int x = x0; x <= x1; x++)
            {
                int bottom = Enumerable.Range(0, _h).Where(y => share[y] < LineCoverage && Ink[x, y]).DefaultIfEmpty(-1).Max();
                if (bottom >= 0)
                {
                    ends[bottom] = ends.GetValueOrDefault(bottom) + 1;
                }
            }

            int baseline = ends.Count == 0 ? glyphBottom : ends.OrderByDescending(e => e.Value).ThenByDescending(e => e.Key).First().Key;
            bool under = false, through = false, over = false;
            double thickness = 0, confidence = 0;
            foreach ((int top, int bottom, double s) in bands.Where(b => b.Bottom - b.Top + 1 <= Math.Max(2, 0.35 * glyphHeight) && WithinGlyphs(b.Top, b.Bottom)))
            {
                double centre = (top + bottom) / 2.0;
                if (centre >= baseline - (0.05 * glyphHeight))
                {
                    under = true;
                }
                else if (centre <= glyphTop + (0.05 * glyphHeight))
                {
                    over = true;
                }
                else
                {
                    through = true;
                }

                thickness = Math.Max(thickness, bottom - top + 1);
                confidence = Math.Max(confidence, Ramp(s, LineCoverage, 0.98));
                for (int y = top; y <= bottom; y++)
                {
                    for (int x = 0; x < _w; x++)
                    {
                        _line[x, y] = Ink[x, y];
                    }
                }
            }

            return under || through || over
                ? new DecorationEffect { Underline = under, LineThrough = through, Overline = over, Thickness = thickness, Confidence = confidence, CssReproducible = true }
                : null;
        }

        // The most frequent ink colour of the glyph body, and the body pixels of a clearly different colour.
        private (Rgba Main, bool[,] MainMask, bool[,] Other, int OtherCount) Colours()
        {
            // The main colour is the ink itself: of the colours drawn often enough (a quarter of the commonest's count), the one that
            // contrasts most with the background. In small sub-pixel-rendered text the fringe tones can outnumber the ink, but they
            // are blends of it with the background.
            bool[,] body = Body();
            (Rgba Colour, int Count)[] counts = [.. Where(body).GroupBy(p => _px[p.X, p.Y]).Select(g => (g.Key, g.Count()))];
            int often = Math.Max(3, (int)Math.Ceiling(0.25 * counts.Max(c => c.Count)));
            Rgba main = counts.Where(c => c.Count >= often).OrderByDescending(c => Distance(c.Colour, _background)).ThenByDescending(c => c.Count)
                .ThenBy(c => c.Colour.R).ThenBy(c => c.Colour.G).ThenBy(c => c.Colour.B).First().Colour;
            // The main colour's own pixels: within a quarter of its contrast with the background (anti-aliasing blends towards it).
            double tolerance = Math.Max(ColourDistance / 2, 0.25 * Distance(main, _background));
            bool[,] mainMask = new bool[_w, _h], other = new bool[_w, _h];
            int otherCount = 0;
            foreach ((int x, int y) in Where(body))
            {
                double d = Distance(_px[x, y], main);
                mainMask[x, y] = d < tolerance;
                other[x, y] = d >= ColourDistance;
                otherCount += other[x, y] ? 1 : 0;
            }

            return (main, mainMask, other, otherCount);
        }

        // The pixels of `mask` near its commonest colour (within a quarter of that colour's contrast with the background): a
        // second colour drawn on purpose (a shadow, an outline), without the scattered mid-tones of anti-aliased edges.
        private (bool[,] Mask, int Count) Dominant(bool[,] mask)
        {
            List<Rgba> tones = [.. Where(mask).Select(p => _px[p.X, p.Y])];
            bool[,] cluster = new bool[_w, _h];
            if (tones.Count == 0)
            {
                return (cluster, 0);
            }

            Rgba tone = tones.GroupBy(c => c).OrderByDescending(g => g.Count()).ThenBy(g => g.Key.R).ThenBy(g => g.Key.G).ThenBy(g => g.Key.B).First().Key;
            double tolerance = Math.Max(24, 0.25 * Distance(tone, _background));
            int count = 0;
            foreach ((int x, int y) in Where(mask))
            {
                cluster[x, y] = Distance(_px[x, y], tone) <= tolerance;
                count += cluster[x, y] ? 1 : 0;
            }

            return (cluster, count);
        }

        private bool Any(bool[,] mask, int x, int y, int radius)
        {
            for (int dy = -radius; dy <= radius; dy++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx >= 0 && ny >= 0 && nx < _w && ny < _h && mask[nx, ny])
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private (double R, double G, double B) Mean(IEnumerable<(int X, int Y)> pixels)
        {
            (double r, double g, double b, int n) = (0, 0, 0, 0);
            foreach ((int x, int y) in pixels)
            {
                (r, g, b, n) = (r + _px[x, y].R, g + _px[x, y].G, b + _px[x, y].B, n + 1);
            }

            return n == 0 ? (0, 0, 0) : (r / n, g / n, b / n);
        }

        public TextShadowEffect? Shadow()
        {
            (_, bool[,] main, bool[,] mixed, int mixedCount) = Colours();
            int mainCount = Where(main).Count();
            if (mixedCount < 8 || mainCount < 8)
            {
                return null;
            }

            // The shadow is the dominant second colour: the pixels near the commonest one. The scattered mid-tones of
            // anti-aliased glyph edges fall outside it.
            (bool[,] other, int otherCount) = Dominant(mixed);

            if (otherCount < 8 || otherCount < 0.05 * InkCount)
            {
                return null;
            }

            List<(int X, int Y)> mainPixels = [.. Where(main)];
            int glyphHeight = mainPixels.Max(p => p.Y) - mainPixels.Min(p => p.Y) + 1, reach = Math.Max(2, glyphHeight / 2);
            int minOffset = Math.Max(2, (int)Math.Round(0.08 * glyphHeight));
            (double score, double exact, int dx, int dy) best = (0, 0, 0, 0);
            for (int dy = -reach; dy <= reach; dy++)
            {
                for (int dx = -reach; dx <= reach; dx++)
                {
                    // A one-pixel offset is LCD anti-aliasing (a coloured fringe on one side of every stroke), not a shadow.
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) < minOffset || (dy == 0 && Math.Abs(dx) <= 2))
                    {
                        continue;   // sub-pixel rendering fringes lie beside each stroke, horizontally
                    }

                    // Scored with a pixel of slack (both edges are anti-aliased); ties broken by the exact match, so the offset is
                    // the true one.
                    int exposed = 0, covered = 0, coveredExactly = 0, inside = 0, insideExactly = 0;
                    foreach ((int x, int y) in mainPixels)
                    {
                        int sx = x + dx, sy = y + dy;
                        if (sx < 0 || sy < 0 || sx >= _w || sy >= _h || main[sx, sy])
                        {
                            continue;
                        }

                        exposed++;
                        covered += Any(other, sx, sy, 1) ? 1 : 0;
                        coveredExactly += other[sx, sy] ? 1 : 0;
                    }

                    foreach ((int x, int y) in Where(other))
                    {
                        inside += Any(main, x - dx, y - dy, 1) ? 1 : 0;
                        insideExactly += Any(main, x - dx, y - dy, 0) ? 1 : 0;
                    }

                    if (exposed >= 8)
                    {
                        double score = Math.Min(covered / (double)exposed, inside / (double)otherCount);
                        double exact = Math.Min(coveredExactly / (double)exposed, insideExactly / (double)otherCount);
                        if (score > best.score + 1e-9 || (Math.Abs(score - best.score) <= 1e-9 && exact > best.exact + 1e-12))
                        {
                            best = (score, exact, dx, dy);
                        }
                    }
                }
            }

            // Sub-pixel fringes hug the strokes; a shadow offset by two pixels or more lies partly clear of them.
            int otherTotal = Where(other).Count(), clear = Where(other).Count(p => !Any(main, p.X, p.Y, 1));
            double apart = otherTotal == 0 ? 0 : clear / (double)otherTotal;
            // A saturated "shadow" beside neutral text on a neutral background is a sub-pixel fringe too.
            (double R, double G, double B) tint = Mean(Where(other)), ink = Mean(mainPixels);
            static double Chroma((double R, double G, double B) c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));
            bool fringe = Chroma(tint) >= 40 && Chroma(ink) <= 30 && Chroma((_background.R, _background.G, _background.B)) <= 30;
            return best.score >= 0.8 && best.exact >= 0.4 && apart >= 0.25 && !fringe   // a fringe matches only by the slack
                ? new TextShadowEffect { Dx = best.dx, Dy = best.dy, Blur = 0, Color = ToColor(tint), Confidence = Ramp(best.score, 0.8, 0.95), CssReproducible = true }
                : null;
        }

        public StrokeEffect? Stroke()
        {
            // Hollow glyphs: background the glyphs enclose (not reached from the region's border) borders most of the ink.
            bool[,] outside = new bool[_w, _h];
            Stack<(int X, int Y)> open = new();
            void Seed(int x, int y)
            {
                if (!Ink[x, y] && !outside[x, y])
                {
                    outside[x, y] = true;
                    open.Push((x, y));
                }
            }

            for (int x = 0; x < _w; x++)
            {
                Seed(x, 0);
                Seed(x, _h - 1);
            }

            for (int y = 0; y < _h; y++)
            {
                Seed(0, y);
                Seed(_w - 1, y);
            }

            while (open.Count > 0)
            {
                (int x, int y) = open.Pop();
                foreach ((int nx, int ny) in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
                {
                    if (nx >= 0 && ny >= 0 && nx < _w && ny < _h)
                    {
                        Seed(nx, ny);
                    }
                }
            }

            bool Hole(int x, int y) => x >= 0 && y >= 0 && x < _w && y < _h && !Ink[x, y] && !outside[x, y];
            bool[,] body = Body();
            List<(int X, int Y)> ink = [.. Where(body)];
            if (ink.Count == 0)
            {
                return null;
            }

            // Hollow lettering: about half the ink's edge borders background the glyphs enclose (an outline's inner side), and
            // nearly every glyph encloses some (a solid l or t never does; only letters with counters do).
            bool Edge((int X, int Y) p) => !(Ink[Math.Min(p.X + 1, _w - 1), p.Y] && Ink[Math.Max(p.X - 1, 0), p.Y] && Ink[p.X, Math.Min(p.Y + 1, _h - 1)] && Ink[p.X, Math.Max(p.Y - 1, 0)])
                || p.X == 0 || p.Y == 0 || p.X == _w - 1 || p.Y == _h - 1;
            bool BordersHole((int X, int Y) p) => Hole(p.X + 1, p.Y) || Hole(p.X - 1, p.Y) || Hole(p.X, p.Y + 1) || Hole(p.X, p.Y - 1);
            List<(int X, int Y)> edge = [.. ink.Where(Edge)];
            double hollow = edge.Count == 0 ? 0 : edge.Count(BordersHole) / (double)edge.Count;
            List<(int X0, int Y0, int X1, int Y1, int Area)> glyphs = [.. Components(body).Where(b => b.Area >= 0.2 * ink.Count / Math.Max(1, Components(body).Count))];
            double enclosing = glyphs.Count == 0 ? 0 : glyphs.Count(b => ink.Any(p => p.X >= b.X0 && p.X <= b.X1 && p.Y >= b.Y0 && p.Y <= b.Y1 && BordersHole(p))) / (double)glyphs.Count;
            // Hollow letters enclose their strokes' cores, an area like the ink's own; solid text encloses only its counters.
            int enclosed = 0;
            for (int y = 0; y < _h; y++)
            {
                for (int x = 0; x < _w; x++)
                {
                    enclosed += Hole(x, y) ? 1 : 0;
                }
            }

            double cores = enclosed / (double)ink.Count;

            // ...and what they enclose is shaped like stroke cores: long and thin, or ring-like (an outlined O), where a solid
            // glyph's counter is a compact oval (the zeros of a price).
            double coreLike = CoreLikeShare(Hole);
            if (hollow >= 0.35 && enclosing >= 0.85 && cores >= 0.35 && coreLike >= 0.6)
            {
                return new StrokeEffect { Width = MedianRun(body), Color = ToColor(Mean(ink)), Confidence = Math.Min(Ramp(hollow, 0.35, 0.45), Ramp(enclosing, 0.85, 0.95)), CssReproducible = true };
            }

            // A ring of a second colour around filled glyphs: it touches the background, the fill hardly does.
            (_, bool[,] main, bool[,] mixed, _) = Colours();
            (bool[,] other, _) = Dominant(mixed);   // the outline colour, without anti-aliased mid-tones
            bool[,] background = new bool[_w, _h];
            for (int y = 0; y < _h; y++)
            {
                for (int x = 0; x < _w; x++)
                {
                    background[x, y] = !Ink[x, y];
                }
            }

            bool TouchesBackground((int X, int Y) p) =>
                p.X == 0 || p.Y == 0 || p.X == _w - 1 || p.Y == _h - 1 || background[p.X + 1, p.Y] || background[p.X - 1, p.Y] || background[p.X, p.Y + 1] || background[p.X, p.Y - 1];

            // Either colour may be the more frequent: a thick ring around thin glyphs outnumbers the fill.
            StrokeEffect? Ring(bool[,] ringMask, bool[,] fillMask)
            {
                List<(int X, int Y)> ring = [.. Where(ringMask)], fill = [.. Where(fillMask)];
                if (ring.Count < 8 || fill.Count < 8 || ring.Count < 0.2 * InkCount)
                {
                    return null;
                }

                // A ring keeps the fill at least a pixel from the background all round; an anti-aliased edge (one pixel of
                // mid-tones) or a shadow (on one side) does not. A ring two pixels thick has only its outer half on the
                // background, so its own contact with the background need only be partial.
                // An outline is a colour of its own; a blend of the fill and the background is anti-aliasing.
                (double R, double G, double B) fc = Mean(fill), rc = Mean(ring);
                if (OffBlend(rc, fc) < 0.2)
                {
                    return null;
                }

                double ringOut = ring.Count(TouchesBackground) / (double)ring.Count;
                double fillOut = fill.Count(p => Any(background, p.X, p.Y, 1)) / (double)fill.Count;
                return ringOut >= 0.3 && fillOut <= 0.1
                    ? new StrokeEffect { Width = MedianRun(ringMask), Color = ToColor(Mean(ring)), Confidence = Math.Min(Ramp(ringOut, 0.3, 0.45), Ramp(fillOut, 0.1, 0.02)), CssReproducible = true }
                    : null;
            }

            return Ring(other, main) ?? Ring(main, other);
        }

        // The share of the enclosed background (by area) in core-like pieces: elongated (3:1 or more) or sparse in their box (a ring,
        // an H or E shape).
        private double CoreLikeShare(Func<int, int, bool> hole)
        {
            bool[,] seen = new bool[_w, _h];
            int total = 0, coreLike = 0;
            Stack<(int X, int Y)> open = new();
            for (int sy = 0; sy < _h; sy++)
            {
                for (int sx = 0; sx < _w; sx++)
                {
                    if (seen[sx, sy] || !hole(sx, sy))
                    {
                        continue;
                    }

                    (int x0, int y0, int x1, int y1, int area) = (sx, sy, sx, sy, 0);
                    seen[sx, sy] = true;
                    open.Push((sx, sy));
                    while (open.Count > 0)
                    {
                        (int x, int y) = open.Pop();
                        area++;
                        (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
                        foreach ((int nx, int ny) in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
                        {
                            if (nx >= 0 && ny >= 0 && nx < _w && ny < _h && !seen[nx, ny] && hole(nx, ny))
                            {
                                seen[nx, ny] = true;
                                open.Push((nx, ny));
                            }
                        }
                    }

                    int w = x1 - x0 + 1, h = y1 - y0 + 1;
                    double aspect = Math.Max(w, h) / (double)Math.Min(w, h), fill = area / (double)(w * h);
                    total += area;
                    coreLike += aspect >= 3 || fill <= 0.65 ? area : 0;   // an oval fills about 0.79 of its box
                }
            }

            return total == 0 ? 0 : coreLike / (double)total;
        }

        // How far `c` lies from the blends of `fill` with the background, as a share of their contrast.
        private double OffBlend((double R, double G, double B) c, (double R, double G, double B) fill)
        {
            (double br, double bg, double bb) = (_background.R, _background.G, _background.B);
            (double dr, double dg, double db) = (fill.R - br, fill.G - bg, fill.B - bb);
            double length2 = (dr * dr) + (dg * dg) + (db * db);
            if (length2 < 1e-9)
            {
                return 1;
            }

            double t = Math.Clamp((((c.R - br) * dr) + ((c.G - bg) * dg) + ((c.B - bb) * db)) / length2, 0, 1);
            (double pr, double pg, double pb) = (br + (t * dr), bg + (t * dg), bb + (t * db));
            return Math.Sqrt(((c.R - pr) * (c.R - pr)) + ((c.G - pg) * (c.G - pg)) + ((c.B - pb) * (c.B - pb))) / Math.Sqrt(length2);
        }

        // The median length of horizontal runs of the mask: a stroke's width.
        private double MedianRun(bool[,] mask)
        {
            List<int> runs = [];
            for (int y = 0; y < _h; y++)
            {
                int run = 0;
                for (int x = 0; x <= _w; x++)
                {
                    if (x < _w && mask[x, y])
                    {
                        run++;
                    }
                    else if (run > 0)
                    {
                        runs.Add(run);
                        run = 0;
                    }
                }
            }

            runs.Sort();
            return runs.Count == 0 ? 0 : runs[runs.Count / 2];
        }

        public GradientFillEffect? Gradient()
        {
            List<(int X, int Y)> ink = [.. Where(Body())];
            if (ink.Count < 12)
            {
                return null;
            }

            (double Score, double Range, (double, double, double) From, (double, double, double) To) Along(Func<(int X, int Y), int> axis)
            {
                int lo = ink.Min(axis), hi = ink.Max(axis), span = hi - lo + 1;
                if (span < 6)
                {
                    return (0, 0, default, default);
                }

                int edge = Math.Max(1, span * 15 / 100);
                (double R, double G, double B) from = Mean(ink.Where(p => axis(p) < lo + edge)), to = Mean(ink.Where(p => axis(p) > hi - edge));
                (double dr, double dg, double db) = (to.R - from.R, to.G - from.G, to.B - from.B);
                double length2 = (dr * dr) + (dg * dg) + (db * db), range = Math.Sqrt(length2);
                if (range < 1e-9)
                {
                    return (0, 0, from, to);
                }

                // Correlation of each pixel's position along the colour ramp with its position along the axis.
                double[] t = [.. ink.Select(p => (((_px[p.X, p.Y].R - from.R) * dr) + ((_px[p.X, p.Y].G - from.G) * dg) + ((_px[p.X, p.Y].B - from.B) * db)) / length2)];
                double[] a = [.. ink.Select(p => (double)axis(p))];
                double mt = t.Average(), ma = a.Average();
                double cov = t.Zip(a, (u, v) => (u - mt) * (v - ma)).Sum(), vt = t.Sum(u => (u - mt) * (u - mt)), va = a.Sum(v => (v - ma) * (v - ma));
                double r = vt <= 1e-12 || va <= 1e-12 ? 0 : cov / Math.Sqrt(vt * va);
                return (r, range, from, to);
            }

            var horizontal = Along(p => p.X);
            var vertical = Along(p => p.Y);
            bool across = horizontal.Score >= vertical.Score;
            var best = across ? horizontal : vertical;
            double confidence = Ramp(best.Score, 0.85, 0.97) * Ramp(best.Range, 40, 80);
            return best.Score >= 0.85 && best.Range >= 40
                ? new GradientFillEffect
                {
                    Angle = across ? 90 : 180,
                    Stops = [new ColorStop(0, ToColor(best.From)), new ColorStop(1, ToColor(best.To))],
                    Confidence = confidence,
                    CssReproducible = true,
                }
                : null;
        }

        public UppercaseEffect? Uppercase(bool shadowed)
        {
            // With a shadow, the glyphs are the main colour alone (the shadow would merge neighbouring letters).
            bool[,] mask = shadowed ? Colours().MainMask : Body();
            List<(int X0, int Y0, int X1, int Y1, int Area)> blobs = Components(mask);
            if (blobs.Count == 0)
            {
                return null;
            }

            int tallest = blobs.Max(b => b.Y1 - b.Y0 + 1);
            int[] heights = [.. blobs.Select(b => b.Y1 - b.Y0 + 1).Where(h => h >= 0.4 * tallest)];   // dots and specks aside
            if (heights.Length < 3)
            {
                return null;
            }

            double uniform = heights.Count(h => h >= 0.9 * tallest) / (double)heights.Length;
            return uniform >= 0.9 ? new UppercaseEffect { Confidence = Ramp(uniform, 0.85, 1) * Ramp(heights.Length, 2, 4), CssReproducible = true } : null;
        }
    }
}
