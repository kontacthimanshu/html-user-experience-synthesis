using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Primitives;
using Uxc.Primitives.Content;
using Uxc.Primitives.Segmentation;
using Uxc.Primitives.Shapes;
using Uxc.Vom;
using ContentLine = Uxc.Primitives.Content.TextLine;

namespace Uxc.Text.Lines;

/// <summary>Where a text line sits horizontally in its container (the VOM parent).</summary>
public enum TextAlignment
{
    /// <summary>Against the container's left edge, or nearer it than the right.</summary>
    Start,

    /// <summary>Equal margins on both sides, within tolerance.</summary>
    Center,

    /// <summary>Nearer the container's right edge.</summary>
    End,
}

/// <summary>
/// A glyph cluster: one or more touching glyph components. At small sizes sub-pixel rendering joins neighbouring letters,
/// and a letter's parts (the dot of an "i") are separate components, so a cluster is the unit the pixels support.
/// </summary>
/// <param name="Bounds">The cluster's bounding box.</param>
/// <param name="Advance">The distance from its left edge to the next cluster's in the same word; its own width when it ends the word.</param>
public sealed record TextGlyph(Box Bounds, int Advance);

/// <summary>
/// A line's ink coverage, one byte per pixel of <see cref="Bounds"/> (row-major): 0 is background, 255 solid ink. Pixels
/// outside the line's own regions and specks are 0, so whatever else crosses the area is left out. The glyph mask that
/// recognition and text-effect detection read.
/// </summary>
/// <remarks>
/// The mask covers the line's bounds, widened only by specks beside it (a sentence's final period that sub-pixel
/// rendering split off). The line's own bounds never change (FR-094).
/// </remarks>
public sealed class InkMask
{
    private readonly byte[] _coverage;

    internal InkMask(Box bounds, byte[] coverage)
    {
        Bounds = bounds;
        _coverage = coverage;
    }

    /// <summary>
    /// A mask of no coverage over <paramref name="bounds"/>: for a line restored without its pixels (<c>uxc regenerate</c>, T198),
    /// whose generation reads its measurements, never its mask.
    /// </summary>
    public static InkMask Blank(Box bounds) => new(bounds, new byte[Math.Max(0, bounds.Width) * Math.Max(0, bounds.Height)]);

    /// <summary>The area covered, in source pixels: the line's bounds and the specks beside it.</summary>
    public Box Bounds { get; }

    /// <summary>Width in pixels.</summary>
    public int Width => Bounds.Width;

    /// <summary>Height in pixels.</summary>
    public int Height => Bounds.Height;

    /// <summary>The coverage at (<paramref name="x"/>, <paramref name="y"/>), relative to <see cref="Bounds"/>' top-left corner.</summary>
    public byte this[int x, int y] => _coverage[(y * Width) + x];

    /// <summary>All coverage values, row-major.</summary>
    public ReadOnlySpan<byte> Coverage => _coverage;
}

/// <summary>A word: glyph clusters separated from their neighbours by a word space.</summary>
/// <param name="Bounds">The union of its glyphs.</param>
/// <param name="Glyphs">Its glyph clusters, left to right.</param>
public sealed record TextWord(Box Bounds, IReadOnlyList<TextGlyph> Glyphs);

