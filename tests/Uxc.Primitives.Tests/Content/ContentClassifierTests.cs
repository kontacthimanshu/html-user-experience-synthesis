using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Content;
using Uxc.Primitives.Segmentation;
using Uxc.Testing.Builders;

namespace Uxc.Primitives.Tests.Content;

// ContentClassifier portion of tasks.md T034 (written first, for T032): text-like stroke clusters, icons and a
// photo-like noise patch, from features only (no OCR).
public sealed class ContentClassifierTests
{
    private static readonly Rgba White = MatrixBuilder.White;
    private static readonly Rgba Ink = MatrixBuilder.Hex("#1B1B34");
    private static readonly Rgba Orange = MatrixBuilder.Hex("#FF6500");

    private static (RegionMap Map, ContentClassification Content) Classify(PixelMatrix m)
    {
        RegionLedger ledger = new();
        SegmentationConfig config = new();
        RegionMap map = new AntiAliasResolver(config).Resolve(m, new ToleranceSegmenter(config.DeltaE00Tolerance).Segment(m, ledger), ledger);
        IReadOnlyList<BoundaryAnalysis> boundaries = new BoundaryAnalyzer(config).Analyze(m, map);
        return (map, new ContentClassifier(config).Classify(m, map, boundaries));
    }

    // Draws block letters (2 px strokes, cap height 12, x-height 8) on a baseline: a crude but stroke-consistent "font".
    private static MatrixBuilder Word(MatrixBuilder b, int x, int baseline, string glyphs, Rgba ink)
    {
        foreach (char c in glyphs)
        {
            switch (c)
            {
                case 'l':   // ascender stem
                    b.Fill(x, baseline - 12, 2, 12, ink);
                    x += 5;
                    break;
                case 'o':   // x-height ring with a counter
                    b.Border(x, baseline - 8, 7, 8, ink, 2);
                    x += 10;
                    break;
                case 'n':
                    b.Fill(x, baseline - 8, 2, 8, ink).Fill(x, baseline - 8, 7, 2, ink).Fill(x + 5, baseline - 8, 2, 8, ink);
                    x += 10;
                    break;
                case '.':
                    b.Fill(x, baseline - 2, 2, 2, ink);
                    x += 5;
                    break;
                case 'i':   // a stem with its dot 2 px above
                    b.Fill(x, baseline - 8, 2, 8, ink).Fill(x, baseline - 12, 2, 2, ink);
                    x += 5;
                    break;
                case 'j':   // a descending stem with its dot
                    b.Fill(x, baseline - 8, 2, 11, ink).Fill(x, baseline - 12, 2, 2, ink);
                    x += 5;
                    break;
                case ' ':
                    x += 6;
                    break;
            }
        }

        return b;
    }

    [Fact]
    public void A_row_of_stroke_consistent_glyphs_is_one_text_line()
    {
        PixelMatrix m = Word(new MatrixBuilder(200, 40, White), 10, 25, "lono nol.", Ink).Build();

        (RegionMap map, ContentClassification content) = Classify(m);

        TextLine line = Assert.Single(content.Lines);
        Assert.Equal(new Box(10, 13, 68, 12), line.Bounds);
        Assert.Equal(25, line.Baseline);
        Assert.InRange(line.XHeight, 7, 9);
        Assert.InRange(line.StrokeWidth, 1.5, 2.5);
        Assert.Equal(new Uxc.Core.Colors.Color(0x1B, 0x1B, 0x34), line.Color);
        Assert.Equal(ContentKind.Text, content.Of(map.RegionAt(10, 20).Id).Kind);
        Assert.Equal(ContentKind.Text, content.Of(map.RegionAt(76, 24).Id).Kind);   // the full stop joins the line
    }

    [Fact]
    public void The_dot_of_an_i_or_a_j_joins_its_letter_and_not_the_x_height()
    {
        // The dot shares no rows with the x-height letters beside it (login-basic's "Sign in" left its i's dot behind as a
        // stray icon); it joins as a tittle, and the x-height is still read from the letter bodies.
        PixelMatrix m = Word(new MatrixBuilder(200, 40, White), 10, 25, "noin njo", Ink).Build();
        (RegionMap map, ContentClassification content) = Classify(m);

        TextLine line = Assert.Single(content.Lines);
        Assert.Equal(13, line.Bounds.Y);   // the dots' top
        Assert.InRange(line.XHeight, 7, 9);
        Assert.Equal(ContentKind.Text, content.Of(map.RegionAt(30, 14).Id).Kind);   // the i's dot
        Assert.Equal(ContentKind.Text, content.Of(map.RegionAt(61, 14).Id).Kind);   // the j's dot
        Assert.DoesNotContain(content.Blobs, b => b.Kind == ContentKind.Icon);
    }

