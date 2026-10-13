using System.Collections.Concurrent;
using System.Globalization;
using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Ingestion;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Testing;
using Uxc.Testing.Builders;
using Uxc.Text.Lines;
using Uxc.Vom;

namespace Uxc.Text.Tests.Lines;

/// <summary>
/// <see cref="TextLineDetector"/> (tasks.md T066) on real browser-rendered text: the synthetic goldens are Arial at
/// known CSS sizes and colours, so their metrics are checkable against the font (x-height 0.519 em, cap height
/// 0.716 em), and the curated mock-up is a real export with sub-pixel rendering.
/// </summary>
public sealed class TextLineDetectorTests
{
    private const string Login = "synthetic/login-basic/mockup.png";
    private const string Desktop = "synthetic/desktop-mixed/mockup.png";
    private const string Projectmock = "curated/projectmock/mockup.png";

    private static readonly ConcurrentDictionary<string, Detected> Cache = new();

    public static TheoryData<string, int, int, double, string> FontLines => new()
    {
        // mock-up, line origin (x, y), CSS font size, text
        { Login, 471, 265, 28, "Sign in (h1, bold)" },
        { Login, 471, 327, 14, "Email (label)" },
        { Login, 484, 359, 16, "name@example.com (placeholder)" },
        { Login, 616, 522, 16, "Sign in (button)" },
        { Desktop, 40, 23, 22, "Acme Studio (brand)" },
        { Desktop, 74, 137, 20, "Profile (h2)" },
        { Desktop, 73, 197, 14, "First name (label)" },
        { Desktop, 971, 485, 14, "caption" },
        { Desktop, 704, 608, 15, "Save changes (button)" },
    };

    [Theory]
    [MemberData(nameof(FontLines))]
    public void X_height_and_cap_height_match_the_font_within_a_pixel(string mockup, int x, int y, double fontSize, string text)
    {
        TextLineGeometry line = Line(mockup, x, y);

        Assert.True(Math.Abs(line.XHeight - (0.519 * fontSize)) <= 1, $"{text}: x-height {line.XHeight}, Arial at {fontSize}px has {0.519 * fontSize:0.0}");
        Assert.True(Math.Abs(line.CapHeight - (0.716 * fontSize)) <= 1, $"{text}: cap height {line.CapHeight}, Arial at {fontSize}px has {0.716 * fontSize:0.0}");
    }

    [Theory]
    [InlineData(Login, 471, 327, "Email")]
    [InlineData(Login, 471, 409, "Password")]
    [InlineData(Desktop, 74, 137, "Profile")]
    [InlineData(Desktop, 73, 197, "First name")]
    public void The_baseline_is_the_bottom_of_text_without_descenders(string mockup, int x, int y, string text)
    {
        TextLineGeometry line = Line(mockup, x, y);

        Assert.True(line.Baseline == line.Bounds.Bottom, $"{text}: baseline {line.Baseline}, ink ends at {line.Bounds.Bottom}");
    }

    [Theory]
    [InlineData(Login, 471, 265, "Sign in")]
    [InlineData(Projectmock, 10, 10, "Create Project")]
    [InlineData(Projectmock, 29, 794, "rg-air-workload-centralindia")]
    public void Descenders_hang_below_the_baseline(string mockup, int x, int y, string text)
    {
        TextLineGeometry line = Line(mockup, x, y);

        Assert.True(line.Baseline < line.Bounds.Bottom, $"{text}: baseline {line.Baseline}, ink ends at {line.Bounds.Bottom}");
        Assert.True(line.Bounds.Bottom - line.Baseline <= 0.5 * line.XHeight, $"{text}: descent {line.Bounds.Bottom - line.Baseline} for x-height {line.XHeight}");
    }

    [Fact]
    public void All_capitals_text_has_no_separate_x_height()
    {
        TextLineGeometry usd = Line(Projectmock, 29, 419);

        Assert.Equal(usd.CapHeight, usd.XHeight);
    }

