using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

// Per-rule tests for a text-input variant of T086, following the full rule test matrix. The variant extends the text-input
// evidence with one distinguishing feature, so its negatives are the plain text input and a sibling variant, and its
// ambiguous case is the distinguishing feature without the input's context. Written first: fails until T086 adds the rule.

// rules/controls/search-input.rule.json: a magnifier at the left.
[Trait("Story", "US2")]
public sealed class SearchInputRuleTests
{
    private const string Rule = "controls/search-input.rule.json";

    [Theory]
    [MemberData(nameof(BaselineRules.AllStyles), MemberType = typeof(BaselineRules))]
    public void A_labelled_input_with_a_magnifier_at_the_left_is_a_search_input(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Inputs(style);
        AssertPositive(ScoreOf(scene, "search"), "SearchInput", style, scene.Latent, "search");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void An_input_holding_text_is_not_a_search_input(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Inputs(style), "text");
        Assert.False(BaselineRules.IsCredibly(s, "SearchInput"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_muted_placeholder_is_the_placeholder_state_and_a_value_is_not(MatrixStyle style)
    {
        // T135: the state names an unlabelled field for assistive technology; a field holding a value has none.
        Require(Rule);
        Scene scene = ControlScenes.Inputs(style);
        AssertState(Rule, "placeholder", null, scene.Context, Shape(scene.Context, scene.Boxes["search"]), Shape(scene.Context, scene.Boxes["text"]), style.ToString());
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_password_input_is_not_a_search_input(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Inputs(style), "password");
        Assert.False(BaselineRules.IsCredibly(s, "SearchInput"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_magnifier_at_the_right_with_no_placeholder_is_not_a_search_input(MatrixStyle style)
    {
        // The rule requires the magnifier at the left (T086), so an icon elsewhere gives no SearchInput reading at all.
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Ambiguous("magnifier-right", style), "box");
        Assert.False(BaselineRules.IsCredibly(s, "SearchInput"), $"{style}: {BaselineRules.Explain(s)}");
    }
}
