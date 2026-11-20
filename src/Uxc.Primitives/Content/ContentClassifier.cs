using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Segmentation;
using Cssimg.Core.Pixels;

namespace Uxc.Primitives.Content;

/// <summary>What a region's pixels depict.</summary>
public enum ContentKind
{
    /// <summary>Structure (page, panels, rings, fills), not content.</summary>
    None,

    /// <summary>Part of a text line.</summary>
    Text,

    /// <summary>Part of an icon or glyph-like symbol.</summary>
    Icon,

    /// <summary>Part of a photo or illustration.</summary>
    Image,
}

/// <summary>A region's role inside its content blob.</summary>
public enum ContentRole
{
    /// <summary>Not part of a blob.</summary>
    None,

    /// <summary>The ink of a glyph or symbol (the dominant colour, or close to it).</summary>
    Glyph,

    /// <summary>A thin coloured fringe beside the ink: sub-pixel (ClearType-style) anti-aliasing.</summary>
    Fringe,

    /// <summary>Background showing through a glyph (the inside of an "o").</summary>
    Counter,

    /// <summary>Any other member (of an icon or image).</summary>
    Part,
}

/// <summary>Measured features of a content blob (no OCR).</summary>
/// <param name="Bounds">The blob's bounding box.</param>
/// <param name="PixelCount">Pixels of all members except counters.</param>
/// <param name="MemberCount">Regions in the blob.</param>
/// <param name="SignificantColours">Distinct colours (ΔE00 above the tolerance) among the non-counter members.</param>
/// <param name="DominantShare">The largest member's share of <paramref name="PixelCount"/>.</param>
/// <param name="StrokeWidth">The median, over ink pixels, of min(horizontal run, vertical run).</param>
/// <param name="StrokeVariation">The coefficient of variation of that run width (0 = perfectly even strokes).</param>
/// <param name="FillRatio">Ink pixels over the bounding-box area.</param>
/// <param name="MidtoneShare">The share of member pixels whose ink coverage is between 0.2 and 0.8.</param>
/// <param name="InkColumns">The widths, left to right, of the runs of columns holding ink, split by columns without any: the
/// glyphs of a word whose letters only touch through their anti-aliasing (sub-pixel colour fringes are not ink).</param>
/// <remarks>
/// Stroke and fill are measured on <em>ink</em> pixels: a pixel's coverage is where its lightness lies between
/// the background (the parent of the blob's largest region) and the ink (that region's colour), and ink means
/// coverage of at least 0.5. Region membership alone would count a sub-pixel (ClearType) halo as ink.
/// </remarks>
public sealed record ContentFeatures(
    Box Bounds, int PixelCount, int MemberCount, int SignificantColours, double DominantShare,
    double StrokeWidth, double StrokeVariation, double FillRatio, double MidtoneShare, IReadOnlyList<int>? InkColumns = null);

/// <summary>A group of touching glyph-scale regions: a glyph, a symbol, or a patch of an image.</summary>
public sealed record ContentBlob(int Index, IReadOnlyList<ElementId> Members, ContentFeatures Features, ContentKind Kind, int? LineIndex);

/// <summary>A line of text: horizontally aligned glyph blobs.</summary>
/// <param name="Index">The line's position in reading order (top to bottom, then left to right).</param>
/// <param name="Bounds">The union of the line's blobs.</param>
/// <param name="Blobs">Blob indices, left to right.</param>
/// <param name="Members">Every region of the line, in id order.</param>
/// <param name="Baseline">The most common blob bottom edge (exclusive y).</param>
/// <param name="XHeight">The median height of the line's short glyphs (those at most 80 % of the tallest).</param>
/// <param name="StrokeWidth">The median stroke width of the line's glyphs.</param>
/// <param name="Color">The pixel-weighted mean colour of the line's glyph ink.</param>
public sealed record TextLine(int Index, Box Bounds, IReadOnlyList<int> Blobs, IReadOnlyList<ElementId> Members, int Baseline, double XHeight, double StrokeWidth, Color Color);

/// <summary>One region's content label.</summary>
public sealed record RegionContent(ElementId RegionId, ContentKind Kind, ContentRole Role, int? BlobIndex, int? LineIndex);

/// <summary>The content classification of a whole matrix.</summary>
public sealed record ContentClassification(IReadOnlyList<RegionContent> Regions, IReadOnlyList<ContentBlob> Blobs, IReadOnlyList<TextLine> Lines)
{
    private readonly Dictionary<ElementId, RegionContent> _byId = Regions.ToDictionary(r => r.RegionId);

    /// <summary>The label of region <paramref name="id"/>.</summary>
    public RegionContent Of(ElementId id) => _byId[id];
}

/// <summary>
/// Labels regions as text, icon or image from geometric and colour features only, with no OCR
/// (research R-005 step 4, R-009; tasks.md T032).
/// </summary>
/// <remarks>
/// <para>
/// <b>Candidates and blobs.</b> Only glyph-scale regions (longest side ≤ <see cref="MaxGlyphSide"/> × scale)
/// can be content, and rows of display-size glyphs (LargeGlyphRows: a watermark's lettering, T211). Larger regions are structure: the page, panels, rings and fills. Candidates that touch,
/// diagonals included, form a blob. That keeps a glyph with its sub-pixel colour fringes, an icon with its
/// parts, and an image's fragments together.
/// </para>
/// <para>
/// <b>Counters.</b> A candidate whose parent is another candidate, and whose colour matches that region's own
/// parent, is background showing through a glyph (the inside of an "o"). It stays in the blob but is left
/// out of colour and stroke statistics.
/// </para>
/// <para>
/// <b>Lines.</b> Glyph-like blobs (height 2 to <see cref="MaxGlyphSide"/> × scale, with ink strokes no thicker
/// than <see cref="MaxStrokeRatio"/> of the height; dots up to 5 px are exempt) join into lines when they overlap vertically by at least half the
/// shorter one, or one lies within the other's vertical span, and the horizontal gap is at most
/// <see cref="LineGapFactor"/> × the taller height. A line is text with at least two blobs, at least one of
/// them 6 px or taller, or as a single blob at least 1.8× wider than tall with even strokes (a word whose
/// letters touch). A control beside its label (a checkbox, radio, toggle or badge) is first detached from the line: a boxy
/// blob at either end, clearly taller than the other glyphs and set apart by a label gap (tasks.md T087).
/// </para>
/// <para>
/// <b>Icons and images.</b> A blob outside every line is an image when it is at least 16 px on both sides,
/// has 12 or more significant colours and no dominant one (under <see cref="ImageDominantShare"/>). Otherwise
/// it is an icon when it is at least 4 px high or wide.
/// </para>
/// </remarks>
public sealed class ContentClassifier
{
    /// <summary>The longest side, in CSS pixels, of a region that can still be content.</summary>
    public const int MaxGlyphSide = 64;

    /// <summary>The largest horizontal gap between blobs of one line, as a multiple of the taller blob's height.</summary>
    public const double LineGapFactor = 1.2;