    [Fact]
    public void Bold_text_has_heavier_strokes_relative_to_its_size_than_regular_text()
    {
        // The curated mock-up's bold labels and regular help text share an x-height. (At 14–16 px, 600 and 400 weights
        // differ by under a pixel of stroke, below what whole-pixel runs resolve.)
        TextLineGeometry bold = Line(Projectmock, 11, 178), regular = Line(Projectmock, 10, 695);

        Assert.True(bold.StrokeWidth / bold.XHeight > regular.StrokeWidth / regular.XHeight,
            $"bold {bold.StrokeWidth}/{bold.XHeight}, regular {regular.StrokeWidth}/{regular.XHeight}");
    }

    [Theory]
    [InlineData(Login, 471, 265, "#212529")]
    [InlineData(Login, 484, 359, "#6C757D")]
    [InlineData(Login, 616, 522, "#FFFFFF")]
    [InlineData(Desktop, 40, 23, "#0D6EFD")]
    [InlineData(Desktop, 971, 485, "#6C757D")]
    [InlineData(Desktop, 596, 608, "#495057")]
    [InlineData(Desktop, 704, 608, "#FFFFFF")]
    public void The_colour_is_the_solid_ink_not_the_sub_pixel_fringes(string mockup, int x, int y, string css)
    {
        TextLineGeometry line = Line(mockup, x, y);
        Color expected = Hex(css);

        Assert.True(DeltaE.Ciede2000(line.Color, expected) <= 2, $"ink {line.Color}, CSS {css} (ΔE00 {DeltaE.Ciede2000(line.Color, expected):0.0})");
    }

    [Theory]
    [InlineData(Login, 471, 265, "Sign in")]
    [InlineData(Login, 471, 327, "Email")]
    [InlineData(Login, 616, 522, "Sign in")]
    [InlineData(Desktop, 40, 23, "Acme Studio")]
    [InlineData(Desktop, 73, 197, "First name")]
    [InlineData(Desktop, 461, 197, "Last name")]
    [InlineData(Desktop, 971, 137, "Cover photo")]
    [InlineData(Desktop, 704, 608, "Save changes")]
    [InlineData(Desktop, 995, 608, "Replace photo")]
    [InlineData(Projectmock, 10, 10, "Create Project")]
    [InlineData(Projectmock, 11, 60, "Name")]
    [InlineData(Projectmock, 11, 178, "Business purpose")]
    [InlineData(Projectmock, 563, 483, "Default regions")]
    [InlineData(Projectmock, 32, 537, "Development")]
    [InlineData(Projectmock, 10, 695, "Select one or more deployment environments.")]
    [InlineData(Projectmock, 11, 741, "Resource group")]
    [InlineData(Projectmock, 29, 794, "rg-air-workload-centralindia")]
    [InlineData(Projectmock, 874, 874, "Create and Select")]
    public void Glyphs_group_into_the_words_of_the_text(string mockup, int x, int y, string text)
    {
        TextLineGeometry line = Line(mockup, x, y);

        Assert.True(line.Words.Count == text.Split(' ').Length, $"\"{text}\": {line.Words.Count} words at {Describe(line)}");
        Assert.All(line.Words, w => Assert.All(w.Glyphs, g => Assert.True(w.Bounds.Contains(g.Bounds))));
        Assert.True(line.Words.Count == 1 ? line.WordSpacing == 0 : line.WordSpacing > 0);
    }

    [Fact]
    public void Small_grey_text_loses_at_most_one_word_space_to_sub_pixel_fringes()
    {
        // 14px #6C757D on white: fringes close the narrowest word gaps to letter-gap size. Recognised text supplies the
        // words; the geometric split is evidence for spacing.
        TextLineGeometry caption = Line(Desktop, 971, 485);

        Assert.InRange(caption.Words.Count, 7, 8);
    }

    [Fact]
    public void Advances_run_from_glyph_to_glyph_within_a_word()
    {
        TextLineGeometry line = Line(Projectmock, 10, 695);

        Assert.All(line.Words, w =>
        {
            for (int i = 0; i + 1 < w.Glyphs.Count; i++)
            {
                Assert.Equal(w.Glyphs[i + 1].Bounds.X - w.Glyphs[i].Bounds.X, w.Glyphs[i].Advance);
            }

            Assert.Equal(w.Glyphs[^1].Bounds.Width, w.Glyphs[^1].Advance);
        });
    }

