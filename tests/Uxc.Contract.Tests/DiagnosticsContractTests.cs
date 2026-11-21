using System.Text.Json;
using Uxc.Cli;
using Uxc.Testing;

namespace Uxc.Contract.Tests;

// `uxc generate --diagnostics` against contracts/run-artifacts.md §7 and cli.md §9 (tasks.md T173; FR-182/183): the overlays
// land in diagnostics/ with index.html, the run manifest records them, and nothing of them reaches the production files.
public sealed class DiagnosticsContractTests : IDisposable
{
    private static readonly string Mockup = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic", "mockup.png");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-diagnostics-contract-" + Guid.NewGuid().ToString("N"));

    public DiagnosticsContractTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private async Task<string> Compile(string name, params string[] options)
    {
        string output = Path.Combine(_root, name);
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Mockup, "--out", output, "--no-validate", .. options], stdout, stderr);
        Assert.True(exit is 0 or 1, stderr.ToString());
        return output;
    }

    [Fact]
    public async Task Diagnostics_are_written_apart_from_the_production_output_and_only_on_request()
    {
        string with = await Compile("with", "--diagnostics");
        string without = await Compile("without");

        string[] expected = ["alignment.png", "boundaries-explicit.png", "boundaries-latent.png", "classifications.png", "containers.png", "index.html", "layout-groups.png", "primitive-ids.png", "unknown-regions.png"];
        Assert.Equal(expected, Directory.GetFiles(Path.Combine(with, "diagnostics")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.False(Directory.Exists(Path.Combine(without, "diagnostics")));

        // The production files are the same with or without diagnostics, and never point at them.
        foreach (string file in (string[])["index.html", "styles/uxc.css"])
        {
            string text = File.ReadAllText(Path.Combine(with, file));
            Assert.DoesNotContain("diagnostics", text, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(File.ReadAllText(Path.Combine(without, file)), text);
        }

        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(with, "artifacts", "run-manifest.json")));
        JsonElement stage = manifest.RootElement.GetProperty("payload").GetProperty("stages").EnumerateArray().Single(s => s.GetProperty("name").GetString() == "diagnostics");
        Assert.Contains("diagnostics/index.html", stage.GetProperty("artefacts").EnumerateArray().Select(a => a.GetString()));
    }
}
