using System.Text.Json;
using Uxc.Core.Errors;
using Uxc.Grammar.Rules;
using Uxc.Testing;

namespace Uxc.Grammar.Tests.Rules;

// RuleLoader and GrammarRule tests (written first, for tasks.md T039).
public sealed class RuleLoaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-rules-" + Guid.NewGuid().ToString("N"));

    public RuleLoaderTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Dir(string name)
    {
        string path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static string Write(string dir, string relative, string json)
    {
        string path = Path.Combine(dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
        return Path.GetFullPath(path);
    }

    private static string Minimal(string id, string kind = "control", string extra = "") => $$"""
        {
          "id": "{{id}}", "version": "1.0.0", "target": "T{{id}}", "kind": "{{kind}}", {{extra}}
          "appliesTo": ["Rectangle"],
          "evidence": [{ "feature": "rectangleLike", "weight": 0.5 }],
          "thresholds": { "probable": 0.6, "confirmed": 0.8 }
        }
        """;

    [Fact]
    public void Every_schema_field_is_read_with_defaults_applied()
    {
        string dir = Dir("full");
        Write(dir, "controls/select.rule.json", """
            {
              "id": "select", "version": "1.2.3", "target": "Select", "kind": "control", "priority": 4, "interactive": true,
              "appliesTo": ["Rectangle", "RoundedRectangle", "Latent"],
              "requires": [{ "feature": "rectangleLike", "min": 0.7, "params": { "maxRadius": 12 } }],
              "evidence": [{ "feature": "selectIndicatorRight", "weight": 0.4 }, { "feature": "labelAbove", "weight": 0.2 }],
              "counterEvidence": [{ "feature": "centeredContent", "weight": 0.25 }],
              "thresholds": { "probable": 0.55, "confirmed": 0.85, "ambiguityMargin": 0.1 },
              "tolerances": { "chevronWidth": 0.6, "insetPx": 4 },
              "resolution": { "relativeTo": "siblingMedian", "allowAbsolutePx": false },
              "states": [{ "state": "open", "when": { "feature": "dropdownListBelow" }, "value": true }],
              "propagation": { "enabled": false, "minSimilarity": 0.95, "bonus": 0.05, "maxCounterEvidence": 0.1 },
              "description": "A drop-down select."
            }
            """);

        GrammarRule r = new RuleLoader().Load([dir]).Rules.Single().Rule;

        Assert.Equal(("select", "1.2.3", "Select", RuleKind.Control, 4, true), (r.Id, r.Version, r.Target, r.Kind, r.Priority, r.Interactive));
        Assert.Equal([RuleTarget.Rectangle, RuleTarget.RoundedRectangle, RuleTarget.Latent], r.AppliesTo);
        FeatureRef requires = Assert.Single(r.Requires);
        Assert.Equal(("rectangleLike", 0.7), (requires.Feature, requires.EffectiveMin));
        Assert.Equal(12, requires.Params!["maxRadius"].GetInt32());
        Assert.Equal([("selectIndicatorRight", 0.4), ("labelAbove", 0.2)], r.Evidence.Select(e => (e.Feature, e.Weight)));
        Assert.Equal(0.25, Assert.Single(r.CounterEvidence).Weight);
        Assert.Equal((0.55, 0.85, 0.1), (r.Thresholds.Probable, r.Thresholds.Confirmed, r.Thresholds.AmbiguityMargin));
        Assert.Equal(4, r.Tolerances["insetPx"]);
        Assert.Equal((RelativeTo.SiblingMedian, false), (r.Resolution.RelativeTo, r.Resolution.AllowAbsolutePx));
        StateRule state = Assert.Single(r.States);
        Assert.Equal(("open", "dropdownListBelow", JsonValueKind.True), (state.State, state.When.Feature, state.Value!.Value.ValueKind));
        Assert.Equal((false, 0.95, 0.05, 0.1), (r.Propagation.Enabled, r.Propagation.MinSimilarity, r.Propagation.Bonus, r.Propagation.MaxCounterEvidence));
        Assert.Equal("A drop-down select.", r.Description);
    }

    [Fact]
    public void Omitted_optional_fields_take_the_schema_defaults()
    {
        string dir = Dir("defaults");
        Write(dir, "x.rule.json", """
            { "id": "x", "version": "1.0.0", "target": "X", "appliesTo": ["Rectangle"],
              "evidence": [{ "feature": "rectangleLike", "weight": 1 }], "thresholds": { "probable": 0.5, "confirmed": 0.9 } }
            """);

        GrammarRule r = new RuleLoader().Load([dir]).Rules.Single().Rule;

        Assert.Equal(RuleKind.Control, r.Kind);
        Assert.Equal(0, r.Priority);
        Assert.True(r.Interactive);
        Assert.Empty(r.Requires);
        Assert.Empty(r.CounterEvidence);
        Assert.Equal(0.05, r.Thresholds.AmbiguityMargin);
        Assert.Empty(r.Tolerances);
        Assert.Equal((RelativeTo.FontXHeight, true), (r.Resolution.RelativeTo, r.Resolution.AllowAbsolutePx));
        Assert.Empty(r.States);
        Assert.Equal((true, 0.9, 0.1, 0.2), (r.Propagation.Enabled, r.Propagation.MinSimilarity, r.Propagation.Bonus, r.Propagation.MaxCounterEvidence));
        Assert.Equal(0.5, r.Evidence[0].EffectiveMin);
    }

    [Theory]
    [InlineData("text", "", false)]                       // research R-021: text rules default to non-interactive
    [InlineData("control", "", true)]
    [InlineData("container", "", true)]
    [InlineData("media", "", true)]
    [InlineData("text", "\"interactive\": true,", true)]   // an explicit value wins
    [InlineData("control", "\"interactive\": false,", false)]
    public void Interactive_defaults_by_kind_unless_declared(string kind, string extra, bool expected)
    {
        string dir = Dir("interactive");
        Write(dir, "r.rule.json", Minimal("r", kind, extra));

        Assert.Equal(expected, new RuleLoader().Load([dir]).Rules.Single().Rule.Interactive);
    }

    [Fact]
    public void Comments_and_trailing_commas_are_allowed()
    {
        string dir = Dir("lenient");
        Write(dir, "c.rule.json", """
            // A rule with comments
            {
              "id": "c", /* inline */ "version": "1.0.0", "target": "C",
              "appliesTo": ["Rectangle",],
              "evidence": [{ "feature": "rectangleLike", "weight": 0.5, },],
              "thresholds": { "probable": 0.6, "confirmed": 0.8, },
            }
            """);

        Assert.Equal("c", new RuleLoader().Load([dir]).Rules.Single().Rule.Id);
    }

    [Fact]
    public void Rule_files_are_found_recursively_in_ordinal_path_order_and_other_files_are_ignored()
    {
        string dir = Dir("tree");
        Write(dir, "text/b.rule.json", Minimal("b", "text"));
        Write(dir, "controls/a.rule.json", Minimal("a"));
        Write(dir, "grammar-rule.schema.json", "{ not a rule }");
        Write(dir, "vocabulary/action-verbs.en.json", "[\"save\"]");
        Write(dir, "README.md", "# rules");

        RuleSet set = new RuleLoader().Load([dir]);

        Assert.Equal(["a", "b"], set.Rules.Select(r => r.Rule.Id));
        Assert.Equal([Path.Combine(dir, "controls", "a.rule.json"), Path.Combine(dir, "text", "b.rule.json")], set.Loaded.Select(r => r.Path));
        Assert.Empty(set.Warnings);
    }

    [Fact]
    public void A_later_directory_overrides_the_same_id_with_a_warning()
    {
        string builtIn = Dir("builtin"), extra = Dir("extra");
        string original = Write(builtIn, "controls/button.rule.json", Minimal("button"));
        Write(builtIn, "controls/link.rule.json", Minimal("link"));
        string replacement = Write(extra, "my-button.rule.json", Minimal("button", extra: "\"priority\": 9,"));

        RuleSet set = new RuleLoader().Load([builtIn, extra]);

        LoadedRule button = set.Rules.Single(r => r.Rule.Id == "button");
        Assert.Equal(9, button.Rule.Priority);
        Assert.Equal(replacement, button.Path);
        Assert.Equal(1, button.DirectoryIndex);
        RuleWarning warning = Assert.Single(set.Warnings);
        Assert.Equal("button", warning.RuleId);
        Assert.Contains(original, warning.Message, StringComparison.Ordinal);
        Assert.Contains(replacement, warning.Message, StringComparison.Ordinal);
        Assert.Equal(3, set.Loaded.Count);   // every file is kept for the validator (duplicate ids, T040)
        Assert.Equal(["button", "link"], set.Rules.Select(r => r.Rule.Id));
    }

    [Theory]
    [InlineData("""{ "id": "u", "version": "1.0.0", "target": "U", "appliesTo": ["Rectangle"], "evidence": [{ "feature": "f", "weight": 1 }], "thresholds": { "probable": 0.5, "confirmed": 0.9 }, "colour": "red" }""", "colour")]
    [InlineData("""{ "id": "u", "version": "1.0.0", "target": "U", "appliesTo": ["Rectangle"], "evidence": [{ "feature": "f", "weight": 1, "wieght": 2 }], "thresholds": { "probable": 0.5, "confirmed": 0.9 } }""", "wieght")]
    [InlineData("""{ "id": "u", "version": "1.0.0", "target": "U", "appliesTo": ["Square"], "evidence": [{ "feature": "f", "weight": 1 }], "thresholds": { "probable": 0.5, "confirmed": 0.9 } }""", "appliesTo")]
    [InlineData("""{ "id": "u", "version": "1.0.0", "target": "U", "kind": "widget", "appliesTo": ["Rectangle"], "evidence": [{ "feature": "f", "weight": 1 }], "thresholds": { "probable": 0.5, "confirmed": 0.9 } }""", "kind")]
    [InlineData("""{ "id": "u", "version": "1.0.0", "appliesTo": ["Rectangle"], "evidence": [{ "feature": "f", "weight": 1 }], "thresholds": { "probable": 0.5, "confirmed": 0.9 } }""", "target")]
    [InlineData("""{ "id": "u", "version": "1.0.0", "target": "U", "appliesTo": ["Rectangle"], "evidence": [{ "feature": "f", "weight": "high" }], "thresholds": { "probable": 0.5, "confirmed": 0.9 } }""", "weight")]
    [InlineData("""{ "id": "u", "version": "1.0.0", "target": "U", """, "")]
    public void Structurally_invalid_files_are_refused_with_exit_4_naming_the_file_and_field(string json, string field)
    {
        string dir = Dir("bad");
        string path = Write(dir, "u.rule.json", json);

        UxcRefusal e = Assert.ThrowsAny<UxcRefusal>(() => new RuleLoader().Load([dir]));

        Assert.Equal(ExitCode.InvalidRequest, e.ExitCode);
        Assert.Contains(path, e.Message, StringComparison.Ordinal);
        Assert.Contains(field, e.Found, StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_rule_directory_is_refused()
    {
        UxcRefusal e = Assert.ThrowsAny<UxcRefusal>(() => new RuleLoader().Load([Path.Combine(_root, "absent")]));

        Assert.Equal(ExitCode.InvalidRequest, e.ExitCode);
    }

    [Fact]
    public void The_rule_set_digest_is_stable_and_follows_content_but_not_location()
    {
        string a = Dir("a"), b = Dir("b");
        Write(a, "x.rule.json", Minimal("x"));
        Write(b, "nested/x.rule.json", Minimal("x"));

        string first = new RuleLoader().Load([a]).Digest;
        Assert.Matches("^sha256:[0-9a-f]{64}$", first);
        Assert.Equal(first, new RuleLoader().Load([a]).Digest);
        Assert.Equal(first, new RuleLoader().Load([b]).Digest);   // same rule, different folder

        Write(a, "x.rule.json", Minimal("x", extra: "\"priority\": 1,"));
        Assert.NotEqual(first, new RuleLoader().Load([a]).Digest);
    }

    [Fact]
    public void The_schema_example_rule_loads()
    {
        using JsonDocument schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "rules", "grammar-rule.schema.json")));
        string dir = Dir("example");
        Write(dir, "text-input.rule.json", schema.RootElement.GetProperty("examples")[0].GetRawText());

        GrammarRule r = new RuleLoader().Load([dir]).Rules.Single().Rule;

        Assert.Equal("text-input", r.Id);
        Assert.Equal(7, r.Evidence.Count);
        Assert.Equal(2, r.CounterEvidence.Count);
    }

    [Fact]
    public void The_built_in_rules_folder_loads()
    {
        RuleSet set = new RuleLoader().Load([Path.Combine(TestPaths.RepositoryRoot, "rules")]);

        Assert.Empty(set.Warnings);
        Assert.Equal(set.Rules.Select(r => r.Rule.Id).Order(StringComparer.Ordinal), set.Rules.Select(r => r.Rule.Id));
    }
}
