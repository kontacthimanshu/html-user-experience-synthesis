using System.Text.Json;
using System.Text.RegularExpressions;
using Uxc.Cli;
using Uxc.Testing;

namespace Uxc.Contract.Tests;

// The published (default) output of `uxc generate` (contracts/cli.md §9): without --internals a run writes the page, the
// conversion fidelity and the source map only, with no analysis artefact and no internal id that points into one.
public sealed partial class PublishedOutputContractTests
{
    private static readonly string Mockup = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic", "mockup.png");

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "uxc-published-" + Guid.NewGuid().ToString("N"));

    // One default run shared by the read-only checks.
    private static readonly Lazy<Task<(int Exit, string Stderr, string Output)>> Run = new(async () =>
    {
        string output = Path.Combine(Root, "shared");
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", Mockup, "--out", output], stdout, stderr);
        return (exit, stderr.ToString(), output);
    });

    private static async Task<string> Output()
    {
        (int exit, string stderr, string output) = await Run.Value;
        Assert.True(exit is 0 or 1, $"exit {exit}: {stderr}");
        return output;
    }

    [GeneratedRegex(@"\b(?:sem|vom|px|diff):\d{5}\b")]
    private static partial Regex InternalId();

    [Fact]
    public async Task Only_the_page_fidelity_and_source_map_are_written()
    {
        string output = await Output();
        string[] files = [.. Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(output, f).Replace('\\', '/'))
            .Where(f => !f.StartsWith("vendor/", StringComparison.Ordinal) && !f.StartsWith("fonts/", StringComparison.Ordinal) && !f.StartsWith("assets/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];
        Assert.Equal(
            [
                "artifacts/render/page-at-source-width.png", "artifacts/source-map.json", "artifacts/validation-report.json", "index.html", "input-mock-up.png",
                "reports/index.html", "reports/source-map.html", "reports/validation-report.html", "styles/uxc.css",
            ], files);
    }

    [Fact]
    public async Task The_fidelity_report_keeps_the_verdict_and_nothing_of_the_error_model()
    {
        string output = await Output();
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(output, "artifacts", "validation-report.json")));
        JsonElement p = doc.RootElement.GetProperty("payload");
        Assert.Equal(
            ["breakpoint", "breakpoints", "disclaimer", "hardGateFailures", "passed", "threshold", "unresolvedDifferences", "validated", "visualSimilarity"],
            p.EnumerateObject().Select(o => o.Name).Order(StringComparer.Ordinal));
        foreach (JsonElement d in p.GetProperty("unresolvedDifferences").EnumerateArray().Concat(p.GetProperty("hardGateFailures").EnumerateArray()))
        {
            Assert.All(d.EnumerateObject(), f => Assert.Contains(f.Name, new[] { "category", "region" }));
        }

        Assert.DoesNotMatch(InternalId(), doc.RootElement.GetRawText());
    }

    [Fact]
    public async Task The_source_map_keeps_what_the_name_editor_needs_and_no_internal_ids()
    {
        string output = await Output();
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(output, "artifacts", "source-map.json")));
        JsonElement[] entries = [.. doc.RootElement.GetProperty("payload").GetProperty("entries").EnumerateArray()];
        Assert.NotEmpty(entries);
        Assert.All(entries, e => Assert.All(e.EnumerateObject(), f => Assert.Contains(f.Name, new[] { "node", "id", "tag", "selector", "classes", "region" })));
        Assert.Contains(entries, e => e.TryGetProperty("region", out _));
        Assert.DoesNotMatch(InternalId(), doc.RootElement.GetRawText());
    }

    [Fact]
    public async Task The_stylesheet_has_no_source_map_comments()
    {
        string output = await Output();
        string css = File.ReadAllText(Path.Combine(output, "styles", "uxc.css"));
        Assert.DoesNotContain("/*", css, StringComparison.Ordinal);
        Assert.Contains("{", css, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_published_output_is_replaced_by_a_new_run_and_refused_by_validate()
    {
        string output = Path.Combine(Root, "replaced");
        StringWriter stdout = new(), stderr = new();
        Assert.True(await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", Mockup, "--out", output, "--no-validate"], stdout, stderr) is 0 or 1, stderr.ToString());
        stderr = new();
        Assert.True(await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", Mockup, "--out", output, "--no-validate"], stdout, stderr) is 0 or 1, stderr.ToString());

        stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["validate", output], new StringWriter(), stderr);
        Assert.Equal(4, exit);
        Assert.Contains("--internals", stderr.ToString(), StringComparison.Ordinal);
    }
}
