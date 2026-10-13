using System.Globalization;
using Cssimg.Core.Pixels;
using Uxc.Core.Geometry;
using Uxc.Primitives.Segmentation;

namespace Uxc.Primitives.Content;

/// <summary>What an icon or image region depicts (FR-099).</summary>
public enum MediaKind
{
    /// <summary>A photograph: continuous tone and grain over many colours.</summary>
    PhotographicImage,

    /// <summary>Drawn artwork larger than an icon, with more colours than a logo, without photographic grain.</summary>
    Illustration,

    /// <summary>A compact mark of few flat colours, larger than an icon.</summary>
    Logo,

    /// <summary>A small free-standing symbol, up to a few text heights.</summary>
    Icon,

    /// <summary>A symbol set in a line of text (a bullet, an inline arrow): no larger than the text, among its glyphs.</summary>
    Glyph,

    /// <summary>An ornament: a thin rule or a flat shape with little detail.</summary>
    Decorative,

    /// <summary>A control's state mark: a check, a radio dot, a select's chevron, inside a small control.</summary>
    ControlIndicator,
}

/// <summary>The measures a media region is classified by.</summary>
/// <param name="Bounds">The region's bounding box.</param>
/// <param name="Colours">Distinct colours among its pixels, each channel quantised to 16 levels.</param>
/// <param name="Texture">The share of its neighbouring pixel pairs that differ, but only slightly (photographic grain, soft tone).</param>
/// <param name="Grain">The share of its pixel triples (along rows) in which some channel steps by at least
/// <see cref="MediaClassifier.GrainStep"/> one way and then the other: noise, which a photograph has and a gradient (monotone
/// in every channel) has not.</param>
/// <param name="EdgeDensity">The share of its pixels with a hard step to a neighbour (line art, glyph outlines).</param>
/// <param name="SizeToText">Its larger side over the page's median text-line height.</param>
/// <param name="InTextRow">It sits within a line of text, among or right beside its glyphs.</param>
/// <param name="Enclosure">The box it sits in, when that box is not the page: a control, a card.</param>
public sealed record MediaFeatures(Box Bounds, int Colours, double Texture, double Grain, double EdgeDensity, double SizeToText, bool InTextRow, Box? Enclosure)
{
    /// <summary>Longer side over shorter side (≥ 1).</summary>
    public double Elongation => (double)Math.Max(Bounds.Width, Bounds.Height) / Math.Max(1, Math.Min(Bounds.Width, Bounds.Height));
}

/// <summary>A media region's kind, with the measures and the reason.</summary>
public sealed record MediaClassification(MediaKind Kind, MediaFeatures Features, string Reason);

/// <summary>
/// Tells media apart (tasks.md T159; FR-098, FR-099): finds photographic areas, so a photograph that segmentation shatters into
/// hundreds of regions is one image, and sub-classifies every icon or image region as a photographic image, illustration, logo,
/// icon, glyph, decorative element or control indicator, from its colour count, texture, edge density, size relative to text
/// and what it sits in.
/// </summary>
/// <remarks>
/// <para>
/// <b>Pixel measures.</b> Colours are counted with every channel quantised to 16 levels, so anti-aliasing adds a handful while
/// a photograph's grain gives hundreds. Neighbouring pixels (right and below) are compared by the sum of their channel
/// differences: 1 to <see cref="SoftStep"/> is a soft step (grain, gradients, tone), above <see cref="HardStep"/> a hard one
/// (an outline against its background). Soft steps alone do not make a photograph: a gradient or a soft shadow is all soft
/// steps, but monotone in every channel, so grain (a channel stepping up then down, or down then up) tells them apart. On the
/// goldens, photograph tiles have a grain of 0.42 to 0.67, gradients and shadows at most 0.09.
/// </para>
/// <para>
/// <b>Photographic areas.</b> The page is cut into <see cref="Tile"/> px tiles (× scale). A tile is photographic when at least
/// <see cref="PhotoTexture"/> of its pixel pairs are soft steps and its grain is at least <see cref="PhotoGrain"/>: a flat fill
/// has no soft steps, text too few among its flat background (sub-pixel fringes give it many colours, but hard steps), a
/// gradient or shadow no grain.
/// Photographic tiles joined by their sides form an area; areas of fewer than <see cref="MinPhotoTiles"/> tiles are dropped. The
/// regions of an area are those whose bounds lie inside it widened by one tile, with at least half their pixels in its tiles
/// or no more pixels than a tile (the grain at its border); text over the photograph is part of the image.
/// </para>
/// <para>
/// <b>Kinds</b>, in order of precedence:
/// </para>
/// <list type="number">
/// <item>at least <see cref="PhotoColours"/> colours, <see cref="PhotoTexture"/> texture and <see cref="PhotoGrain"/> grain:
/// <see cref="MediaKind.PhotographicImage"/>;</item>
/// <item>no larger than <see cref="GlyphSize"/> text heights and within a text row: <see cref="MediaKind.Glyph"/>;</item>
/// <item>no larger than <see cref="IconSize"/> text heights, inside a box no larger than <see cref="IndicatorBoxSize"/> text
/// heights (a checkbox, a radio) or at the trailing quarter of a field-shaped box (at least <see cref="FieldElongation"/> times
/// as wide as high, at most <see cref="IndicatorBoxSize"/> text heights high: a select's chevron): <see cref="MediaKind.ControlIndicator"/>;</item>
/// <item>no larger than <see cref="IconSize"/> text heights: <see cref="MediaKind.Icon"/>;</item>
/// <item>elongated at least <see cref="RuleElongation"/> : 1, or with an edge density below <see cref="PlainEdgeDensity"/> and at
/// most <see cref="LogoColours"/> colours (a flat shape): <see cref="MediaKind.Decorative"/>;</item>
/// <item>at most <see cref="LogoColours"/> colours and no larger than <see cref="LogoSize"/> text heights: <see cref="MediaKind.Logo"/>;</item>
/// <item>anything else: <see cref="MediaKind.Illustration"/>.</item>
/// </list>
/// </remarks>
public sealed class MediaClassifier
{
    /// <summary>The largest channel-difference sum of a soft step.</summary>
    public const int SoftStep = 24;

