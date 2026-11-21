using System.Collections.Concurrent;
using System.Text.Json;
using Cssimg.Core.Pixels;
using Uxc.Cli;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Ingestion;
using Uxc.Primitives;
using Uxc.Testing;
using Uxc.Validation;
using Uxc.Validation.Matching;
using Uxc.Vom;

namespace Uxc.Golden.Tests;

// US11 acceptance (tasks.md T145; spec US11 scenarios 1–7 and the edge cases): fidelity is measured in a real browser, not
// assumed. Scenarios 1–4, 6 and 7 compile login-basic through `uxc generate` and read the published report; scenario 5 and the
// edge cases drive ValidationEngine.Evaluate with the source mock-up as the render, perturbed on purpose: an erased element
// (high similarity, hard gate), anti-aliasing-level noise (below aaFloorDeltaE) and a one-pixel shift (sub-pixel rendering).
//
// Written first, per the tasks.md conventions: what fails here waits for T148–T153. They carry the trait Story=US11; run the
// rest with --filter "Story!=US11".
[Trait("Story", "US11")]
[Collection(Uxc.Golden.Tests.Goldens.PinnedBrowserCollection.Name)]
public sealed class US11_ValidationTests
{
    private const string PinnedChrome = "153.0.8010.52";

    private static readonly string Golden = GoldenDir("login-basic");

    private static string GoldenDir(string name) => Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", name);

    private sealed record Compilation(int Exit, string Stdout, string Stderr, string Out)
    {
        public JsonElement Report => Payload("validation-report.json");

        public JsonElement Manifest => Payload("run-manifest.json");

        private JsonElement Payload(string file) =>
            JsonDocument.Parse(File.ReadAllText(Path.Combine(Out, "artifacts", file))).RootElement.GetProperty("payload").Clone();

        public override string ToString() => $"exit {Exit}; stderr: {Stderr.Trim()}";
    }

    private static readonly ConcurrentDictionary<string, Lazy<Task<Compilation>>> Compiled = new(StringComparer.Ordinal);

