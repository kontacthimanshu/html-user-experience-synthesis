using System.Collections.Concurrent;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uxc.Cli;
using Uxc.Core.Geometry;
using Uxc.Golden.Tests.Harness;
using Uxc.Semantic.Model;
using Uxc.Testing;

namespace Uxc.Golden.Tests;

// US1 text recognition (tasks.md T062; research R-009; contracts/cli.md §1 --ocr and §8 exit 5). On the login golden:
//  - with the default --ocr tesseract, the heading, labels and button caption are real HTML text matching expected.json
//    EXACTLY on every CI platform. The OCR version guard (T013/T067) pins one Tesseract engine version everywhere, so a
//    divergence is a failure naming the platform and both engine versions; the comparison is never loosened;
//  - with --ocr none, the report warns "text not recognised" and the raster-fallback ratio includes the text area;
//  - a missing traineddata file with the default engine exits 5 and names tools/fetch-tessdata.ps1.
//
// Written first (tasks.md conventions): Story=US1, failing until T078 implements `uxc generate` (and T067 the recogniser).
// The raster-fallback ratio is read from the compile command's --json data as `rasterFallbackAreaRatio` (data-model §11).
[Trait("Story", "US1")]
public sealed partial class US1_TextTests
{
    private static readonly string Golden = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic");

    private static readonly string Mockup = Path.Combine(Golden, "mockup.png");

    private sealed record Run(int Exit, string Stdout, string Stderr, string Output);