    /// <summary>
    /// The largest gap between two groups of glyphs on one baseline that still makes them one line, as a multiple of their
    /// x-height: a monospaced word space (0.6 em of advance plus its bearings, about 1.5–1.7 x-heights) joins the words of a
    /// line, while items set apart stay lines of their own: a breadcrumb's separators 2.5 x-heights from its words, labels
    /// set apart (the typography golden's weight specimens, nine x-heights apart).
    /// </summary>
    public const double RowJoinFactor = 2.0;

    /// <summary>
    /// The thickest ink stroke of a glyph, as a share of its height. Bold x-height letters with a sub-pixel halo
    /// measure about half their height (the curated mock's labels: 5 px strokes on 10 px letters); solid blocks
    /// measure their full height.
    /// </summary>
    public const double MaxStrokeRatio = 0.55;

    /// <summary>
    /// The largest share of an image blob's pixels that one colour region may hold. A photo has no dominant colour;
    /// sub-pixel-rendered text still has an ink region holding 15–50 % of its pixels.
    /// </summary>
    public const double ImageDominantShare = 0.1;

    /// <summary>The tallest display glyph, as a multiple of <see cref="MaxGlyphSide"/>.</summary>
    public const double LargeGlyphFactor = 4;

    private readonly double _tolerance;
    private readonly double _scale;

