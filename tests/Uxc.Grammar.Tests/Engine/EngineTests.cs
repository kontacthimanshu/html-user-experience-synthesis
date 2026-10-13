using Uxc.Core.Errors;
using Uxc.Core.Inference;
using Uxc.Grammar.Features;
using Uxc.Grammar.Features.Geometric;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Features.Geometric;
using Uxc.Primitives.Shapes;
using Uxc.Vom;
using static Uxc.Grammar.Tests.Engine.RuleFiles;

namespace Uxc.Grammar.Tests.Engine;

// Grammar engine unit tests (tasks.md T044), end to end through the real pieces: rule files on disk → RuleLoader →
// RuleValidator against the geometric feature registry → CandidateScorer on a synthetic form. Covers loader override
// precedence, every validator error case, scorer arithmetic, tie-breaking, state mapping (Ambiguous included) and
// determinism. The fine-grained unit tests stay beside each class (Rules/, Features/, Scoring/).
public sealed class EngineTests : IDisposable
{
    private static readonly FeatureRegistry Registry = new FeatureRegistry().RegisterGeometric();

    private static readonly InferenceContext Scene = GeometricScene.Form(1);

    // The filled input: labelled, single line, bordered, white on white, left-aligned value.
    private static readonly VomElement Input = GeometricScene.At(Scene, GeometricScene.Input1, 1, PrimitiveType.RoundedRectangle);

    private readonly RuleFiles _files = new();

    public void Dispose() => _files.Dispose();

    private static RuleSet Load(params string[] dirs) => new RuleLoader().Load(dirs);

    private static IReadOnlyList<RuleError> Validate(RuleSet set) => new RuleValidator(Registry.Names).Validate(set);

    private static CandidateScoring Score(RuleSet set)
    {
        new RuleValidator(Registry.Names).ValidateOrThrow(set);
        return new CandidateScorer(Registry).Score(set, Scene);
    }

    private string OneRule(string json, string? fileName = null)
    {
        string dir = _files.Dir(Guid.NewGuid().ToString("N"));
        Write(dir, fileName ?? "r.rule.json", json);
        return dir;
    }

    // ---- Loader override precedence ---------------------------------------------------------------------------

    [Fact]
    public void The_last_directory_defining_an_id_is_the_rule_that_scores()
    {
        string builtIn = _files.Dir("builtin"), team = _files.Dir("team"), user = _files.Dir("user");
        Write(builtIn, "controls/text-input.rule.json", Rule("text-input", version: "1.0.0"));
        Write(team, "text-input.rule.json", Rule("text-input", version: "2.0.0", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": 0.7 }]"));
        string winner = Write(user, "nested/text-input.rule.json", Rule("text-input", version: "3.0.0", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": 0.9 }]"));

        RuleSet set = Load(builtIn, team, user);
        SemanticCandidate c = Score(set)[Input.Id].Winner!;

        Assert.Equal(winner, Assert.Single(set.Rules).Path);
        Assert.Equal(2, set.Warnings.Count);   // each later definition reports the one it replaces
        Assert.Equal(("text-input", "3.0.0", 0.9), (c.RuleId, c.RuleVersion, c.Confidence.Score));
    }

    [Fact]
    public void An_override_may_change_kind_and_so_the_tie_policy()
    {
        string builtIn = _files.Dir("builtin"), user = _files.Dir("user");
        Write(builtIn, "button.rule.json", Rule("button", "Button", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": 0.9 }]"));
        Write(builtIn, "tag.rule.json", Rule("tag", "Tag", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": 0.88 }]", extra: "\"kind\": \"control\""));
        Write(user, "tag.rule.json", Rule("tag", "Tag", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": 0.88 }]", extra: "\"kind\": \"text\""));

        Assert.Equal("button", Score(Load(builtIn))[Input.Id].Winner!.RuleId);
        Assert.Equal("tag", Score(Load(builtIn, user))[Input.Id].Winner!.RuleId);
    }

