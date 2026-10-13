using Uxc.Cli.CommandLine;
using Uxc.Cli.Commands;
using Uxc.Cli.Pipeline;

namespace Uxc.Cli.Tests.Commands;

// uxc analyze (tasks.md T174; contracts/cli.md §2): option mapping and the deferred --overrides. The end-to-end behaviour is
// covered by AnalyzeContractTests.
public sealed class AnalyzeCommandTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "uxc-analyze-command-" + Guid.NewGuid().ToString("N"));

    public AnalyzeCommandTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static ParsedCommand Parse(params string[] args) => new CommandParser(CommandCatalog.All).Parse(["analyze", .. args]);

    [Fact]
    public void The_options_reach_the_pipeline_and_nothing_is_validated()
    {
        CompileOptions o = AnalyzeCommand.Options(Parse("m.png", "--out", "o", "--scale", "2", "--rules", "r1", "--rules", "r2", "--diagnostics"));

        Assert.Equal(("m.png", "o", 2.0), (o.Input, o.Out, o.Scale));
        Assert.Equal(["r1", "r2"], o.RuleDirectories);
        Assert.Equal((false, false, true), (o.Validate, o.Correct, o.Diagnostics));
        Assert.False(AnalyzeCommand.Options(Parse("m.png", "--out", "o")).Diagnostics);
    }

    [Fact]
    public async Task An_unreadable_overrides_file_exits_4_before_any_analysis()
    {
        // T197: --overrides is read while the options are built, so a bad file is refused before the input is even opened.
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["analyze", "m.png", "--out", Path.Combine(_dir, "o"), "--overrides", Path.Combine(_dir, "ov.json")], stdout, stderr);

        Assert.Equal(4, exit);
        Assert.Contains("ov.json", stderr.ToString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_dir, "o")));
    }
}
