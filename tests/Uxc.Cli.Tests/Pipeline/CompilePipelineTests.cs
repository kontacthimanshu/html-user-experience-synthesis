using System.Text;
using System.Text.Json;
using Uxc.Cli.Pipeline;
using Uxc.Core.Errors;
using Uxc.Core.Run;
using Uxc.Semantic.Serialization;
using Uxc.Testing;
using Uxc.Validation;

namespace Uxc.Cli.Tests.Pipeline;

// CompilePipeline (tasks.md T077) on the login golden, through the real stages and the pinned browser: every
// contracts/cli.md §9 file is written, artefacts are strictly readable, the manifest records versions, digests and
// stages, and two compiles of the same input give identical bytes apart from the manifest's stage durations.
public sealed class CompilePipelineTests : IDisposable
{
    private static readonly string Login = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic", "mockup.png");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-pipeline-" + Guid.NewGuid().ToString("N"));

    public CompilePipelineTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static readonly string[] Required =
    [
        "index.html", "input-mock-up.png", "styles/uxc.css", "vendor/bootstrap/bootstrap.min.css",
        "artifacts/source.pxr", "artifacts/vom.json", "artifacts/spatial-graph.json", "artifacts/candidates.json",
        "artifacts/semantic-model.json", "artifacts/layout.json", "artifacts/ledger.json", "artifacts/explanations.json",
        "artifacts/design-tokens.json", "artifacts/source-map.json", "artifacts/generation-inputs.json", "artifacts/render/page-at-source-width.png", "artifacts/render/page-at-source-width.pxr",
        "artifacts/validation-report.json", "artifacts/run-manifest.json",
    ];

    private Task<CompileResult> Compile(string name, CompileOptions? overrides = null) =>
        new CompilePipeline().RunAsync((overrides ?? new CompileOptions { Internals = true, Input = Login, Out = "unused" }) with { Out = Path.Combine(_root, name) });

    [Fact]
    public async Task A_compile_writes_the_whole_output_and_a_consistent_report()
    {
        CompileResult r = await Compile("out");

        string[] missing = [.. Required.Where(f => !File.Exists(Path.Combine(r.OutDirectory, f)))];
        Assert.True(missing.Length == 0, "missing: " + string.Join(", ", missing));
        Assert.DoesNotContain(Directory.EnumerateFileSystemEntries(_root), p => Path.GetFileName(p).Contains("uxc-staging", StringComparison.Ordinal));

        string artifacts = Path.Combine(r.OutDirectory, "artifacts");
        ValidationReport report = ValidationReportArtifact.ReadFile(artifacts).Payload;
        Assert.Equal(r.Report.VisualSimilarity, report.VisualSimilarity);
        Assert.True(report.Validated);
        Assert.Equal(report.Passed, r.Accepted);
        Assert.NotEmpty(report.Iterations);
        Assert.Equal(0, report.Iterations[0].N);

        Assert.True(ArtifactSerializer.ReadFile(Artifacts.Ledger, artifacts).Payload.Complete);
        ArtifactSerializer.ReadFile(Artifacts.Vom, artifacts);
        ArtifactSerializer.ReadFile(Artifacts.SemanticModel, artifacts);
        ArtifactSerializer.ReadFile(Artifacts.SourceMap, artifacts);

        RunManifest manifest = RunManifest.Read(File.ReadAllText(Path.Combine(artifacts, "run-manifest.json"))).Payload;
        Assert.Equal(("5.3.8", Rendering.Cdp.CdpBrowser.PinnedVersion, CliApp.Version), (manifest.Versions.Bootstrap, manifest.Versions.Chrome, manifest.Versions.Uxc));
        Assert.False(string.IsNullOrWhiteSpace(manifest.Versions.CssimgCommit));
        Assert.StartsWith("tesseract", manifest.Versions.Ocr, StringComparison.Ordinal);
        Assert.Equal(Digest.OfFile(Login), manifest.Inputs.Mockup);
        Assert.Equal(["ingest", "primitives", "vom", "text", "ocr", "spatial", "grammar", "latent", "containers", "grammar.score", "layout", "states", "semantic", "fontVerification", "generate", "validate", "correct"],
            manifest.Stages.Select(s => s.Name));

        // The render in the output is the render of the output's own page.
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(artifacts, "validation-report.json")));
        Assert.Equal("artifacts/render/page-at-source-width.pxr", doc.RootElement.GetProperty("payload").GetProperty("renderPxr").GetString());
    }

    [Fact]
    public async Task Compiling_twice_gives_identical_bytes_except_stage_durations()
    {
        CompileResult first = await Compile("a"), second = await Compile("b");

        string[] Files(string dir) => [.. Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(dir, f).Replace('\\', '/')).Order(StringComparer.Ordinal)];
        Assert.Equal(Files(first.OutDirectory), Files(second.OutDirectory));
        foreach (string f in Files(first.OutDirectory).Where(f => f != "artifacts/run-manifest.json"))
        {
            Assert.True(File.ReadAllBytes(Path.Combine(first.OutDirectory, f)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(second.OutDirectory, f))), $"{f} differs");
        }

        Assert.Equal(first.Manifest.DeterminismDigest(), second.Manifest.DeterminismDigest());
    }

    [Fact]
    public async Task With_ocr_none_the_ocr_adapter_is_never_invoked()
    {
        // T156 (US9): the traineddata points nowhere, so building the Tesseract adapter would fail the run (exit 5). With
        // --ocr none the compile succeeds and records no OCR at all; with OCR on, the same configuration is refused.
        Core.Configuration.UxcConfig missing = Core.Configuration.UxcConfig.Default with
        {
            Ocr = Core.Configuration.UxcConfig.Default.Ocr with { Traineddata = Path.Combine(_root, "no-such.traineddata") },
        };

        CompileResult r = await Compile("ocr-none", new CompileOptions { Internals = true, Input = Login, Out = "unused", Validate = false, Ocr = OcrMode.None, Config = missing });
        Assert.Equal("none", r.Manifest.Versions.Ocr);
        Assert.Null(r.Manifest.Versions.Traineddata);

        UxcException refused = await Assert.ThrowsAnyAsync<UxcException>(() =>
            Compile("ocr-on", new CompileOptions { Internals = true, Input = Login, Out = "unused", Validate = false, Ocr = OcrMode.Tesseract, Config = missing }));
        Assert.Equal(ExitCode.EnvironmentUnavailable, refused.ExitCode);
    }

    [Fact]
    public async Task Without_validation_the_run_is_never_accepted_and_says_so()
    {
        CompileResult r = await Compile("nv", new CompileOptions { Internals = true, Input = Login, Out = "unused", Validate = false, Ocr = OcrMode.None });

        Assert.False(r.Accepted);
        Assert.False(r.Report.Validated);
        Assert.StartsWith("NOT VALIDATED", r.Notes[0], StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(r.OutDirectory, "artifacts", "render", "page-at-source-width.png")));
        Assert.Equal("none", r.Manifest.Versions.Ocr);
        Assert.Contains(r.Notes, n => n.StartsWith("text not recognised", StringComparison.Ordinal));
        string report = Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(r.OutDirectory, "artifacts", "validation-report.json")));
        Assert.Contains("NOT VALIDATED", report, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_earlier_output_is_replaced_and_other_content_is_refused_without_force()
    {
        CompileOptions fast = new() { Input = Login, Out = "unused", Validate = false, Ocr = OcrMode.None };
        await Compile("same", fast);
        await File.WriteAllTextAsync(Path.Combine(_root, "same", "stale.txt"), "old");
        await Compile("same", fast);
        Assert.False(File.Exists(Path.Combine(_root, "same", "stale.txt")));

        Directory.CreateDirectory(Path.Combine(_root, "other"));
        await File.WriteAllTextAsync(Path.Combine(_root, "other", "keep.txt"), "mine");
        UxcRefusal refused = await Assert.ThrowsAsync<UxcRefusal>(() => Compile("other", fast));
        Assert.Equal(ExitCode.InvalidRequest, refused.ExitCode);
        Assert.True(File.Exists(Path.Combine(_root, "other", "keep.txt")));
        await Compile("other", fast with { Force = true });
    }

    [Fact]
    public async Task Unreadable_input_is_refused_with_exit_2_and_nothing_is_written()
    {
        string bogus = Path.Combine(_root, "not-an-image.png");
        await File.WriteAllTextAsync(bogus, "hello");

        UxcException e = await Assert.ThrowsAnyAsync<UxcException>(() => Compile("bad", new CompileOptions { Internals = true, Input = bogus, Out = "unused" }));
        Assert.Equal(ExitCode.InputRefused, e.ExitCode);
        Assert.False(Directory.Exists(Path.Combine(_root, "bad")));
    }
}