    /// <summary>The smallest channel-difference sum of a hard step.</summary>
    public const int HardStep = 96;

    /// <summary>The photographic-area tile side, in px at scale 1.</summary>
    public const int Tile = 16;

    /// <summary>The least channel step, each way, that counts as grain.</summary>
    public const int GrainStep = 2;

    /// <summary>The fewest tiles of a photographic area.</summary>
    public const int MinPhotoTiles = 4;

    /// <summary>The fewest colours of a photographic image.</summary>
    public const int PhotoColours = 16;

    /// <summary>The least soft-step share of a photographic image or tile.</summary>
    public const double PhotoTexture = 0.25;

    /// <summary>The least grain of a photographic image or tile.</summary>
    public const double PhotoGrain = 0.25;

    /// <summary>The largest glyph, in text heights.</summary>
    public const double GlyphSize = 1.6;

    /// <summary>The largest icon or control indicator, in text heights.</summary>
    public const double IconSize = 3;

    /// <summary>The largest box (side) a control indicator sits in, in text heights; also the tallest field.</summary>
    public const double IndicatorBoxSize = 3;

    /// <summary>The least width-to-height ratio of a field whose trailing mark is an indicator.</summary>
    public const double FieldElongation = 3;

    /// <summary>The elongation from which a mark is a rule (decorative).</summary>
    public const double RuleElongation = 6;

    /// <summary>The edge density below which a few-colour mark is a plain shape (decorative).</summary>
    public const double PlainEdgeDensity = 0.04;

    /// <summary>The most colours of a logo or plain shape.</summary>
    public const int LogoColours = 12;

    /// <summary>The largest logo, in text heights.</summary>
    public const double LogoSize = 10;

    private readonly int _tile;

    /// <summary>Creates the classifier for a mock-up at <paramref name="scaleFactor"/>.</summary>
    public MediaClassifier(double scaleFactor = 1) => _tile = Math.Max(4, (int)Math.Round(Tile * scaleFactor));

