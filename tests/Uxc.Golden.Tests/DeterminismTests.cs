using Uxc.Cli.Pipeline;
using Uxc.Testing;

namespace Uxc.Golden.Tests;

/// <summary>
/// Determinism across the whole golden suite (tasks.md T202; SC-013, FR-185): every golden of <c>tests/golden</c>, compiled
/// twice with the same converter, rules, configuration, Bootstrap, OCR data and browser, writes byte-identical artefacts and
/// output files — the VOM, the semantic model, the generated page and stylesheet, the renders and the validation report —
/// with only the run manifest's stage durations exempt. Each golden is one case, compiled twice by the same runner as
/// <c>uxc golden run --twice</c>, so a failure names the golden and the files that differ.
/// </summary>
[Trait("Category", "Determinism")]
public sealed class DeterminismTests
{
    private static readonly string Suite = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden");

    public static TheoryData<string> Goldens()
    {
        TheoryData<string> data = [];
        foreach ((string name, _) in GoldenRunner.Discover(Suite, null))
        {
            data.Add(name);
        }

        return data;
    }

    [Fact]
    public void The_suite_holds_every_golden()
    {
        // The determinism cases cover the suite: every synthetic and curated golden (29 since T199).
        Assert.True(GoldenRunner.Discover(Suite, null).Count >= 29);
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task Compiling_a_golden_twice_writes_identical_artefacts_and_output_files(string golden)
    {
        GoldenOutcome outcome = Assert.Single(await new GoldenRunner().RunAsync(new GoldenRunOptions { Suite = Suite, Filter = golden, Twice = true }));

        Assert.True(outcome.Error is null, $"{golden}: compile failed (exit {(int)outcome.Exit}): {outcome.Error}");
        Assert.True(outcome.Deterministic, $"{golden}: differing between two runs: {string.Join(", ", outcome.Differences!)}");
    }
}
