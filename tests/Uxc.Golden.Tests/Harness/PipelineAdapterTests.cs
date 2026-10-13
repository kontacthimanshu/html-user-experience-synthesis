using Uxc.Cli.Pipeline;
using Uxc.Testing;

namespace Uxc.Golden.Tests.Harness;

// GoldenHarness over the real CompilePipeline (tasks.md T079): every golden runs end to end through the harness. These
// tests check the wiring (the harness reads a complete, real run), not the golden's pass/fail, which the US1 tests own.
[Trait("Story", "US1")]
public sealed class PipelineAdapterTests
{
    private static readonly string RunRoot = Path.Combine(Path.GetTempPath(), "uxc-adapter-" + Guid.NewGuid().ToString("N"));

    public static TheoryData<string> Goldens() =>
    [
        Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic"),
        Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "desktop-mixed"),
        TestPaths.Curated("projectmock"),
    ];

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task Each_golden_runs_through_the_harness_on_the_real_pipeline(string golden)
    {
        GoldenResult result = await PipelineAdapter.Harness(bless: false, runRoot: RunRoot).RunAsync(golden, UserStory.Parse("US1"));

        Assert.True(result.LedgerComplete);
        Assert.NotEmpty(result.Controls.Matches);   // the expectation was compared with a real model
        Assert.DoesNotContain(result.Failures, f => f.Contains("SC-002", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Compile_options_can_be_adjusted_per_harness()
    {
        string login = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic");
        int compiles = 0;
        GoldenHarness harness = PipelineAdapter.Harness(o => { compiles++; return o with { Ocr = OcrMode.None, Validate = false }; }, bless: false, runRoot: RunRoot);

        GoldenResult result = await harness.RunAsync(login, UserStory.Parse("US1"));

        Assert.Equal(1, compiles);
        Assert.True(result.LedgerComplete);
        Assert.Contains(result.Failures, f => f.StartsWith("source:", StringComparison.Ordinal));   // an unvalidated run cannot meet the similarity floor
    }
}
