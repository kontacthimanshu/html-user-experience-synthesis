using Uxc.Core.Inference;
using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Latent;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Latent;

/// <summary>Shared checks for the latent rule tests: one rule's own candidate on a latent element of the white-on-white form.</summary>
internal static class LatentRules
{
    /// <summary>The candidate rule <paramref name="ruleId"/> produced for <paramref name="key"/>'s latent element, or null.</summary>
    public static SemanticCandidate? Candidate(Scene scene, string key, string ruleId) =>
        BaselineRules.Score(scene.Context)[LatentScenes.Element(scene, key).Id].Candidates.SingleOrDefault(c => c.RuleId == ruleId);

    public static string Explain(Scene scene, string key) => BaselineRules.Explain(BaselineRules.Score(scene.Context)[LatentScenes.Element(scene, key).Id]);
}

// Per-rule tests for rules/controls/latent-text-input.rule.json (T103; spec US3; constitution § White-on-White), following the
// rule test matrix for white-on-white controls (1× and 2×, both palettes; borders and fills do not apply: nothing is drawn):
// labelled fields holding a value or nothing and an unlabelled placeholder field as positives; a box in empty space with no
// context and a box cutting through a label as negatives; a field-sized blank slot at the column's foot as the ambiguous case
// (US3 scenario 5: kept, never confirmed). The rule's own candidate is asserted, whatever else scores the element.
// Written first: fails until T103 adds the rule (and its T102 features).
[Trait("Story", "US3")]
public sealed class LatentTextInputRuleTests
{
    private const string Rule = "controls/latent-text-input.rule.json";
    private const string Id = "latent-text-input";

    [Theory]
    [MemberData(nameof(LatentScenes.Styles), MemberType = typeof(LatentScenes))]
    public void Labelled_white_fields_and_a_placeholder_field_are_text_inputs(int scale, Palette palette)
    {
        Require(Rule);
        Scene scene = LatentScenes.WithLatent(scale, palette, LatentScenes.Hidden);
        foreach ((string key, ConfidenceState least) in new[] { ("value", ConfidenceState.Confirmed), ("empty", ConfidenceState.Probable), ("placeholder", ConfidenceState.Probable) })
        {
            SemanticCandidate? c = LatentRules.Candidate(scene, key, Id);
            Assert.True(c is not null && c.CandidateType == "TextInput" && c.Confidence.State >= least, $"{scale}x {palette} {key}: {LatentRules.Explain(scene, key)}");
        }
    }

    [Theory]
    [MemberData(nameof(LatentScenes.Styles), MemberType = typeof(LatentScenes))]
    public void The_unlabelled_placeholder_field_is_in_the_placeholder_state_and_a_valued_field_is_not(int scale, Palette palette)
    {
        // T135: its placeholder names the unlabelled field for assistive technology.
        Require(Rule);
        Scene scene = LatentScenes.WithLatent(scale, palette, LatentScenes.Hidden);
        AssertState(Rule, "placeholder", null, scene.Context, Shape(scene.Context, scene.Boxes["placeholder"]), Shape(scene.Context, scene.Boxes["value"]), $"{scale}x {palette}");
    }

    [Theory]
    [MemberData(nameof(LatentScenes.Styles), MemberType = typeof(LatentScenes))]
    public void A_box_with_no_context_is_not_a_text_input(int scale, Palette palette)
    {
        Require(Rule);
        Scene scene = LatentScenes.WithLatent(scale, palette, "stray");
        SemanticCandidate? c = LatentRules.Candidate(scene, "stray", Id);
        Assert.True(c is null || c.Confidence.State < ConfidenceState.Probable, $"{scale}x {palette}: {LatentRules.Explain(scene, "stray")}");
    }

    [Theory]
    [MemberData(nameof(LatentScenes.Styles), MemberType = typeof(LatentScenes))]
    public void A_box_cutting_through_a_label_is_not_a_text_input(int scale, Palette palette)
    {
        Require(Rule);
        Scene scene = LatentScenes.WithLatent(scale, palette, "cut");
        SemanticCandidate? c = LatentRules.Candidate(scene, "cut", Id);
        Assert.True(c is null || c.Confidence.State < ConfidenceState.Probable, $"{scale}x {palette}: {LatentRules.Explain(scene, "cut")}");
    }