    private static readonly Lazy<string> RunRoot = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "uxc-us11-e2e");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        return root;
    });

    // One compile of login-basic per distinct argument set, shared by the tests that read it.
    private static Task<Compilation> Compile(params string[] options) => CompileGolden("login-basic", options);

    private static async Task<Compilation> CompileGolden(string golden, params string[] options)
    {
        string key = golden + " " + string.Join(' ', options);
        Compilation c = await Compiled.GetOrAdd(key, _ => new(async () =>
        {
            string output = Path.Combine(RunRoot.Value, golden + "-" + Guid.NewGuid().ToString("N"));
            StringWriter stdout = new(), stderr = new();
            int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Path.Combine(GoldenDir(golden), "mockup.png"), "--out", output, .. options], stdout, stderr);
            return new Compilation(exit, stdout.ToString(), stderr.ToString(), output);
        })).Value;
        Assert.True(c.Exit is 0 or 1, c.ToString());
        return c;
    }

    // ---- Scenarios 1–3: a real browser at the source viewport, its screenshot transformed to PXR ------------------------------

    [Fact]
    public async Task The_output_is_rendered_by_the_pinned_real_browser()
    {
        Compilation c = await Compile();

        Assert.True(c.Report.GetProperty("validated").GetBoolean(), "the run was not validated in a browser");
        Assert.Equal(PinnedChrome, c.Manifest.GetProperty("versions").GetProperty("chrome").GetString());
        Assert.True(File.Exists(Path.Combine(c.Out, "artifacts", "render", "page-at-source-width.png")), "no browser render was published");
    }

    [Fact]
    public async Task The_render_uses_the_source_viewport_dimensions()
    {
        Compilation c = await Compile();
        PixelMatrix source = new ImageIngestor().Ingest(Path.Combine(Golden, "mockup.png")).Matrix;
        PixelMatrix render = new ImageIngestor().Ingest(Path.Combine(c.Out, "artifacts", "render", "page-at-source-width.png")).Matrix;

        Assert.Equal((source.Width, source.Height), (render.Width, render.Height));
    }

    [Fact]
    public async Task The_screenshot_is_transformed_to_pxr()
    {
        Compilation c = await Compile();
        string pxr = Path.Combine(c.Out, "artifacts", "render", "page-at-source-width.pxr");

        Assert.Equal("artifacts/render/page-at-source-width.pxr", c.Report.GetProperty("renderPxr").GetString());
        Assert.True(File.Exists(pxr), "the render PXR was not published");
        Assert.True(new FileInfo(pxr).Length > 0);
        Assert.True(File.Exists(Path.Combine(c.Out, "artifacts", "source.pxr")), "the source PXR was not published");
    }

    // ---- Scenario 4: a measurable error and similarity ------------------------------------------------------------------------

    [Fact]
    public async Task Comparison_produces_a_measured_error_its_components_and_a_similarity()
    {
        Compilation c = await Compile();
        JsonElement r = c.Report;
        double error = r.GetProperty("error").GetDouble(), similarity = r.GetProperty("visualSimilarity").GetDouble();

        Assert.InRange(error, 0, 1);
        Assert.InRange(similarity, 0, 1);
        Assert.Equal(ValidationEngine.Score(1 - error), similarity);
        foreach (string component in new[] { "color", "position", "size", "boundary", "text", "missingRegion", "unexpectedRegion" })
        {
            Assert.InRange(r.GetProperty("components").GetProperty(component).GetDouble(), 0, 1);
        }

        // Every component is measured once T148 lands: none keeps weight 0.
        Assert.All(r.GetProperty("weights").EnumerateObject(), w => Assert.True(w.Value.GetDouble() > 0, $"{w.Name} is not weighted (not measured)"));
        Assert.Equal(ValidationReport.DisclaimerText, r.GetProperty("disclaimer").GetString());
    }

    // ---- Scenario 5: meeting the threshold may accept --------------------------------------------------------------------------

    [Fact]
    public async Task Meeting_the_threshold_with_a_clear_hard_gate_accepts()
    {
        Compilation c = await Compile("--threshold", "0");
        JsonElement r = c.Report;
        bool clear = r.GetProperty("hardGateFailures").GetArrayLength() == 0;

        Assert.Equal(clear, r.GetProperty("passed").GetBoolean());
        Assert.Equal(clear ? 0 : 1, c.Exit);
    }

    [Fact]
    public void An_identical_render_is_accepted()
    {
        (PixelMatrix source, Uxc.Vom.Vom vom) = Source();
        ErrorMeasurement m = new ValidationEngine(UxcConfig.Default).Evaluate(source, vom, source).Measurement;

        Assert.Equal(1, ValidationEngine.Score(m.VisualSimilarity));
        Assert.Empty(m.HardGateFailures);
        Assert.True(ValidationEngine.IsAccepted(m, UxcConfig.Default.Validation.Threshold));
    }

    // ---- Scenario 6: below the threshold, differences map to candidate corrections ----------------------------------------------
    // Scenarios 6 and 7 need differences to correct and report: login-basic now reproduces pixel for pixel (similarity 1, so
    // even an unreachable threshold passes), so they compile unknown-widget, whose generically preserved widget keeps some.

    [Fact]
    public async Task Below_the_threshold_differences_are_mapped_to_candidate_corrections()
    {
        Compilation c = await CompileGolden("unknown-widget", "--threshold", "1");   // unreachable: correction runs to its limits
        JsonElement r = c.Report;

        Assert.False(r.GetProperty("passed").GetBoolean());
        Assert.True(r.GetProperty("iterations").GetArrayLength() >= 2, "correction never ran an iteration");

        // Every applied correction names the difference it answers (SC-019).
        string[] applied = [.. r.GetProperty("iterations").EnumerateArray().SelectMany(i => i.GetProperty("correctionsApplied").EnumerateArray()).Select(a => a.GetString()!)];
        Assert.NotEmpty(applied);
        Assert.All(applied, a => Assert.Contains("diff:", a, StringComparison.Ordinal));

        // A difference on a matched element carries its correction target (semantic element and property).
        Assert.All(r.GetProperty("unresolvedDifferences").EnumerateArray().Where(d => d.TryGetProperty("renderVomId", out JsonElement v) && v.ValueKind == JsonValueKind.String),
            d => Assert.True(d.TryGetProperty("correctionTarget", out JsonElement t) && t.ValueKind == JsonValueKind.Object, $"{d.GetProperty("id")} has no correction target"));
    }

    // ---- Scenario 7: unresolved differences are reported, not hidden -------------------------------------------------------------

    [Fact]
    public async Task Unresolved_differences_are_listed_in_the_report_and_the_run_summary()
    {
        Compilation c = await CompileGolden("unknown-widget", "--threshold", "1", "--no-correct");
        JsonElement r = c.Report;
        JsonElement[] unresolved = [.. r.GetProperty("unresolvedDifferences").EnumerateArray()];

        Assert.False(r.GetProperty("passed").GetBoolean());
        Assert.Equal(1, c.Exit);
        Assert.NotEmpty(unresolved);
        Assert.All(unresolved, d => Assert.False(d.GetProperty("resolved").GetBoolean()));
        Assert.All(unresolved, d => Assert.StartsWith("diff:", d.GetProperty("id").GetString(), StringComparison.Ordinal));
        Assert.Contains($"{unresolved.Length} unresolved difference(s)", c.Stdout, StringComparison.Ordinal);
    }

    // ---- Extra breakpoints (T151; R-013) ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Extra_breakpoints_are_rendered_and_checked_for_regressions_without_a_fidelity_score()
    {
        Compilation c = await Compile("--breakpoints", "sm,md");
        JsonElement[] checks = [.. c.Report.GetProperty("breakpoints").EnumerateArray()];

        Assert.Equal(["sm", "md"], checks.Select(b => b.GetProperty("name").GetString()));
        Assert.Equal([576, 768], checks.Select(b => b.GetProperty("width").GetInt32()));
        Assert.All(checks, b =>
        {
            Assert.False(b.TryGetProperty("visualSimilarity", out _), "a breakpoint has no source to score against");
            string png = Path.Combine(c.Out, b.GetProperty("renderPng").GetString()!.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(png), $"{png} was not published");
            Assert.Equal(b.GetProperty("width").GetInt32(), new ImageIngestor().Ingest(png).Matrix.Width);
            Assert.True(File.Exists(Path.ChangeExtension(png, ".pxr")));
            Assert.Contains($"Breakpoint {b.GetProperty("name").GetString()} ({b.GetProperty("width").GetInt32()} px):", c.Stdout, StringComparison.Ordinal);
        });
    }

    // ---- uxc validate (T152) -----------------------------------------------------------------------------------------------------------

    private sealed record Validation(int Exit, string Stdout, string Stderr, string Run)
    {
        public JsonElement Report => JsonDocument.Parse(File.ReadAllText(Path.Combine(Run, "artifacts", "validation-report.json"))).RootElement.GetProperty("payload").Clone();

        public JsonElement Manifest => JsonDocument.Parse(File.ReadAllText(Path.Combine(Run, "artifacts", "run-manifest.json"))).RootElement.GetProperty("payload").Clone();
    }

    // A private copy of a compiled run (correction off, so its CSS is the generator's own), for one validate test to change.
    private static async Task<string> CopyOfRun()
    {
        Compilation c = await Compile("--max-iterations", "0");
        string copy = Path.Combine(RunRoot.Value, "validate-" + Guid.NewGuid().ToString("N"));
        foreach (string file in Directory.EnumerateFiles(c.Out, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(copy, Path.GetRelativePath(c.Out, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }

        return copy;
    }

    private static async Task<Validation> Validate(string run, params string[] options)
    {
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["validate", run, .. options], stdout, stderr);
        return new Validation(exit, stdout.ToString(), stderr.ToString(), run);
    }

    [Fact]
    public async Task Validate_re_renders_an_existing_run_and_rewrites_its_report_and_manifest()
    {
        string run = await CopyOfRun();
        Validation v = await Validate(run, "--no-correct");

        Assert.True(v.Exit is 0 or 1, $"exit {v.Exit}: {v.Stderr}");
        Assert.True(v.Report.GetProperty("validated").GetBoolean());
        Assert.Equal(v.Report.GetProperty("passed").GetBoolean() ? 0 : 1, v.Exit);
        Assert.Contains(v.Manifest.GetProperty("stages").EnumerateArray(), s => s.GetProperty("name").GetString() == "validate");
        Assert.Empty(v.Report.GetProperty("environmentDrift").EnumerateArray());
        Assert.Contains("Visual similarity:", v.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Environment_drift_is_refused_with_exit_4_unless_accepted_and_then_recorded()
    {
        string run = await CopyOfRun();
        string manifest = Path.Combine(run, "artifacts", "run-manifest.json");
        string recorded = File.ReadAllText(manifest);
        string tampered = System.Text.RegularExpressions.Regex.Replace(recorded, @"""chrome""\s*:\s*""[^""]*""", "\"chrome\": \"0.0.0.0\"");
        Assert.NotEqual(recorded, tampered);
        File.WriteAllText(manifest, tampered);

        Validation refused = await Validate(run, "--no-correct");
        Assert.Equal(4, refused.Exit);
        Assert.Contains("chrome recorded 0.0.0.0", refused.Stderr, StringComparison.Ordinal);
        Assert.Contains(PinnedChrome, refused.Stderr, StringComparison.Ordinal);

        Validation accepted = await Validate(run, "--no-correct", "--accept-drift");
        Assert.True(accepted.Exit is 0 or 1, $"exit {accepted.Exit}: {accepted.Stderr}");
        JsonElement drift = Assert.Single(accepted.Report.GetProperty("environmentDrift").EnumerateArray());
        Assert.Equal(("chrome", "0.0.0.0", PinnedChrome), (drift.GetProperty("item").GetString(), drift.GetProperty("recorded").GetString(), drift.GetProperty("current").GetString()));
        Assert.Equal(PinnedChrome, accepted.Manifest.GetProperty("versions").GetProperty("chrome").GetString());   // now validated under the current one
    }

    [Fact]
    public async Task A_perturbed_css_value_is_attributed_to_its_element_and_correction_improves_on_it()
    {
        // The independent test of US11: one deliberately perturbed CSS value (the button 40 px wider).
        string run = await CopyOfRun();
        Semantic.Model.SemanticUiModel model = Semantic.Serialization.ArtifactSerializer.ReadFile(Semantic.Serialization.Artifacts.SemanticModel, Path.Combine(run, "artifacts")).Payload;
        Semantic.Model.SemanticControl button = model.Controls.Where(c => c.Type == Semantic.Model.ControlType.Button).OrderBy(c => c.Id).First();
        string css = Path.Combine(run, "styles", "uxc.css"), selector = "." + Generation.Css.StyleNames.ClassOf("Button", button.Id) + " {";
        string text = File.ReadAllText(css);
        int rule = text.IndexOf(selector, StringComparison.Ordinal);
        Assert.True(rule >= 0, $"{selector} not in uxc.css");
        int width = text.IndexOf("width: ", rule, StringComparison.Ordinal), end = text.IndexOf("px;", width, StringComparison.Ordinal);
        double px = double.Parse(text[(width + 7)..end], System.Globalization.CultureInfo.InvariantCulture);
        File.WriteAllText(css, text[..(width + 7)] + (px + 40).ToString(System.Globalization.CultureInfo.InvariantCulture) + text[end..]);

        Validation uncorrected = await Validate(run, "--no-correct");
        Assert.Contains(uncorrected.Report.GetProperty("unresolvedDifferences").EnumerateArray(), d =>
            d.GetProperty("category").GetString() == "Size" && d.TryGetProperty("correctionTarget", out JsonElement t) && t.ValueKind == JsonValueKind.Object
            && t.GetProperty("semanticId").GetString() == button.Id.ToString());

        Validation corrected = await Validate(run);
        Assert.True(corrected.Report.GetProperty("visualSimilarity").GetDouble() >= uncorrected.Report.GetProperty("visualSimilarity").GetDouble());
        Assert.True(corrected.Report.GetProperty("iterations").GetArrayLength() >= 2, "correction did not run");
    }

    // ---- Semantic accuracy (T153; SC-017) ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Semantic_accuracy_is_reported_apart_from_visual_similarity_only_when_expectations_are_supplied()
    {
        string expected = Path.Combine(Golden, "expected.json"), output = Path.Combine(RunRoot.Value, "accuracy-" + Guid.NewGuid().ToString("N"));
        Cli.Pipeline.CompileResult r = await new Cli.Pipeline.CompilePipeline().RunAsync(new Cli.Pipeline.CompileOptions
        {
            Input = Path.Combine(Golden, "mockup.png"), Out = output, Validate = false, Expectations = expected, Internals = true,
        });

        SemanticAccuracyReport accuracy = r.Report.SemanticAccuracy ?? throw new InvalidOperationException("no semantic accuracy with expectations supplied");
        Assert.Equal(expected, accuracy.Expectations);
        TypeAccuracy inputs = Assert.Single(accuracy.PerType, t => t.Type == "TextInput");
        Assert.Equal(1, inputs.Expected);   // email (the password is a PasswordInput)
        Assert.All(accuracy.PerType, t => Assert.InRange(t.Precision, 0, 1));

        // In the published report it sits beside visualSimilarity, never folded into it; without expectations it is absent.
        JsonElement published = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "artifacts", "validation-report.json"))).RootElement.GetProperty("payload");
        Assert.Equal(JsonValueKind.Array, published.GetProperty("semanticAccuracy").GetProperty("perType").ValueKind);
        Compilation plain = await Compile();
        Assert.False(plain.Report.TryGetProperty("semanticAccuracy", out JsonElement none) && none.ValueKind != JsonValueKind.Null);
    }

    // ---- Edge cases ----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void High_similarity_with_a_missing_element_fails_the_hard_gate()
    {
        // Erase one meaningful leaf element (paint its box with what is behind it): the score barely moves, the gate trips.
        (PixelMatrix source, Uxc.Vom.Vom vom) = Source();
        double minArea = UxcConfig.Default.Segmentation.MinRegionArea;
        VomElement erased = VomMatcher.Comparable(vom).Where(e => e.ChildIds.Count == 0 && e.ParentId is not null && e.Bounds.Area >= 4 * minArea && e.Fill is not null)
            .OrderBy(e => e.Bounds.Area).ThenBy(e => e.Id).First();
        Rgba behind = Behind(source, vom, erased);
        PixelMatrix render = Edit(source, (x, y, p) => erased.Bounds.Contains(x, y) ? behind : p);

        ErrorMeasurement m = new ValidationEngine(UxcConfig.Default).Evaluate(source, vom, render).Measurement;

        Assert.True(m.VisualSimilarity >= 0.98, $"erasing {erased.Id} {erased.Bounds} dropped similarity to {m.VisualSimilarity:0.####}");
        Assert.Contains(m.HardGateFailures, f => f.Region.IoU(erased.Bounds) >= 0.7);
        Assert.False(ValidationEngine.IsAccepted(m, ValidationEngine.Score(m.VisualSimilarity)), "a missing element must fail however high the similarity");
    }

    [Fact]
    public void An_antialiasing_only_difference_passes_under_the_floor()
    {
        // Every pixel off by one level in one channel: ΔE00 well under aaFloorDeltaE (1.0).
        (PixelMatrix source, Uxc.Vom.Vom vom) = Source();
        PixelMatrix render = Edit(source, (_, _, p) => new Rgba((byte)(p.R == 255 ? 254 : p.R + 1), p.G, p.B, p.A));

        ErrorMeasurement m = new ValidationEngine(UxcConfig.Default).Evaluate(source, vom, render).Measurement;

        Assert.Equal(0, m.Components.Color);
        Assert.Empty(m.HardGateFailures);
        Assert.True(ValidationEngine.IsAccepted(m, UxcConfig.Default.Validation.Threshold), $"similarity {m.VisualSimilarity:0.####}");
    }

    [Fact]
    public void A_sub_pixel_rendering_difference_is_tolerated()
    {
        // One element drawn a pixel to the right (a browser rounding a fractional position): still accepted.
        (PixelMatrix source, Uxc.Vom.Vom vom) = Source();
        VomElement moved = VomMatcher.Comparable(vom).Where(e => e.ChildIds.Count == 0 && e.ParentId is not null && e.Bounds.Area >= 1000)
            .OrderByDescending(e => e.Bounds.Area).ThenBy(e => e.Id).First();
        Box b = moved.Bounds;
        Rgba behind = Behind(source, vom, moved);
        PixelMatrix render = Edit(source, (x, y, p) =>
            x > b.X && x <= b.Right && y >= b.Y && y < b.Bottom ? source[x - 1, y]
            : x == b.X && y >= b.Y && y < b.Bottom ? behind
            : p);

        ErrorMeasurement m = new ValidationEngine(UxcConfig.Default).Evaluate(source, vom, render).Measurement;

        Assert.Empty(m.HardGateFailures);
        Assert.True(ValidationEngine.IsAccepted(m, UxcConfig.Default.Validation.Threshold),
            $"a one-pixel shift of {moved.Id} {b} dropped similarity to {m.VisualSimilarity:0.####}");
    }

    // ---- Helpers --------------------------------------------------------------------------------------------------------------------

    private static readonly Lazy<(PixelMatrix Matrix, Uxc.Vom.Vom Vom)> SourceRun = new(() =>
    {
        PixelMatrix matrix = new ImageIngestor().Ingest(Path.Combine(Golden, "mockup.png")).Matrix;
        Uxc.Vom.Vom vom = new VomBuilder().Build(new PrimitiveDetector(UxcConfig.Default.Segmentation).Detect(matrix, new RegionLedger()), 1);
        return (matrix, vom);
    });

    private static (PixelMatrix Matrix, Uxc.Vom.Vom Vom) Source() => SourceRun.Value;

    // The colour behind an element: its parent's fill, else the pixel just left of it.
    private static Rgba Behind(PixelMatrix source, Uxc.Vom.Vom vom, VomElement e) =>
        e.ParentId is { } p && vom[p].Fill is { } fill ? new Rgba(fill.R, fill.G, fill.B, 255) : source[Math.Max(0, e.Bounds.X - 1), e.Bounds.Y];

    // A copy of the source with each pixel replaced by `pixel(x, y, original)`.
    private static PixelMatrix Edit(PixelMatrix source, Func<int, int, Rgba, Rgba> pixel)
    {
        Rgba[] pixels = new Rgba[source.Width * source.Height];
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                pixels[(y * source.Width) + x] = pixel(x, y, source[x, y]);
            }
        }

        return new PixelMatrix(source.Width, source.Height, pixels, source.SourceDigest, "uxc-tests/us11-perturbed");
    }
}
