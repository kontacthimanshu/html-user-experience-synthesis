using System.Text.Json;
using Uxc.Cli.Commands;
using Uxc.Cli.Output;
using Uxc.Cli.Pipeline;
using Uxc.Core.Errors;
using Uxc.Core.Run;
using Uxc.Core.Serialization;
using Uxc.Testing;
using Uxc.Validation;

namespace Uxc.Cli.Tests.Pipeline;

/// <summary>
/// <c>uxc golden run</c> (tasks.md T201; contracts/cli.md §7): goldens are found by their <c>expected.json</c> and
/// <c>mockup.png</c> and filtered by a glob; two runs are compared file by file, the run manifest without its stage durations;
/// the report gives one line per golden and exits 0 only when every golden is accepted and deterministic; and a real suite of
/// one golden runs end to end, twice, deterministically.
/// </summary>
public sealed class GoldenRunnerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-goldenrun-" + Guid.NewGuid().ToString("N"));

    public GoldenRunnerTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Golden(string name, bool png = true)
    {
        string dir = Path.Combine(_root, "suite", name.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "expected.json"), "{}");
        if (png)
        {
            File.WriteAllBytes(Path.Combine(dir, "mockup.png"), [0]);
        }

        return dir;
    }

    [Fact]
    public void Goldens_are_the_directories_with_expectations_and_a_mockup_in_name_order()
    {
        Golden("synthetic/login-basic");
        Golden("synthetic/form-card");
        Golden("curated/projectmock");
        Golden("synthetic/no-mockup", png: false);

        Assert.Equal(["curated/projectmock", "synthetic/form-card", "synthetic/login-basic"],
            GoldenRunner.Discover(Path.Combine(_root, "suite"), null).Select(g => g.Name));
    }

    [Theory]
    [InlineData("login-*", new[] { "synthetic/login-basic" })]
    [InlineData("synthetic/*", new[] { "synthetic/form-card", "synthetic/login-basic" })]
    [InlineData("*FORM*", new[] { "synthetic/form-card" })]
    [InlineData("?urated/*", new[] { "curated/projectmock" })]
    public void The_filter_is_a_glob_over_the_name_or_its_last_segment(string filter, string[] names)
    {
        Golden("synthetic/login-basic");
        Golden("synthetic/form-card");
        Golden("curated/projectmock");

        Assert.Equal(names, GoldenRunner.Discover(Path.Combine(_root, "suite"), filter).Select(g => g.Name));
    }

    [Fact]
    public void A_missing_suite_or_a_filter_matching_nothing_is_refused()
    {
        Golden("synthetic/login-basic");

        Assert.Equal(ExitCode.InvalidRequest, Assert.Throws<UxcRefusal>(() => GoldenRunner.Discover(Path.Combine(_root, "nowhere"), null)).ExitCode);
        Assert.Equal(ExitCode.InvalidRequest, Assert.Throws<UxcRefusal>(() => GoldenRunner.Discover(Path.Combine(_root, "suite"), "dashboard")).ExitCode);
    }

    [Fact]
    public void Two_runs_differ_only_where_a_file_differs_and_stage_durations_do_not_count()
    {
        string a = Path.Combine(_root, "a"), b = Path.Combine(_root, "b");
        foreach (string dir in new[] { a, b })
        {
            Directory.CreateDirectory(Path.Combine(dir, "artifacts"));
            File.WriteAllText(Path.Combine(dir, "index.html"), "<p>same</p>");
        }

        File.WriteAllBytes(Path.Combine(a, "artifacts", "run-manifest.json"), Manifest(12));
        File.WriteAllBytes(Path.Combine(b, "artifacts", "run-manifest.json"), Manifest(9876));
        Assert.Empty(GoldenRunner.Compare(a, b));

        File.WriteAllText(Path.Combine(b, "index.html"), "<p>other</p>");
        File.WriteAllText(Path.Combine(b, "extra.css"), "p{}");
        Assert.Equal(["extra.css", "index.html"], GoldenRunner.Compare(a, b));
    }

    private static byte[] Manifest(long durationMs)
    {
        string digest = "sha256:" + new string('0', 64);
        RunManifest manifest = new()
        {
            Deterministic = true,
            Digests = new() { Config = digest, Fonts = digest, Overrides = null, Rules = digest },
            Inputs = new() { Mockup = digest, Pxr = digest, ScaleFactor = 1 },
            Versions = new() { Bootstrap = "5.3.8", BootstrapIcons = "1.13.1", Chrome = "153.0.8010.52", CssimgCommit = "876c7ce", Ocr = "tesseract", Traineddata = digest, Uxc = "0.1.0" },
            Stages = [new() { Name = "ingest", DurationMs = durationMs, Artefacts = ["artifacts/source.pxr"] }],
        };
        return CanonicalJson.SerializeToUtf8Bytes(new ArtifactEnvelope<RunManifest>
        {
            Schema = RunManifest.SchemaId, RunId = "r-1", ProducedBy = "uxc test", InputDigest = digest, Payload = manifest,
        });
    }

    [Fact]
    public void The_report_gives_a_line_per_golden_and_exits_0_only_when_every_golden_is_accepted_and_deterministic()
    {
        SemanticAccuracyReport accuracy = new("expected.json", [new TypeAccuracy("Button", 2, 2, 4, 0.5, 1), new TypeAccuracy("Label", 1, 2, 1, 1, 0.5)]);
        GoldenOutcome good = new("synthetic/a", ExitCode.Success, null, 0.9931, 0.99, accuracy, true, 12_300, []);

        CommandResult ok = GoldenRunCommand.Result([good], twice: true);
        Assert.Equal(ExitCode.Success, ok.ExitCode);
        Assert.Equal("synthetic/a: similarity 0.9931 (accepted); semantic P 0.60 R 0.75; ledger complete; 12.3 s; deterministic", ok.Lines[0]);

        GoldenOutcome drifting = good with { Name = "synthetic/b", Differences = ["styles/uxc.css"] };
        GoldenOutcome failed = new("synthetic/c", ExitCode.LedgerViolation, "a region would have been lost", null, 0, null, false, 800, null);
        CommandResult bad = GoldenRunCommand.Result([good, drifting, failed], twice: true);
        Assert.Equal(ExitCode.NotAccepted, bad.ExitCode);
        Assert.Contains("NOT deterministic (1 file(s) differ)", bad.Lines[1], StringComparison.Ordinal);
        Assert.Equal("synthetic/c: failed (exit 3) after 0.8 s", bad.Lines[2]);
        Assert.Equal("Goldens: 3; accepted 2; not accepted 0; failed 1; non-deterministic 1.", bad.Lines[3]);
        Assert.Contains("synthetic/c: a region would have been lost", bad.Warnings);
        Assert.Contains("synthetic/b: differing between runs: styles/uxc.css", bad.Warnings);
    }

    [Fact]
    public async Task A_suite_of_one_golden_runs_twice_end_to_end_deterministically()
    {
        string source = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic");
        string dir = Golden("synthetic/login-basic");
        File.Copy(Path.Combine(source, "expected.json"), Path.Combine(dir, "expected.json"), overwrite: true);
        File.Copy(Path.Combine(source, "mockup.png"), Path.Combine(dir, "mockup.png"), overwrite: true);

        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["golden", "run", Path.Combine(_root, "suite"), "--twice", "--json"], stdout, stderr);

        Assert.True(exit is 0 or 1, $"exit {exit}: {stderr}");
        using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
        JsonElement golden = Assert.Single(doc.RootElement.GetProperty("data").GetProperty("goldens").EnumerateArray().ToList());
        Assert.Equal("synthetic/login-basic", golden.GetProperty("name").GetString());
        Assert.True(golden.GetProperty("deterministic").GetBoolean(), golden.GetProperty("differences").ToString());
        Assert.True(golden.GetProperty("ledgerComplete").GetBoolean());
        Assert.InRange(golden.GetProperty("visualSimilarity").GetDouble(), 0, 1);
        Assert.NotEmpty(golden.GetProperty("semanticAccuracy").EnumerateArray());
    }
}