    [Theory]
    [MemberData(nameof(LatentScenes.Styles), MemberType = typeof(LatentScenes))]
    public void A_blank_slot_with_no_label_or_text_is_kept_but_not_confirmed(int scale, Palette palette)
    {
        Require(Rule);
        Scene scene = LatentScenes.WithLatent(scale, palette, [.. LatentScenes.Hidden, "blank"]);
        SemanticCandidate? c = LatentRules.Candidate(scene, "blank", Id);
        Assert.True(c is not null, $"{scale}x {palette}: the TextInput reading must be kept for explanation; {LatentRules.Explain(scene, "blank")}");
        Assert.True(c!.Confidence.State != ConfidenceState.Confirmed, $"{scale}x {palette}: insufficient evidence must not confirm it; {LatentRules.Explain(scene, "blank")}");
    }

    [Theory]
    [MemberData(nameof(LatentScenes.Styles), MemberType = typeof(LatentScenes))]
    public void A_text_area_is_not_a_single_line_text_input(int scale, Palette palette)
    {
        Require(Rule);
        Scene scene = LatentScenes.WithLatent(scale, palette, LatentScenes.Hidden);
        SemanticCandidate? c = LatentRules.Candidate(scene, "area", Id);
        Assert.True(c is null || c.Confidence.State < ConfidenceState.Confirmed, $"{scale}x {palette}: {LatentRules.Explain(scene, "area")}");
    }

    [Fact]
    public void The_rule_applies_to_latent_elements_only_with_the_task_thresholds()
    {
        Uxc.Grammar.Rules.GrammarRule rule = Rule(Rule);
        Assert.Equal("TextInput", rule.Target);
        Assert.Equal([Uxc.Grammar.Rules.RuleTarget.Latent], rule.AppliesTo);
        Assert.Equal((0.60, 0.80), (rule.Thresholds.Probable, rule.Thresholds.Confirmed));
        Assert.Superset(   // every constitution weight is evidence (the rule may add more)
            new HashSet<string> { "labelAboveWeight", "leftAlignmentWeight", "standardHeightWeight", "siblingWidthWeight", "repetitionWeight", "innerTextWeight", "whitespaceBoundaryWeight" },
            rule.Evidence.Select(e => e.Feature).ToHashSet());
    }
}

// Per-rule tests for rules/controls/latent-text-area.rule.json (T103), on the same matrix: the empty labelled white text area
// as the positive; the single-line fields as negatives; a tall box in empty space with no label as the ambiguous case. Written
// first: fails until T103 adds the rule.
[Trait("Story", "US3")]
public sealed class LatentTextAreaRuleTests
{
    private const string Rule = "controls/latent-text-area.rule.json";
    private const string Id = "latent-text-area";

    [Theory]
    [MemberData(nameof(LatentScenes.Styles), MemberType = typeof(LatentScenes))]
    public void A_labelled_tall_white_region_in_the_column_is_a_text_area(int scale, Palette palette)
    {
        Require(Rule);
        Scene scene = LatentScenes.WithLatent(scale, palette, LatentScenes.Hidden);
        SemanticCandidate? c = LatentRules.Candidate(scene, "area", Id);
        Assert.True(c is not null && c.CandidateType == "TextArea" && c.Confidence.State >= ConfidenceState.Probable, $"{scale}x {palette}: {LatentRules.Explain(scene, "area")}");
    }

    [Theory]
    [MemberData(nameof(LatentScenes.Styles), MemberType = typeof(LatentScenes))]
    public void Single_line_fields_are_not_text_areas(int scale, Palette palette)
    {
        Require(Rule);
        Scene scene = LatentScenes.WithLatent(scale, palette, LatentScenes.Hidden);
        foreach (string key in new[] { "value", "empty", "placeholder" })
        {
            SemanticCandidate? c = LatentRules.Candidate(scene, key, Id);
            Assert.True(c is null || c.Confidence.State < ConfidenceState.Probable, $"{scale}x {palette} {key}: {LatentRules.Explain(scene, key)}");
        }
    }

    [Theory]
    [MemberData(nameof(LatentScenes.Styles), MemberType = typeof(LatentScenes))]
    public void A_box_with_no_context_is_not_a_text_area(int scale, Palette palette)
    {
        Require(Rule);
        Scene scene = LatentScenes.WithLatent(scale, palette, "stray");
        SemanticCandidate? c = LatentRules.Candidate(scene, "stray", Id);
        Assert.True(c is null || c.Confidence.State < ConfidenceState.Probable, $"{scale}x {palette}: {LatentRules.Explain(scene, "stray")}");
    }

    [Fact]
    public void The_rule_applies_to_latent_elements_only_with_the_task_thresholds()
    {
        Uxc.Grammar.Rules.GrammarRule rule = Rule(Rule);
        Assert.Equal("TextArea", rule.Target);
        Assert.Equal([Uxc.Grammar.Rules.RuleTarget.Latent], rule.AppliesTo);
        Assert.Equal((0.60, 0.80), (rule.Thresholds.Probable, rule.Thresholds.Confirmed));
    }
}
