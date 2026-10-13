using Uxc.Core.Errors;
using Uxc.Core.Inference;
using Uxc.Grammar.Features;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Features.Geometric;
using Uxc.Primitives.Shapes;
using Uxc.Vom;

namespace Uxc.Grammar.Tests.Scoring;

// CandidateScorer (tasks.md T043): requires predicates, weighted arithmetic, ranking, state mapping with ambiguity,
// the non-interactive tie policy (FR-212) and deterministic order. Features are fixed values so the arithmetic is exact.
public sealed class CandidateScorerTests
{
    private sealed class Fixed(string name, Func<VomElement, double> value) : IFeatureExtractor
    {
        public string Name => name;

        public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters) =>
            new(value(element), $"{name} fixed");
    }

    private static readonly InferenceContext Scene = GeometricScene.Form(1);

    private static readonly VomElement Input = GeometricScene.At(Scene, GeometricScene.Input1, 1, PrimitiveType.RoundedRectangle);

    // Features named by their value on the input: "f100" = 1.0, "f050" = 0.5 …; 0 on every other element.
    private static FeatureRegistry Registry()
    {
        FeatureRegistry registry = new();
        foreach (int v in new[] { 0, 10, 15, 20, 30, 40, 50, 60, 70, 80, 90, 100 })
        {
            registry.Register(new Fixed($"f{v:D3}", e => e.Id == Input.Id ? v / 100.0 : 0));
        }

        return registry;
    }

    private static CandidateScorer Scorer() => new(Registry());

    private static WeightedFeature W(string feature, double weight) => new() { Feature = feature, Weight = weight };

    private static GrammarRule Rule(
        string id, string target, WeightedFeature[] evidence, WeightedFeature[]? counter = null, FeatureRef[]? requires = null,
        int priority = 0, RuleKind kind = RuleKind.Control, double probable = 0.6, double confirmed = 0.8, double margin = 0.05,
        RuleTarget[]? appliesTo = null) => new()
        {
            Id = id,
            Version = "1.0.0",
            Target = target,
            Kind = kind,
            Priority = priority,
            AppliesTo = appliesTo ?? [RuleTarget.Rectangle, RuleTarget.RoundedRectangle, RuleTarget.Latent],
            Requires = requires ?? [],
            Evidence = evidence,
            CounterEvidence = counter ?? [],
            Thresholds = new RuleThresholds { Probable = probable, Confirmed = confirmed, AmbiguityMargin = margin },
        };

    private static ElementScoring ScoreInput(params GrammarRule[] rules) => Scorer().Score(rules, Scene)[Input.Id];

    [Fact]
    public void Score_is_weighted_evidence_minus_weighted_counter_evidence()
    {
        ElementScoring s = ScoreInput(Rule("r", "TextInput", [W("f100", 0.5), W("f050", 0.4)], [W("f100", 0.2)]));

        SemanticCandidate c = Assert.Single(s.Candidates);
        Assert.Equal(0.5, c.Confidence.Score, 10);
        Assert.Equal([0.5, 0.2], c.Evidence.Select(e => Math.Round(e.Contribution, 10)));
        Assert.Equal(-0.2, Assert.Single(c.CounterEvidence).Contribution, 10);
        Assert.All(c.Evidence.Concat(c.CounterEvidence), e => Assert.Equal($"{e.Feature} fixed", e.Detail));
        Assert.Equal(("TextInput", "r", "1.0.0"), (c.CandidateType, c.RuleId, c.RuleVersion));
        Assert.Equal(Input.SourceRegions, c.SourceRegions);
    }

    [Fact]
    public void Score_is_clamped_to_the_unit_interval()
    {
        Assert.Equal(0, ScoreInput(Rule("r", "T", [W("f020", 1)], [W("f100", 0.9)])).Winner!.Confidence.Score);   // 0.2 − 0.9
        Assert.Equal(1, ScoreInput(Rule("r", "T", [W("f100", 1), W("f050", 1)])).Winner!.Confidence.Score);       // 1.0 + 0.5
    }

    [Fact]
    public void Weights_summing_to_the_confirmed_threshold_reach_it_despite_floating_point()
    {
        // In binary floating point 0.7 + 0.1 is 0.7999999999999999, just short of the 0.8 threshold.
        Assert.True(0.7 + 0.1 < 0.8);
        ElementScoring s = ScoreInput(Rule("r", "T", [W("f100", 0.7), W("f100", 0.1)]));

        Assert.Equal(0.8, s.Winner!.Confidence.Score);
        Assert.Equal(ConfidenceState.Confirmed, s.Confidence.State);
    }

    [Fact]
    public void A_failed_requirement_produces_no_candidate_and_min_defaults_to_one_half()
    {
        Assert.Empty(ScoreInput(Rule("r", "T", [W("f100", 1)], requires: [new FeatureRef { Feature = "f040" }])).Candidates);
        Assert.Single(ScoreInput(Rule("r", "T", [W("f100", 1)], requires: [new FeatureRef { Feature = "f040", Min = 0.3 }])).Candidates);
        Assert.Single(ScoreInput(Rule("r", "T", [W("f100", 1)], requires: [new FeatureRef { Feature = "f050" }])).Candidates);
    }

    [Fact]
    public void A_rule_applies_only_to_its_primitive_types_and_latent_elements_only_to_latent()
    {
        GrammarRule textOnly = Rule("t", "Label", [W("f100", 1)], appliesTo: [RuleTarget.TextRegion]);
        CandidateScoring scoring = Scorer().Score([textOnly], Scene);

        Assert.Empty(scoring[Input.Id].Candidates);
        Assert.All(Scene.Vom.Elements.Where(e => e.PrimitiveType == PrimitiveType.TextRegion), e => Assert.Single(scoring[e.Id].Candidates));

        (InferenceContext latentScene, VomElement latent) = GeometricScene.LatentField(1);
        Assert.False(CandidateScorer.Applies(Rule("r", "T", [W("f100", 1)], appliesTo: [RuleTarget.Rectangle]), latent));
        Assert.True(CandidateScorer.Applies(Rule("r", "T", [W("f100", 1)], appliesTo: [RuleTarget.Latent]), latent));
        Assert.NotNull(latentScene);
    }

    [Fact]
    public void The_fallback_rule_is_never_scored_however_strong_its_evidence()
    {
        // T095: rules/controls/unknown-control.rule.json documents the Unknown outcome; it adds no candidate.
        ElementScoring s = ScoreInput(Rule("unknown-control", CandidateScorer.FallbackTarget, [W("f100", 1)]));

        Assert.Empty(s.Candidates);
        Assert.Null(s.Winner);
        Assert.Equal(ConfidenceState.Unknown, s.Confidence.State);
    }

    [Fact]
    public void Every_element_is_scored_and_elements_without_candidates_are_unknown_zero()
    {
        CandidateScoring scoring = Scorer().Score([Rule("r", "T", [W("f100", 1)])], Scene);

        Assert.Equal(Scene.Vom.Elements.Select(e => e.Id).Order(), scoring.Elements.Select(e => e.ElementId));
        ElementScoring text = scoring.Elements.First(e => Scene.Vom[e.ElementId].PrimitiveType == PrimitiveType.TextRegion);
        Assert.Null(text.Winner);
        Assert.Equal((0.0, ConfidenceState.Unknown), (text.Confidence.Score, text.Confidence.State));
    }

    [Fact]
    public void The_winner_is_highest_score_then_priority_then_rule_id()
    {
        Assert.Equal("high", ScoreInput(Rule("high", "A", [W("f090", 1)]), Rule("low", "B", [W("f050", 1)], priority: 9)).Winner!.RuleId);
        Assert.Equal("prior", ScoreInput(Rule("a-plain", "A", [W("f050", 1)]), Rule("prior", "A", [W("f050", 1)], priority: 1)).Winner!.RuleId);
        Assert.Equal("a-rule", ScoreInput(Rule("b-rule", "A", [W("f050", 1)]), Rule("a-rule", "A", [W("f050", 1)])).Winner!.RuleId);

        ElementScoring all = ScoreInput(Rule("c", "C", [W("f030", 1)]), Rule("a", "A", [W("f090", 1)]), Rule("b", "B", [W("f050", 1)]));
        Assert.Equal(["a", "b", "c"], all.Candidates.Select(c => c.RuleId));
    }

    [Theory]
    [InlineData("f090", ConfidenceState.Confirmed)]
    [InlineData("f080", ConfidenceState.Confirmed)]
    [InlineData("f070", ConfidenceState.Probable)]
    [InlineData("f060", ConfidenceState.Probable)]
    [InlineData("f050", ConfidenceState.Unknown)]
    public void The_winner_score_maps_to_a_state_with_its_rule_thresholds(string feature, ConfidenceState expected)
    {
        Assert.Equal(expected, ScoreInput(Rule("r", "T", [W(feature, 1)])).Confidence.State);
    }

    [Fact]
    public void Two_credible_readings_of_different_types_within_the_margin_are_ambiguous()
    {
        ElementScoring s = ScoreInput(Rule("input", "TextInput", [W("f090", 1)]), Rule("select", "Select", [W("f090", 0.95)]));   // 0.9 vs 0.855

        Assert.Equal(ConfidenceState.Ambiguous, s.Confidence.State);
        Assert.Equal(0.9, s.Confidence.Score);
        Assert.Equal("input", s.Winner!.RuleId);
        Assert.Equal(["ambiguousWith:select"], s.Winner.Reasons);
        Assert.Equal(["ambiguousWith:input"], s.Candidates[1].Reasons);
        Assert.Equal(ConfidenceState.Confirmed, s.Winner.Confidence.State);   // each candidate keeps its own state
    }

    [Fact]
    public void Same_type_rules_weak_rivals_and_distant_rivals_do_not_make_it_ambiguous()
    {
        Assert.Equal(ConfidenceState.Confirmed, ScoreInput(Rule("a", "TextInput", [W("f090", 1)]), Rule("b", "TextInput", [W("f090", 1)])).Confidence.State);
        Assert.Equal(ConfidenceState.Confirmed, ScoreInput(Rule("a", "TextInput", [W("f090", 1)]), Rule("b", "Select", [W("f090", 1)], probable: 0.95, confirmed: 0.99)).Confidence.State);
        Assert.Equal(ConfidenceState.Confirmed, ScoreInput(Rule("a", "TextInput", [W("f090", 1)]), Rule("b", "Select", [W("f080", 1)])).Confidence.State);
        Assert.Equal(ConfidenceState.Unknown, ScoreInput(Rule("a", "TextInput", [W("f050", 1)]), Rule("b", "Select", [W("f050", 1)])).Confidence.State);
    }

    [Fact]
    public void The_ambiguity_margin_comes_from_the_winning_rule()
    {
        Assert.Equal(ConfidenceState.Confirmed, ScoreInput(Rule("a", "A", [W("f090", 1)], margin: 0.01), Rule("b", "B", [W("f090", 0.95)])).Confidence.State);
        Assert.Equal(ConfidenceState.Ambiguous, ScoreInput(Rule("a", "A", [W("f090", 1)], margin: 0.2), Rule("b", "B", [W("f070", 1)])).Confidence.State);
    }

    [Fact]
    public void A_close_non_interactive_reading_beats_an_interactive_leader_and_both_are_kept()
    {
        GrammarRule button = Rule("button", "Button", [W("f090", 1)]);
        GrammarRule tag = Rule("tag-chip", "Tag", [W("f090", 0.95)], kind: RuleKind.Text);   // 0.855, within 0.05

        ElementScoring s = ScoreInput(button, tag);

        Assert.Equal("tag-chip", s.Winner!.RuleId);
        Assert.False(s.Winner.Interactive);
        Assert.Equal(ConfidenceState.Confirmed, s.Confidence.State);   // settled by policy, not Ambiguous
        Assert.Equal(["tag-chip", "button"], s.Candidates.Select(c => c.RuleId));
        Assert.All(s.Candidates, c => Assert.Equal([CandidateReasons.NonInteractivePreferred], c.Reasons));
    }

    [Fact]
    public void The_tie_policy_does_not_apply_outside_the_margin_or_when_non_interactive_already_leads()
    {
        ElementScoring clear = ScoreInput(Rule("button", "Button", [W("f090", 1)]), Rule("tag-chip", "Tag", [W("f080", 1)], kind: RuleKind.Text));
        Assert.Equal("button", clear.Winner!.RuleId);
        Assert.All(clear.Candidates, c => Assert.Empty(c.Reasons));

        ElementScoring leads = ScoreInput(Rule("button", "Button", [W("f080", 1)]), Rule("tag-chip", "Tag", [W("f090", 1)], kind: RuleKind.Text));
        Assert.Equal("tag-chip", leads.Winner!.RuleId);
        Assert.DoesNotContain(leads.Candidates, c => c.Reasons.Contains(CandidateReasons.NonInteractivePreferred));
    }

    [Fact]
    public void The_interactive_flag_can_be_declared_on_any_rule()
    {
        GrammarRule passive = Rule("label", "Label", [W("f090", 0.95)]) with { InteractiveDeclared = false };

        Assert.Equal("label", ScoreInput(Rule("button", "Button", [W("f090", 1)]), passive).Winner!.RuleId);
    }

    [Fact]
    public void A_third_credible_type_can_still_make_a_settled_tie_ambiguous()
    {
        ElementScoring s = ScoreInput(
            Rule("button", "Button", [W("f090", 1)]),
            Rule("tag-chip", "Tag", [W("f090", 0.95)], kind: RuleKind.Text),
            Rule("status", "StatusLabel", [W("f090", 0.93)], kind: RuleKind.Text));

        Assert.Equal("tag-chip", s.Winner!.RuleId);
        Assert.Equal(ConfidenceState.Ambiguous, s.Confidence.State);
        Assert.Contains("ambiguousWith:status", s.Winner.Reasons);
        Assert.DoesNotContain(s.Candidates.Single(c => c.RuleId == "button").Reasons, r => r.StartsWith("ambiguousWith", StringComparison.Ordinal));
    }

    [Fact]
    public void An_unregistered_feature_is_an_invalid_request()
    {
        UxcRefusal e = Assert.ThrowsAny<UxcRefusal>(() => ScoreInput(Rule("r", "T", [W("nope", 1)])));

        Assert.Equal(ExitCode.InvalidRequest, e.ExitCode);
    }

    [Fact]
    public void Scoring_is_deterministic_and_independent_of_rule_input_order()
    {
        GrammarRule[] rules =
        [
            Rule("c", "C", [W("f070", 1)]), Rule("a", "A", [W("f070", 1)]), Rule("b", "B", [W("f090", 0.5), W("f020", 1)], [W("f010", 1)]),
            Rule("t", "Tag", [W("f070", 1)], kind: RuleKind.Text),
        ];

        static string Dump(CandidateScoring s) => string.Join("\n", s.Elements.Select(e =>
            $"{e.ElementId} {e.Confidence} [{string.Join("; ", e.Candidates.Select(c => $"{c.RuleId} {c.Confidence} {string.Join(",", c.Reasons)}"))}]"));

        string first = Dump(Scorer().Score(rules, Scene));
        Assert.Equal(first, Dump(Scorer().Score(rules.Reverse(), Scene)));
        Assert.Equal(first, Dump(Scorer().Score(rules, Scene)));
    }
}