    /// <summary>The photographic areas of <paramref name="matrix"/>: unions of joined photographic tiles, top to bottom, left to right.</summary>
    public IReadOnlyList<PhotographicArea> PhotographicAreas(PixelMatrix matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        int cols = (matrix.Width + _tile - 1) / _tile, rows = (matrix.Height + _tile - 1) / _tile;
        bool[] photo = new bool[cols * rows];
        for (int ty = 0; ty < rows; ty++)
        {
            for (int tx = 0; tx < cols; tx++)
            {
                Box tile = TileBox(tx, ty, matrix);
                (_, double texture, double grain, _) = Measure(matrix, [.. Rows(tile)]);
                photo[(ty * cols) + tx] = texture >= PhotoTexture && grain >= PhotoGrain;
            }
        }

        List<PhotographicArea> areas = [];
        bool[] seen = new bool[photo.Length];
        for (int start = 0; start < photo.Length; start++)
        {
            if (!photo[start] || seen[start])
            {
                continue;
            }

            List<int> tiles = [];
            Stack<int> open = new([start]);
            seen[start] = true;
            while (open.TryPop(out int t))
            {
                tiles.Add(t);
                int tx = t % cols, ty = t / cols;
                foreach ((int nx, int ny) in ((int, int)[])[(tx - 1, ty), (tx + 1, ty), (tx, ty - 1), (tx, ty + 1)])
                {
                    int n = (ny * cols) + nx;
                    if (nx >= 0 && nx < cols && ny >= 0 && ny < rows && photo[n] && !seen[n])
                    {
                        seen[n] = true;
                        open.Push(n);
                    }
                }
            }

            if (tiles.Count >= MinPhotoTiles)
            {
                Box[] boxes = [.. tiles.Order().Select(t => TileBox(t % cols, t / cols, matrix))];
                areas.Add(new PhotographicArea(boxes.Aggregate((a, b) => a.Union(b)), boxes));
            }
        }

        return [.. areas.OrderBy(a => a.Bounds.Y).ThenBy(a => a.Bounds.X)];
    }

