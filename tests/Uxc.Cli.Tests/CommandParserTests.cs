using System.Text.RegularExpressions;
using Uxc.Cli.CommandLine;
using Uxc.Core.Errors;
using Uxc.Testing;

namespace Uxc.Cli.Tests;

// The command-line parser and catalogue (tasks.md T053; contracts/cli.md §1–§7).
public sealed partial class CommandParserTests
{
    private static readonly CommandParser Parser = new(CommandCatalog.All);

    private static ParsedCommand Parse(params string[] args) => Parser.Parse(args);

    private static UsageException Refused(params string[] args) => Assert.Throws<UsageException>(() => Parser.Parse(args));

    // ---- The catalogue is the contract -------------------------------------------------------------------------

    [GeneratedRegex(@"```text\r?\n(?<body>.*?)```", RegexOptions.Singleline)]
    private static partial Regex CodeBlock();

    [GeneratedRegex(@"--([a-z][a-z-]*)")]
    private static partial Regex OptionName();

    // Each "uxc …" synopsis line of contracts/cli.md (continuation lines included), keyed by command name.
    private static Dictionary<string, HashSet<string>> ContractSynopses()
    {
        string cli = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "specs", "001-pxr-ux-to-html", "contracts", "cli.md"));
        Dictionary<string, HashSet<string>> synopses = new(StringComparer.Ordinal);
        foreach (Match block in CodeBlock().Matches(cli))
        {
            string? current = null;
            foreach (string raw in block.Groups["body"].Value.Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("uxc ", StringComparison.Ordinal))
                {
                    current = string.Join(' ', line.Split(' ').Skip(1).TakeWhile(w => w.Length > 0 && char.IsLetter(w[0])));
                    synopses.TryAdd(current, []);
                }
                else if (current is not null && !line.StartsWith('['))
                {
                    current = null;   // not a continuation line
                }

                if (current is not null)
                {
                    synopses[current].UnionWith(OptionName().Matches(line).Select(m => m.Groups[1].Value));
                }
            }
        }

        return synopses;
    }

    [Fact]
    public void The_catalogue_has_exactly_the_contract_commands()
    {
        Assert.Equal(ContractSynopses().Keys.Order(StringComparer.Ordinal), CommandCatalog.All.Select(c => c.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Each_command_has_exactly_the_contract_options_plus_json()
    {
        foreach ((string command, HashSet<string> contract) in ContractSynopses())
        {
            CommandSpec spec = CommandCatalog.All.Single(c => c.Name == command);
            HashSet<string> ours = [.. spec.AllOptions.Select(o => o.Name)];
            contract.Add("json");   // every command writes one JSON object with --json (contract introduction)

            Assert.True(ours.SetEquals(contract), $"{command}: catalogue [{string.Join(", ", ours.Order())}] vs contract [{string.Join(", ", contract.Order())}]");
        }
    }

    // ---- Successful parses -------------------------------------------------------------------------------------

    [Fact]
    public void Compile_takes_the_documented_defaults()
    {
        ParsedCommand c = Parse("generate", "mock.png", "--out", "out");

        Assert.Equal("generate", c.Name);
        Assert.Equal("mock.png", c.Argument("input"));
        Assert.Equal("out", c.Value("out"));
        Assert.Equal(1, c.Double("scale"));
        Assert.Equal(0.99, c.Double("threshold"));
        Assert.Equal(5, c.Int("max-iterations"));
        Assert.Equal("tesseract", c.Value("ocr"));
        Assert.True(c.Flag("deterministic"));
        Assert.False(c.Flag("no-validate"));
        Assert.False(c.Json);
        Assert.Empty(c.Values("rules"));
        Assert.False(c.Has("threshold"));
    }

    [Fact]
    public void Options_take_both_forms_repeat_split_and_negate_in_any_order()
    {
        ParsedCommand c = Parse("generate", "--rules", "a", "mock.PXR", "--out=o", "--rules=b", "--breakpoints", "sm, md,lg",
            "--threshold", "0.995", "--no-deterministic", "--ocr=none", "--json", "--force");

        Assert.Equal("mock.PXR", c.Argument("input"));
        Assert.Equal(["a", "b"], c.Values("rules"));
        Assert.Equal(["sm", "md", "lg"], c.Values("breakpoints"));
        Assert.Equal(0.995, c.Double("threshold"));
        Assert.False(c.Flag("deterministic"));
        Assert.Equal("none", c.Value("ocr"));
        Assert.True(c.Json);
        Assert.True(c.Flag("force"));
    }

    [Theory]
    [InlineData("analyze", "x.jpg", "--out", "o")]
    [InlineData("regenerate", "run")]
    [InlineData("validate", "run", "--accept-drift", "--threshold", "0.999")]
    [InlineData("explain", "run", "--element", "vom:00042", "--all-candidates")]
    [InlineData("explain", "run", "--at", "120,48")]
    [InlineData("rules", "list", "--rules", "custom")]
    [InlineData("rules", "validate", "a.rule.json", "dir")]
    [InlineData("golden", "run")]
    [InlineData("golden", "run", "suite", "--filter", "login-*", "--twice")]
    [InlineData("golden", "render", "fixture.html", "--out", "m.png", "--scale", "2")]
    public void Every_command_parses(params string[] args)
    {
        Assert.Equal(string.Join(' ', CommandCatalog.All.Single(c => c.Path.SequenceEqual(args.Take(c.Path.Count))).Path), Parse(args).Name);
    }

    [Fact]
    public void Rules_validate_takes_many_paths_and_double_dash_ends_options()
    {
        Assert.Equal(["a", "b", "--json"], Parse("rules", "validate", "a", "b", "--", "--json").Arguments("path"));
    }

    // ---- Refusals (exit 4) -------------------------------------------------------------------------------------

    [Theory]
    [InlineData("compiler")]
    [InlineData("rules")]
    [InlineData("golden", "bless")]
    public void Unknown_commands_are_refused_listing_the_commands(params string[] args)
    {
        UsageException e = Refused(args);

        Assert.Equal(ExitCode.InvalidRequest, e.ExitCode);
        Assert.Contains("generate", e.Required + string.Join(",", CommandCatalog.All.Select(c => c.Name)), StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_option_suggests_the_nearest()
    {
        UsageException e = Refused("generate", "m.png", "--out", "o", "--tresh", "1");

        Assert.Contains("unknown option --tresh", e.Found, StringComparison.Ordinal);
        Assert.Contains("did you mean --threshold?", e.Instead, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--threshold '2'", "generate", "m.png", "--out", "o", "--threshold", "2")]
    [InlineData("--threshold '-0.5'", "generate", "m.png", "--out", "o", "--threshold", "-0.5")]
    [InlineData("--scale '0'", "generate", "m.png", "--out", "o", "--scale", "0")]
    [InlineData("--max-iterations '-1'", "generate", "m.png", "--out", "o", "--max-iterations", "-1")]
    [InlineData("--ocr 'easyocr'", "generate", "m.png", "--out", "o", "--ocr", "easyocr")]
    [InlineData("--breakpoints 'huge'", "generate", "m.png", "--out", "o", "--breakpoints", "sm,huge")]
    [InlineData("--at '1;2'", "explain", "run", "--at", "1;2")]
    [InlineData("without --out", "generate", "m.png")]
    [InlineData("without <input>", "generate", "--out", "o")]
    [InlineData("without <fixture.html>", "golden", "render", "--out", "x.png")]
    [InlineData("without <path>", "rules", "validate")]
    [InlineData("unexpected argument 'extra'", "regenerate", "run", "extra")]
    [InlineData("--out given twice", "generate", "m.png", "--out", "a", "--out", "b")]
    [InlineData("--force=yes", "generate", "m.png", "--out", "o", "--force=yes")]
    [InlineData("--out without a value", "generate", "m.png", "--out")]
    [InlineData("needs exactly one of --element and --at", "explain", "run")]
    [InlineData("needs exactly one of --element and --at", "explain", "run", "--element", "vom:00001", "--at", "1,2")]
    [InlineData("'-o'", "generate", "m.png", "-o", "x")]
    public void Malformed_requests_are_refused_with_exit_4_naming_the_problem(string found, params string[] args)
    {
        UsageException e = Refused(args);

        Assert.Equal(ExitCode.InvalidRequest, e.ExitCode);
        Assert.Contains(found, e.Message, StringComparison.Ordinal);
        Assert.Contains("Found:", e.Message, StringComparison.Ordinal);
        Assert.Contains("Instead:", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_command_is_named_even_when_the_rest_does_not_parse()
    {
        Assert.Equal("golden render", Parser.CommandName(["golden", "render", "--bogus"]));
        Assert.Null(Parser.CommandName(["nope"]));
    }

    [Fact]
    public void Usage_lines_show_required_and_optional_parts()
    {
        Assert.Equal("uxc golden render <fixture.html> --out <out> [--scale <scale>] [--json]", CommandCatalog.All.Single(c => c.Name == "golden render").Usage());
        Assert.Equal("uxc rules validate <path>... [--json]", CommandCatalog.All.Single(c => c.Name == "rules validate").Usage());
    }
}