    [Fact]
    public void A_duplicate_within_one_directory_is_an_error_even_when_a_later_directory_overrides_it()
    {
        string builtIn = _files.Dir("builtin"), user = _files.Dir("user");
        Write(builtIn, "a/x.rule.json", Rule("x"));
        string dup = Write(builtIn, "b/x.rule.json", Rule("x"));
        Write(user, "x.rule.json", Rule("x"));

        RuleError e = Assert.Single(Validate(Load(builtIn, user)));

        Assert.Equal((dup, "x", "id"), (e.File, e.RuleId, e.Field));
        Assert.Contains("duplicate", e.Problem, StringComparison.Ordinal);
    }

    // ---- Every validator error case ---------------------------------------------------------------------------

    public static TheoryData<string, string, string> ErrorCases() => new()
    {
        // id, version, target, appliesTo
        { "id-pattern", Rule("Bad_Id"), "id" },
        { "file-name", Rule("other"), "id" },
        { "version", Rule("r", version: "1.0"), "version" },
        { "target-blank", Rule("r", target: " "), "target" },
        { "appliesTo-empty", Rule("r", appliesTo: "[]"), "appliesTo" },
        { "appliesTo-repeat", Rule("r", appliesTo: "[\"Rectangle\", \"Rectangle\"]"), "appliesTo" },

        // evidence
        { "evidence-empty", Rule("r", evidence: "[]"), "evidence" },
        { "evidence-sum", Rule("r", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": 0.7 }, { \"feature\": \"innerText\", \"weight\": 0.4 }]"), "evidence" },
        { "evidence-weight-low", Rule("r", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": -0.1 }]"), "evidence[0].weight" },
        { "evidence-weight-high", Rule("r", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": 1.5 }]"), "evidence[0].weight" },
        { "evidence-min", Rule("r", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": 0.5, \"min\": 2 }]"), "evidence[0].min" },
        { "evidence-unknown", Rule("r", evidence: "[{ \"feature\": \"glowEffect\", \"weight\": 0.5 }]"), "evidence[0].feature" },
        { "evidence-pattern", Rule("r", evidence: "[{ \"feature\": \"label-above\", \"weight\": 0.5 }]"), "evidence[0].feature" },

        // requires, counterEvidence
        { "requires-unknown", Rule("r", extra: "\"requires\": [{ \"feature\": \"nope\" }]"), "requires[0].feature" },
        { "requires-min", Rule("r", extra: "\"requires\": [{ \"feature\": \"rectangleLike\", \"min\": -0.1 }]"), "requires[0].min" },
        { "counter-weight", Rule("r", extra: "\"counterEvidence\": [{ \"feature\": \"centeredContent\", \"weight\": 2 }]"), "counterEvidence[0].weight" },
        { "counter-unknown", Rule("r", extra: "\"counterEvidence\": [{ \"feature\": \"nope\", \"weight\": 0.2 }]"), "counterEvidence[0].feature" },

        // thresholds
        { "probable-zero", Rule("r", thresholds: "{ \"probable\": 0, \"confirmed\": 0.8 }"), "thresholds.probable" },
        { "probable-high", Rule("r", thresholds: "{ \"probable\": 1.2, \"confirmed\": 0.8 }"), "thresholds.probable" },
        { "confirmed-zero", Rule("r", thresholds: "{ \"probable\": 0.6, \"confirmed\": 0 }"), "thresholds.confirmed" },
        { "confirmed-high", Rule("r", thresholds: "{ \"probable\": 0.6, \"confirmed\": 1.5 }"), "thresholds.confirmed" },
        { "order", Rule("r", thresholds: "{ \"probable\": 0.8, \"confirmed\": 0.6 }"), "thresholds" },
        { "order-equal", Rule("r", thresholds: "{ \"probable\": 0.7, \"confirmed\": 0.7 }"), "thresholds" },
        { "margin-low", Rule("r", thresholds: "{ \"probable\": 0.6, \"confirmed\": 0.8, \"ambiguityMargin\": -0.1 }"), "thresholds.ambiguityMargin" },
        { "margin-high", Rule("r", thresholds: "{ \"probable\": 0.6, \"confirmed\": 0.8, \"ambiguityMargin\": 0.6 }"), "thresholds.ambiguityMargin" },

        // tolerances, states, propagation
        { "tolerance", Rule("r", extra: "\"tolerances\": { \"gap\": -1 }"), "tolerances.gap" },
        { "state-blank", Rule("r", extra: "\"states\": [{ \"state\": \"\", \"when\": { \"feature\": \"innerText\" } }]"), "states[0].state" },
        { "state-feature", Rule("r", extra: "\"states\": [{ \"state\": \"checked\", \"when\": { \"feature\": \"nope\" } }]"), "states[0].when.feature" },
        { "state-min", Rule("r", extra: "\"states\": [{ \"state\": \"checked\", \"when\": { \"feature\": \"innerText\", \"min\": 3 } }]"), "states[0].when.min" },
        { "state-value", Rule("r", extra: "\"states\": [{ \"state\": \"checked\", \"when\": { \"feature\": \"innerText\" }, \"value\": { } }]"), "states[0].value" },
        { "propagation-similarity", Rule("r", extra: "\"propagation\": { \"minSimilarity\": 1.1 }"), "propagation.minSimilarity" },
        { "propagation-bonus", Rule("r", extra: "\"propagation\": { \"bonus\": 0.31 }"), "propagation.bonus" },
        { "propagation-counter", Rule("r", extra: "\"propagation\": { \"maxCounterEvidence\": 1.5 }"), "propagation.maxCounterEvidence" },
    };

