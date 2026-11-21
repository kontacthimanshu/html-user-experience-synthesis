using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uxc.Cli;
using Uxc.Cli.CommandLine;
using Uxc.Testing;

namespace Uxc.Contract.Tests;

// `uxc generate` against contracts/cli.md §1 and run-artifacts.md §4 (tasks.md T059). The option table and the NOT VALIDATED
// text are read from the contract itself, so the tests follow the document rather than a copy of it.
//
// Option parsing passes today. The behaviour tests run the real command and are written first (tasks.md conventions):
// they carry Story=US1 and fail until T078 implements `uxc generate`; run the rest with --filter "Story!=US1".
public sealed partial class CliCompileContractTests : IDisposable
{
    private static readonly string CliContract = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "specs", "001-pxr-ux-to-html", "contracts", "cli.md"));

    private static readonly string Mockup = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic", "mockup.png");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-compile-contract-" + Guid.NewGuid().ToString("N"));

    public CliCompileContractTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static CommandSpec Compile => CommandCatalog.All.Single(c => c.Name == "generate");

    private static ParsedCommand Parse(params string[] args) => new CommandParser(CommandCatalog.All).Parse(["generate", .. args]);

    private static async Task<(int Exit, string Out, string Err)> Run(params string[] args)
    {
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", .. args], stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    // ---- The §1 option table --------------------------------------------------------------------------------------

    [GeneratedRegex(@"^\| `--(?<name>[a-z-]+)` \| (?<default>[^|]+?) \|", RegexOptions.Multiline)]
    private static partial Regex OptionRow();

    private static Dictionary<string, string> ContractDefaults()
    {
        string section = CliContract[CliContract.IndexOf("## 1. `uxc generate`", StringComparison.Ordinal)..CliContract.IndexOf("## 2.", StringComparison.Ordinal)];
        return OptionRow().Matches(section).ToDictionary(m => m.Groups["name"].Value, m => m.Groups["default"].Value.Replace("`", string.Empty, StringComparison.Ordinal).Trim(), StringComparer.Ordinal);
    }

    [Fact]
    public void Every_option_in_the_contract_table_is_a_compile_option()
    {
        Dictionary<string, string> table = ContractDefaults();

        Assert.True(table.Count >= 15, $"only {table.Count} rows parsed from the §1 table");
        Assert.All(table.Keys, name => Assert.Contains(Compile.AllOptions, o => o.Name == name));
    }

    [Fact]
    public void Defaults_are_the_contracts_defaults()
    {
        ParsedCommand bare = Parse("mock.png", "--out", "o");

        foreach ((string name, string documented) in ContractDefaults())
        {
            OptionSpec option = Compile.AllOptions.Single(o => o.Name == name);
            switch (documented)
            {
                case "required":
                    Assert.True(option.Required, $"--{name} is documented as required");
                    break;
                case "on":
                    Assert.True(bare.Flag(name), $"--{name} is documented as on by default");
                    break;
                case "off":
                    Assert.Equal(OptionKind.Flag, option.Kind);
                    Assert.False(bare.Flag(name), $"--{name} is documented as off by default");
                    break;
                case "none" or "built-in defaults" or "built-in rules/":
                    Assert.False(bare.Has(name));
                    Assert.True(option.Default is null, $"--{name} is documented with no value by default");
                    break;
                default:
                    Assert.True(string.Equals(bare.Value(name), documented, StringComparison.Ordinal)
                        || double.TryParse(documented, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && bare.Double(name) == d,
                        $"--{name}: default '{bare.Value(name)}', documented '{documented}'");
                    break;
            }
        }
    }

    [Fact]
    public void Every_documented_option_parses_with_a_value_of_its_kind()
    {
        ParsedCommand c = Parse(
            "mock.pxr", "--out", "o", "--scale", "2", "--config", "c.json", "--rules", "r1", "--rules", "r2", "--overrides", "ov.json",
            "--threshold", "0.995", "--no-validate", "--no-correct", "--max-iterations", "3", "--breakpoints", "sm,md,lg",
            "--interactive", "--ocr", "none", "--diagnostics", "--minify", "--no-deterministic", "--force", "--json");

        Assert.Equal((2.0, "c.json", "ov.json", 0.995, 3, "none"), (c.Double("scale")!.Value, c.Value("config"), c.Value("overrides"), c.Double("threshold")!.Value, c.Int("max-iterations")!.Value, c.Value("ocr")));
        Assert.Equal(["r1", "r2"], c.Values("rules"));
        Assert.Equal(["sm", "md", "lg"], c.Values("breakpoints"));
        Assert.All(new[] { "no-validate", "no-correct", "interactive", "diagnostics", "minify", "force", "json" }, f => Assert.True(c.Flag(f), f));
        Assert.False(c.Flag("deterministic"));
    }

    [Theory]
    [InlineData("--threshold", "1.01")]
    [InlineData("--threshold", "x")]
    [InlineData("--max-iterations", "-1")]
    [InlineData("--ocr", "paddle")]
    [InlineData("--scale", "0")]
    public async Task Out_of_contract_values_exit_4(string option, string value)
    {
        (int exit, _, string err) = await Run(Mockup, "--out", Path.Combine(_root, "o"), option, value);

        Assert.Equal(4, exit);
        Assert.Contains(option, err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_out_exits_4_and_an_unsupported_input_format_exits_2()
    {
        Assert.Equal(4, (await Run(Mockup)).Exit);
        // A format refusal is an input refusal (cli.md §8: exit 2, naming the supported formats), not a malformed request.
        string svg = Path.Combine(_root, "logo.svg");
        Directory.CreateDirectory(_root);
        File.WriteAllText(svg, "<svg xmlns=\"http://www.w3.org/2000/svg\"/>");
        (int exit, _, string err) = await Run(svg, "--out", Path.Combine(_root, "o"));
        Assert.Equal(2, exit);
        Assert.Contains("PNG", err, StringComparison.Ordinal);
    }

    // ---- Behaviour of the command (written first: fails until T078) -----------------------------------------------

    [Fact]
    [Trait("Story", "US1")]
    public async Task An_existing_out_directory_without_force_exits_4_and_is_left_untouched()
    {
        string output = Path.Combine(_root, "existing");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "keep.txt"), "mine");

        (int exit, _, string err) = await Run(Mockup, "--out", output);

        Assert.True(exit == 4, $"exit {exit}: {err}");
        Assert.Contains("--force", err, StringComparison.Ordinal);
        Assert.Equal(["keep.txt"], Directory.EnumerateFileSystemEntries(output).Select(Path.GetFileName));
    }

    [Fact]
    [Trait("Story", "US1")]
    public async Task Force_replaces_an_existing_out_directory()
    {
        string output = Path.Combine(_root, "replaced");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "stale.txt"), "old");

        (int exit, _, string err) = await Run(Mockup, "--out", output, "--force");

        Assert.True(exit is 0 or 1, $"exit {exit}: {err}");
        Assert.False(File.Exists(Path.Combine(output, "stale.txt")));
        Assert.True(File.Exists(Path.Combine(output, "index.html")));
    }

    [Fact]
    [Trait("Story", "US1")]
    public async Task Json_emits_exactly_one_object_describing_the_run()
    {
        (int exit, string stdout, string err) = await Run(Mockup, "--out", Path.Combine(_root, "json"), "--json");

        Assert.True(exit is 0 or 1, $"exit {exit}: {err}");
        using JsonDocument doc = JsonDocument.Parse(stdout);   // throws on anything after the one value
        JsonElement o = doc.RootElement;
        Assert.Equal(JsonValueKind.Object, o.ValueKind);
        Assert.Equal(("generate", exit, exit == 0 ? "accepted" : "notAccepted"), (o.GetProperty("command").GetString(), o.GetProperty("exitCode").GetInt32(), o.GetProperty("status").GetString()));
        Assert.Equal(JsonValueKind.Object, o.GetProperty("data").ValueKind);
    }

    // The NOT VALIDATED notice, verbatim from the --no-validate row of the §1 table.
    [GeneratedRegex(@"`(?<notice>NOT VALIDATED[^`]+)`")]
    private static partial Regex NotValidated();

    [Fact]
    public void The_not_validated_notice_is_read_from_the_contract()
    {
        Assert.StartsWith("NOT VALIDATED — output has not been browser-rendered", NotValidated().Match(CliContract).Groups["notice"].Value, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Story", "US1")]
    public async Task No_validate_produces_an_unmeasured_report_that_is_never_accepted()
    {
        string output = Path.Combine(_root, "unvalidated");
        string notice = NotValidated().Match(CliContract).Groups["notice"].Value;

        (int exit, string stdout, string err) = await Run(Mockup, "--out", output, "--no-validate");

        Assert.True(exit == 1, $"exit {exit}: {err}");   // can never be Accepted
        Assert.StartsWith(notice, stdout.TrimStart(), StringComparison.Ordinal);   // the report begins with the notice

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "artifacts", "validation-report.json")));
        JsonElement report = doc.RootElement.GetProperty("payload");
        Assert.False(report.GetProperty("validated").GetBoolean());
        Assert.False(report.GetProperty("passed").GetBoolean());
        Assert.Equal(notice, report.GetProperty("notice").GetString());
        Assert.True(!report.TryGetProperty("visualSimilarity", out JsonElement s) || s.ValueKind == JsonValueKind.Null, "an unvalidated run reports no measured similarity");
        Assert.False(Directory.Exists(Path.Combine(output, "artifacts", "render")), "nothing is rendered without validation");
    }
}