    [Fact]
    public void A_large_solid_dot_over_its_stem_joins_the_line()
    {
        // At display sizes an i's dot is a solid 7 px square: its stroke is its own width, so it is no glyph-like blob (only
        // dots up to five pixels are exempt), yet it is the i's tittle, two pixels over its stem (the typography golden's title).
        MatrixBuilder b = new(200, 70, White);
        b.Border(10, 30, 14, 24, Ink, 4).Border(30, 30, 14, 24, Ink, 4);   // two ring letters with counters
        b.Fill(50, 30, 5, 24, Ink).Fill(49, 20, 8, 8, Ink);               // the i: its stem and, two pixels above, an 8 px dot
        b.Border(62, 30, 14, 24, Ink, 4);
        (RegionMap map, ContentClassification content) = Classify(b.Build());

        TextLine line = Assert.Single(content.Lines);
        Assert.Equal(20, line.Bounds.Y);
        Assert.Equal(ContentKind.Text, content.Of(map.RegionAt(52, 23).Id).Kind);
    }

    [Fact]
    public void A_small_word_set_over_a_heading_stays_its_own_line()
    {
        // An eyebrow above a title: small letters a few px over large ones are not their diacritics.
        MatrixBuilder b = new(200, 80, White);
        Word(b, 10, 20, "nol", Ink);
        b.Fill(10, 26, 6, 30, Ink).Fill(22, 26, 6, 30, Ink).Fill(34, 26, 24, 6, Ink).Fill(34, 26, 6, 30, Ink).Fill(52, 26, 6, 30, Ink);   // tall bold glyphs
        (_, ContentClassification content) = Classify(b.Build());

        Assert.Equal(2, content.Lines.Count);
    }

    [Fact]
    public void A_line_of_mostly_tall_glyphs_takes_its_x_height_from_its_lowercase_bodies()
    {
        // Five ascender stems (ten ink columns reaching 12 px) beside one o (seven columns reaching 8 px), as "Bold 700"'s
        // capitals and digits outnumber its o: the commonest column top is the cap height, the x-height the o's.
        PixelMatrix m = Word(new MatrixBuilder(200, 40, White), 10, 25, "lllllo", Ink).Build();
        (_, ContentClassification content) = Classify(m);

        TextLine line = Assert.Single(content.Lines);
        Assert.InRange(line.XHeight, 7, 9);
    }

    [Fact]
    public void Words_a_monospaced_space_apart_are_one_line_and_labels_set_apart_are_not()
    {
        // A monospaced word space (0.6 em of advance and its bearings: 16 px here, twice the 8 px x-height) exceeds the glyph
        // reach, sized for proportional text; words on one baseline that close are one line. 30 px apart they are not.
        MatrixBuilder b = new(400, 80, White);
        Word(b, 10, 25, "nol", Ink);
        Word(b, 48, 25, "lono", Ink);   // "nol" ends at 32: a 16 px gap
        Word(b, 10, 60, "nol", Ink);
        Word(b, 62, 60, "lono", Ink);   // a 30 px gap
        (_, ContentClassification content) = Classify(b.Build());

        Assert.Equal(3, content.Lines.Count);
        Assert.Contains(content.Lines, l => l.Bounds.Y < 30 && l.Bounds.X == 10 && l.Bounds.Right >= 80);
    }

    [Fact]
    public void A_letter_right_after_a_glyph_is_not_set_apart_by_a_mark_that_ends_earlier()
    {
        // The gap before a line's last blob runs from the furthest right edge before it: a dot above the previous letter
        // ends 6 px before the letter's own end, and measured from it a boxy "p" looked set apart, a control's label gap.
        MatrixBuilder b = new(200, 50, White);
        Word(b, 10, 25, "nono", Ink);   // the last n spans 40–47
        b.Fill(40, 13, 2, 2, Ink);      // a mark over it, ending at 42
        b.Border(48, 17, 9, 8, Ink, 2).Fill(48, 17, 2, 11, Ink);   // a "p": bowl and descender, right after the n
        (RegionMap map, ContentClassification content) = Classify(b.Build());

        TextLine line = Assert.Single(content.Lines);
        Assert.True(line.Bounds.Right >= 57, $"{line.Bounds}");
        Assert.Equal(ContentKind.Text, content.Of(map.RegionAt(48, 27).Id).Kind);
    }

    [Fact]
    public void Letter_counters_belong_to_their_glyph_and_do_not_count_as_colours()
    {
        PixelMatrix m = Word(new MatrixBuilder(100, 40, White), 10, 25, "olo", Ink).Build();

        (RegionMap map, ContentClassification content) = Classify(m);

        RegionContent counter = content.Of(map.RegionAt(13, 21).Id);   // inside the first 'o'
        Assert.Equal(ContentRole.Counter, counter.Role);
        Assert.Equal(ContentKind.Text, counter.Kind);
        Assert.Equal(1, content.Blobs[counter.BlobIndex!.Value].Features.SignificantColours);
    }