    [Theory]
    [MemberData(nameof(ErrorCases))]
    public void Each_validator_error_case_is_reported_once_naming_file_rule_and_field(string name, string json, string field)
    {
        string fileName = name == "id-pattern" ? "Bad_Id.rule.json" : "r.rule.json";
        string dir = OneRule(json, fileName);

        RuleError e = Assert.Single(Validate(Load(dir)));

        Assert.Equal((Path.Combine(dir, fileName), field), (e.File, e.Field));
        Assert.Equal(name == "id-pattern" ? "Bad_Id" : name == "file-name" ? "other" : "r", e.RuleId);
        UxcRefusal refusal = Assert.Throws<RuleValidationException>(() => new RuleValidator(Registry.Names).ValidateOrThrow(Load(dir)));
        Assert.Equal(ExitCode.InvalidRequest, refusal.ExitCode);
    }

    [Fact]
    public void Several_errors_in_one_rule_are_all_reported()
    {
        string dir = OneRule(Rule("r", version: "x", thresholds: "{ \"probable\": 0.8, \"confirmed\": 0.6 }", evidence: "[{ \"feature\": \"nope\", \"weight\": 0.5 }]"));

        Assert.Equal(["version", "evidence[0].feature", "thresholds"], Validate(Load(dir)).Select(e => e.Field));
    }

    [Fact]
    public void Evidence_weights_below_one_are_a_warning_not_an_error()
    {
        string dir = OneRule(Rule("r", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": 0.5 }, { \"feature\": \"innerText\", \"weight\": 0.3 }]"));
        string exact = OneRule(Rule("r", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": 0.7 }, { \"feature\": \"innerText\", \"weight\": 0.1 }, { \"feature\": \"singleLineHeight\", \"weight\": 0.2 }]"));

        Assert.Empty(Validate(Load(dir)));
        RuleWarning w = Assert.Single(new RuleValidator(Registry.Names).Warnings(Load(dir)));
        Assert.Contains("0.8", w.Message, StringComparison.Ordinal);
        Assert.Empty(new RuleValidator(Registry.Names).Warnings(Load(exact)));   // 0.7 + 0.1 + 0.2 is 1 within rounding
    }

    // ---- Scorer arithmetic ------------------------------------------------------------------------------------

