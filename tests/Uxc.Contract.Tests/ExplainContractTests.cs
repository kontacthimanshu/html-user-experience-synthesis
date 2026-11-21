using System.Text.Json;
using System.Text.RegularExpressions;
using Uxc.Cli;
using Uxc.Core.Errors;
using Uxc.Testing;

namespace Uxc.Contract.Tests;

// The `uxc explain` contract (tasks.md T170; contracts/cli.md §5, run-artifacts.md `explanations.json`), written first for
// T171/T172: the human format follows the §5 sample's layout line by line, `--json` prints exactly the element's
// explanations.json entry with the documented fields, `--element` accepts px:, vom: and sem: ids, `--at x,y` resolves the
// top-most element at a point, and invalid requests exit 4. Carries the trait Story=US12 (all pass since T172).
[Trait("Story", "US12")]
public sealed partial class ExplainContractTests
{
    private static readonly string CliContract = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "specs", "001-pxr-ux-to-html", "contracts", "cli.md"));

    private static readonly Lazy<Task<string>> Login = new(async () =>
    {
        string output = Path.Combine(Path.GetTempPath(), "uxc-explain-contract-" + Guid.NewGuid().ToString("N"));
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(
            ["generate", "--internals", Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic", "mockup.png"), "--out", output, "--no-validate"],
            new StringWriter(), new StringWriter());
        Assert.True(exit is 0 or 1, $"compile exit {exit}");
        return output;
    });

    private static async Task<(int Exit, string Stdout, string Stderr)> Explain(params string[] args)
    {
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["explain", await Login.Value, .. args], stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    private static async Task<JsonElement> Explanations()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(await Login.Value, "artifacts", "explanations.json")));
        return doc.RootElement.GetProperty("payload").Clone();
    }

    // The email field: the login golden's TextInput (vom ids are deterministic; found by its box in the VOM).
    private static async Task<(string Vom, string Sem)> Email()
    {
        using JsonDocument vom = JsonDocument.Parse(File.ReadAllText(Path.Combine(await Login.Value, "artifacts", "vom.json")));
        string id = vom.RootElement.GetProperty("payload").GetProperty("elements").EnumerateArray()
            .Single(e => e.GetProperty("bounds") is var b && b.GetProperty("x").GetInt32() == 471 && b.GetProperty("y").GetInt32() == 347 && b.GetProperty("width").GetInt32() == 340)
            .GetProperty("id").GetString()!;
        return (id, id.Replace("vom:", "sem:", StringComparison.Ordinal));
    }

    // ---- The human format: the cli.md §5 layout --------------------------------------------------------------------------

    [GeneratedRegex(@"^vom:\d{5}  →  sem:\d{5}  Classified as: [A-Za-z]+   Confidence: \d\.\d{2} \((Confirmed|Probable|Ambiguous|Unknown)\)$")]
    private static partial Regex Header();

    [GeneratedRegex(@"^rule: [a-z0-9-]+@\d+\.\d+\.\d+$")]
    private static partial Regex RuleLine();

    [GeneratedRegex(@"^  \+ \d\.\d{2} [A-Za-z]+( +\S.*)?$")]
    private static partial Regex EvidenceLine();

    [GeneratedRegex(@"^  - \d\.\d{2} [A-Za-z]+( +\S.*)?$")]
    private static partial Regex CounterLine();

    [GeneratedRegex(@"^Competing: [A-Za-z]+ \d\.\d{2} \([A-Za-z]+\)(, [A-Za-z]+ \d\.\d{2} \([A-Za-z]+\))*$")]
    private static partial Regex CompetingLine();

    [GeneratedRegex(@"^Ledger: px:\d{5} [A-Za-z]+ → (sem|vom):\d{5}(; px:\d{5} [A-Za-z]+ → (sem|vom):\d{5})*$")]
    private static partial Regex LedgerLine();

    // Checks one explanation against the layout: header, rule, Evidence: block, Counter-evidence: block, Competing?, Ledger.
    private static void FollowsLayout(string[] lines, bool competing)
    {
        Assert.Matches(Header(), lines[0]);
        Assert.Matches(RuleLine(), lines[1]);
        Assert.Equal("Evidence:", lines[2]);
        int counter = Array.IndexOf(lines, "Counter-evidence:");
        Assert.True(counter > 2, "a Counter-evidence: block follows the evidence");
        Assert.All(lines[3..counter], l => Assert.Matches(EvidenceLine(), l));
        int next = Array.FindIndex(lines, counter + 1, l => !l.StartsWith("  ", StringComparison.Ordinal));
        Assert.All(lines[(counter + 1)..next], l => Assert.Matches(CounterLine(), l));
        if (competing)
        {
            Assert.Matches(CompetingLine(), lines[next++]);
        }

        Assert.Matches(LedgerLine(), lines[next]);
        Assert.Equal(next + 1, lines.Length);
    }

    [Fact]
    public void The_patterns_match_the_contract_sample()
    {
        // The §5 sample itself, its elided "  ..." line left out: the checks below hold the command to that layout.
        string sample = Regex.Match(CliContract, @"## 5\. `uxc explain`.*?```text\n.*?```.*?```text\n(?<s>.*?)```", RegexOptions.Singleline).Groups["s"].Value;
        string[] lines = [.. sample.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0 && l != "  ...")];

        FollowsLayout(lines, competing: true);
    }

    [Fact]
    public async Task The_human_format_follows_the_contract_layout()
    {
        (_, string sem) = await Email();

        (int exit, string stdout, string stderr) = await Explain("--element", sem, "--all-candidates");
        Assert.True(exit == 0, stderr);
        FollowsLayout(stdout.TrimEnd('\n').Split('\n').Select(l => l.TrimEnd('\r')).ToArray(), competing: true);
        Assert.Contains($"→  {sem}  Classified as: TextInput", stdout, StringComparison.Ordinal);

        (int plainExit, string plain, _) = await Explain("--element", sem);
        Assert.Equal(0, plainExit);
        FollowsLayout(plain.TrimEnd('\n').Split('\n').Select(l => l.TrimEnd('\r')).ToArray(), competing: false);   // no Competing: without --all-candidates
    }

    // ---- --json: the explanations.json entry ----------------------------------------------------------------------------

    [Fact]
    public async Task Json_output_is_the_elements_explanations_entry_with_the_documented_fields()
    {
        (_, string sem) = await Email();
        JsonElement entry = (await Explanations()).GetProperty(sem);

        (int exit, string stdout, string stderr) = await Explain("--element", sem, "--all-candidates", "--json");
        Assert.True(exit == 0, stderr);
        using JsonDocument printed = JsonDocument.Parse(stdout);
        Assert.Equal(JsonSerializer.Serialize(entry), JsonSerializer.Serialize(printed.RootElement));

        foreach (string field in (string[])["vomId", "type", "winner", "competing", "sourceRegions", "ledger", "overrides"])
        {
            Assert.True(entry.TryGetProperty(field, out _), $"explanations entry has no '{field}'");
        }

        JsonElement winner = entry.GetProperty("winner");
        foreach (string field in (string[])["type", "ruleId", "ruleVersion", "score", "state", "evidence", "counterEvidence"])
        {
            Assert.True(winner.TryGetProperty(field, out _), $"winner has no '{field}'");
        }

        Assert.All(winner.GetProperty("evidence").EnumerateArray().Concat(winner.GetProperty("counterEvidence").EnumerateArray()), x =>
        {
            foreach (string field in (string[])["feature", "value", "weight", "contribution", "detail"])
            {
                Assert.True(x.TryGetProperty(field, out _), $"evidence item has no '{field}'");
            }
        });
        Assert.All(entry.GetProperty("competing").EnumerateArray(), c =>
        {
            foreach (string field in (string[])["type", "ruleId", "ruleVersion", "score", "state"])
            {
                Assert.True(c.TryGetProperty(field, out _), $"competing candidate has no '{field}'");
            }
        });
    }

    // ---- --element ids and --at points ------------------------------------------------------------------------------------

    [Fact]
    public async Task An_element_may_be_named_by_its_px_vom_or_sem_id()
    {
        (string vom, string sem) = await Email();
        string px = (await Explanations()).GetProperty(sem).GetProperty("sourceRegions")[0].GetString()!;

        string[] firstLines = [.. await Task.WhenAll(new[] { sem, vom, px }.Select(async id => (await Explain("--element", id)).Stdout.Split('\n')[0]))];

        Assert.All(firstLines, l => Assert.StartsWith($"{vom}  →  {sem}", l, StringComparison.Ordinal));
    }

    [Fact]
    public async Task At_a_point_the_top_most_element_is_explained()
    {
        (string vom, string sem) = await Email();

        // Inside the email field, right of its text: the field itself, not the card or the page behind it.
        (int exit, string stdout, string stderr) = await Explain("--at", "800,366");
        Assert.True(exit == 0, stderr);
        Assert.StartsWith($"{vom}  →  {sem}", stdout, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--element", "sem:99999")]
    [InlineData("--at", "5000,5000")]
    [InlineData("--at", "not-a-point")]
    public async Task An_invalid_request_exits_4_and_says_why(string option, string value)
    {
        (int exit, string stdout, string stderr) = await Explain(option, value);

        Assert.Equal((int)ExitCode.InvalidRequest, exit);
        Assert.Empty(stdout);
        Assert.Contains(value, stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Neither_an_element_nor_a_point_is_an_invalid_request()
    {
        (int exit, _, string stderr) = await Explain();

        Assert.Equal((int)ExitCode.InvalidRequest, exit);
        Assert.Matches("(?i)--element|--at", stderr);
    }
}
