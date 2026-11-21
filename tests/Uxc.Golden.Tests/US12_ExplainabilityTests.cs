using System.Collections.Concurrent;
using System.Text.Json;
using Uxc.Cli;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Golden.Tests.Harness;
using Uxc.Semantic.Model;
using Uxc.Testing;

namespace Uxc.Golden.Tests;

// Acceptance tests for spec US12 "Explain Every Semantic Inference" (tasks.md T169), scenarios 1–4: the real `uxc generate` and
// `uxc explain` on the login-basic golden (scenario 2 on unknown-widget, whose controls stay ambiguous), read back from the output.
//
//   1. A recognised control (the email field) is explained with its candidate type, score and state, evidence and
//      counter-evidence with contributions, rule id and version, source regions and ledger disposition.
//   2. A control left unresolved shows its competing candidates, sorted by score, each with its rule.
//   3. A threshold change in a copied rule (text-input, `confirmed` raised above the email field's score, version marked)
//      changes the classification, and the explanation names that rule and version.
//   4. Two runs of the same input give byte-identical explanations and classifications.
//
// Written first, per the tasks.md conventions: the full explanations.json (T171) and `uxc explain` (T172) arrive later, so
// most of these failed until then; all pass since T172. They carry the trait Story=US12; run the rest with --filter "Story!=US12".
[Trait("Story", "US12")]
public sealed class US12_ExplainabilityTests
{
    private static readonly string Login = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic");

