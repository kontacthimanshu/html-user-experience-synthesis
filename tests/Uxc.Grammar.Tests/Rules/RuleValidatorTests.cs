using Uxc.Core.Errors;
using Uxc.Grammar.Rules;

namespace Uxc.Grammar.Tests.Rules;

// RuleValidator tests (written first, for tasks.md T040).
public sealed class RuleValidatorTests : IDisposable
{
    private static readonly HashSet<string> Known = ["rectangleLike", "labelAbove", "centeredContent", "innerText"];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-validate-" + Guid.NewGuid().ToString("N"));

    public RuleValidatorTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Dir(string name)
    {
        string path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static void Write(string dir, string relative, string json)
    {
        string path = Path.Combine(dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
    }

    // A valid rule; each parameter replaces one whole section, and `extra` appends further properties.
    private static string Rule(string id = "text-input", string? thresholds = null, string? evidence = null, string? extra = null, string version = "1.0.0", string appliesTo = "[\"Rectangle\"]") => $$"""
        {
          "id": "{{id}}", "version": "{{version}}", "target": "TextInput", "appliesTo": {{appliesTo}},
          "evidence": {{evidence ?? "[{ \"feature\": \"rectangleLike\", \"weight\": 0.5 }, { \"feature\": \"labelAbove\", \"weight\": 0.3 }]"}},
          "thresholds": {{thresholds ?? "{ \"probable\": 0.6, \"confirmed\": 0.8 }"}}{{(extra is null ? "" : ", " + extra)}}
        }
        """;

    private IReadOnlyList<RuleError> Errors(string json, string fileName = "text-input.rule.json")
    {
        string dir = Dir(Guid.NewGuid().ToString("N"));
        Write(dir, fileName, json);
        return new RuleValidator(Known).Validate(new RuleLoader().Load([dir]));
    }

    [Fact]
    public void The_fallback_rule_with_zero_weight_is_valid_and_not_warned_about()
    {
        // T095: its evidence weight is 0 by design (the schema requires one entry; the engine never scores it).
        string dir = Dir("fallback");
        Write(dir, "unknown-control.rule.json", """
            { "id": "unknown-control", "version": "1.0.0", "target": "Unknown", "appliesTo": ["Rectangle"],
              "evidence": [{ "feature": "rectangleLike", "weight": 0 }], "thresholds": { "probable": 0.6, "confirmed": 0.8 } }
            """);
        Write(dir, "text-input.rule.json", Rule(evidence: "[{ \"feature\": \"rectangleLike\", \"weight\": 0.5 }]"));
        RuleSet set = new RuleLoader().Load([dir]);
        RuleValidator validator = new(Known);

        Assert.Empty(validator.Validate(set));
        Assert.Equal(["text-input"], validator.Warnings(set).Select(w => w.RuleId));   // its 0.5 sum is warned about; the fallback is not
    }

    [Fact]
    public void A_valid_rule_has_no_errors()
    {
        Assert.Empty(Errors(Rule(extra: """
            "counterEvidence": [{ "feature": "centeredContent", "weight": 0.2 }],
            "requires": [{ "feature": "rectangleLike", "min": 0.7 }],
            "tolerances": { "gap": 0.5 },
            "states": [{ "state": "filled", "when": { "feature": "innerText" }, "value": "yes" }],
            "propagation": { "minSimilarity": 0.95, "bonus": 0.3, "maxCounterEvidence": 0 }
            """)));
    }

    [Theory]
    [InlineData("{ \"probable\": 0.8, \"confirmed\": 0.6 }", "thresholds")]          // probable ≥ confirmed
    [InlineData("{ \"probable\": 0.7, \"confirmed\": 0.7 }", "thresholds")]          // equal
    [InlineData("{ \"probable\": 0, \"confirmed\": 0.8 }", "thresholds.probable")]   // must be > 0
    [InlineData("{ \"probable\": 0.6, \"confirmed\": 1.2 }", "thresholds.confirmed")] // must be ≤ 1
    [InlineData("{ \"probable\": 0.6, \"confirmed\": 0.8, \"ambiguityMargin\": 0.6 }", "thresholds.ambiguityMargin")]
    public void Thresholds_must_satisfy_zero_lt_probable_lt_confirmed_le_one(string thresholds, string field)
    {
        RuleError error = Assert.Single(Errors(Rule(thresholds: thresholds)));

        Assert.Equal(field, error.Field);
        Assert.Equal("text-input", error.RuleId);
        Assert.EndsWith("text-input.rule.json", error.File, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[{ \"feature\": \"rectangleLike\", \"weight\": -0.1 }]", "evidence[0].weight")]
    [InlineData("[{ \"feature\": \"rectangleLike\", \"weight\": 1.5 }]", "evidence[0].weight")]
    [InlineData("[{ \"feature\": \"rectangleLike\", \"weight\": 0.5, \"min\": 2 }]", "evidence[0].min")]
    [InlineData("[{ \"feature\": \"glowEffect\", \"weight\": 0.5 }]", "evidence[0].feature")]   // not in the registry
    [InlineData("[{ \"feature\": \"bad-name\", \"weight\": 0.5 }]", "evidence[0].feature")]    // pattern
    [InlineData("[]", "evidence")]                                                               // minItems 1
    public void Evidence_weights_ranges_and_feature_names_are_checked(string evidence, string field)
    {
        RuleError error = Assert.Single(Errors(Rule(evidence: evidence)));

        Assert.Equal(field, error.Field);
    }

    [Theory]
    [InlineData("\"requires\": [{ \"feature\": \"unknownPredicate\" }]", "requires[0].feature")]
    [InlineData("\"counterEvidence\": [{ \"feature\": \"centeredContent\", \"weight\": -1 }]", "counterEvidence[0].weight")]
    [InlineData("\"tolerances\": { \"gap\": -0.5 }", "tolerances.gap")]
    [InlineData("\"states\": [{ \"state\": \"checked\", \"when\": { \"feature\": \"nope\" } }]", "states[0].when.feature")]
    [InlineData("\"states\": [{ \"state\": \"checked\", \"when\": { \"feature\": \"innerText\" }, \"value\": [1] }]", "states[0].value")]
    [InlineData("\"states\": [{ \"state\": \"\", \"when\": { \"feature\": \"innerText\" } }]", "states[0].state")]
    [InlineData("\"propagation\": { \"bonus\": 0.5 }", "propagation.bonus")]
    [InlineData("\"propagation\": { \"minSimilarity\": 1.5 }", "propagation.minSimilarity")]
    [InlineData("\"propagation\": { \"maxCounterEvidence\": -0.1 }", "propagation.maxCounterEvidence")]
    public void Other_sections_are_checked_against_the_schema(string extra, string field)
    {
        RuleError error = Assert.Single(Errors(Rule(extra: extra)));

        Assert.Equal(field, error.Field);
    }

    [Theory]
    [InlineData("Text-Input", "id")]
    [InlineData("1st", "id")]
    public void Ids_must_match_the_pattern(string id, string field)
    {
        IReadOnlyList<RuleError> errors = Errors(Rule(id: id), fileName: id + ".rule.json");

        Assert.Contains(errors, e => e.Field == field);
    }

    [Fact]
    public void The_file_name_must_match_the_id()
    {
        RuleError error = Assert.Single(Errors(Rule(id: "text-input"), fileName: "textinput.rule.json"));

        Assert.Equal("id", error.Field);
        Assert.Contains("textinput.rule.json", error.Problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.0", "version")]
    [InlineData("v1.0.0", "version")]
    public void Versions_must_be_semantic(string version, string field)
    {
        Assert.Equal(field, Assert.Single(Errors(Rule(version: version))).Field);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[\"Rectangle\", \"Rectangle\"]")]
    public void AppliesTo_must_be_non_empty_and_unique(string appliesTo)
    {
        Assert.Equal("appliesTo", Assert.Single(Errors(Rule(appliesTo: appliesTo))).Field);
    }

    [Fact]
    public void Duplicate_ids_in_one_directory_are_errors_but_overrides_across_directories_are_not()
    {
        string builtIn = Dir("builtin"), extra = Dir("extra");
        Write(builtIn, "controls/text-input.rule.json", Rule());
        Write(builtIn, "legacy/text-input.rule.json", Rule());
        Write(extra, "text-input.rule.json", Rule());

        IReadOnlyList<RuleError> errors = new RuleValidator(Known).Validate(new RuleLoader().Load([builtIn, extra]));

        RuleError duplicate = Assert.Single(errors);
        Assert.Equal("id", duplicate.Field);
        Assert.Contains("controls", duplicate.Problem, StringComparison.Ordinal);
        Assert.Contains("legacy", duplicate.File, StringComparison.Ordinal);
    }

    [Fact]
    public void All_errors_are_reported_in_file_order()
    {
        string dir = Dir("many");
        Write(dir, "a.rule.json", Rule(id: "a", thresholds: "{ \"probable\": 0.9, \"confirmed\": 0.5 }"));
        Write(dir, "b.rule.json", Rule(id: "b", evidence: "[{ \"feature\": \"glowEffect\", \"weight\": 0.5 }]"));

        IReadOnlyList<RuleError> errors = new RuleValidator(Known).Validate(new RuleLoader().Load([dir]));

        Assert.Equal(["a", "b"], errors.Select(e => e.RuleId));
    }

    [Fact]
    public void ValidateOrThrow_refuses_with_exit_4_naming_file_rule_and_field()
    {
        string dir = Dir("throw");
        Write(dir, "text-input.rule.json", Rule(thresholds: "{ \"probable\": 0.9, \"confirmed\": 0.5 }"));

        RuleValidationException e = Assert.Throws<RuleValidationException>(() => new RuleValidator(Known).ValidateOrThrow(new RuleLoader().Load([dir])));

        Assert.Equal(ExitCode.InvalidRequest, e.ExitCode);
        Assert.Single(e.Errors);
        Assert.Contains("text-input.rule.json", e.Found, StringComparison.Ordinal);
        Assert.Contains("'text-input'", e.Found, StringComparison.Ordinal);
        Assert.Contains("thresholds", e.Found, StringComparison.Ordinal);
    }

    [Fact]
    public void A_valid_set_passes_ValidateOrThrow()
    {
        string dir = Dir("ok");
        Write(dir, "text-input.rule.json", Rule());

        new RuleValidator(Known).ValidateOrThrow(new RuleLoader().Load([dir]));
    }
}