    [Fact]
    public void Two_lines_of_text_stay_separate_and_far_apart_words_do_not_join()
    {
        MatrixBuilder b = new(300, 60, White);
        Word(b, 10, 20, "lon", Ink);
        Word(b, 10, 45, "nol", Ink);
        Word(b, 200, 20, "nol", Ink);   // same baseline, 160 px away: another label
        (_, ContentClassification content) = Classify(b.Build());

        Assert.Equal(3, content.Lines.Count);
    }

    [Fact]
    public void Sub_pixel_colour_fringes_join_their_glyph_as_fringe_members()
    {
        // ClearType-style fringes: saturated 1 px columns on either side of each stem.
        MatrixBuilder b = new(80, 40, White);
        Word(b, 10, 25, "lnl", Ink);
        foreach (int x in new[] { 9, 14, 24 })
        {
            b.Fill(x, 13, 1, 12, MatrixBuilder.Hex("#4096E5"));
        }

        foreach (int x in new[] { 12, 22, 27 })
        {
            b.Fill(x, 13, 1, 12, MatrixBuilder.Hex("#DA965B"));
        }

        (RegionMap map, ContentClassification content) = Classify(b.Build());

        TextLine line = Assert.Single(content.Lines);
        RegionContent fringe = content.Of(map.RegionAt(9, 20).Id);
        Assert.Equal(ContentKind.Text, fringe.Kind);
        Assert.Equal(ContentRole.Fringe, fringe.Role);
        Assert.DoesNotContain(content.Blobs, blob => blob.Kind == ContentKind.Icon);
    }

    [Fact]
    public void An_isolated_compact_glyph_is_an_icon()
    {
        // A select chevron: a small V on its own, far from any text.
        MatrixBuilder b = new(80, 40, White);
        static double Segment(double px, double py, double ax, double ay, double bx, double by)
        {
            double t = Math.Clamp((((px - ax) * (bx - ax)) + ((py - ay) * (by - ay))) / (((bx - ax) * (bx - ax)) + ((by - ay) * (by - ay))), 0, 1);
            return Math.Sqrt(Math.Pow(px - (ax + (t * (bx - ax))), 2) + Math.Pow(py - (ay + (t * (by - ay))), 2));
        }

        b.FillShape((px, py) => Math.Min(Segment(px, py, 31, 16, 40, 24), Segment(px, py, 40, 24, 49, 16)) <= 1.3, Ink);
        (RegionMap map, ContentClassification content) = Classify(b.Build());

        Assert.Equal(ContentKind.Icon, content.Of(map.RegionAt(40, 23).Id).Kind);
        Assert.Empty(content.Lines);
    }

    [Fact]
    public void A_photo_like_noise_patch_is_an_image()
    {
        Random random = new(42);   // fixed seed: deterministic fixture
        MatrixBuilder b = new(80, 60, White);
        b.Paint((x, y) => x is >= 10 and < 50 && y is >= 10 and < 50
            ? new Rgba((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), 255)
            : White);
        (RegionMap map, ContentClassification content) = Classify(b.Build());

        ContentBlob blob = content.Blobs[content.Of(map.RegionAt(30, 30).Id).BlobIndex!.Value];
        Assert.Equal(ContentKind.Image, blob.Kind);
        Assert.True(blob.Features.SignificantColours >= 12);
    }

    [Fact]
    public void Structural_shapes_are_not_content()
    {
        PixelMatrix m = new MatrixBuilder(300, 120, White).RoundedOutline(10, 10, 280, 60, 8, 3, Orange).Build();

        (RegionMap map, ContentClassification content) = Classify(m);

        Assert.Equal(ContentKind.None, content.Of(map.RegionAt(0, 0).Id).Kind);    // page
        Assert.Equal(ContentKind.None, content.Of(map.RegionAt(11, 40).Id).Kind);  // ring
        Assert.Equal(ContentKind.None, content.Of(map.RegionAt(100, 40).Id).Kind); // interior
        Assert.Empty(content.Lines);
    }

    [Fact]
    public void Every_region_is_classified_once_in_region_order_deterministically()
    {
        PixelMatrix m = Word(new MatrixBuilder(200, 40, White), 10, 25, "lono nol.", Ink).Build();

        (RegionMap map, ContentClassification a) = Classify(m);
        (_, ContentClassification b) = Classify(m);

        Assert.Equal(map.Regions.Select(r => r.Id), a.Regions.Select(r => r.RegionId));
        Assert.Equal(a.Regions, b.Regions);
        Assert.Equal(a.Lines.Select(l => l.Bounds), b.Lines.Select(l => l.Bounds));
    }
}