    [Theory]
    [InlineData(Login, 616, 522, TextAlignment.Center)]
    [InlineData(Desktop, 596, 608, TextAlignment.Center)]
    [InlineData(Projectmock, 874, 874, TextAlignment.Center)]
    [InlineData(Login, 471, 327, TextAlignment.Start)]
    [InlineData(Desktop, 461, 197, TextAlignment.Start)]
    [InlineData(Projectmock, 563, 483, TextAlignment.Start)]
    public void Alignment_is_read_from_the_margins_in_the_container(string mockup, int x, int y, TextAlignment expected)
    {
        Assert.Equal(expected, Line(mockup, x, y).Alignment);
    }

    [Theory]
    [InlineData("left", TextAlignment.Start)]
    [InlineData("centre", TextAlignment.Center)]
    [InlineData("right", TextAlignment.End)]
    public void A_word_placed_in_a_card_reports_where_it_was_placed(string placement, TextAlignment expected)
    {
        // The login label "Password", cut out with its page background and pasted into a card of that background.
        PixelMatrix login = Load(Login).Matrix;
        Box crop = new(469, 405, 70, 18);
        Rgba page = login[crop.X, crop.Y];
        int left = placement switch { "left" => 32, "centre" => (400 - crop.Width) / 2, _ => 400 - 32 - crop.Width };
        MatrixBuilder builder = new MatrixBuilder(440, 120, MatrixBuilder.White).Border(19, 19, 402, 82, MatrixBuilder.Hex("#CED4DA")).Fill(20, 20, 400, 80, page);
        for (int y = 0; y < crop.Height; y++)
        {
            for (int x = 0; x < crop.Width; x++)
            {
                builder.Pixel(20 + left + x, 50 + y, login[crop.X + x, crop.Y + y]);
            }
        }

        Detected detected = Run(builder.Build(), 1);
        TextLineGeometry line = Assert.Single(detected.Layout.Lines);

        Assert.Equal(expected, line.Alignment);
    }

    [Fact]
    public void At_2x_the_metrics_double_and_the_words_are_the_same()
    {
        PixelMatrix login = Load(Login).Matrix;
        Box crop = new(440, 240, 400, 330);
        PixelMatrix one = new MatrixBuilder(crop.Width, crop.Height, MatrixBuilder.White).Paint((x, y) => login[crop.X + x, crop.Y + y]).Build();
        PixelMatrix two = new MatrixBuilder(crop.Width * 2, crop.Height * 2, MatrixBuilder.White).Paint((x, y) => login[crop.X + (x / 2), crop.Y + (y / 2)]).Build();

        Detected at1 = Run(one, 1), at2 = Run(two, 2);
        // Not the email placeholder: pixel doubling splits the input's ring, and the primitive stage groups its 76 px
        // left side into the placeholder's line.
        foreach ((int x, int y) in new[] { (471, 265), (471, 327), (471, 409), (616, 522) })
        {
            TextLineGeometry a = Find(at1, x - crop.X, y - crop.Y), b = Find(at2, 2 * (x - crop.X), 2 * (y - crop.Y));
            Assert.Equal(2 * a.Baseline, b.Baseline);
            Assert.InRange(b.XHeight, (2 * a.XHeight) - 1, (2 * a.XHeight) + 1);
            Assert.InRange(b.CapHeight, (2 * a.CapHeight) - 1, (2 * a.CapHeight) + 1);
            Assert.Equal(a.Words.Count, b.Words.Count);
            Assert.Equal(a.Alignment, b.Alignment);
            Assert.True(DeltaE.Ciede2000(a.Color, b.Color) <= 1, $"{a.Color} at 1×, {b.Color} at 2×");
        }
    }