/// <summary>
/// The measured geometry of one text line (a VOM <see cref="PrimitiveType.TextRegion"/>). It is read-only evidence: its
/// <see cref="Bounds"/> are the element's bounds, and nothing here, or in recognised text, changes them (FR-094).
/// </summary>
/// <param name="ElementId">The VOM text element.</param>
/// <param name="Bounds">The element's bounds, unchanged.</param>
/// <param name="Baseline">The baseline: the exclusive y below the ink of letters without descenders.</param>
/// <param name="XHeight">From the baseline to the top of lowercase letters (the cap height for all-capitals text).</param>
/// <param name="CapHeight">From the baseline to the top of capitals and ascenders (the x-height when the line has none).</param>
/// <param name="StrokeWidth">The median ink stroke width (the font weight's evidence).</param>
/// <param name="Words">The words, left to right.</param>
/// <param name="WordSpacing">The median gap between words (0 for a single word).</param>
/// <param name="Alignment">Its horizontal position in its container.</param>
/// <param name="Color">The solid ink colour (the channel-wise extreme between which all its pixels and the background lie).</param>
/// <param name="Background">The colour behind the line: its container's fill (white on the bare page).</param>
/// <param name="Mask">The ink coverage over <paramref name="Bounds"/>.</param>
public sealed record TextLineGeometry(
    ElementId ElementId, Box Bounds, int Baseline, double XHeight, double CapHeight, double StrokeWidth,
    IReadOnlyList<TextWord> Words, double WordSpacing, TextAlignment Alignment, Color Color, Color Background, InkMask Mask)
{
    /// <summary>
    /// The ink a recognizer reads (T213): <see cref="Mask"/> plus the regions of elements nested in the line. Under an underline
    /// drawn with skip-ink, descenders and line segments merge into a region of their own, a child of the line, which the
    /// geometry leaves out (it would move the baseline) but the letters need; thin line pieces lying inside the line (a segment of the
    /// underline detected as its own Line) join it, so the decoration is whole and removable. Null when it equals <see cref="Mask"/>.
    /// </summary>
    public InkMask? RecognitionMask { get; init; }
}

/// <summary>The text geometry of a VOM: one entry per text line, in element id order.</summary>
public sealed class TextLayout
{
    private readonly Dictionary<ElementId, TextLineGeometry> _byId;

    internal TextLayout(IReadOnlyList<TextLineGeometry> lines)
    {
        Lines = lines;
        _byId = lines.ToDictionary(l => l.ElementId);
    }

    /// <summary>A layout of <paramref name="lines"/> restored from a run's artefacts (<c>uxc regenerate</c>, T198), in element id order.</summary>
    public static TextLayout Restore(IEnumerable<TextLineGeometry> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return new TextLayout([.. lines.OrderBy(l => l.ElementId)]);
    }

    /// <summary>Every text line, in element id order.</summary>
    public IReadOnlyList<TextLineGeometry> Lines { get; }

    /// <summary>The geometry of text element <paramref name="id"/>.</summary>
    public TextLineGeometry this[ElementId id] => _byId[id];
}

/// <summary>
/// Measures the text lines of a VOM (research R-009; tasks.md T066): groups each text line's glyph components into glyph
/// clusters and words, and measures baseline, x-height, cap height, stroke weight, advances, alignment and colour.
/// </summary>
/// <remarks>
/// <para>
/// <b>Lines and components.</b> Each <see cref="PrimitiveType.TextRegion"/> is one line, grouped by the primitive stage
/// from baseline-aligned glyph blobs. Blobs that overlap horizontally by at least half the narrower one form a glyph
/// cluster (an "i" with its dot, an accent over its letter).
/// </para>
/// <para>
/// <b>Ink.</b> The mask holds the coverage of the line's own regions, and of specks (at most <see cref="SpeckSide"/> px ×
/// scale, or a stroke, on a side, and on no other line) within its rows and at most half an x-height beside it:
/// sub-pixel rendering can split a period into single-pixel colour regions that never joined the line. Specks beside
/// the line widen the mask, never the line's bounds.
/// </para>
/// <para>
/// <b>Vertical metrics</b> come from the ink of each column: pixels of the line's regions whose coverage, between the
/// container's background and the line's ink colour, is at least 0.5. The baseline is the most common column bottom
/// (descenders are a minority of columns), the x-line the most common column top, and the cap line the most common top
/// among columns clearly taller than the x-height. "Most common" is taken over 3 px bands, because round letters
/// overshoot the line by a pixel. Column statistics are robust where whole words rasterise as one
/// blob, which defeats per-glyph heights.
/// </para>
/// <para>
/// <b>Words.</b> A gap between clusters of at least <see cref="WordGapFactor"/> × x-height (and at least
/// <see cref="MinWordGap"/> px × scale) separates words. Letter gaps (side bearings, kerning) stay below it; a word space
/// adds a quarter to a third of an em, about half an x-height, to the side bearings. Sub-pixel fringes narrow measured
/// gaps at small sizes, and touching letters hide theirs, so words are geometric evidence; recognised text supplies
/// the words themselves.
/// </para>
/// <para>
/// <b>Alignment</b> compares the line's margins in its VOM parent: equal within max(2 px × scale, a quarter x-height) is
/// <see cref="TextAlignment.Center"/>; a right margin at most half the left is <see cref="TextAlignment.End"/>;
/// anything else is <see cref="TextAlignment.Start"/>, the flow of text in a column of a wider container.
/// </para>
/// <para>
/// <b>Colour.</b> The ink is the largest cluster of similar colours among the line's pixels that are clearly not the
/// background. Sub-pixel rendering surrounds the ink with coloured fringes, so a mean over all glyph pixels drifts
/// towards the background and the fringes' hues.
/// </para>
/// <para>
/// <b>Read-only geometry (FR-094).</b> The detector reads the VOM and creates new records; bounds are copied, never
/// adjusted, and later text recognition only attaches content to these lines.
/// </para>
/// </remarks>
public sealed class TextLineDetector
{
    /// <summary>The smallest word gap, as a multiple of the x-height.</summary>
    public const double WordGapFactor = 0.35;

