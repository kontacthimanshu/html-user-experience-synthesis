using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uxc.Cli;
using Uxc.Core.Geometry;
using Uxc.Golden.Tests.Harness;
using Uxc.Semantic.Model;
using Uxc.Testing;

namespace Uxc.Golden.Tests;

// US1 end-to-end acceptance (tasks.md T058; spec US1 Independent Test; quickstart Scenario A1). Every test drives the
// real `uxc generate` in process and reads only the published output (contracts/cli.md §9).
//
// Written first, per the tasks.md conventions: these tests FAIL until the US1 pipeline lands (T077 CompilePipeline,
// T078 the compile command); today `uxc generate` exits 6 naming T078. They carry the trait Story=US1, so the rest of
// the suite can be run green meanwhile with: dotnet test --filter "Story!=US1".
[Trait("Story", "US1")]
public sealed partial class US1_EndToEndTests
{
    private static readonly string Synthetic = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic");

    private static readonly string Projectmock = TestPaths.Curated("projectmock");

    private sealed record Compilation(int Exit, string Stdout, string Stderr, string OutDirectory)
    {
        public CompiledRun Run => CompiledRun.Load(OutDirectory);

        public override string ToString() => $"exit {Exit}; stderr: {Stderr.Trim()}";
    }

    // One compile per input, shared by all tests (the pipeline is deterministic; compiling twice proves nothing more here).
    private static readonly ConcurrentDictionary<string, Lazy<Task<Compilation>>> Compiled = new(StringComparer.Ordinal);

    private static Task<Compilation> Compile(string input) => Compiled.GetOrAdd(input, i => new(() => CompileAsync(i))).Value;