    private static readonly string UnknownWidget = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "unknown-widget");

    private static readonly Box Email = new(471, 347, 340, 38);

    private sealed record Run(int Exit, string Stdout, string Stderr, string Out)
    {
        public CompiledRun Compiled { get; } = CompiledRun.Load(Out);

        public JsonElement Explanations
        {
            get
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Out, "artifacts", "explanations.json")));
                return doc.RootElement.GetProperty("payload").Clone();
            }
        }

        public override string ToString() => $"exit {Exit}; stderr: {Stderr.Trim()}";
    }

    private static readonly ConcurrentDictionary<string, Lazy<Task<Run>>> Runs = new(StringComparer.Ordinal);

    private static readonly Lazy<string> Root = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "uxc-us12-e2e");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        Directory.CreateDirectory(root);
        return root;
    });

    private static Task<Run> Compile(string key, params string[] options) => CompileGolden(key, Login, options);

    private static async Task<Run> CompileGolden(string key, string golden, params string[] options)
    {
        Run r = await Runs.GetOrAdd(key, _ => new(async () =>
        {
            string output = Path.Combine(Root.Value, key + "-" + Guid.NewGuid().ToString("N"));
            StringWriter stdout = new(), stderr = new();
            int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Path.Combine(golden, "mockup.png"), "--out", output, "--no-validate", .. options], stdout, stderr);
            return new Run(exit, stdout.ToString(), stderr.ToString(), output);
        })).Value;
        Assert.True(r.Exit is 0 or 1, r.ToString());
        return r;
    }

    private static async Task<(int Exit, string Stdout, string Stderr)> Explain(Run run, params string[] options)
    {
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["explain", run.Out, .. options], stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    private static ElementId VomAt(Run run, Box box) => run.Compiled.Output.Vom.Elements
        .Where(e => e.ParentId is not null && e.Bounds.IoU(box) >= 0.9).OrderByDescending(e => e.Bounds.IoU(box)).First().Id;

    private static ElementId SemOf(ElementId vom) => vom.WithStage(IdStage.Sem);

    // ---- Scenario 1: a recognised control is explained in full --------------------------------------------------------------

    [Fact]
    public async Task A_recognised_control_is_explained_with_its_evidence_rule_regions_and_ledger()
    {
        Run run = await Compile("base");
        ElementId sem = SemOf(VomAt(run, Email));
        JsonElement e = run.Explanations.GetProperty(sem.ToString());

        JsonElement winner = e.GetProperty("winner");
        Assert.Equal("TextInput", winner.GetProperty("type").GetString());
        Assert.InRange(winner.GetProperty("score").GetDouble(), 0.8, 1);
        Assert.Equal("Confirmed", winner.GetProperty("state").GetString());
        Assert.Equal("text-input", winner.GetProperty("ruleId").GetString());
        Assert.False(string.IsNullOrWhiteSpace(winner.GetProperty("ruleVersion").GetString()));
        Assert.NotEmpty(winner.GetProperty("evidence").EnumerateArray());
        Assert.All(winner.GetProperty("evidence").EnumerateArray(), x =>
        {
            Assert.False(string.IsNullOrWhiteSpace(x.GetProperty("feature").GetString()));
            _ = x.GetProperty("contribution").GetDouble();
        });
        _ = winner.GetProperty("counterEvidence");
        Assert.NotEmpty(e.GetProperty("sourceRegions").EnumerateArray());
        Assert.Contains("Classified", e.GetProperty("ledger").GetString(), StringComparison.Ordinal);

        (int exit, string stdout, string stderr) = await Explain(run, "--element", sem.ToString());
        Assert.True(exit == 0, stderr);
        Assert.Contains($"→  {sem}", stdout, StringComparison.Ordinal);
        Assert.Contains("Classified as: TextInput", stdout, StringComparison.Ordinal);
        Assert.Matches(@"rule: text-input@\d+\.\d+\.\d+", stdout);
        Assert.Contains("Evidence:", stdout, StringComparison.Ordinal);
        Assert.Contains("Counter-evidence:", stdout, StringComparison.Ordinal);
        Assert.Matches(@"Ledger: px:\d+ Classified → " + sem, stdout);
    }

    // ---- Scenario 2: competing candidates can be inspected ------------------------------------------------------------------

    [Fact]
    public async Task An_unresolved_control_shows_its_competing_candidates_sorted_by_score()
    {
        // login-basic has no ambiguous control left (every element is resolved); unknown-widget is made of them.
        Run run = await CompileGolden("ambiguous", UnknownWidget);
        SemanticControl unresolved = run.Compiled.Output.Model.Controls
            .Where(c => c.Type == ControlType.Unknown && run.Explanations.TryGetProperty(c.Id.ToString(), out JsonElement x) && x.GetProperty("competing").GetArrayLength() >= 2)
            .OrderBy(c => c.Id).FirstOrDefault()
            ?? throw new Xunit.Sdk.XunitException("unknown-widget has no unresolved control with competing candidates");
        JsonElement competing = run.Explanations.GetProperty(unresolved.Id.ToString()).GetProperty("competing");

        double[] scores = [.. competing.EnumerateArray().Select(c => c.GetProperty("score").GetDouble())];
        Assert.Equal(scores.OrderByDescending(s => s), scores);
        Assert.All(competing.EnumerateArray(), c =>
        {
            Assert.False(string.IsNullOrWhiteSpace(c.GetProperty("ruleId").GetString()));
            _ = c.GetProperty("state").GetString();
        });

        (int exit, string stdout, string stderr) = await Explain(run, "--element", unresolved.Id.ToString(), "--all-candidates");
        Assert.True(exit == 0, stderr);
        Assert.Contains("Competing:", stdout, StringComparison.Ordinal);
        Assert.Contains(competing[0].GetProperty("type").GetString()!, stdout, StringComparison.Ordinal);

        (int jsonExit, string json, _) = await Explain(run, "--element", unresolved.Id.ToString(), "--all-candidates", "--json");
        Assert.Equal(0, jsonExit);
        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.Equal(competing.GetArrayLength(), doc.RootElement.GetProperty("competing").GetArrayLength());
    }

    // ---- Scenario 3: a threshold change is traceable to the rule ------------------------------------------------------------

    [Fact]
    public async Task A_raised_threshold_in_a_copied_rule_changes_the_classification_and_names_that_rule_version()
    {
        Run baseline = await Compile("base");
        string rules = Path.Combine(Root.Value, "rules-raised");
        Directory.CreateDirectory(rules);
        string text = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "rules", "controls", "text-input.rule.json"));
        string edited = System.Text.RegularExpressions.Regex.Replace(text, "\"confirmed\":\\s*[0-9.]+", "\"confirmed\": 0.99");
        edited = System.Text.RegularExpressions.Regex.Replace(edited, "\"version\":\\s*\"[^\"]+\"", "\"version\": \"9.9.9\"");
        Assert.NotEqual(text, edited);
        File.WriteAllText(Path.Combine(rules, "text-input.rule.json"), edited);

        Run raised = await Compile("raised", "--rules", rules);
        ElementId sem = SemOf(VomAt(raised, Email));

        Assert.Equal(ControlType.TextInput, baseline.Compiled.Output.Model.Controls.Single(c => c.Id == SemOf(VomAt(baseline, Email))).Type);
        // The explanation names the copied rule's version on the text-input reading, now below its raised threshold; the field
        // is no longer a TextInput (unclassified, it may stay generic as a control or, holding its value text, as a container).
        JsonElement e = raised.Explanations.GetProperty(sem.ToString());
        Assert.NotEqual("TextInput", e.GetProperty("type").GetString());
        JsonElement reading = e.GetProperty("competing").EnumerateArray().Concat(e.TryGetProperty("winner", out JsonElement w) && w.ValueKind == JsonValueKind.Object ? [w] : [])
            .Single(c => c.GetProperty("ruleId").GetString() == "text-input");
        Assert.Equal("9.9.9", reading.GetProperty("ruleVersion").GetString());
        Assert.NotEqual("Confirmed", reading.GetProperty("state").GetString());

        // And the run records which rules it used: the rule digest differs from the baseline's.
        Assert.NotEqual(Digest(baseline), Digest(raised));
    }

    private static string Digest(Run run)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(run.Out, "artifacts", "run-manifest.json")));
        return doc.RootElement.GetProperty("payload").GetProperty("digests").GetProperty("rules").GetString()!;
    }

    // ---- Scenario 4: deterministic explanations -----------------------------------------------------------------------------

    [Fact]
    public async Task Two_runs_give_identical_explanations_and_classifications()
    {
        Run first = await Compile("base"), second = await Compile("again");

        Assert.Equal(File.ReadAllBytes(Path.Combine(first.Out, "artifacts", "explanations.json")), File.ReadAllBytes(Path.Combine(second.Out, "artifacts", "explanations.json")));
        Assert.Equal(File.ReadAllBytes(Path.Combine(first.Out, "artifacts", "candidates.json")), File.ReadAllBytes(Path.Combine(second.Out, "artifacts", "candidates.json")));
        Assert.Equal(first.Compiled.Output.Model.Controls.Select(c => (c.Id, c.Type, c.Confidence.State)), second.Compiled.Output.Model.Controls.Select(c => (c.Id, c.Type, c.Confidence.State)));
    }
}