    /// <summary>The smallest word gap in CSS pixels.</summary>
    public const int MinWordGap = 2;

    /// <summary>The ΔE00 within which colours belong to one ink cluster.</summary>
    public const double InkTolerance = 5;

    /// <summary>The ΔE00 from the background below which a colour is background or its anti-aliasing, not ink.</summary>
    public const double BackgroundDistance = 10;

    private const int InkCandidates = 16;

    // Channel slack for "between", in 8-bit levels: compression noise and gamma.
    private const int ChannelSlack = 12;

    /// <summary>
    /// The largest side, in CSS pixels (or the stroke width, if larger), of a speck inside a line's bounds that counts as
    /// its ink: a period or the dot of an "i" that sub-pixel rendering split into single-pixel colour regions, which the
    /// primitive stage keeps as separate elements.
    /// </summary>
    public const int SpeckSide = 2;

    /// <summary>The share of the narrower blob two blobs must overlap horizontally to be one glyph cluster.</summary>
    public const double ClusterOverlap = 0.5;

    /// <summary>Measures every text line of <paramref name="vom"/>, built from <paramref name="detection"/> of <paramref name="matrix"/>.</summary>
    public TextLayout Detect(Vom.Vom vom, PrimitiveDetection detection, PixelMatrix matrix)
    {
        ArgumentNullException.ThrowIfNull(vom);
        ArgumentNullException.ThrowIfNull(detection);
        ArgumentNullException.ThrowIfNull(matrix);
        if (matrix.Width != vom.Width || matrix.Height != vom.Height)
        {
            throw new ArgumentException($"The matrix is {matrix.Width}×{matrix.Height}, the VOM {vom.Width}×{vom.Height}.", nameof(matrix));
        }

        List<TextLineGeometry> lines = [];
        foreach (VomElement element in vom.Elements.Where(e => e.PrimitiveType == PrimitiveType.TextRegion))
        {
            int? lineIndex = element.SourceRegions.Select(id => detection.Content.Of(id).LineIndex).FirstOrDefault(i => i is not null);
            if (lineIndex is not int index)
            {
                throw new InvalidOperationException($"{element.Id} is a text region, but none of its source regions belongs to a text line of the detection.");
            }

            lines.Add(Measure(vom, element, detection, detection.Content.Lines[index], matrix));
        }

        return new TextLayout(lines);
    }