    [Fact]
    public void The_score_is_the_weighted_sum_of_the_registry_values_minus_counter_evidence()
    {
        string dir = OneRule(Rule("r", evidence: """
            [{ "feature": "singleLineHeight", "weight": 0.3 }, { "feature": "labelAbove", "weight": 0.3 },
             { "feature": "innerText", "weight": 0.2 }, { "feature": "multiLineGeometry", "weight": 0.2 }]
            """, extra: "\"counterEvidence\": [{ \"feature\": \"leftInnerPadding\", \"weight\": 0.25 }, { \"feature\": \"centeredContent\", \"weight\": 0.5 }]"));
        GrammarRule rule = Assert.Single(Load(dir).Rules).Rule;

        SemanticCandidate c = Score(Load(dir))[Input.Id].Winner!;

        double expected = rule.Evidence.Sum(f => f.Weight * Registry.Evaluate(f.Feature, Input, Scene, FeatureParameters.For(f, rule)).Value)
            - rule.CounterEvidence.Sum(f => f.Weight * Registry.Evaluate(f.Feature, Input, Scene, FeatureParameters.For(f, rule)).Value);
        Assert.Equal(Math.Round(Math.Clamp(expected, 0, 1), 10), c.Confidence.Score);
        Assert.Equal(0.55, c.Confidence.Score, 10);   // 0.3 + 0.3 + 0.2 + 0 − 0.25 − 0
        Assert.Equal(["singleLineHeight", "labelAbove", "innerText", "multiLineGeometry"], c.Evidence.Select(e => e.Feature));
        Assert.Equal([-0.25, 0], c.CounterEvidence.Select(e => Math.Round(e.Contribution, 10)));
    }