    [Theory]
    [InlineData(Login)]
    [InlineData(Desktop)]
    [InlineData(Projectmock)]
    public void Text_geometry_is_read_only_evidence_and_never_alters_the_boxes(string mockup)
    {
        // FR-094: one line per text region, with the element's bounds; the VOM is untouched.
        Detected detected = Load(mockup);
        VomElement[] before = [.. detected.Vom.Elements];

        TextLayout layout = new TextLineDetector().Detect(detected.Vom, detected.Detection, detected.Matrix);

        Assert.Equal(before, detected.Vom.Elements);
        VomElement[] text = [.. detected.Vom.Elements.Where(e => e.PrimitiveType == PrimitiveType.TextRegion)];
        Assert.Equal(text.Select(e => e.Id), layout.Lines.Select(l => l.ElementId));
        Assert.All(text, e =>
        {
            TextLineGeometry line = layout[e.Id];
            Assert.Equal(e.Bounds, line.Bounds);
            Assert.True(line.Mask.Bounds.Contains(e.Bounds), $"{e.Id}: mask {line.Mask.Bounds} does not cover {e.Bounds}");
            Assert.Equal(line.Mask.Bounds.Y, e.Bounds.Y);
            Assert.Equal(line.Mask.Bounds.Height, e.Bounds.Height);
            Assert.All(line.Words, w => Assert.True(e.Bounds.Contains(w.Bounds), $"{e.Id}: word {w.Bounds} outside {e.Bounds}"));
        });
    }

    [Fact]
    public void Detection_is_deterministic()
    {
        string Dump(Detected d) => string.Join("\n", d.Layout.Lines.Select(Describe));

        Assert.Equal(Dump(Load(Projectmock)), Dump(Run(Load(Projectmock).Matrix, 1)));
    }

    [Fact]
    public void A_matrix_of_another_size_is_refused()
    {
        Detected login = Load(Login);
        PixelMatrix other = new MatrixBuilder(10, 10, MatrixBuilder.White).Build();

        Assert.Throws<ArgumentException>(() => new TextLineDetector().Detect(login.Vom, login.Detection, other));
    }

    private sealed record Detected(PixelMatrix Matrix, PrimitiveDetection Detection, Uxc.Vom.Vom Vom, TextLayout Layout);

    private static Detected Load(string mockup) =>
        Cache.GetOrAdd(mockup, m => Run(new ImageIngestor().Ingest(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", m)).Matrix, 1));

    private static Detected Run(PixelMatrix matrix, double scale)
    {
        PrimitiveDetection detection = new PrimitiveDetector(new SegmentationConfig(), scale).Detect(matrix, new RegionLedger());
        Uxc.Vom.Vom vom = new VomBuilder().Build(detection, scale);
        return new Detected(matrix, detection, vom, new TextLineDetector().Detect(vom, detection, matrix));
    }

    private static TextLineGeometry Line(string mockup, int x, int y) => Find(Load(mockup), x, y);

    // The line whose bounds start at (x, y), within 2 px.
    private static TextLineGeometry Find(Detected detected, int x, int y)
    {
        TextLineGeometry? line = detected.Layout.Lines
            .Where(l => Math.Abs(l.Bounds.X - x) <= 2 && Math.Abs(l.Bounds.Y - y) <= 2)
            .OrderBy(l => Math.Abs(l.Bounds.X - x) + Math.Abs(l.Bounds.Y - y)).FirstOrDefault();
        Assert.True(line is not null, $"no text line at ({x}, {y}); lines: {string.Join("; ", detected.Layout.Lines.Select(l => l.Bounds))}");
        return line;
    }

    private static string Describe(TextLineGeometry l) => string.Create(CultureInfo.InvariantCulture,
        $"{l.ElementId} {l.Bounds} baseline {l.Baseline} x {l.XHeight} cap {l.CapHeight} stroke {l.StrokeWidth} {l.Alignment} {l.Color} words [{string.Join(" | ", l.Words.Select(w => $"{w.Bounds}:{string.Join(",", w.Glyphs.Select(g => g.Advance))}"))}] spacing {l.WordSpacing}");

    private static Color Hex(string css)
    {
        Rgba c = MatrixBuilder.Hex(css);
        return new Color(c.R, c.G, c.B);
    }
}