    private static TextLineGeometry Measure(Vom.Vom vom, VomElement element, PrimitiveDetection detection, ContentLine line, PixelMatrix matrix)
    {
        double scale = vom.ScaleFactor;
        Box bounds = element.Bounds;
        Color background = element.ParentId is ElementId parent ? vom[parent].Fill ?? White : White;
        Color ink = InkColour(element, detection, matrix, background) ?? line.Color;
        InkMask mask = Coverage(element, detection, matrix, ink, background,
            Math.Max(SpeckSide * scale, Math.Ceiling(line.StrokeWidth)), (int)Math.Ceiling(Math.Max(SpeckSide * scale, 0.5 * line.XHeight)));
        (int[] tops, int[] bottoms) = ColumnInk(mask);

        int baseline = Mode(bottoms, preferLower: false) ?? bounds.Bottom;
        int xTop = Mode(tops, preferLower: true) ?? bounds.Y;
        int xHeight = Math.Max(1, baseline - xTop);
        int tallMargin = Math.Max(1, (int)Math.Round(0.15 * xHeight, MidpointRounding.AwayFromZero));
        int capTop = Mode([.. tops.Where(t => t >= 0 && t < xTop - tallMargin)], preferLower: true) ?? xTop;

        List<Box> glyphs = Clusters([.. line.Blobs.Select(i => detection.Content.Blobs[i].Features.Bounds)]);
        double minGap = Math.Max(MinWordGap * scale, WordGapFactor * xHeight);
        List<List<Box>> words = [[glyphs[0]]];
        List<int> wordGaps = [];
        for (int i = 1; i < glyphs.Count; i++)
        {
            int gap = glyphs[i].X - words[^1].Max(g => g.Right);
            if (gap >= minGap)
            {
                wordGaps.Add(gap);
                words.Add([]);
            }

            words[^1].Add(glyphs[i]);
        }

        // The recognizer also reads the regions of elements nested in the line (T213; see RecognitionMask).
        ElementId[] nested = [.. Descendants(vom, element).Concat(vom.Elements.Where(d => d.Id != element.Id && d.ChildIds.Count == 0 && d.Bounds.Height <= 2 * scale))
            .Where(d => bounds.Contains(d.Bounds)).Select(d => d.Id).Distinct().SelectMany(id => vom[id].SourceRegions)];
        InkMask? recognition = nested.Length == 0 ? null : Coverage(element, detection, matrix, ink, background,
            Math.Max(SpeckSide * scale, Math.Ceiling(line.StrokeWidth)), (int)Math.Ceiling(Math.Max(SpeckSide * scale, 0.5 * line.XHeight)), nested, mask.Bounds);
        return new TextLineGeometry(
            element.Id, bounds, baseline, xHeight, baseline - capTop, line.StrokeWidth,
            [.. words.Select(Word)], Median(wordGaps), Align(vom, element, xHeight, scale), ink, background, mask)
        {
            RecognitionMask = recognition,
        };
    }

    private static IEnumerable<VomElement> Descendants(Vom.Vom vom, VomElement element)
    {
        foreach (ElementId id in element.ChildIds)
        {
            VomElement child = vom[id];
            yield return child;
            foreach (VomElement d in Descendants(vom, child))
            {
                yield return d;
            }
        }
    }

    // The solid ink colour. Sub-pixel rendering covers each channel separately, so every glyph pixel lies, channel by
    // channel, between the ink and the background; a fringe colour (an orange or blue halo) does not contain the others.
    // Among the most frequent exact colours away from the background, the ink is the one that most of the line's pixels
    // lie between it and the background (then the larger colour cluster); the result is its cluster's (ΔE00 ≤ InkTolerance)
    // commonest exact colour when that holds at least InkModeShare of it: a lossless mock-up's fully covered pixels are the ink itself,
    // and the cluster's partly covered neighbours would pull a mean a level towards the background. Otherwise (compression
    // noise spreads the ink over many near colours) it is the cluster's pixel-weighted mean.
    /// <summary>The share of its colour cluster the ink's exact colour must hold to be taken as it is, not averaged.</summary>
    public const double InkModeShare = 0.5;

    private static bool Between(Color c, Color ink, Color background)
    {
        static bool Channel(byte v, byte a, byte b) => v >= Math.Min(a, b) - ChannelSlack && v <= Math.Max(a, b) + ChannelSlack;
        return Channel(c.R, ink.R, background.R) && Channel(c.G, ink.G, background.G) && Channel(c.B, ink.B, background.B);
    }

