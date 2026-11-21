using System.Text.Json;
using Uxc.Cli;
using Uxc.Core.Errors;
using Uxc.Testing;

namespace Uxc.Contract.Tests;

// `uxc analyze` against contracts/cli.md §2 (tasks.md T174): it stops after the Semantic UI Model and writes artifacts/ only
// (no HTML, no styles, no validation), the same artefacts a compile writes up to the model, optional diagnostics, and an output
// that `uxc explain` reads.
public sealed class AnalyzeContractTests : IDisposable
{
    private static readonly string Mockup = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic", "mockup.png");

    private static readonly string[] ModelArtefacts =
        ["candidates.json", "design-tokens.json", "explanations.json", "layout.json", "ledger.json", "semantic-model.json", "source.pxr", "spatial-graph.json", "vom.json"];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-analyze-contract-" + Guid.NewGuid().ToString("N"));

    public AnalyzeContractTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static async Task<(int Exit, string Out, string Err)> Run(params string[] args)
    {
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(args, stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    [Fact]
    public async Task Analyze_writes_the_model_artefacts_only_and_they_match_a_compiles()
    {
        string analyzed = Path.Combine(_root, "analyzed"), compiled = Path.Combine(_root, "compiled");
        (int exit, string stdout, string stderr) = await Run("analyze", Mockup, "--out", analyzed);
        Assert.True(exit == 0, stderr);
        Assert.Contains("Analysis only", stdout, StringComparison.Ordinal);
        Assert.True((await Run("generate", "--internals", Mockup, "--out", compiled, "--no-validate")).Exit is 0 or 1);

        // artifacts/ and their report pages only: no page, no styles, no assets, no vendored files, no validation report or renders.
        Assert.Equal(["artifacts", "reports"], Directory.GetFileSystemEntries(analyzed).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.False(File.Exists(Path.Combine(analyzed, "reports", "validation-report.html")), "no fidelity page without a validation");
        string[] written = [.. Directory.GetFiles(Path.Combine(analyzed, "artifacts"), "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Path.Combine(analyzed, "artifacts"), f).Replace('\\', '/')).Order(StringComparer.Ordinal)];
        Assert.Equal(ModelArtefacts.Append("run-manifest.json").Order(StringComparer.Ordinal), written);

        // The same analysis as a compile's: every model artefact is byte-identical.
        Assert.All(ModelArtefacts, f => Assert.Equal(File.ReadAllBytes(Path.Combine(compiled, "artifacts", f)), File.ReadAllBytes(Path.Combine(analyzed, "artifacts", f))));

        // The manifest records the stages run, none past the model.
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(analyzed, "artifacts", "run-manifest.json")));
        string[] stages = [.. manifest.RootElement.GetProperty("payload").GetProperty("stages").EnumerateArray().Select(s => s.GetProperty("name").GetString()!)];
        Assert.Contains("semantic", stages);
        Assert.DoesNotContain("generate", stages);
        Assert.DoesNotContain("validate", stages);
    }

    [Fact]
    public async Task Diagnostics_are_written_on_request_and_explain_reads_the_output()
    {
        string output = Path.Combine(_root, "diag");
        Assert.Equal(0, (await Run("analyze", Mockup, "--out", output, "--diagnostics")).Exit);

        Assert.True(File.Exists(Path.Combine(output, "diagnostics", "index.html")));
        Assert.True(File.Exists(Path.Combine(output, "diagnostics", "classifications.png")));
        Assert.False(File.Exists(Path.Combine(output, "diagnostics", "differences-source.png")), "nothing was validated");

        (int exit, string stdout, string stderr) = await Run("explain", output, "--at", "800,366");
        Assert.True(exit == 0, stderr);
        Assert.Contains("Classified as: TextInput", stdout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_earlier_output_is_replaced_other_content_is_refused_and_json_reports_one_object()
    {
        string output = Path.Combine(_root, "twice");
        (int exit, string json, _) = await Run("analyze", Mockup, "--out", output, "--json");
        Assert.Equal(0, exit);
        using (JsonDocument doc = JsonDocument.Parse(json))
        {
            JsonElement data = doc.RootElement.GetProperty("data");
            Assert.Equal(("analyze", true), (doc.RootElement.GetProperty("command").GetString(), data.GetProperty("ledgerComplete").GetBoolean()));
            Assert.True(data.GetProperty("controls").GetInt32() > 0);
        }

        Assert.Equal(0, (await Run("analyze", Mockup, "--out", output)).Exit);

        string other = Path.Combine(_root, "other");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "keep.txt"), "mine");
        Assert.Equal((int)ExitCode.InvalidRequest, (await Run("analyze", Mockup, "--out", other)).Exit);
        Assert.Equal(0, (await Run("analyze", Mockup, "--out", other, "--force")).Exit);
    }
}
