using System.Diagnostics;
using System.Globalization;
using Uxc.Cli.Pipeline;
using Uxc.Core.Run;
using Uxc.Testing;
using Xunit.Abstractions;

namespace Uxc.Golden.Tests;

/// <summary>
/// A performance benchmark: excluded from the default run, it runs only where <c>UXC_PERFORMANCE=1</c> (the nightly workflow,
/// <c>.github/workflows/nightly.yml</c>, or a local <c>dotnet test --filter Category=Performance</c> with the variable set).
/// </summary>
public sealed class PerformanceFactAttribute : FactAttribute
{
    public PerformanceFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("UXC_PERFORMANCE") != "1")
        {
            Skip = "performance benchmark: set UXC_PERFORMANCE=1 and run with --filter Category=Performance (tasks.md T203)";
        }
    }
}

/// <summary>The theory counterpart of <see cref="PerformanceFactAttribute"/>.</summary>
public sealed class PerformanceTheoryAttribute : TheoryAttribute
{
    public PerformanceTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("UXC_PERFORMANCE") != "1")
        {
            Skip = "performance benchmark: set UXC_PERFORMANCE=1 and run with --filter Category=Performance (tasks.md T203)";
        }
    }
}

/// <summary>
/// The research R-019 budgets (tasks.md T203), on the reference machine; results are recorded in <c>RESULTS.md</c>. Stage times
/// come from the run manifest (OCR is its own <c>ocr</c> stage); the full compile is timed end to end; peak memory is the
/// working-set peak of a separate <c>uxc</c> process. The 1920×1080, 390×844 and 4096×4096 inputs are
/// <c>tests/golden/perf/*</c> (tools/golden/perf_fixtures.py); OCR is also timed on the text-heavy <c>typography</c> and
/// <c>dashboard</c> goldens.
/// </summary>
[Trait("Category", "Performance")]
public sealed class PerformanceTests(ITestOutputHelper output) : IDisposable
{
    private static readonly string Golden = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-perf-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static string Input(string name) => Path.Combine(Golden, name.Replace('/', Path.DirectorySeparatorChar), "mockup.png");

    private Task<AnalyzeResult> Analyze(string name) =>
        new CompilePipeline().AnalyzeAsync(new CompileOptions { Input = Input(name), Out = Path.Combine(_root, name.Replace('/', '-')), Force = true });

    private static long Stage(RunManifest manifest, string name) => manifest.Stages.Single(s => s.Name == name).DurationMs;

    private void Report(string budget, long measured, long limit, string unit = "ms") =>
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{budget}: {measured} {unit} (budget {limit} {unit})"));

    [PerformanceFact]
    public async Task A_1920x1080_page_reaches_the_semantic_model_within_10_s_excluding_ocr()
    {
        RunManifest manifest = (await Analyze("perf/desktop-1920")).Manifest;
        long analysis = manifest.Stages.Where(s => s.Name != "ocr").Sum(s => s.DurationMs);

        Report("1920x1080 analysis excluding OCR", analysis, 10_000);
        Assert.InRange(analysis, 0, 10_000);
    }

    [PerformanceTheory]
    [InlineData("perf/desktop-1920")]
    [InlineData("synthetic/typography")]
    [InlineData("synthetic/dashboard")]
    public async Task Ocr_takes_at_most_8_s(string page)
    {
        long ocr = Stage((await Analyze(page)).Manifest, "ocr");

        Report($"OCR {page}", ocr, 8_000);
        Assert.InRange(ocr, 0, 8_000);
    }

    [PerformanceFact]
    public async Task A_390x844_page_is_analysed_within_5_s_excluding_ocr()
    {
        RunManifest manifest = (await Analyze("perf/mobile-390")).Manifest;
        long analysis = manifest.Stages.Where(s => s.Name != "ocr").Sum(s => s.DurationMs);

        Report("390x844 analysis excluding OCR", analysis, 5_000);
        Assert.InRange(analysis, 0, 5_000);
    }

    [PerformanceFact]
    public async Task Text_effect_verification_of_the_styled_text_gallery_takes_at_most_3_s()
    {
        CompileResult r = await new CompilePipeline().RunAsync(new CompileOptions
        {
            Internals = true,
            Input = Input("synthetic/styled-text-gallery"), Out = Path.Combine(_root, "styled-text"), Force = true,
        });
        long verification = Stage(r.Manifest, "textEffectVerification");

        Report("textEffectVerification styled-text-gallery", verification, 3_000);
        Assert.InRange(verification, 0, 3_000);
    }

    [PerformanceFact]
    public async Task A_full_1920x1080_compile_takes_at_most_40_s_including_ocr()
    {
        Stopwatch clock = Stopwatch.StartNew();
        CompileResult r = await new CompilePipeline().RunAsync(new CompileOptions
        {
            Internals = true,
            Input = Input("perf/desktop-1920"), Out = Path.Combine(_root, "desktop-compile"), Force = true,
        });
        long total = clock.ElapsedMilliseconds;

        output.WriteLine(string.Join(", ", r.Manifest.Stages.Select(s => $"{s.Name} {s.DurationMs}")));
        Report("full compile 1920x1080 (OCR, render, validation, correction)", total, 40_000);
        Assert.InRange(total, 0, 40_000);
    }

    [PerformanceFact]
    public void Peak_memory_at_4096x4096_is_at_most_1_5_GB()
    {
        // A separate uxc process, so the peak is the compiler's alone (not the test host's); sampled while it runs.
        string exe = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "uxc.exe" : "uxc");
        ProcessStartInfo start = new(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string arg in new[] { "generate", "--internals", Input("perf/large-4096"), "--out", Path.Combine(_root, "large"), "--no-validate", "--force" })
        {
            start.ArgumentList.Add(arg);
        }

        using Process process = Process.Start(start)!;
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        long peak = 0;
        while (!process.WaitForExit(100))
        {
            process.Refresh();
            peak = Math.Max(peak, process.PeakWorkingSet64);
        }

        Assert.True(process.ExitCode is 0 or 1, $"uxc generate exit {process.ExitCode}: {stdout.Result}{stderr.Result}");
        long mb = peak / (1024 * 1024);
        Report("peak working set 4096x4096 compile", mb, 1536, "MB");
        Assert.InRange(mb, 1, 1536);
    }
}