    private static Color? InkColour(VomElement element, PrimitiveDetection detection, PixelMatrix matrix, Color background)
    {
        Box b = element.Bounds;
        HashSet<ElementId> members = [.. element.SourceRegions];
        Dictionary<Color, int> counts = [];
        for (int y = b.Y; y < b.Bottom; y++)
        {
            ReadOnlySpan<Rgba> row = matrix.GetRow(y);
            for (int x = b.X; x < b.Right; x++)
            {
                if (members.Contains(detection.Regions.RegionAt(x, y).Id))
                {
                    Color c = new(row[x].R, row[x].G, row[x].B);
                    counts[c] = counts.GetValueOrDefault(c) + 1;
                }
            }
        }

        (Color Colour, int Count)[] colours = [.. counts
            .Where(kv => DeltaE.Ciede2000(kv.Key, background) > BackgroundDistance)
            .Select(kv => (kv.Key, kv.Value))
            .OrderByDescending(c => c.Value).ThenBy(c => c.Key.R).ThenBy(c => c.Key.G).ThenBy(c => c.Key.B)];
        if (colours.Length == 0)
        {
            return null;
        }

        (Color Colour, int Count)[] best = [];
        int bestBetween = -1;
        foreach ((Color candidate, _) in colours.Take(InkCandidates))
        {
            int between = colours.Where(c => Between(c.Colour, candidate, background)).Sum(c => c.Count);
            (Color Colour, int Count)[] cluster = [.. colours.Where(c => DeltaE.Ciede2000(c.Colour, candidate) <= InkTolerance)];
            if (between > bestBetween || (between == bestBetween && cluster.Sum(c => c.Count) > best.Sum(c => c.Count)))
            {
                (best, bestBetween) = (cluster, between);
            }
        }

        double n = best.Sum(c => c.Count);
        (Color Colour, int Count) mode = best[0];   // colours, and so each cluster, run commonest first
        if (mode.Count >= InkModeShare * n)
        {
            return mode.Colour;
        }

        return new Color(
            (byte)Math.Round(best.Sum(c => c.Colour.R * c.Count) / n, MidpointRounding.AwayFromZero),
            (byte)Math.Round(best.Sum(c => c.Colour.G * c.Count) / n, MidpointRounding.AwayFromZero),
            (byte)Math.Round(best.Sum(c => c.Colour.B * c.Count) / n, MidpointRounding.AwayFromZero));
    }

    // The coverage of the line's regions, and of specks (see SpeckSide) within its rows and at most `reach` beside it.
    private static InkMask Coverage(VomElement element, PrimitiveDetection detection, PixelMatrix matrix, Color ink, Color background, double speckSide, int reach,
        IEnumerable<ElementId>? extra = null, Box? fixedArea = null)
    {
        Box b = element.Bounds, area = b;
        HashSet<ElementId> members = [.. element.SourceRegions, .. extra ?? []];
        Box search = new(Math.Max(0, b.X - reach), b.Y, Math.Min(matrix.Width, b.Right + reach) - Math.Max(0, b.X - reach), b.Height);
        for (int y = search.Y; y < search.Bottom; y++)
        {
            for (int x = search.X; x < search.Right; x++)
            {
                Region region = detection.Regions.RegionAt(x, y);
                if (!members.Contains(region.Id) && search.Contains(region.Bounds) && Math.Max(region.Bounds.Width, region.Bounds.Height) <= speckSide
                    && detection.Content.Of(region.Id).LineIndex is null)
                {
                    members.Add(region.Id);
                    area = area.Union(region.Bounds);
                }
            }
        }

        area = fixedArea ?? area;   // the recognition mask keeps the geometry mask's area, so both describe the same pixels
        double lInk = ink.ToLab().L, lBackground = background.ToLab().L;
        byte[] coverage = new byte[area.Width * area.Height];
        for (int y = area.Y; y < area.Bottom; y++)
        {
            ReadOnlySpan<Rgba> row = matrix.GetRow(y);
            for (int x = area.X; x < area.Right; x++)
            {
                if (members.Contains(detection.Regions.RegionAt(x, y).Id))
                {
                    Rgba p = row[x];
                    double c = Coverage(new Color(p.R, p.G, p.B), ink, background, lInk, lBackground);
                    coverage[((y - area.Y) * area.Width) + (x - area.X)] = (byte)Math.Round(c * 255, MidpointRounding.AwayFromZero);
                }
            }
        }

        return new InkMask(area, coverage);
    }

