using Uxc.Cli.CommandLine;
using Uxc.Cli.Commands;
using Uxc.Cli.Pipeline;
using Uxc.Core.Ledger;
using Uxc.Core.Run;
using Uxc.Validation;

namespace Uxc.Cli.Tests.Commands;

// uxc generate (tasks.md T078; contracts/cli.md §1, §8): option mapping, the status wording and the deferred options.
// The end-to-end behaviour is covered by CliCompileContractTests and US1_EndToEndTests.
public sealed class CompileCommandTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "uxc-compile-command-" + Guid.NewGuid().ToString("N"));

    public CompileCommandTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static ParsedCommand Parse(params string[] args) => new CommandParser(CommandCatalog.All).Parse(["generate", .. args]);

    [Fact]
    public void Threshold_and_max_iterations_override_the_config_only_when_given()
    {
        string config = Path.Combine(_dir, "c.json");
        File.WriteAllText(config, """{ "schema": "uxc/config@1", "validation": { "threshold": 0.995 }, "correction": { "maxIterations": 2 } }""");

        CompileOptions fromConfig = CompileCommand.Options(Parse("m.png", "--out", "o", "--config", config));
        CompileOptions given = CompileCommand.Options(Parse("m.png", "--out", "o", "--config", config, "--threshold", "0.999", "--max-iterations", "7"));

        Assert.Equal((0.995, 2), (fromConfig.Config.Validation.Threshold, fromConfig.Config.Correction.MaxIterations));
        Assert.Equal((0.999, 7), (given.Config.Validation.Threshold, given.Config.Correction.MaxIterations));
    }

    [Fact]
    public void Flags_map_to_pipeline_options()
    {
        CompileOptions o = CompileCommand.Options(Parse("m.pxr", "--out", "o", "--scale", "2", "--rules", "r1", "--rules", "r2", "--ocr", "none",
            "--no-validate", "--no-correct", "--interactive", "--minify", "--force", "--no-deterministic"));

        Assert.Equal(("m.pxr", "o", 2.0, OcrMode.None), (o.Input, o.Out, o.Scale, o.Ocr));
        Assert.Equal(["r1", "r2"], o.RuleDirectories);
        Assert.Equal((false, false, true, true, true, false), (o.Validate, o.Correct, o.Interactive, o.Minify, o.Force, o.Deterministic));
        Assert.Null(CompileCommand.Options(Parse("m.png", "--out", "o")).Ocr);   // follows ocr.engine unless given
    }

    [Fact]
    public void Breakpoints_reach_the_compile_options()
    {
        // T151: no longer refused; the names are passed on in order.
        Assert.Equal(["sm", "lg"], CompileCommand.Options(Parse("m.png", "--out", "o", "--breakpoints", "sm,lg")).Breakpoints);
        Assert.Empty(CompileCommand.Options(Parse("m.png", "--out", "o")).Breakpoints);
    }

    [Fact]
    public void Diagnostics_reach_the_compile_options()
    {
        // T173: no longer refused; off unless asked for.
        Assert.True(CompileCommand.Options(Parse("m.png", "--out", "o", "--diagnostics")).Diagnostics);
        Assert.False(CompileCommand.Options(Parse("m.png", "--out", "o")).Diagnostics);
    }

    [Fact]
    public async Task Overrides_reach_the_compile_options_and_a_bad_file_exits_4_before_any_analysis()
    {
        // T197: read and checked while the options are built.
        string golden = Path.Combine(Uxc.Testing.TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "white-minimal-form", "overrides.json");
        Assert.Equal(6, CompileCommand.Options(Parse("m.png", "--out", "o", "--overrides", golden)).Overrides!.Overrides.Count);
        Assert.Null(CompileCommand.Options(Parse("m.png", "--out", "o")).Overrides);

        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", "m.png", "--out", Path.Combine(_dir, "o"), "--overrides", Path.Combine(_dir, "ov.json")], stdout, stderr);
        Assert.Equal(4, exit);
        Assert.False(Directory.Exists(Path.Combine(_dir, "o")));
    }

    private static CompileResult Result(bool validated, bool passed) => new(
        "C:/out", passed,
        new ValidationReport
        {
            Notice = validated ? null : ValidationReport.NotValidatedNotice,
            Breakpoint = "source", SourcePxr = "artifacts/source.pxr", VisualSimilarity = validated ? 0.9912 : null, Threshold = 0.99,
            HardGateFailures = [], Passed = passed, Validated = validated, Iterations = validated ? [new(0, 0.9912, [])] : [],
            UnresolvedDifferences = [], EnvironmentDrift = [], TextEffectFallbacks = [], Disclaimer = ValidationReport.DisclaimerText,
        },
        new LedgerReport(0, 0, 12, 40, 1, 3, Complete: true, RasterFallbackAreaRatio: 0.01, RasterFallbackWarnRatio: 0.25),
        new RunManifest
        {
            Deterministic = true,
            Digests = new() { Config = "sha256:" + new string('a', 64), Fonts = "sha256:" + new string('a', 64), Overrides = null, Rules = "sha256:" + new string('a', 64) },
            Inputs = new() { Mockup = "sha256:" + new string('a', 64), Pxr = "sha256:" + new string('a', 64), ScaleFactor = 1 },
            Versions = new() { Bootstrap = "5.3.8", BootstrapIcons = "1.13.1", Chrome = "x", CssimgCommit = "c", Ocr = "none", Traineddata = null, Uxc = "0.1.0" },
            Stages = [],
        },
        validated ? Correction.CorrectionStop.Accepted : null, ["a note"]);

    [Theory]
    [InlineData(true, true, "Accepted", 0)]
    [InlineData(true, false, "Reported", 1)]
    [InlineData(false, false, "Not accepted", 1)]
    public void The_status_names_the_outcome(bool validated, bool passed, string status, int exit)
    {
        Output.CommandResult r = CompileCommand.Result(Result(validated, passed));

        Assert.Equal(exit, (int)r.ExitCode);
        Assert.Contains($"Status: {status}", r.Lines);
        Assert.Equal(status, r.Data["status"]!.GetValue<string>());
        Assert.Contains("Ledger: complete, 56 regions — 12 merged, 40 classified, 1 suppressed as background, 3 generically preserved.", r.Lines);
        Assert.Contains("Raster fallback: 1.0 % of the page area (within the 25 % warning level).", r.Lines);
        Assert.True(r.Data["ledger"]!["complete"]!.GetValue<bool>());
        Assert.Equal(56, r.Data["ledger"]!["regions"]!.GetValue<int>());
        Assert.Equal(0.01, r.Data["rasterFallbackAreaRatio"]!.GetValue<double>());
        Assert.False(r.Data["rasterFallbackExceeded"]!.GetValue<bool>());
        Assert.Contains("Output: C:/out", r.Lines);
        Assert.Equal(["a note"], r.Warnings);
        if (!validated)
        {
            Assert.Equal(ValidationReport.NotValidatedNotice, r.Lines[0]);
            Assert.Null(r.Data["visualSimilarity"]);
        }
        else
        {
            Assert.Contains(r.Lines, l => l.StartsWith("Visual similarity: 0.9912 (threshold 0.99)", StringComparison.Ordinal));
        }
    }
}
