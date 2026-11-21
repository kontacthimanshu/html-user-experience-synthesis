using System.Collections.Concurrent;
using Cssimg.Core.Pixels;
using Uxc.Cli;
using Uxc.Core.Geometry;
using Uxc.Golden.Tests.Harness;
using Uxc.Ingestion;
using Uxc.Semantic.Model;
using Uxc.Testing;

namespace Uxc.Golden.Tests;

// US9 acceptance (tasks.md T155; spec US9 scenarios 1–6 and the edge cases "OCR cannot confidently identify text" and
// "exact font unavailable"): the real `uxc generate` on the goldens typography and mixed-media-card (T154), read back from the
// published output only (contracts/cli.md §9). Boxes match at IoU ≥ 0.7 (T047).
//
// Written first, per the tasks.md conventions: font matching, media sub-classification and icon substitution arrive with
// T157–T161, so these fail until then. They carry the trait Story=US9; run the rest with --filter "Story!=US9".
[Trait("Story", "US9")]
public sealed class US9_TextMediaTests
{
    private static readonly UserStory Us9 = UserStory.Parse("US9");

    private static readonly string Typography = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "typography");

    private static readonly string MixedMedia = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "mixed-media-card");

    // The families uxc ships (vendor/fonts): a substitution must name one of them.
    private static readonly string[] Vendored = ["Inter", "Roboto", "JetBrains Mono", "Source Serif 4"];

    private sealed record Compilation(int Exit, string Stdout, string Stderr, string Out, GoldenExpectation Expectation)
    {
        public CompiledRun Run { get; } = CompiledRun.Load(Out);

        public override string ToString() => $"exit {Exit}; stderr: {Stderr.Trim()}";
    }

    private static readonly ConcurrentDictionary<string, Lazy<Task<Compilation>>> Compiled = new(StringComparer.Ordinal);

    private static readonly Lazy<string> RunRoot = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "uxc-us9-e2e");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        return root;
    });

    private static async Task<Compilation> Compile(string golden, params string[] options)
    {
        string key = golden + "|" + string.Join(' ', options);
        Compilation c = await Compiled.GetOrAdd(key, _ => new(async () =>
        {
            string output = Path.Combine(RunRoot.Value, Path.GetFileName(golden) + "-" + Guid.NewGuid().ToString("N"));
            StringWriter stdout = new(), stderr = new();
            int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Path.Combine(golden, "mockup.png"), "--out", output, .. options], stdout, stderr);
            return new Compilation(exit, stdout.ToString(), stderr.ToString(), output, GoldenExpectation.Load(golden));
        })).Value;
        Assert.True(c.Exit is 0 or 1, c.ToString());
        return c;
    }

    private static ExpectedControl Expected(Compilation c, string id) => c.Expectation.Controls.Single(x => x.Id == id);

    private static SemanticControl Control(Compilation c, string id, bool typed = true)
    {
        ItemMatch m = ExpectationMatcher.MatchControls(c.Expectation, c.Run.Output.Controls, Us9).Matches.Single(x => x.ExpectedId == id);
        Assert.True(m.Actual is not null, $"{id} ({m.ExpectedType} at {m.ExpectedBox}) was not produced as any control");
        if (typed)
        {
            Assert.True(m.TypeCorrect, $"{id}: expected {m.ExpectedType}, got {m.Actual!.Type} (IoU {m.IoU:0.##})");
        }

        return c.Run.ControlOf[m.Actual!];
    }

    // The styles of a control's text lines.
    private static TextStyle[] Styles(Compilation c, SemanticControl control) =>
        [.. c.Run.Output.Model.TextContent.Where(t => t.SemanticId == control.Id).Select(t => t.Style)];

    // ---- Scenarios 1–2: text is recognised on its own, and never changes the source geometry --------------------------------

    [Theory]
    [InlineData("h1")]
    [InlineData("h2")]
    [InlineData("label-email")]
    [InlineData("body")]
    [InlineData("spaced")]
    public async Task Headings_labels_and_body_text_carry_their_recognised_text(string id)
    {
        Compilation c = await Compile(Typography);
        SemanticControl control = Control(c, id, typed: false);
        string expected = Expected(c, id).Text!;

        Assert.True(control.TextRecognized, $"{id}: text not recognised");
        Assert.Equal(Normalise(expected), Normalise(control.Text ?? string.Empty));
    }

    private static string Normalise(string text) => string.Join(' ', text.Split((char[])[' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public async Task Text_recognition_runs_apart_from_geometry_and_never_moves_an_element()
    {
        // The same mock-up with and without OCR: the VOM — every element's id and box — is identical.
        Compilation read = await Compile(Typography), unread = await Compile(Typography, "--ocr", "none");
        Dictionary<string, Box> boxes = read.Run.Output.Vom.Elements.ToDictionary(e => e.Id.ToString(), e => e.Bounds);

        Assert.Equal(boxes.Count, unread.Run.Output.Vom.Elements.Count);
        Assert.All(unread.Run.Output.Vom.Elements, e => Assert.Equal(boxes[e.Id.ToString()], e.Bounds));

        // And every control's geometry is its VOM element's, recognised text or not (FR-089).
        Assert.All(read.Run.Output.Model.Controls.Where(x => x.SourceGeometry is not null), x => Assert.Equal(boxes[x.VomId.ToString()], x.SourceGeometry!.Value));
    }

    // ---- Scenario 3 and the edge case "exact font unavailable": the nearest fallback, recorded ------------------------------

    [Theory]
    [InlineData("h1", 700)]
    [InlineData("h2", 600)]
    [InlineData("body", 400)]
    [InlineData("weight-400", 400)]
    [InlineData("weight-600", 600)]
    [InlineData("weight-700", 700)]
    public async Task Text_set_in_a_vendored_face_is_matched_to_it_with_its_weight(string id, int weight)
    {
        Compilation c = await Compile(Typography);
        TextStyle style = Assert.Single(Styles(c, Control(c, id, typed: false)).DistinctBy(s => (s.FontFamily, s.FontWeight)));

        Assert.Equal("Inter", style.FontFamily);
        Assert.Equal(weight, style.FontWeight);
    }

    [Fact]
    public async Task Letter_spacing_and_size_are_measured()
    {
        Compilation c = await Compile(Typography);
        TextStyle spaced = Styles(c, Control(c, "spaced", typed: false)).Single();
        TextStyle h1 = Styles(c, Control(c, "h1", typed: false)).Single();

        Assert.InRange(spaced.LetterSpacing ?? 0, 2, 4);   // 3 px
        Assert.InRange(h1.FontSize ?? 0, 38, 42);          // 40 px
    }

    [Fact]
    public async Task An_unavailable_face_is_substituted_by_the_nearest_vendored_one_and_the_substitution_is_reported()
    {
        Compilation c = await Compile(Typography);
        TextStyle typed = Assert.Single(Styles(c, Control(c, "typed", typed: false)));

        Assert.Contains(typed.FontFamily, Vendored);
        Assert.Equal("JetBrains Mono", typed.FontFamily);   // the vendored monospaced face is the nearest to Courier New
        Assert.Matches("(?i)font substitution", c.Stdout);
        Assert.Contains("JetBrains Mono", c.Stdout, StringComparison.Ordinal);
    }

    // ---- Scenario 4: media are told apart ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("photo")]
    [InlineData("avatar")]
    [InlineData("icon")]
    public async Task A_photograph_an_avatar_and_an_icon_are_classified_as_such(string id)
    {
        Compilation c = await Compile(MixedMedia);
        _ = Control(c, id);
    }

    // ---- Scenarios 5–6: an icon may be substituted; what cannot be reconstructed keeps its pixels ---------------------------

    [Fact]
    public async Task A_reproducible_icon_is_substituted_by_a_bootstrap_icon()
    {
        Compilation c = await Compile(MixedMedia);
        SemanticControl icon = Control(c, "icon");
        string id = icon.Id.ToString();

        Assert.Matches(@"<i [^>]*class=""[^""]*\bbi bi-heart\b", c.Run.Html);
        Assert.DoesNotContain(c.Run.Output.SourceMap, s => s.SemanticId == icon.Id && s.Node.EndsWith("/img[1]", StringComparison.Ordinal));
        Assert.False(File.Exists(Path.Combine(c.Out, "assets", "regions", id.Replace(':', '-') + ".png")), $"{id} was kept as a raster crop");
    }

    [Theory]
    [InlineData("photo")]
    [InlineData("avatar")]
    public async Task An_image_that_cannot_be_reconstructed_keeps_its_exact_pixels(string id)
    {
        Compilation c = await Compile(MixedMedia);
        SemanticControl media = Control(c, id);
        string crop = Path.Combine(c.Out, "assets", "regions", media.Id.ToString().Replace(':', '-') + ".png");
        Assert.True(File.Exists(crop), $"{id} has no raster crop");

        PixelMatrix source = new ImageIngestor().Ingest(Path.Combine(MixedMedia, "mockup.png")).Matrix, pixels = new ImageIngestor().Ingest(crop).Matrix;
        Box box = c.Run.Output.Vom.Elements.Single(e => e.Id == media.VomId).Bounds;
        Assert.Equal((box.Width, box.Height), (pixels.Width, pixels.Height));
        int same = 0;
        for (int y = 0; y < box.Height; y++)
        {
            for (int x = 0; x < box.Width; x++)
            {
                same += pixels[x, y].Packed == source[box.X + x, box.Y + y].Packed ? 1 : 0;
            }
        }

        Assert.Equal(box.Area, same);   // the crop is the source, pixel for pixel
    }

    // ---- Edge case: OCR cannot confidently identify the text --------------------------------------------------------------------

    [Fact]
    public async Task Unreadable_text_is_preserved_visually_and_reported()
    {
        // With OCR off every line is unreadable: each is kept as exact pixels on its element, and the report says so.
        Compilation c = await Compile(Typography, "--ocr", "none");

        Assert.All(c.Run.Output.Model.Controls.Where(x => x.Type is ControlType.Heading or ControlType.Paragraph or ControlType.Label), x => Assert.False(x.TextRecognized));
        Assert.All(c.Run.Output.Model.TextContent, t => Assert.True(File.Exists(Path.Combine(c.Out, "assets", "regions", $"{t.SemanticId.ToString().Replace(':', '-')}-{t.VomId.ToString().Replace(':', '-')}.png")),
            $"{t.VomId} of {t.SemanticId} is not preserved as pixels"));
        Assert.Contains("text not recognised", c.Stdout + c.Stderr, StringComparison.Ordinal);
    }

    // ---- The goldens as a whole -------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("typography")]
    [InlineData("mixed-media-card")]
    public async Task Every_us9_item_matches_by_type_and_box(string golden)
    {
        Compilation c = await Compile(golden == "typography" ? Typography : MixedMedia);
        MatchReport m = ExpectationMatcher.MatchControls(c.Expectation, c.Run.Output.Controls, Us9);

        Assert.Empty(m.Misses.Select(x => $"{x.ExpectedId} ({x.ExpectedType})"));
        Assert.Empty(m.WrongType.Select(x => $"{x.ExpectedId}: expected {x.ExpectedType}, got {x.Actual!.Type}"));
    }
}