    [Fact]
    public void Rule_params_tolerances_and_resolution_reach_the_features()
    {
        // maxRatio 3 makes the 4.5 x-height input too tall for singleLineHeight; pageWidth changes the unit.
        string dir = OneRule(Rule("r", evidence: "[{ \"feature\": \"singleLineHeight\", \"weight\": 1, \"params\": { \"maxRatio\": 3 } }]"));
        string page = OneRule(Rule("r", evidence: "[{ \"feature\": \"singleLineHeight\", \"weight\": 1 }]", extra: "\"resolution\": { \"relativeTo\": \"pageWidth\" }"));

        Assert.True(Score(Load(dir))[Input.Id].Winner!.Confidence.Score < 0.5);
        Assert.Contains("page width", Score(Load(page))[Input.Id].Winner!.Evidence[0].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void A_requirement_below_its_min_removes_the_rule_from_the_element()
    {
        string dir = OneRule(Rule("r", extra: "\"requires\": [{ \"feature\": \"multiLineGeometry\" }]"));
        string relaxed = OneRule(Rule("r", extra: "\"requires\": [{ \"feature\": \"multiLineGeometry\", \"min\": 0 }]"));

        Assert.Empty(Score(Load(dir))[Input.Id].Candidates);
        Assert.Single(Score(Load(relaxed))[Input.Id].Candidates);
    }

    // ---- Tie-breaking -----------------------------------------------------------------------------------------

    [Fact]
    public void Equal_scores_are_broken_by_priority_then_by_rule_id()
    {
        string dir = _files.Dir("ties");
        Write(dir, "b-input.rule.json", Rule("b-input"));
        Write(dir, "a-input.rule.json", Rule("a-input"));
        Write(dir, "c-input.rule.json", Rule("c-input", extra: "\"priority\": 1"));

        ElementScoring s = Score(Load(dir))[Input.Id];

        Assert.Equal(["c-input", "a-input", "b-input"], s.Candidates.Select(c => c.RuleId));
        Assert.Single(s.Candidates.Select(c => c.Confidence.Score).Distinct());
    }

    // ---- State mapping ----------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0.85, ConfidenceState.Confirmed)]
    [InlineData(0.80, ConfidenceState.Confirmed)]
    [InlineData(0.79, ConfidenceState.Probable)]
    [InlineData(0.60, ConfidenceState.Probable)]
    [InlineData(0.59, ConfidenceState.Unknown)]
    public void A_lone_winner_maps_to_confirmed_probable_or_unknown(double weight, ConfidenceState expected)
    {
        string dir = OneRule(Rule("r", evidence: $"[{{ \"feature\": \"labelAbove\", \"weight\": {weight.ToString(System.Globalization.CultureInfo.InvariantCulture)} }}]"));

        Assert.Equal(expected, Score(Load(dir))[Input.Id].Confidence.State);
    }

    [Fact]
    public void Two_credible_types_within_the_margin_are_ambiguous_and_both_are_kept()
    {
        string dir = _files.Dir("ambiguous");
        Write(dir, "text-input.rule.json", Rule("text-input", "TextInput", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": 0.9 }]"));
        Write(dir, "select.rule.json", Rule("select", "Select", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": 0.87 }]"));
        Write(dir, "far.rule.json", Rule("far", "Slider", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": 0.7 }]"));

        ElementScoring s = Score(Load(dir))[Input.Id];

        Assert.Equal(ConfidenceState.Ambiguous, s.Confidence.State);
        Assert.Equal(["text-input", "select", "far"], s.Candidates.Select(c => c.RuleId));
        Assert.Equal(["ambiguousWith:select"], s.Candidates[0].Reasons);
        Assert.Empty(s.Candidates[2].Reasons);
    }

    [Fact]
    public void A_wider_margin_in_the_winning_rule_widens_ambiguity()
    {
        string dir = _files.Dir("margin");
        Write(dir, "text-input.rule.json", Rule("text-input", "TextInput", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": 0.9 }]",
            thresholds: "{ \"probable\": 0.6, \"confirmed\": 0.8, \"ambiguityMargin\": 0.25 }"));
        Write(dir, "far.rule.json", Rule("far", "Slider", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": 0.7 }]"));

        Assert.Equal(ConfidenceState.Ambiguous, Score(Load(dir))[Input.Id].Confidence.State);
    }

    [Fact]
    public void Text_rules_win_close_calls_against_controls_without_becoming_ambiguous()
    {
        string dir = _files.Dir("policy");
        Write(dir, "button.rule.json", Rule("button", "Button", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": 0.9 }]"));
        Write(dir, "status-label.rule.json", Rule("status-label", "StatusLabel", evidence: "[{ \"feature\": \"labelAbove\", \"weight\": 0.86 }]", extra: "\"kind\": \"text\""));

        ElementScoring s = Score(Load(dir))[Input.Id];

        Assert.Equal(("status-label", ConfidenceState.Confirmed), (s.Winner!.RuleId, s.Confidence.State));
        Assert.All(s.Candidates, c => Assert.Contains(CandidateReasons.NonInteractivePreferred, c.Reasons));
    }

    // ---- Determinism ------------------------------------------------------------------------------------------

    [Fact]
    public void The_whole_engine_is_deterministic_across_runs_and_file_layouts()
    {
        string[] rules =
        [
            Rule("text-input", "TextInput"),
            Rule("button", "Button", evidence: "[{ \"feature\": \"centeredContent\", \"weight\": 0.5 }, { \"feature\": \"fillContrastToParent\", \"weight\": 0.5 }]",
                extra: "\"counterEvidence\": [{ \"feature\": \"labelAbove\", \"weight\": 0.3 }]"),
            Rule("text-area", "TextArea", evidence: "[{ \"feature\": \"multiLineGeometry\", \"weight\": 0.6 }, { \"feature\": \"labelAbove\", \"weight\": 0.4 }]"),
            Rule("tag", "Tag", evidence: "[{ \"feature\": \"innerText\", \"weight\": 0.6 }, { \"feature\": \"fillContrastToParent\", \"weight\": 0.4 }]", extra: "\"kind\": \"text\""),
        ];
        string[] ids = ["text-input", "button", "text-area", "tag"];

        string flat = _files.Dir("flat"), nested = _files.Dir("nested");
        for (int i = 0; i < rules.Length; i++)
        {
            Write(flat, ids[i] + ".rule.json", rules[i]);
            Write(nested, $"{(rules.Length - i):D2}/{ids[i]}.rule.json", rules[i]);   // reversed load order
        }

        static string Dump(CandidateScoring s) => string.Join("\n", s.Elements.Select(e =>
            $"{e.ElementId} {e.Confidence} " + string.Join(" | ", e.Candidates.Select(c =>
                $"{c.RuleId}@{c.RuleVersion} {c.Confidence} [{string.Join(",", c.Reasons)}] "
                + string.Join(";", c.Evidence.Concat(c.CounterEvidence).Select(x => $"{x.Feature}={x.Value:R}×{x.Weight:R}:{x.Detail}"))))));

        string first = Dump(Score(Load(flat)));
        Assert.Equal(first, Dump(Score(Load(flat))));
        Assert.Equal(first, Dump(Score(Load(nested))));
        Assert.Equal(first, Dump(new CandidateScorer(Registry).Score(Load(flat), GeometricScene.Form(1))));   // a fresh scene build
        Assert.Contains("text-input@1.0.0", first, StringComparison.Ordinal);
    }
}