    /// <summary>Creates a classifier using <c>segmentation.deltaE00Tolerance</c>, for a mock-up at <paramref name="scaleFactor"/>.</summary>
    public ContentClassifier(SegmentationConfig config, double scaleFactor = 1)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!(scaleFactor > 0) || !double.IsFinite(scaleFactor))
        {
            throw new ArgumentOutOfRangeException(nameof(scaleFactor), scaleFactor, "The scale factor must be a finite number > 0.");
        }

        _tolerance = config.DeltaE00Tolerance;
        _scale = scaleFactor;
    }

    /// <summary>Classifies every region of <paramref name="map"/>.</summary>
    public ContentClassification Classify(PixelMatrix matrix, RegionMap map, IReadOnlyList<BoundaryAnalysis> boundaries)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(boundaries);

        IReadOnlyList<Region> regions = map.Regions;
        int n = regions.Count;
        Dictionary<ElementId, int> indexOf = [];
        for (int i = 0; i < n; i++)
        {
            indexOf[regions[i].Id] = i;
        }

        int[] parentOf = new int[n], enclosureOf = new int[n];
        Array.Fill(parentOf, -1);
        Array.Fill(enclosureOf, -1);
        foreach (BoundaryAnalysis a in boundaries)
        {
            if (a.ParentId is ElementId p && indexOf.TryGetValue(a.RegionId, out int self))
            {
                parentOf[self] = indexOf[p];
                enclosureOf[self] = a.Border is BorderInfo border ? indexOf[border.RingId] : indexOf[p];
            }
        }

        double maxSide = MaxGlyphSide * _scale;
        bool[] candidate = new bool[n];
        for (int i = 0; i < n; i++)
        {
            candidate[i] = Math.Max(regions[i].Bounds.Width, regions[i].Bounds.Height) <= maxSide;
        }

        // Display-size lettering (a watermark, a hero word): rows of oversized glyphs join the candidates (T211).
        HashSet<int> large = LargeGlyphRows(regions, parentOf, candidate, maxSide);
        foreach (int i in large)
        {
            candidate[i] = true;
        }

        // A counter is enclosed by a candidate (directly, or by it as a 1-3 px "border" ring, as a 2 px "o" is) and
        // has the colour of what lies beyond that enclosure: the background showing through.
        bool[] counter = new bool[n];
        for (int i = 0; i < n; i++)
        {
            int e = enclosureOf[i];
            int background = e < 0 ? -1 : e == parentOf[i] ? parentOf[e] : parentOf[i];
            counter[i] = candidate[i] && e >= 0 && candidate[e] && background >= 0
                && DeltaE.Ciede2000(regions[i].MeanColor, regions[background].MeanColor) <= _tolerance;
        }

        List<List<int>> blobs = GroupBlobs(map, candidate);
        List<(List<int> Members, ContentFeatures Features, int Dominant)> measured =
            [.. blobs.Select(members => Measure(matrix, map, regions, members, counter, parentOf))];

        // Lines over glyph-like blobs.
        double glyphMax = MaxGlyphSide * _scale;
        HashSet<int> largeBlobs = [.. measured.Select((b, i) => (b, i)).Where(x => x.b.Members.Any(large.Contains)).Select(x => x.i)];
        bool[] glyphLike = [.. measured.Select((b, i) =>
            b.Features.Bounds.Height >= 2 && (b.Features.Bounds.Height <= glyphMax || (largeBlobs.Contains(i) && b.Features.Bounds.Height <= LargeGlyphFactor * glyphMax))
            && (b.Features.Bounds.Height <= 5 || b.Features.StrokeWidth <= Math.Max(1.5, MaxStrokeRatio * b.Features.Bounds.Height)))];   // dots are exempt
        HashSet<List<int>> labelLines = new(ReferenceEqualityComparer.Instance);
        List<ContentFeatures> features = [.. measured.Select(b => b.Features)];
        List<List<int>> lines = DetachControls(JoinRows(GroupLines(features, glyphLike), features), features, labelLines);

        int[] lineOfBlob = new int[measured.Count];
        Array.Fill(lineOfBlob, -1);
        List<List<int>> textLines = [];
        foreach (List<int> line in lines)
        {
            if (IsText(line, measured) || (labelLines.Contains(line) && IsLabelWord(line, measured)) || IsStruckWord(line, measured, regions, counter))
            {
                foreach (int b in line)
                {
                    lineOfBlob[b] = textLines.Count;
                }

                textLines.Add(line);
            }
        }

        // Vertical text (writing-mode: a sidebar caption, T212): glyphs stacked in a column on a shared edge.
        foreach (List<int> column in VerticalColumns(measured.Select(b => b.Features).ToList(), glyphLike, lineOfBlob))
        {
            foreach (int b in column)
            {
                lineOfBlob[b] = textLines.Count;
            }

            textLines.Add(column);
        }

        // Kinds per blob.
        ContentKind[] kinds = new ContentKind[measured.Count];
        for (int b = 0; b < measured.Count; b++)
        {
            ContentFeatures f = measured[b].Features;
            kinds[b] = lineOfBlob[b] >= 0 ? ContentKind.Text
                : f.Bounds.Width >= 16 && f.Bounds.Height >= 16 && f.SignificantColours >= 12 && f.DominantShare < ImageDominantShare ? ContentKind.Image
                : Math.Max(f.Bounds.Width, f.Bounds.Height) >= 4 ? ContentKind.Icon
                : ContentKind.None;
        }

        // Reading order for lines: top, then left.
        int[] order = [.. Enumerable.Range(0, textLines.Count)
            .OrderBy(l => textLines[l].Min(b => measured[b].Features.Bounds.Y))
            .ThenBy(l => textLines[l].Min(b => measured[b].Features.Bounds.X))];
        int[] lineRank = new int[textLines.Count];
        for (int r = 0; r < order.Length; r++)
        {
            lineRank[order[r]] = r;
        }

        List<ContentBlob> blobRecords = [];
        for (int b = 0; b < measured.Count; b++)
        {
            int? line = lineOfBlob[b] >= 0 ? lineRank[lineOfBlob[b]] : null;
            blobRecords.Add(new ContentBlob(b, [.. measured[b].Members.Order().Select(i => regions[i].Id)], measured[b].Features, kinds[b], line));
        }

        List<TextLine> lineRecords = [.. order.Select((l, rank) => BuildLine(rank, textLines[l], measured, regions, map, counter, matrix))];

        // Per-region labels.
        RegionContent[] labels = new RegionContent[n];
        for (int i = 0; i < n; i++)
        {
            labels[i] = new RegionContent(regions[i].Id, ContentKind.None, ContentRole.None, null, null);
        }

        for (int b = 0; b < measured.Count; b++)
        {
            (List<int> members, _, int dominant) = measured[b];
            Color ink = regions[dominant].MeanColor;
            foreach (int i in members)
            {
                ContentRole role = counter[i] ? ContentRole.Counter
                    : kinds[b] != ContentKind.Text && kinds[b] != ContentKind.Icon ? ContentRole.Part
                    : i == dominant || DeltaE.Ciede2000(regions[i].MeanColor, ink) <= 3 * _tolerance ? ContentRole.Glyph
                    : ContentRole.Fringe;
                if (kinds[b] == ContentKind.None)
                {
                    role = ContentRole.None;
                }

                labels[i] = new RegionContent(regions[i].Id, kinds[b], role, b, blobRecords[b].LineIndex);
            }
        }

        return new ContentClassification(labels, blobRecords, lineRecords);
    }

    // Candidates touching through any of the 8 neighbours form one blob; blobs are ordered by their lowest region index.
    private static List<List<int>> GroupBlobs(RegionMap map, bool[] candidate)
    {
        int n = candidate.Length;
        int[] parent = new int[n];
        for (int i = 0; i < n; i++)
        {
            parent[i] = i;
        }

        int Find(int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }

            return i;
        }

        void Union(int a, int b)
        {
            int ra = Find(a), rb = Find(b);
            if (ra != rb)
            {
                parent[Math.Max(ra, rb)] = Math.Min(ra, rb);
            }
        }

        for (int y = 0; y < map.Height; y++)
        {
            for (int x = 0; x < map.Width; x++)
            {
                int a = map.RegionIndexAt(x, y);
                if (!candidate[a])
                {
                    continue;
                }

                foreach ((int dx, int dy) in new[] { (1, 0), (0, 1), (1, 1), (-1, 1) })
                {
                    int nx = x + dx, ny = y + dy;
                    if ((uint)nx < (uint)map.Width && (uint)ny < (uint)map.Height)
                    {
                        int b = map.RegionIndexAt(nx, ny);
                        if (b != a && candidate[b])
                        {
                            Union(a, b);
                        }
                    }
                }
            }
        }

        Dictionary<int, List<int>> groups = [];
        for (int i = 0; i < n; i++)
        {
            if (candidate[i])
            {
                int root = Find(i);
                if (!groups.TryGetValue(root, out List<int>? list))
                {
                    list = [];
                    groups.Add(root, list);
                }

                list.Add(i);
            }
        }

        return [.. groups.OrderBy(g => g.Key).Select(g => g.Value)];
    }

    /// <summary>
    /// Rows of display-size glyphs (T211; a watermark, a hero word): regions taller than a glyph-scale candidate, up to
    /// <see cref="LargeGlyphFactor"/> times it, that are lettering, not structure. That means three or more siblings
    /// (one parent) in a row, heights within 10 % and tops within 6 % of one another, each 0.15–1.3 times as wide as tall,
    /// consecutive gaps at most 0.6 heights, and each ink 20–75 % of its box. Strokes, not a filled panel and not a thin ring.
    /// </summary>
    private static HashSet<int> LargeGlyphRows(IReadOnlyList<Region> regions, int[] parentOf, bool[] candidate, double maxSide)
    {
        HashSet<int> found = [];
        bool Glyph(int i)
        {
            Box b = regions[i].Bounds;
            double fill = (double)regions[i].PixelCount / Math.Max(1, (long)b.Width * b.Height);
            return !candidate[i] && b.Height > maxSide && b.Height <= LargeGlyphFactor * maxSide
                && b.Width >= 0.15 * b.Height && b.Width <= 1.3 * b.Height && fill >= 0.2 && fill <= 0.75;
        }

        foreach (IGrouping<int, int> siblings in Enumerable.Range(0, regions.Count).Where(Glyph).GroupBy(i => parentOf[i]))
        {
            int[] row = [.. siblings.OrderBy(i => regions[i].Bounds.X).ThenBy(i => regions[i].Id)];
            List<int> run = [];
            void Flush()
            {
                if (run.Count >= 3)
                {
                    found.UnionWith(run);
                }

                run.Clear();
            }

            foreach (int i in row)
            {
                Box b = regions[i].Bounds;
                if (run.Count > 0)
                {
                    Box last = regions[run[^1]].Bounds;
                    double h = Math.Max(b.Height, last.Height);
                    bool same = Math.Abs(b.Height - last.Height) <= 0.1 * h && Math.Abs(b.Y - last.Y) <= 0.06 * h
                        && b.X >= last.Right && b.X - last.Right <= 0.6 * h;
                    if (!same)
                    {
                        Flush();
                    }
                }

                run.Add(i);
            }

            Flush();
        }

        return found;
    }

    private (List<int> Members, ContentFeatures Features, int Dominant) Measure(
        PixelMatrix matrix, RegionMap map, IReadOnlyList<Region> regions, List<int> members, bool[] counter, int[] parentOf)
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (int i in members)
        {
            Box b = regions[i].Bounds;
            minX = Math.Min(minX, b.X);
            minY = Math.Min(minY, b.Y);
            maxX = Math.Max(maxX, b.Right);
            maxY = Math.Max(maxY, b.Bottom);
        }

        Box bounds = new(minX, minY, maxX - minX, maxY - minY);
        List<int> inkMembers = [.. members.Where(i => !counter[i])];
        if (inkMembers.Count == 0)
        {
            inkMembers = members;
        }

        int pixels = inkMembers.Sum(i => regions[i].PixelCount);
        int dominant = inkMembers.OrderByDescending(i => regions[i].PixelCount).ThenBy(i => i).First();
        double share = regions[dominant].PixelCount / (double)Math.Max(1, pixels);

        // Distinct colours: greedy clustering of member colours, largest first.
        List<Color> palette = [];
        foreach (int i in inkMembers.OrderByDescending(i => regions[i].PixelCount).ThenBy(i => i))
        {
            Color c = regions[i].MeanColor;
            if (!palette.Any(p => DeltaE.Ciede2000(p, c) <= _tolerance))
            {
                palette.Add(c);
            }
        }

        // Ink coverage from lightness, between the background and the ink colour.
        Color ink = regions[dominant].MeanColor;
        Color background = parentOf[dominant] >= 0 ? regions[parentOf[dominant]].MeanColor : new Color(255, 255, 255);
        double lInk = ink.ToLab().L, lBackground = background.ToLab().L;
        HashSet<int> memberSet = [.. inkMembers];
        bool[] on = new bool[bounds.Width * bounds.Height];
        int inkCount = 0, midtones = 0, memberPixels = 0;
        for (int y = 0; y < bounds.Height; y++)
        {
            ReadOnlySpan<Rgba> row = matrix.GetRow(bounds.Y + y);
            for (int x = 0; x < bounds.Width; x++)
            {
                if (!memberSet.Contains(map.RegionIndexAt(bounds.X + x, bounds.Y + y)))
                {
                    continue;
                }

                memberPixels++;
                Rgba p = row[bounds.X + x];
                double coverage = Coverage(new Color(p.R, p.G, p.B), ink, background, lInk, lBackground);
                if (coverage >= 0.5)
                {
                    on[(y * bounds.Width) + x] = true;
                    inkCount++;
                }

                if (coverage is > 0.2 and < 0.8)
                {
                    midtones++;
                }
            }
        }

        (double stroke, double variation) = Strokes(on, bounds.Width, bounds.Height);
        return (members, new ContentFeatures(bounds, pixels, members.Count, palette.Count, Math.Round(share, 4),
            stroke, Math.Round(variation, 4), Math.Round(inkCount / (double)(bounds.Width * bounds.Height), 4),
            Math.Round(midtones / (double)Math.Max(1, memberPixels), 4), InkColumnRuns(on, bounds.Width, bounds.Height)), dominant);
    }

    // Lightness position between background (0) and ink (1); RGB projection when the two have similar lightness.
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

    // Stroke width per ink pixel = min(horizontal run, vertical run) through it; median and coefficient of variation.
    // The widths of the runs of columns that hold at least one ink pixel.
    private static int[] InkColumnRuns(bool[] on, int width, int height)
    {
        List<int> runs = [];
        int run = 0;
        for (int x = 0; x < width; x++)
        {
            bool ink = false;
            for (int y = 0; y < height && !ink; y++)
            {
                ink = on[(y * width) + x];
            }

            if (ink)
            {
                run++;
            }
            else if (run > 0)
            {
                runs.Add(run);
                run = 0;
            }
        }

        if (run > 0)
        {
            runs.Add(run);
        }

        return [.. runs];
    }

    private static (double Median, double Variation) Strokes(bool[] on, int width, int height)
    {
        int[] h = new int[on.Length], v = new int[on.Length];
        for (int y = 0; y < height; y++)
        {
            int x = 0;
            while (x < width)
            {
                if (!on[(y * width) + x])
                {
                    x++;
                    continue;
                }

                int start = x;
                while (x < width && on[(y * width) + x])
                {
                    x++;
                }

                for (int k = start; k < x; k++)
                {
                    h[(y * width) + k] = x - start;
                }
            }
        }

        for (int x = 0; x < width; x++)
        {
            int y = 0;
            while (y < height)
            {
                if (!on[(y * width) + x])
                {
                    y++;
                    continue;
                }

                int start = y;
                while (y < height && on[(y * width) + x])
                {
                    y++;
                }

                for (int k = start; k < y; k++)
                {
                    v[(k * width) + x] = y - start;
                }
            }
        }

        List<double> widths = [];
        for (int i = 0; i < on.Length; i++)
        {
            if (on[i])
            {
                widths.Add(Math.Min(h[i], v[i]));
            }
        }

        if (widths.Count == 0)
        {
            return (0, 0);
        }

        widths.Sort();
        double median = widths[widths.Count / 2];
        double mean = widths.Average();
        double sd = Math.Sqrt(widths.Sum(w => (w - mean) * (w - mean)) / widths.Count);
        return (median, mean > 0 ? sd / mean : 0);
    }

    private static List<List<int>> GroupLines(List<ContentFeatures> features, bool[] glyphLike)
    {
        int n = features.Count;
        int[] parent = new int[n];
        for (int i = 0; i < n; i++)
        {
            parent[i] = i;
        }

        int Find(int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }

            return i;
        }

        // Sweep in x order; only nearby blobs can join, so compare each blob with those starting within reach.
        int[] byX = [.. Enumerable.Range(0, n).Where(i => glyphLike[i]).OrderBy(i => features[i].Bounds.X).ThenBy(i => i)];
        for (int p = 0; p < byX.Length; p++)
        {
            Box a = features[byX[p]].Bounds;
            for (int q = p + 1; q < byX.Length; q++)
            {
                Box b = features[byX[q]].Bounds;
                double reach = LineGapFactor * Math.Max(a.Height, b.Height);
                if (b.X - a.Right > MaxGlyphSide * 2)
                {
                    break;   // sorted by x: nothing further can be within reach of a
                }

                int gap = Math.Max(b.X - a.Right, a.X - b.Right);
                if (gap > reach)
                {
                    continue;
                }

                int overlap = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y);
                bool within = (b.Y >= a.Y && b.Bottom <= a.Bottom) || (a.Y >= b.Y && a.Bottom <= b.Bottom);
                if (within || overlap >= 0.5 * Math.Min(a.Height, b.Height))
                {
                    int ra = Find(byX[p]), rb = Find(byX[q]);
                    if (ra != rb)
                    {
                        parent[Math.Max(ra, rb)] = Math.Min(ra, rb);
                    }
                }
            }
        }

        // A mark left alone (no other glyph shares its rows) that sits on a glyph of a line as its diacritic joins that line;
        // a word's letters, an eyebrow's above a title, keep their own line, and the letters of a vertical column (each alone
        // on its row, T212) never join one another.
        // A solid dot is no glyph-like blob once taller than five pixels (its stroke is its own width: the i of 40 px text), so
        // the marks tried also take in the blobs left out of grouping; the diacritic test alone admits them. A mark one pixel
        // high is tried too: sub-pixel (ClearType) text draws a small i's dot as an orange and a blue pixel side by side.
        Dictionary<int, int> sizes = byX.GroupBy(Find).ToDictionary(g => g.Key, g => g.Count());
        int maxSide = byX.Length == 0 ? 0 : byX.Max(i => Math.Max(features[i].Bounds.Width, features[i].Bounds.Height));
        int[] loose = [.. Enumerable.Range(0, n).Where(i => !glyphLike[i] && Math.Max(features[i].Bounds.Width, features[i].Bounds.Height) <= maxSide / 2)];
        int[] lefts = [.. byX.Select(i => features[i].Bounds.X)];
        List<int> joined = [];
        foreach (int m in byX.Where(i => sizes[Find(i)] == 1).Concat(loose).ToArray())
        {
            Box mark = features[m].Bounds;
            double centre = mark.X + (mark.Width / 2.0);
            int from = LowerBound(lefts, (int)Math.Floor(centre) - maxSide), to = LowerBound(lefts, (int)Math.Ceiling(centre) + 1);   // glyphs whose columns can hold the centre
            int? glyph = byX[from..to].Where(g => g != m && sizes[Find(g)] > 1 && Diacritic(mark, features[g].Bounds)).OrderBy(g => features[g].Bounds.Height).ThenBy(g => g).Cast<int?>().LastOrDefault();
            if (glyph is int g)
            {
                parent[Find(m)] = Find(g);
                if (!glyphLike[m])
                {
                    joined.Add(m);
                }
            }
        }

        Dictionary<int, List<int>> groups = [];
        foreach (int i in byX.Concat(joined))
        {
            int root = Find(i);
            if (!groups.TryGetValue(root, out List<int>? list))
            {
                list = [];
                groups.Add(root, list);
            }

            list.Add(i);
        }

        return [.. groups.OrderBy(g => g.Key).Select(g => g.Value.OrderBy(i => features[i].Bounds.X).ThenBy(i => i).ToList())];
    }

    // The first index of the ascending `values` at or above `value`.
    private static int LowerBound(int[] values, int value)
    {
        int lo = 0, hi = values.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            (lo, hi) = values[mid] < value ? (mid + 1, hi) : (lo, mid);
        }

        return lo;
    }

    // Groups on one baseline and of one x-height (within RowJoinFactor x-heights of each other) are one line: a wide word space
    // (a monospaced face, 0.6 em) exceeds the glyph reach of GroupLines, which is sized for proportional text. Groups merge
    // left to right; the result keeps x order.
    private sealed record Row(List<int> Members, int Left, int Right, int Top, int Bottom, int Baseline, double X);

    private static List<List<int>> JoinRows(List<List<int>> groups, List<ContentFeatures> features)
    {
        Row Of(List<int> g)
        {
            int baseline = g.GroupBy(i => features[i].Bounds.Bottom).OrderByDescending(b => b.Count()).ThenByDescending(b => b.Key).First().Key;
            int tallest = g.Max(i => features[i].Bounds.Height);
            double[] heights = [.. g.Where(i => features[i].Bounds.Bottom >= baseline - (0.25 * tallest)).Select(i => (double)features[i].Bounds.Height)
                .Where(h => h <= 0.8 * tallest && h >= 3).Order()];
            return new Row(g, g.Min(i => features[i].Bounds.X), g.Max(i => features[i].Bounds.Right), g.Min(i => features[i].Bounds.Y),
                g.Max(i => features[i].Bounds.Bottom), baseline, heights.Length > 0 ? heights[heights.Length / 2] : tallest);
        }

        List<Row> rows = [.. groups.Select(Of).OrderBy(r => r.Left).ThenBy(r => r.Members[0])];
        bool[] taken = new bool[rows.Count];
        List<List<int>> joined = [];
        for (int a = 0; a < rows.Count; a++)
        {
            if (taken[a])
            {
                continue;
            }

            Row row = rows[a];
            for (bool grew = true; grew;)
            {
                grew = false;
                for (int b = a + 1; b < rows.Count && rows[b].Left <= row.Right + (RowJoinFactor * Math.Max(row.X, rows[b].X)); b++)
                {
                    Row next = rows[b];
                    double x = Math.Max(row.X, next.X);
                    if (!taken[b] && next.Left >= row.Right && next.Left - row.Right <= RowJoinFactor * x && Math.Abs(row.Baseline - next.Baseline) <= Math.Max(1, 0.1 * x)
                        && Math.Min(row.X, next.X) >= 0.8 * x && next.Top < row.Bottom && next.Bottom > row.Top)
                    {
                        taken[b] = true;
                        row = Of([.. row.Members.Concat(next.Members).OrderBy(i => features[i].Bounds.X).ThenBy(i => i)]);
                        grew = true;
                        break;
                    }
                }
            }

            joined.Add(row.Members);
        }

        return joined;
    }

    // A diacritic or tittle (the dot of an i or a j, an accent, a cedilla): a small mark, at most 0.4 of the glyph's height
    // and about its width (≤ 1.5× + 2 px: a dot over a stem, an accent over its vowel; a letter of an eyebrow word is wider
    // than a heading's stem), directly above or below it (half its width over the glyph's columns, its centre within them)
    // across a gap of at most 0.3 of that height or 2 px (small text sets an i's dot 1–2 px over a 7 px stem). It shares
    // no rows with the x-height letters beside it, so the row overlap above never joins it to its line; only a mark left
    // alone by that grouping is tested.
    private static bool Diacritic(Box mark, Box glyph)
    {
        int columns = Math.Min(mark.Right, glyph.Right) - Math.Max(mark.X, glyph.X);
        int gap = Math.Max(glyph.Y - mark.Bottom, mark.Y - glyph.Bottom);
        double centre = mark.X + (mark.Width / 2.0);
        return mark.Height <= 0.4 * glyph.Height && mark.Width <= (1.5 * glyph.Width) + 2 && columns >= 0.5 * mark.Width && centre >= glyph.X && centre <= glyph.Right
            && gap >= 0 && gap <= Math.Max(2, 0.3 * glyph.Height);
    }


    // A control drawn beside its label (a checkbox, radio, toggle or badge) passes the glyph test (a ring looks like an
    // "o"), and its label is within reach, so line grouping takes it as the first or last letter. It is told apart by
    // being boxy (width ÷ height 0.75–2.2: a checkbox or radio about 1, a toggle 1.9, a badge 2; a bold capitalised word
    // whose letters touch, "Full", is wider and stays text; T101), clearly taller than the line's other glyphs (≥ 1.2× their
    // median height) and
    // set apart by a label gap (≥ 4 CSS px and ≥ twice the line's median gap between glyphs). Such blobs leave the line,
    // each as a group of its own, which a single boxy blob never passes as text: it stays icon-like content. What
    // remains is the control's label, recorded in <paramref name="labelLines"/> so a one-blob word still counts as text.
    private List<List<int>> DetachControls(List<List<int>> lines, List<ContentFeatures> features, HashSet<List<int>> labelLines)
    {
        bool Control(int candidate, IReadOnlyList<int> rest, int gap, double taller = 1.2)
        {
            Box c = features[candidate].Bounds;
            double aspect = c.Width / (double)c.Height;
            double[] heights = [.. rest.Select(b => (double)features[b].Bounds.Height).Order()];
            double[] gaps = [.. rest.Zip(rest.Skip(1), (a, b) => (double)(features[b].Bounds.X - features[a].Bounds.Right)).Order()];
            double medianGap = gaps.Length == 0 ? 0 : gaps[gaps.Length / 2];
            return aspect is >= 0.75 and <= 2.2 && c.Height >= taller * heights[heights.Length / 2] && gap >= Math.Max(4 * _scale, 2 * medianGap);
        }

        // The gap beside a blob runs to the furthest right edge before it and the nearest left edge after it, not to its
        // neighbours in x order: an i's dot starts left of the stem's end, and measured from it a "p" right after "shi" sat
        // 4 px apart, a label's gap, and was taken for a control.
        int RightOf(IEnumerable<int> blobs) => blobs.Max(b => features[b].Bounds.Right);
        int LeftOf(IEnumerable<int> blobs) => blobs.Min(b => features[b].Bounds.X);

        // A control between two labels (a row of buttons: an outlined button's caption, an icon-only button, a link-style
        // caption) reaches both: a tall control bridges wide gaps. A boxy blob inside the line, at least 1.5× the other
        // glyphs' height (stricter than at the ends: an inline icon in a sentence is barely taller) with a label gap on both
        // sides, splits the line where it stands (T093).
        List<List<int>> segments = [];
        HashSet<List<int>> labels = [];   // the parts a control split: labels, by reference
        foreach (List<int> line in lines)
        {
            List<int> left = [.. line];
            bool split = false;
            for (int i = 1; i < left.Count - 1; i++)
            {
                List<int> others = [.. left.Where((_, k) => k != i)];
                int gap = Math.Min(features[left[i]].Bounds.X - RightOf(left.Take(i)), LeftOf(left.Skip(i + 1)) - features[left[i]].Bounds.Right);
                if (Control(left[i], others, gap, taller: 1.5))
                {
                    List<int> before = [.. left.Take(i)];
                    segments.Add(before);
                    labels.Add(before);
                    segments.Add([left[i]]);
                    left = [.. left.Skip(i + 1)];
                    i = 0;
                    split = true;
                }
            }

            segments.Add(left);
            if (split)
            {
                labels.Add(left);
            }
        }

        List<List<int>> result = [];
        foreach (List<int> line in segments)
        {
            List<int> rest = [.. line];
            while (rest.Count >= 2 && Control(rest[0], rest.Skip(1).ToList(), LeftOf(rest.Skip(1)) - features[rest[0]].Bounds.Right))
            {
                result.Add([rest[0]]);
                rest.RemoveAt(0);
            }

            while (rest.Count >= 2 && Control(rest[^1], rest.Take(rest.Count - 1).ToList(), features[rest[^1]].Bounds.X - RightOf(rest.Take(rest.Count - 1))))
            {
                result.Add([rest[^1]]);
                rest.RemoveAt(rest.Count - 1);
            }

            if (rest.Count < line.Count || labels.Contains(line))
            {
                labelLines.Add(rest);   // what a control was detached from is its label
            }

            result.Add(rest);
        }

        return result;
    }

    // A label a control was detached from may be one word whose letters touch (sub-pixel fringes join them into one blob),
    // which alone would not pass as text: it is text when at least 1.8× wider than tall, 6 px or taller, with fairly even
    // strokes (0.7, looser than a free-standing line: anti-aliased fringes of a short bold word vary its run widths).
    private static bool IsLabelWord(List<int> line, List<(List<int> Members, ContentFeatures Features, int Dominant)> blobs)
    {
        if (line.Count != 1)
        {
            return false;
        }

        ContentFeatures f = blobs[line[0]].Features;
        return f.Bounds.Height >= 6 && f.Bounds.Width >= 1.8 * f.Bounds.Height && f.StrokeVariation <= 0.7;
    }

    // Two or three glyphs side by side may be icons rather than letters (a toolbar's magnifier and plus): every one about
    // square (width ÷ height 0.75–1.33), all the same height (within 10 %) and set well apart (each gap at least 0.6 of
    // that height). Letters differ in height (ascenders against x-height) and sit closer; such a row is not a word (T094).
    private static bool IsIconRow(List<int> line, List<(List<int> Members, ContentFeatures Features, int Dominant)> blobs)
    {
        if (line.Count > 3)
        {
            return false;
        }

        Box[] boxes = [.. line.Select(b => blobs[b].Features.Bounds).OrderBy(b => b.X)];
        double height = boxes.Max(b => b.Height);
        return boxes.All(b => b.Width / (double)b.Height is >= 0.75 and <= 1.33 && b.Height >= 0.9 * height)
            && boxes.Zip(boxes.Skip(1), (a, b) => b.X - a.Right).All(gap => gap >= 0.6 * height);
    }

    // A lone blob is text when it is a wide, tall word shape with fairly even strokes: 0.65 admits a word whose letters
    // touch through anti-aliased fringes (a select's value, "Germany", measures 0.60; T089).
    private static bool IsText(List<int> line, List<(List<int> Members, ContentFeatures Features, int Dominant)> blobs)
    {
        if (line.Count >= 2)
        {
            return !IsIconRow(line, blobs) && line.Any(b => blobs[b].Features.Bounds.Height >= 6);
        }

        ContentFeatures f = blobs[line[0]].Features;
        return f.Bounds.Height >= 8 && f.Bounds.Width >= 3 * f.Bounds.Height && (f.StrokeVariation <= 0.65 || IsChainedWord(f));
    }

    /// <summary>
    /// A word whose letters touch only through their sub-pixel (ClearType) fringes: one blob, but its ink falls apart into
    /// glyphs at the columns without ink. A word has at least four of them, letter-sized (none wider than 1.2× the blob's
    /// height, their median at most 0.8× it). Ink is measured against the blob's commonest colour, which in fringed text can be
    /// a fringe, so the glyphs may cover only half the word's width ("Delivered": twelve runs over 33 of its 59 columns).
    /// Its strokes vary more than a single glyph run's would (a D's bowl beside an l's stem), which is why the even-stroke
    /// test missed it. A row of icons touching through their halos has square glyphs (median about 1× the height).
    /// </summary>
    private static bool IsChainedWord(ContentFeatures f)
    {
        if (f.InkColumns is not { Count: >= 4 } glyphs)
        {
            return false;
        }

        int[] widths = [.. glyphs.Order()];
        double h = f.Bounds.Height;
        return widths[^1] <= 1.2 * h && widths[widths.Length / 2] <= 0.8 * h;
    }

    /// <summary>
    /// Columns of vertical text (T212): glyph-like blobs in no text line that stack top to bottom. Each one overlaps the one above
    /// horizontally by at least half the narrower, with widths within 2× and a vertical gap at most 0.6 × the wider. A column is text
    /// when it holds four or more blobs, is at least three times taller than wide, and its glyphs share a left or right edge
    /// (within 2 px or 20 % of the median width): rotated glyphs stand on one baseline.
    /// </summary>
    private static List<List<int>> VerticalColumns(List<ContentFeatures> features, bool[] glyphLike, int[] lineOfBlob)
    {
        int[] free = [.. Enumerable.Range(0, features.Count).Where(i => glyphLike[i] && lineOfBlob[i] < 0).OrderBy(i => features[i].Bounds.Y).ThenBy(i => i)];
        bool[] used = new bool[features.Count];
        List<List<int>> columns = [];
        foreach (int start in free)
        {
            if (used[start])
            {
                continue;
            }

            List<int> column = [start];
            Box last = features[start].Bounds;
            foreach (int next in free)
            {
                Box b = features[next].Bounds;
                if (used[next] || next == start || b.Y < last.Bottom)
                {
                    continue;
                }

                int overlap = Math.Min(last.Right, b.Right) - Math.Max(last.X, b.X);
                int wide = Math.Max(last.Width, b.Width), narrow = Math.Max(1, Math.Min(last.Width, b.Width));
                if (overlap >= 0.5 * narrow && wide <= 2 * narrow && b.Y - last.Bottom <= 0.6 * wide)
                {
                    column.Add(next);
                    last = b;
                }
                else if (b.Y - last.Bottom > 0.6 * wide)
                {
                    break;   // sorted by y: the column has ended
                }
            }

            Box[] boxes = [.. column.Select(i => features[i].Bounds)];
            double median = boxes.Select(x => (double)x.Width).Order().ElementAt(boxes.Length / 2);
            Box all = boxes.Skip(1).Aggregate(boxes[0], (acc, x) => acc.Union(x));
            double tolerance = Math.Max(2, 0.2 * median);
            bool edge = boxes.Max(x => x.X) - boxes.Min(x => x.X) <= tolerance || boxes.Max(x => x.Right) - boxes.Min(x => x.Right) <= tolerance;
            if (column.Count >= 4 && all.Height >= 3 * all.Width && edge)
            {
                foreach (int i in column)
                {
                    used[i] = true;
                }

                columns.Add(column);
            }
        }

        return columns;
    }

    /// <summary>
    /// A single blob that is a struck-through word (T213; a crossed-out price): at least 8 px tall and twice as wide as tall, and
    /// crossed by a band at most two rows thick (and at most 15 % of its height) in its middle 30–70 %, in which its ink covers
    /// at least 85 % of its width, and at least 1.8 times as much as the rows on either side. A line-through joins a word's letters
    /// into one blob that is shorter than the
    /// 3 : 1 a touching word otherwise needs. No glyph has a stroke that full, and no icon has one so thin.
    /// </summary>
    private static bool IsStruckWord(List<int> line, List<(List<int> Members, ContentFeatures Features, int Dominant)> blobs, IReadOnlyList<Region> regions, bool[] counter)
    {
        if (line.Count != 1)
        {
            return false;
        }

        Box b = blobs[line[0]].Features.Bounds;
        if (b.Height < 8 || b.Width < 2 * b.Height)
        {
            return false;
        }

        int[] ink = new int[b.Height];
        foreach (int m in blobs[line[0]].Members.Where(m => !counter[m]))
        {
            foreach (PixelRun run in regions[m].Runs)
            {
                ink[run.Y - b.Y] += run.Length;
            }
        }

        int thickest = Math.Max(2, (int)(0.15 * b.Height));
        for (int y = (int)(0.3 * b.Height); y <= (int)(0.7 * b.Height); y++)
        {
            if (ink[y] < 0.85 * b.Width)
            {
                continue;
            }

            int end = y;
            while (end + 1 < b.Height && ink[end + 1] >= 0.85 * b.Width)
            {
                end++;
            }

            int start = y;
            while (start > 0 && ink[start - 1] >= 0.85 * b.Width)
            {
                start--;
            }

            // A line-through is far fuller than the letter rows on either side; a full middle row of small bold letters merged
            // into one blob has full neighbours too.
            int neighbours = Math.Max(start > 0 ? ink[start - 1] : 0, end + 1 < b.Height ? ink[end + 1] : 0);
            return end - start + 1 <= thickest && ink[start..(end + 1)].Min() >= 1.8 * neighbours;
        }

        return false;
    }

    // The line's x-height from its ink columns (FU-5), as the text-line stage measures it: per column, the top and bottom of its
    // ink (the line's member regions, counters excepted); the commonest bottom is the baseline and the commonest top, the
    // lower one on a tie, the top of the lowercase bodies. Touching letters, which primitive detection reports as one glyph
    // blob as tall as the word's ascenders, do not inflate it as the median blob height did. Null with fewer than three ink
    // columns.
    private static double? ColumnXHeight(List<int> line, List<(List<int> Members, ContentFeatures Features, int Dominant)> blobs, Box bounds, RegionMap map, bool[] counter)
    {
        HashSet<int> ink = [.. line.SelectMany(b => blobs[b].Members).Where(i => !counter[i])];
        Dictionary<int, int> tops = [], bottoms = [];
        int columns = 0;
        for (int x = bounds.X; x < bounds.Right; x++)
        {
            int top = -1, bottom = -1;
            for (int y = bounds.Y; y < bounds.Bottom; y++)
            {
                if (ink.Contains(map.RegionIndexAt(x, y)))
                {
                    top = top < 0 ? y : top;
                    bottom = y;
                }
            }

            if (top >= 0)
            {
                columns++;
                tops[top] = tops.GetValueOrDefault(top) + 1;
                bottoms[bottom] = bottoms.GetValueOrDefault(bottom) + 1;
            }
        }

        if (columns < 3)
        {
            return null;
        }

        int baseline = bottoms.OrderByDescending(b => b.Value).ThenByDescending(b => b.Key).First().Key;
        int xTop = tops.OrderByDescending(t => t.Value).ThenByDescending(t => t.Key).First().Key;

        // Capitals, ascenders and digits can outnumber the lowercase bodies ("Bold 700": only the o shows the x-height), so
        // the commonest top is then the cap height. A clearly lower top level (more than 15 % of the cap height lower) holding
        // at least 15 % of the columns, and at least 40 % of the cap height above the baseline (not a period or a hyphen), is
        // the x-height; all-capitals text has none and keeps its cap height.
        int cap = baseline - xTop + 1, margin = Math.Max(1, (int)Math.Round(0.15 * cap));
        int[] lower = [.. tops.Where(t => t.Key >= xTop + margin && baseline - t.Key + 1 >= 0.4 * cap)
            .GroupBy(t => t.Key).Select(g => g.Key)];
        if (lower.Length > 0 && xTop <= tops.Keys.Min() + 1)   // only when the commonest top is the line's highest: the caps'
        {
            int band = lower.OrderByDescending(t => tops.Where(o => Math.Abs(o.Key - t) <= 1).Sum(o => o.Value)).ThenByDescending(t => t).First();
            int share = tops.Where(o => Math.Abs(o.Key - band) <= 1).Sum(o => o.Value);
            if (share >= 0.15 * columns)
            {
                xTop = tops.Where(o => Math.Abs(o.Key - band) <= 1).OrderByDescending(o => o.Value).ThenByDescending(o => o.Key).First().Key;
            }
        }

        return xTop <= baseline ? baseline - xTop + 1 : null;   // the rows the lowercase bodies span, as the text-line stage measures them
    }

    private static TextLine BuildLine(
        int rank, List<int> line, List<(List<int> Members, ContentFeatures Features, int Dominant)> blobs, IReadOnlyList<Region> regions,
        RegionMap map, bool[] counter, PixelMatrix matrix)
    {
        Box bounds = line.Skip(1).Aggregate(blobs[line[0]].Features.Bounds, (acc, b) => acc.Union(blobs[b].Features.Bounds));
        int baseline = line.GroupBy(b => blobs[b].Features.Bounds.Bottom)
            .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First().Key;
        int tallest = line.Max(b => blobs[b].Features.Bounds.Height);
        // The x-height from the short glyphs on the baseline: a mark wholly above it (a tittle, an accent, an apostrophe)
        // is not a letter body.
        double[] shortHeights = [.. line.Where(b => blobs[b].Features.Bounds.Bottom >= baseline - (0.25 * tallest))
            .Select(b => (double)blobs[b].Features.Bounds.Height).Where(h => h <= 0.8 * tallest && h >= 3).Order()];
        // The ink columns' x-height corrects the blob median downwards, where touching letters inflate it (FU-5); a column
        // figure above the blob median means the line holds pieces that are no letters (a pill's arcs grouped with its words),
        // and the median stands.
        double blobXHeight = shortHeights.Length > 0 ? shortHeights[shortHeights.Length / 2] : tallest;
        double xHeight = ColumnXHeight(line, blobs, bounds, map, counter) is double columnX && columnX <= blobXHeight ? columnX : blobXHeight;
        if (bounds.Height >= 3 * bounds.Width && line.Count >= 4)   // a vertical column (T212): the x band runs across, in the widths
        {
            int widest = line.Max(b => blobs[b].Features.Bounds.Width);
            double[] shortWidths = [.. line.Select(b => (double)blobs[b].Features.Bounds.Width).Where(w => w <= 0.85 * widest && w >= 3).Order()];
            xHeight = shortWidths.Length > 0 ? shortWidths[shortWidths.Length / 2] : widest;
        }
        double[] strokes = [.. line.Select(b => blobs[b].Features.StrokeWidth).Order()];

        // Ink colour: the line's extreme colour against its background, else the solid ink's own colour, else the
        // pixel-weighted mean of each blob's dominant member.
        Color color = ContrastInk(bounds, matrix) ?? SolidInk(line, blobs, regions, map, matrix) ?? MeanInk(line, blobs, regions);
        List<ElementId> members = [.. line.SelectMany(b => blobs[b].Members).Order().Select(i => regions[i].Id)];
        return new TextLine(rank, bounds, line, members, baseline, xHeight, strokes[strokes.Length / 2], color);
    }

    /// <summary>The share of a line's solid glyph pixels that must hold one exact colour for it to be the line's ink.</summary>
    public const double SolidInkShare = 0.2;

    /// <summary>The share of the line's largest contrast to its background a pixel must reach to count as ink.</summary>
    public const double InkContrastShare = 0.8;

    // The ink as the extreme of the line's anti-aliasing: every partly covered pixel blends the background towards the ink,
    // channel by channel under subpixel (ClearType) rendering too, so the fully covered pixels are those farthest from the
    // background. The background is the commonest colour of the ring just outside the line; the ink is the commonest exact
    // colour among the pixels within InkContrastShare of the farthest. Thin subpixel text breaks into fringe columns and
    // background gaps larger than any of its ink regions, so its largest member read white or orange; null when the line
    // barely stands out (fewer than three such pixels, or a contrast under 24 RGB levels).
    private static Color? ContrastInk(Box bounds, PixelMatrix matrix)
    {
        Dictionary<int, int> ring = [];
        void Ring(int x, int y)
        {
            if ((uint)x < (uint)matrix.Width && (uint)y < (uint)matrix.Height)
            {
                Rgba p = matrix[x, y];
                int key = (p.R << 16) | (p.G << 8) | p.B;
                ring[key] = ring.GetValueOrDefault(key) + 1;
            }
        }

        for (int x = bounds.X - 1; x <= bounds.Right; x++)
        {
            Ring(x, bounds.Y - 1);
            Ring(x, bounds.Bottom);
        }

        for (int y = bounds.Y; y < bounds.Bottom; y++)
        {
            Ring(bounds.X - 1, y);
            Ring(bounds.Right, y);
        }

        if (ring.Count == 0)
        {
            return null;
        }

        int bg = ring.OrderByDescending(c => c.Value).ThenBy(c => c.Key).First().Key;
        int br = bg >> 16, bgG = (bg >> 8) & 0xFF, bb = bg & 0xFF;
        static int Distance(Rgba p, int r, int g, int b) => ((p.R - r) * (p.R - r)) + ((p.G - g) * (p.G - g)) + ((p.B - b) * (p.B - b));

        int farthest = 0;
        for (int y = bounds.Y; y < bounds.Bottom; y++)
        {
            ReadOnlySpan<Rgba> row = matrix.GetRow(y);
            for (int x = bounds.X; x < bounds.Right; x++)
            {
                farthest = Math.Max(farthest, Distance(row[x], br, bgG, bb));
            }
        }

        if (farthest < 24 * 24)
        {
            return null;
        }

        double threshold = InkContrastShare * InkContrastShare * farthest;
        Dictionary<int, int> counts = [];
        for (int y = bounds.Y; y < bounds.Bottom; y++)
        {
            ReadOnlySpan<Rgba> row = matrix.GetRow(y);
            for (int x = bounds.X; x < bounds.Right; x++)
            {
                Rgba p = row[x];
                if (Distance(p, br, bgG, bb) >= threshold)
                {
                    int key = (p.R << 16) | (p.G << 8) | p.B;
                    counts[key] = counts.GetValueOrDefault(key) + 1;
                }
            }
        }

        (int ink, int n) = counts.OrderByDescending(c => c.Value).ThenBy(c => c.Key).Select(c => (c.Key, c.Value)).First();
        return n >= 3 ? new Color((byte)(ink >> 16), (byte)(ink >> 8), (byte)ink) : null;
    }

    // The commonest exact colour of the line's solid glyph pixels (each blob's dominant member, its anti-aliased edge pixels
    // excluded), when it holds at least SolidInkShare of them: fully covered pixels are the ink itself, while a mean takes in
    // the partly covered ones and comes out a level or two towards the background. Null for text without a dominant colour
    // (a gradient, a texture).
    private static Color? SolidInk(List<int> line, List<(List<int> Members, ContentFeatures Features, int Dominant)> blobs, IReadOnlyList<Region> regions,
        RegionMap map, PixelMatrix matrix)
    {
        Dictionary<int, int> counts = [];
        int total = 0;
        foreach (int b in line)
        {
            int dominant = blobs[b].Dominant;
            Box box = regions[dominant].Bounds;
            for (int y = box.Y; y < box.Bottom; y++)
            {
                ReadOnlySpan<Rgba> row = matrix.GetRow(y);
                for (int x = box.X; x < box.Right; x++)
                {
                    if (map.RegionIndexAt(x, y) != dominant || map.IsEdgePixel(x, y))
                    {
                        continue;
                    }

                    Rgba p = row[x];
                    int key = (p.R << 16) | (p.G << 8) | p.B;
                    counts[key] = counts.GetValueOrDefault(key) + 1;
                    total++;
                }
            }
        }

        if (total == 0)
        {
            return null;
        }

        (int ink, int n) = counts.OrderByDescending(c => c.Value).ThenBy(c => c.Key).Select(c => (c.Key, c.Value)).First();
        return n >= SolidInkShare * total ? new Color((byte)(ink >> 16), (byte)(ink >> 8), (byte)ink) : null;
    }

    private static Color MeanInk(List<int> line, List<(List<int> Members, ContentFeatures Features, int Dominant)> blobs, IReadOnlyList<Region> regions)
    {
        long r = 0, g = 0, bl = 0, count = 0;
        foreach (int b in line)
        {
            Region d = regions[blobs[b].Dominant];
            r += (long)d.MeanColor.R * d.PixelCount;
            g += (long)d.MeanColor.G * d.PixelCount;
            bl += (long)d.MeanColor.B * d.PixelCount;
            count += d.PixelCount;
        }

        return new((byte)(((2 * r) + count) / (2 * count)), (byte)(((2 * g) + count) / (2 * count)), (byte)(((2 * bl) + count) / (2 * count)));
    }
}