    // Per column of the mask: the top and exclusive bottom of its ink (coverage ≥ 0.5; -1 without ink).
    private static (int[] Tops, int[] Bottoms) ColumnInk(InkMask mask)
    {
        Box bounds = mask.Bounds;
        int[] tops = new int[mask.Width], bottoms = new int[mask.Width];
        Array.Fill(tops, -1);
        Array.Fill(bottoms, -1);
        for (int y = 0; y < mask.Height; y++)
        {
            for (int x = 0; x < mask.Width; x++)
            {
                if (mask[x, y] >= 128)
                {
                    if (tops[x] < 0)
                    {
                        tops[x] = bounds.Y + y;
                    }

                    bottoms[x] = bounds.Y + y + 1;
                }
            }
        }

        return (tops, bottoms);
    }

    // Lightness position between background (0) and ink (1); RGB projection when the two have similar lightness
    // (the content classifier's measure, so both stages agree on what ink is).
    private static double Coverage(Color c, Color ink, Color background, double lInk, double lBackground)
    {
        if (Math.Abs(lBackground - lInk) >= 5)
        {
            return Math.Clamp((lBackground - c.ToLab().L) / (lBackground - lInk), 0, 1);
        }

        double dr = ink.R - background.R, dg = ink.G - background.G, db = ink.B - background.B;
        double norm = (dr * dr) + (dg * dg) + (db * db);
        return norm == 0 ? 1 : Math.Clamp((((c.R - background.R) * dr) + ((c.G - background.G) * dg) + ((c.B - background.B) * db)) / norm, 0, 1);
    }

    // The typographic line among column edges (values ≥ 0): the densest 3 px band, then its most common value. Round
    // letters overshoot flat ones by a pixel, so a band counts them with the stems they belong to. Ties go to the lower
    // (larger y) or upper value.
    private static int? Mode(IEnumerable<int> values, bool preferLower)
    {
        Dictionary<int, int> counts = values.Where(v => v >= 0).GroupBy(v => v).ToDictionary(g => g.Key, g => g.Count());
        if (counts.Count == 0)
        {
            return null;
        }

        int Count(int v) => counts.GetValueOrDefault(v);
        int Rank(int v) => preferLower ? -v : v;
        int centre = counts.Keys.OrderByDescending(v => Count(v - 1) + Count(v) + Count(v + 1)).ThenBy(Rank).First();
        return Enumerable.Range(centre - 1, 3).Where(counts.ContainsKey).OrderByDescending(Count).ThenBy(Rank).First();
    }

    // Blobs, left to right, merged into clusters while they overlap horizontally by half the narrower one.
    private static List<Box> Clusters(List<Box> blobs)
    {
        List<Box> clusters = [];
        foreach (Box blob in blobs.OrderBy(b => b.X).ThenBy(b => b.Y))
        {
            if (clusters.Count > 0)
            {
                Box last = clusters[^1];
                int overlap = Math.Min(last.Right, blob.Right) - Math.Max(last.X, blob.X);
                if (overlap >= ClusterOverlap * Math.Min(last.Width, blob.Width))
                {
                    clusters[^1] = last.Union(blob);
                    continue;
                }
            }

            clusters.Add(blob);
        }

        return clusters;
    }

    private static TextWord Word(List<Box> glyphs)
    {
        Box bounds = glyphs.Skip(1).Aggregate(glyphs[0], (a, g) => a.Union(g));
        return new TextWord(bounds, [.. glyphs.Select((g, i) => new TextGlyph(g, i + 1 < glyphs.Count ? glyphs[i + 1].X - g.X : g.Width))]);
    }

    private static TextAlignment Align(Vom.Vom vom, VomElement element, int xHeight, double scale)
    {
        if (element.ParentId is not ElementId parentId)
        {
            return TextAlignment.Start;
        }

        Box container = vom[parentId].Bounds;
        int left = element.Bounds.X - container.X, right = container.Right - element.Bounds.Right;
        double tolerance = Math.Max(2 * scale, 0.25 * xHeight);
        return Math.Abs(left - right) <= tolerance ? TextAlignment.Center : right <= 0.5 * left ? TextAlignment.End : TextAlignment.Start;
    }

    private static double Median(List<int> values)
    {
        if (values.Count == 0)
        {
            return 0;
        }

        int[] sorted = [.. values.Order()];
        int mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }

    private static Color White => new(255, 255, 255);
}
