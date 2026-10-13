using System.Collections.Concurrent;
using System.Text.Json;
using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Ingestion;
using Uxc.Primitives;
using Uxc.Testing;
using Uxc.Text.Lines;
using Uxc.Vom;

namespace Uxc.Text.Tests.Lines;

// Text geometry on the typography golden (tasks.md T156; T154 golden; spec US9): Inter at known sizes and weights, so line
// grouping, x-height and cap height (Inter: x-height 0.546 em, cap height 0.727 em) and the stroke evidence of weight can be
// checked against what the page was set in. Lines are found by their measured ink boxes in expected.json (IoU ≥ 0.7).
public sealed class TypographyLineTests
{
    private const double InterXHeight = 0.546, InterCapHeight = 0.727;

    private static readonly string Golden = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "typography");

    private static readonly Lazy<TextLayout> Layout = new(() =>
    {
        PixelMatrix matrix = new ImageIngestor().Ingest(Path.Combine(Golden, "mockup.png")).Matrix;
        PrimitiveDetection detection = new PrimitiveDetector(new SegmentationConfig()).Detect(matrix, new RegionLedger());
        Uxc.Vom.Vom vom = new VomBuilder().Build(detection, 1);
        return new TextLineDetector().Detect(vom, detection, matrix);
    });

    private static readonly Lazy<Dictionary<string, Box>> Boxes = new(() =>
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Golden, "expected.json")));
        return doc.RootElement.GetProperty("controls").EnumerateArray().ToDictionary(
            c => c.GetProperty("id").GetString()!,
            c =>
            {
                JsonElement b = c.TryGetProperty("valueBox", out JsonElement v) ? v : c.GetProperty("box");
                return new Box(b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32());
            });
    });

    // The text lines inside the expected ink box of item `id`.
    private static TextLineGeometry[] LinesOf(string id)
    {
        Box box = Boxes.Value[id];
        return [.. Layout.Value.Lines.Where(l => box.Contains(l.Bounds) || l.Bounds.IoU(box) >= 0.7).OrderBy(l => l.Bounds.Y).ThenBy(l => l.Bounds.X)];
    }

    private static TextLineGeometry LineOf(string id)
    {
        TextLineGeometry[] lines = LinesOf(id);
        Assert.True(lines.Length == 1, $"{id}: {lines.Length} lines in {Boxes.Value[id]}: {string.Join("; ", lines.Select(l => l.Bounds))}");
        return lines[0];
    }

    // ---- Line grouping ----------------------------------------------------------------------------------------------------------

    // Red until US9 (T158): bold "Bold 700" measures its x-height as its cap height (13 px), so the word-gap threshold
    // swallows its space and it reads as one word.
    [Fact]
    [Trait("Story", "US9")]
    public void Three_words_far_apart_on_one_row_are_three_lines_not_one()
    {
        // "Regular 400", "Semibold 600" and "Bold 700" share a baseline but are 200 px apart: each is its own line.
        TextLineGeometry[] row = [LineOf("weight-400"), LineOf("weight-600"), LineOf("weight-700")];

        Assert.Equal(3, row.Select(l => l.ElementId).Distinct().Count());
        Assert.All(row, l => Assert.Equal(2, l.Words.Count));
    }

    [Fact]
    public void Two_lines_of_body_text_are_two_lines_one_line_pitch_apart()
    {
        TextLineGeometry[] body = LinesOf("body");

        Assert.Equal(2, body.Length);
        Assert.InRange(body[1].Baseline - body[0].Baseline, 25, 27);   // a 26 px line height
    }

    // Red until US9 (T158): 3 px of letter spacing exceeds the word-gap threshold, so the line splits into six words.
    [Fact]
    [Trait("Story", "US9")]
    public void Letter_spaced_capitals_stay_three_words_on_one_line()
    {
        // 3 px of letter spacing must not split the words into letters, nor merge them into one.
        TextLineGeometry spaced = LineOf("spaced");

        Assert.Equal(3, spaced.Words.Count);
        Assert.True(spaced.WordSpacing > spaced.Words.SelectMany(w => w.Glyphs).Zip(spaced.Words.SelectMany(w => w.Glyphs).Skip(1),
            (a, b) => (double)(b.Bounds.X - a.Bounds.Right)).Where(g => g >= 0).DefaultIfEmpty(0).Average(), "word gaps must exceed letter gaps");
    }

    // ---- Ink colour ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Every_line_s_ink_is_the_exact_colour_it_was_set_in()
    {
        // A lossless mock-up set in #212529: the fully covered pixels are the ink itself, so its exact colour comes back, not
        // a mean a level lighter from the partly covered ones (#22252A).
        string[] ids = ["h1", "h2", "h3", "label-email", "email", "weight-400", "weight-600", "weight-700", "spaced", "typed"];
        Assert.All(ids, id => Assert.Equal("#212529", LineOf(id).Color.ToHex()));
        Assert.All(LinesOf("body"), l => Assert.Equal("#212529", l.Color.ToHex()));
    }

    // ---- x-height and cap height ------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("h1", 40)]
    [InlineData("h2", 28)]
    [InlineData("h3", 20)]
    [InlineData("weight-400", 18)]
    [InlineData("email", 16)]
    public void X_height_and_cap_height_match_inter_at_its_size(string id, double size)
    {
        TextLineGeometry line = LineOf(id);
        double tolerance = Math.Max(1, 0.04 * size);

        Assert.True(Math.Abs(line.XHeight - (InterXHeight * size)) <= tolerance, $"{id}: x-height {line.XHeight}, Inter at {size}px has {InterXHeight * size:0.0}");
        Assert.True(Math.Abs(line.CapHeight - (InterCapHeight * size)) <= tolerance, $"{id}: cap height {line.CapHeight}, Inter at {size}px has {InterCapHeight * size:0.0}");
    }

    [Fact]
    public void Capitals_only_text_reports_its_cap_height_as_x_height()
    {
        TextLineGeometry spaced = LineOf("spaced");

        Assert.Equal(spaced.CapHeight, spaced.XHeight);
        Assert.True(Math.Abs(spaced.CapHeight - (InterCapHeight * 14)) <= 1, $"cap height {spaced.CapHeight}");
    }

    // ---- Weight estimation -------------------------------------------------------------------------------------------------------

    // Red until US9 (T158): stroke widths are whole pixels, so 400 and 600 at 18 px both measure 0.200 of the x-height.
    [Fact]
    [Trait("Story", "US9")]
    public void Stroke_weight_relative_to_size_rises_with_the_font_weight()
    {
        // The same face and size at 400, 600 and 700: the stroke evidence orders them.
        double Relative(string id) => LineOf(id).StrokeWidth / LineOf(id).XHeight;
        double regular = Relative("weight-400"), semibold = Relative("weight-600"), bold = Relative("weight-700");

        Assert.True(regular < semibold && semibold < bold, $"400 {regular:0.000}, 600 {semibold:0.000}, 700 {bold:0.000}");
    }
}