    private static readonly Lazy<string> RunRoot = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "uxc-us1-text");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        Directory.CreateDirectory(root);
        return root;
    });

    private static readonly ConcurrentDictionary<string, Lazy<Task<Run>>> Runs = new(StringComparer.Ordinal);

    private static Task<Run> Compile(string name, params string[] options) => Runs.GetOrAdd(name, n => new(async () =>
    {
        string output = Path.Combine(RunRoot.Value, n);
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Mockup, "--out", output, "--json", .. options], stdout, stderr);
        return new Run(exit, stdout.ToString(), stderr.ToString(), output);
    })).Value;

    private static void AssertCompiled(Run r) => Assert.True(r.Exit is 0 or 1, $"exit {r.Exit}: {r.Stderr.Trim()}");

    // The heading, both labels and the button caption: the US1 texts of the golden.
    private static readonly string[] TextIds = ["heading", "label-email", "label-password", "submit"];

    public static TheoryData<string> Texts() => [.. TextIds];

    // Where a divergence came from, for the failure message.
    private static string Environment(Run r)
    {
        string runner = "unknown";
        string manifest = Path.Combine(r.Output, "artifacts", "run-manifest.json");
        if (File.Exists(manifest))
        {
            using JsonDocument m = JsonDocument.Parse(File.ReadAllText(manifest));
            runner = m.RootElement.GetProperty("payload").GetProperty("versions").GetProperty("ocr").GetString() ?? "unknown";
        }

        using JsonDocument pin = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "tools", "tessdata-version.json")));
        string pinned = pin.RootElement.TryGetProperty("engineVersion", out JsonElement v) && v.GetString() is { Length: > 0 } s ? s : "(not yet pinned)";
        return $"platform {RenderSnapshot.CurrentPlatform ?? RuntimeInformation.RuntimeIdentifier}, OCR engine on this runner {runner}, pinned engineVersion {pinned}";
    }

    // ---- Default OCR: exact real text ------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Texts))]
    public async Task With_default_ocr_the_text_is_recognised_exactly(string id)
    {
        Run r = await Compile("tesseract");
        AssertCompiled(r);
        CompiledRun run = CompiledRun.Load(r.Output);
        GoldenExpectation e = GoldenExpectation.Load(Golden);
        ExpectedControl expected = e.Controls.Single(c => c.Id == id);
        Box box = expected.Extra.TryGetValue("textBox", out JsonElement t) ? JsonSerializer.Deserialize<Box>(t.GetRawText()) : expected.Box;

        // The control that carries this text: the text region itself, or the button whose caption it is.
        SemanticControl? control = run.Output.Model.Controls
            .Select(c => (c, b: run.Output.Vom.Elements.FirstOrDefault(v => v.Id == c.VomId)?.Bounds))
            .Where(x => x.b is Box b && b.IoU(expected.Box) >= ExpectationMatcher.MinIoU)
            .Select(x => x.c).FirstOrDefault();

        Assert.True(control is not null, $"{id}: no semantic control at {expected.Box}");
        Assert.True(control!.TextRecognized, $"{id}: text was not recognised ({Environment(r)})");
        Assert.True(control.Text == expected.Text, $"{id}: recognised \"{control.Text}\", expected exactly \"{expected.Text}\" ({Environment(r)})");
        Assert.True(box.Width > 0);
    }

    [GeneratedRegex(@">(?<text>[^<>]+)<")]
    private static partial Regex TextNode();

    [Fact]
    public async Task With_default_ocr_the_texts_are_html_text_not_images()
    {
        Run r = await Compile("tesseract");
        AssertCompiled(r);
        string html = File.ReadAllText(Path.Combine(r.Output, "index.html"));
        HashSet<string> textNodes = [.. TextNode().Matches(html).Select(m => WebUtility.HtmlDecode(m.Groups["text"].Value).Trim()).Where(s => s.Length > 0)];
        GoldenExpectation e = GoldenExpectation.Load(Golden);

        foreach (ExpectedControl c in e.Controls.Where(c => TextIds.Contains(c.Id)))
        {
            Assert.True(textNodes.Contains(c.Text!), $"\"{c.Text}\" is not a text node of index.html ({Environment(r)})");
        }

        Assert.Matches(@"<button\b[^>]*>\s*Sign in\s*</button>", html);   // the caption is the button's own text
    }

    // ---- --ocr none -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task With_ocr_none_the_report_warns_and_the_raster_fallback_ratio_includes_the_text()
    {
        Run none = await Compile("none", "--ocr", "none"), tesseract = await Compile("tesseract");
        AssertCompiled(none);
        AssertCompiled(tesseract);
        using JsonDocument noneJson = JsonDocument.Parse(none.Stdout), tesseractJson = JsonDocument.Parse(tesseract.Stdout);

        Assert.Contains(noneJson.RootElement.GetProperty("warnings").EnumerateArray(), w => w.GetString()!.Contains("text not recognised", StringComparison.Ordinal));
        Assert.DoesNotContain(tesseractJson.RootElement.GetProperty("warnings").EnumerateArray(), w => w.GetString()!.Contains("text not recognised", StringComparison.Ordinal));

        double withoutOcr = noneJson.RootElement.GetProperty("data").GetProperty("rasterFallbackAreaRatio").GetDouble();
        double withOcr = tesseractJson.RootElement.GetProperty("data").GetProperty("rasterFallbackAreaRatio").GetDouble();

        // The unrecognised text area now counts: at least the ink of the heading, labels and caption, on top of the rest.
        GoldenExpectation e = GoldenExpectation.Load(Golden);
        double textArea = e.Controls.Where(c => TextIds.Contains(c.Id))
            .Select(c => c.Extra.TryGetValue("textBox", out JsonElement t) ? JsonSerializer.Deserialize<Box>(t.GetRawText()) : c.Box)
            .Sum(b => (double)b.Area) / (1280.0 * 800.0);
        Assert.True(withoutOcr >= withOcr + (textArea * 0.99), $"raster fallback {withoutOcr:0.#####} without OCR vs {withOcr:0.#####} with; the text ink alone is {textArea:0.#####} of the page");
    }

    [Fact]
    public async Task With_ocr_none_no_text_is_claimed_as_recognised()
    {
        Run r = await Compile("none", "--ocr", "none");
        AssertCompiled(r);

        Assert.DoesNotContain(CompiledRun.Load(r.Output).Output.Model.Controls, c => c.TextRecognized);
    }

    // ---- Missing traineddata ------------------------------------------------------------------------------------

    [Fact]
    public async Task A_missing_traineddata_with_the_default_engine_exits_5_naming_the_fetch_script()
    {
        string config = Path.Combine(RunRoot.Value, "missing-traineddata.json");
        File.WriteAllText(config, MissingTraineddataConfig(Path.Combine(RunRoot.Value, "nowhere", "eng.traineddata")));

        Run r = await Compile("missing-traineddata", "--config", config);

        Assert.True(r.Exit == 5, $"exit {r.Exit}: {r.Stderr.Trim()}");
        Assert.Contains("tools/fetch-tessdata.ps1", r.Stderr, StringComparison.Ordinal);
        using JsonDocument doc = JsonDocument.Parse(r.Stdout);
        Assert.Equal(5, doc.RootElement.GetProperty("exitCode").GetInt32());
    }

    /// <summary>A valid configuration whose only change is a traineddata path that does not exist.</summary>
    internal static string MissingTraineddataConfig(string traineddata) => $$"""
        { "schema": "uxc/config@1", "ocr": { "engine": "tesseract", "traineddata": {{JsonSerializer.Serialize(traineddata)}} } }
        """;
}

// Guards the setup of US1_TextTests independently of `uxc generate`: the missing-traineddata configuration is itself valid,
// so when compile exists its exit 5 can only come from the missing file, never from a refused configuration (exit 4).
public sealed class US1_TextSetupTests
{
    [Fact]
    public void The_missing_traineddata_configuration_is_a_valid_configuration()
    {
        string path = Path.Combine(Path.GetTempPath(), "nowhere-" + Guid.NewGuid().ToString("N"), "eng.traineddata");

        Uxc.Core.Configuration.UxcConfig config = Uxc.Core.Configuration.UxcConfigLoader.Parse(US1_TextTests.MissingTraineddataConfig(path), "test.json");

        Assert.Equal(("tesseract", path), (config.Ocr.Engine, config.Ocr.Traineddata));
        Assert.False(File.Exists(path));
    }
}