    /// <summary>The regions of <paramref name="map"/> that belong to <paramref name="area"/> (see the remarks), in id order.</summary>
    public IReadOnlyList<Region> PhotographRegions(RegionMap map, PhotographicArea area)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(area);
        Box widened = new(area.Bounds.X - _tile, area.Bounds.Y - _tile, area.Bounds.Width + (2 * _tile), area.Bounds.Height + (2 * _tile));
        int tileArea = _tile * _tile;
        return [.. map.Regions
            .Where(r => widened.Contains(r.Bounds) && (r.PixelCount <= tileArea || 2 * PixelsIn(r, area.Tiles) >= r.PixelCount))
            .OrderBy(r => r.Id)];
    }

    /// <summary>
    /// Measures a media region made of <paramref name="members"/>: its pixels, its size against <paramref name="textHeight"/>,
    /// whether it is <paramref name="inTextRow"/>, and the box it sits in (<paramref name="enclosure"/>, null on the bare page).
    /// </summary>
    public static MediaFeatures Measure(PixelMatrix matrix, IReadOnlyList<Region> members, double textHeight, bool inTextRow, Box? enclosure)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(members);
        Box bounds = members.Select(r => r.Bounds).Aggregate((a, b) => a.Union(b));
        (int colours, double texture, double grain, double edges) = Measure(matrix, [.. members.SelectMany(r => r.Runs)]);
        return new MediaFeatures(bounds, colours, texture, grain, edges, Math.Max(bounds.Width, bounds.Height) / Math.Max(1, textHeight), inTextRow, enclosure);
    }

    /// <summary>The kind of a media region with <paramref name="f"/> (see the remarks).</summary>
    public static MediaClassification Classify(MediaFeatures f)
    {
        ArgumentNullException.ThrowIfNull(f);
        string measures = string.Create(CultureInfo.InvariantCulture,
            $"{f.Colours} colours, texture {f.Texture:0.00}, grain {f.Grain:0.00}, edges {f.EdgeDensity:0.00}, {f.SizeToText:0.0} text heights");
        if (f.Colours >= PhotoColours && f.Texture >= PhotoTexture && f.Grain >= PhotoGrain)
        {
            return new(MediaKind.PhotographicImage, f, $"continuous tone: {measures}");
        }

        if (f.SizeToText <= GlyphSize && f.InTextRow)
        {
            return new(MediaKind.Glyph, f, $"set in a line of text: {measures}");
        }

        if (f.SizeToText <= IconSize && f.Enclosure is Box box && IsIndicatorBox(f, box))
        {
            return new(MediaKind.ControlIndicator, f, $"the mark of a control {box}: {measures}");
        }

        if (f.SizeToText <= IconSize)
        {
            return new(MediaKind.Icon, f, $"a small symbol: {measures}");
        }

        if (f.Elongation >= RuleElongation || (f.EdgeDensity < PlainEdgeDensity && f.Colours <= LogoColours))
        {
            return new(MediaKind.Decorative, f, $"{(f.Elongation >= RuleElongation ? "a rule" : "a plain shape")}: {measures}");
        }

        return f.Colours <= LogoColours && f.SizeToText <= LogoSize
            ? new(MediaKind.Logo, f, $"a compact mark of few colours: {measures}")
            : new(MediaKind.Illustration, f, $"drawn artwork: {measures}");
    }

    // A small box (a checkbox, a radio), or the trailing quarter of a field-shaped one (a select's chevron).
    private static bool IsIndicatorBox(MediaFeatures f, Box box)
    {
        double text = Math.Max(f.Bounds.Width, f.Bounds.Height) / Math.Max(f.SizeToText, 1e-9);
        if (Math.Max(box.Width, box.Height) <= IndicatorBoxSize * text)
        {
            return true;
        }

        return box.Height <= IndicatorBoxSize * text && box.Width >= FieldElongation * box.Height
            && f.Bounds.X >= box.X + (0.75 * box.Width);
    }

    private static IEnumerable<PixelRun> Rows(Box b)
    {
        for (int y = b.Y; y < b.Bottom; y++)
        {
            yield return new PixelRun(y, b.X, b.Width);
        }
    }

    private Box TileBox(int tx, int ty, PixelMatrix matrix)
    {
        int x = tx * _tile, y = ty * _tile;
        return new Box(x, y, Math.Min(_tile, matrix.Width - x), Math.Min(_tile, matrix.Height - y));
    }

    private static int PixelsIn(Region region, IReadOnlyList<Box> tiles)
    {
        int count = 0;
        foreach (PixelRun run in region.Runs)
        {
            foreach (Box t in tiles)
            {
                if (run.Y >= t.Y && run.Y < t.Bottom)
                {
                    count += Math.Max(0, Math.Min(run.X + run.Length, t.Right) - Math.Max(run.X, t.X));
                }
            }
        }

        return count;
    }

    // Colours (16 levels per channel), the soft-step share of pixel pairs, grain, the hard-step share of pixels, over the runs' pixels.
    private static (int Colours, double Texture, double Grain, double Edges) Measure(PixelMatrix m, IReadOnlyList<PixelRun> runs)
    {
        HashSet<(int, int)> pixels = [];
        foreach (PixelRun r in runs)
        {
            for (int x = r.X; x < r.X + r.Length; x++)
            {
                pixels.Add((x, r.Y));
            }
        }

        HashSet<int> colours = [];
        int pairs = 0, soft = 0, edged = 0, triples = 0, grainy = 0;
        foreach ((int x, int y) in pixels)
        {
            Rgba p = m[x, y];
            colours.Add(((p.R >> 4) << 8) | ((p.G >> 4) << 4) | (p.B >> 4));
            bool hard = false;
            foreach ((int nx, int ny) in ((int, int)[])[(x + 1, y), (x, y + 1)])
            {
                if (!pixels.Contains((nx, ny)))
                {
                    continue;
                }

                int d = Step(p, m[nx, ny]);
                pairs++;
                soft += d is > 0 and <= SoftStep ? 1 : 0;
                hard |= d > HardStep;
            }

            foreach ((int nx, int ny) in ((int, int)[])[(x - 1, y), (x, y - 1)])
            {
                hard |= m.Contains(nx, ny) && Step(p, m[nx, ny]) > HardStep;
            }

            if (!hard && m.Contains(x + 1, y) && !pixels.Contains((x + 1, y)))
            {
                hard = Step(p, m[x + 1, y]) > HardStep;
            }

            if (!hard && m.Contains(x, y + 1) && !pixels.Contains((x, y + 1)))
            {
                hard = Step(p, m[x, y + 1]) > HardStep;
            }

            edged += hard ? 1 : 0;
            if (pixels.Contains((x + 1, y)) && pixels.Contains((x + 2, y)))
            {
                Rgba q = m[x + 1, y], r = m[x + 2, y];
                bool moved = false, flipped = false;
                foreach ((int a, int b, int c) in ((int, int, int)[])[(p.R, q.R, r.R), (p.G, q.G, r.G), (p.B, q.B, r.B)])
                {
                    int d1 = b - a, d2 = c - b;
                    moved |= d1 != 0 || d2 != 0;
                    flipped |= (d1 >= GrainStep && d2 <= -GrainStep) || (d1 <= -GrainStep && d2 >= GrainStep);
                }

                triples += moved ? 1 : 0;
                grainy += flipped ? 1 : 0;
            }
        }

        return (colours.Count, pairs == 0 ? 0 : (double)soft / pairs, triples == 0 ? 0 : (double)grainy / triples,
            pixels.Count == 0 ? 0 : (double)edged / pixels.Count);
    }

    private static int Step(Rgba a, Rgba b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
}

/// <summary>A photographic area: joined photographic tiles.</summary>
/// <param name="Bounds">The union of the tiles.</param>
/// <param name="Tiles">The tiles, in row-major order.</param>
public sealed record PhotographicArea(Box Bounds, IReadOnlyList<Box> Tiles);