    // Runs live under one temp folder. The previous test run's outputs are cleared when this run starts, so the latest
    // run stays available for inspection without outputs piling up.
    private static readonly Lazy<string> RunRoot = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "uxc-us1-e2e");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        return root;
    });

    private static async Task<Compilation> CompileAsync(string input)
    {
        string output = Path.Combine(RunRoot.Value, Path.GetFileName(Path.GetDirectoryName(input))! + "-" + Guid.NewGuid().ToString("N"));
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", input, "--out", output, "--json"], stdout, stderr);
        return new Compilation(exit, stdout.ToString(), stderr.ToString(), output);
    }

    public static TheoryData<string> Goldens() =>
    [
        Path.Combine(Synthetic, "login-basic", "mockup.png"),
        Path.Combine(Synthetic, "desktop-mixed", "mockup.png"),
        Path.Combine(Projectmock, "source.pxr"),
    ];

    public static TheoryData<string> SyntheticGoldens() =>
    [
        Path.Combine(Synthetic, "login-basic", "mockup.png"),
        Path.Combine(Synthetic, "desktop-mixed", "mockup.png"),
    ];

    // ---- Every golden ---------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task Compiling_exits_0_or_1_never_3(string input)
    {
        Compilation c = await Compile(input);

        Assert.True(c.Exit is 0 or 1, $"{input}: {c}");
        using JsonDocument doc = JsonDocument.Parse(c.Stdout);   // --json: exactly one object
        Assert.Equal(c.Exit == 0 ? "accepted" : "notAccepted", doc.RootElement.GetProperty("status").GetString());
    }

    // contracts/cli.md §9.
    private static readonly string[] RequiredFiles =
    [
        "index.html", "styles/uxc.css",
        "artifacts/source.pxr", "artifacts/vom.json", "artifacts/spatial-graph.json", "artifacts/candidates.json",
        "artifacts/semantic-model.json", "artifacts/layout.json", "artifacts/ledger.json", "artifacts/explanations.json",
        "artifacts/design-tokens.json", "artifacts/source-map.json", "artifacts/render/page-at-source-width.png", "artifacts/render/page-at-source-width.pxr",
        "artifacts/validation-report.json", "artifacts/run-manifest.json",
    ];

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task The_output_layout_matches_the_contract(string input)
    {
        Compilation c = await Compile(input);
        Assert.True(c.Exit is 0 or 1, c.ToString());

        string[] missing = [.. RequiredFiles.Where(f => !File.Exists(Path.Combine(c.OutDirectory, f.Replace('/', Path.DirectorySeparatorChar))))];
        Assert.True(missing.Length == 0, $"missing: {string.Join(", ", missing)}");
        string copy = Path.Combine(c.OutDirectory, "input-mock-up" + Path.GetExtension(input).ToLowerInvariant());
        Assert.True(File.Exists(copy) && File.ReadAllBytes(copy).AsSpan().SequenceEqual(File.ReadAllBytes(input)), "the input is copied beside the page, byte for byte");
        Assert.NotEmpty(Directory.EnumerateFiles(Path.Combine(c.OutDirectory, "vendor", "bootstrap"), "*.css"));
        Assert.False(Directory.Exists(Path.Combine(c.OutDirectory, "diagnostics")), "diagnostics/ is written only with --diagnostics");
        Assert.False(File.Exists(Path.Combine(c.OutDirectory, "vendor", "bootstrap", "bootstrap.bundle.min.js")), "Bootstrap JS only with --interactive");
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task The_ledger_is_complete(string input)
    {
        Compilation c = await Compile(input);
        Assert.True(c.Exit is 0 or 1, c.ToString());

        Assert.True(c.Run.Output.Ledger.Complete, $"{c.Run.Output.Ledger.Counts.Recognized} region(s) without a terminal disposition");
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task The_validation_report_measures_a_similarity_against_a_threshold(string input)
    {
        Compilation c = await Compile(input);
        Assert.True(c.Exit is 0 or 1, c.ToString());
        JsonElement report = c.Run.ValidationReport;

        double similarity = report.GetProperty("visualSimilarity").GetDouble(), threshold = report.GetProperty("threshold").GetDouble();
        Assert.InRange(similarity, 0, 1);
        Assert.Equal(0.99, threshold);   // the default (contracts/cli.md §1)
        Assert.True(report.GetProperty("validated").GetBoolean());
        bool passed = report.GetProperty("passed").GetBoolean();
        Assert.Equal(passed, c.Exit == 0);   // accepted iff the report passed; otherwise exit 1 with the differences reported
        if (!passed)
        {
            Assert.True(similarity < threshold || report.GetProperty("hardGateFailures").GetArrayLength() > 0, "not accepted, yet no reason is reported");
        }
    }

    // ---- Synthetic goldens ------------------------------------------------------------------------------------------

    [GeneratedRegex(@"<input\b", RegexOptions.IgnoreCase)]
    private static partial Regex Input();

    [GeneratedRegex(@"<button\b", RegexOptions.IgnoreCase)]
    private static partial Regex Button();

    [Theory]
    [MemberData(nameof(SyntheticGoldens))]
    public async Task Semantic_inputs_and_buttons_are_generated(string input)
    {
        Compilation c = await Compile(input);
        Assert.True(c.Exit is 0 or 1, c.ToString());

        Assert.Matches(Input(), c.Run.Html);
        Assert.Matches(Button(), c.Run.Html);
    }

    [Fact]
    public async Task The_decorative_logo_is_preserved_as_a_pxr_visual_region()
    {
        string golden = Path.Combine(Synthetic, "login-basic");
        Compilation c = await Compile(Path.Combine(golden, "mockup.png"));
        Assert.True(c.Exit is 0 or 1, c.ToString());
        CompiledRun run = c.Run;
        Box logo = GoldenExpectation.Load(golden).Controls.Single(x => x.Id == "logo").Box;
        Dictionary<Uxc.Core.Ids.ElementId, Box> bounds = run.Output.Vom.Elements.ToDictionary(e => e.Id, e => e.Bounds);

        Assert.Contains("pxr-visual-region", run.Html, StringComparison.Ordinal);
        bool preserved = run.Output.Model.UnknownRegions.Any(u => u.Bounds.IoU(logo) >= ExpectationMatcher.MinIoU)
            || run.Output.Model.Controls.Any(x => x.Type == ControlType.Unknown && bounds.TryGetValue(x.VomId, out Box b) && b.IoU(logo) >= ExpectationMatcher.MinIoU);
        Assert.True(preserved, "the decorative logo is neither an unknown region nor an Unknown control in the semantic model");
        Assert.DoesNotContain(run.HardGateBoxes(), b => b.IoU(logo) > 0);
    }

    // ---- The curated projectmock (the MVP's real-world acceptance case) -----------------------------------------------

    [Fact]
    public async Task Projectmock_matches_every_us1_control_by_type_and_box()
    {
        Compilation c = await Compile(Path.Combine(Projectmock, "source.pxr"));
        Assert.True(c.Exit is 0 or 1, c.ToString());
        GoldenExpectation e = GoldenExpectation.Load(Projectmock);

        MatchReport controls = ExpectationMatcher.MatchControls(e, c.Run.Output.Controls, UserStory.Parse("US1"));

        // The heading, 6 labels, 3 text inputs, the help text and the button.
        Assert.Equal(12, controls.Matches.Count);
        Assert.Empty(controls.Misses.Select(m => $"{m.ExpectedId} ({m.ExpectedType})"));
        Assert.Empty(controls.WrongType.Select(m => $"{m.ExpectedId}: expected {m.ExpectedType}, got {m.Actual!.Type}"));
    }

    [GeneratedRegex(@"<label\b[^>]*\bfor\s*=\s*""(?<id>[^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex LabelFor();

    [Fact]
    public async Task Projectmock_labels_resolve_to_label_for_on_the_three_text_inputs()
    {
        Compilation c = await Compile(Path.Combine(Projectmock, "source.pxr"));
        Assert.True(c.Exit is 0 or 1, c.ToString());
        CompiledRun run = c.Run;
        GoldenExpectation e = GoldenExpectation.Load(Projectmock);
        MatchReport controls = ExpectationMatcher.MatchControls(e, run.Output.Controls, UserStory.Parse("US1"));
        SemanticControl? Matched(string id) => controls.Matches.SingleOrDefault(m => m.ExpectedId == id)?.Actual is ActualItem a ? run.ControlOf[a] : null;

        // The semantic model links each label to its input (baseline association, T068).
        foreach (ExpectedControl input in e.Controls.Where(x => x.Type == "TextInput"))
        {
            ExpectedControl label = e.Controls.Single(x => x.Extra.TryGetValue("labelFor", out JsonElement f) && f.GetString() == input.Id);
            SemanticControl? semanticLabel = Matched(label.Id!), semanticInput = Matched(input.Id!);
            Assert.True(semanticLabel is not null && semanticInput is not null, $"{label.Id} or {input.Id} was not recognised");
            Assert.Equal(semanticInput!.Id, semanticLabel!.LabelFor);
        }

        // In the HTML, every <label for> resolves to an element id, and three of them to <input> elements.
        string html = run.Html;
        string[] targets = [.. LabelFor().Matches(html).Select(m => m.Groups["id"].Value)];
        Assert.All(targets, id => Assert.Matches($@"\bid\s*=\s*""{Regex.Escape(id)}""", html));
        Assert.True(targets.Count(id => Regex.IsMatch(html, $@"<input\b[^>]*\bid\s*=\s*""{Regex.Escape(id)}""", RegexOptions.IgnoreCase)) >= 3,
            "fewer than three <label for> resolve to an <input>");
    }

    [Fact]
    public async Task Projectmock_items_asserted_later_are_preserved_without_a_missing_region_failure()
    {
        Compilation c = await Compile(Path.Combine(Projectmock, "source.pxr"));
        Assert.True(c.Exit is 0 or 1, c.ToString());
        GoldenExpectation e = GoldenExpectation.Load(Projectmock);
        Box[] failures = [.. c.Run.HardGateBoxes()];

        // The text area, list box and select are asserted from US2; at US1 they only have to be rendered.
        foreach (ExpectedControl later in e.Controls.Where(x => !x.IsAssertedAt(UserStory.Parse("US1"))))
        {
            Assert.DoesNotContain(failures, f => f.IoU(later.Box) > 0 || later.Box.Contains(f));
        }

        Assert.Equal(3, e.Controls.Count(x => !x.IsAssertedAt(UserStory.Parse("US1"))));
    }

    [Fact]
    public async Task Projectmock_runs_through_the_harness_complete_and_provisional()
    {
        Compilation c = await Compile(Path.Combine(Projectmock, "source.pxr"));
        Assert.True(c.Exit is 0 or 1, c.ToString());
        GoldenHarness harness = PipelineAdapter.Harness(bless: false, runRoot: Path.Combine(RunRoot.Value, "harness"));   // the harness drives the real pipeline (T079)

        GoldenResult result = await harness.RunAsync(Projectmock, UserStory.Parse("US1"));

        Assert.True(result.LedgerComplete);
        Assert.True(result.Provisional);
        Assert.Contains(result.Notices, n => n.StartsWith("PROVISIONAL", StringComparison.Ordinal));
        Assert.Empty(result.Controls.Misses);
        Assert.DoesNotContain(result.Failures, f => f.StartsWith("SC-", StringComparison.Ordinal));   // SC-002 and SC-025 hold
    }
}
