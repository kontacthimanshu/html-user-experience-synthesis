using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

// Per-rule tests for a text-input variant of T086, following the full rule test matrix. The variant extends the text-input
// evidence with one distinguishing feature, so its negatives are the plain text input and a sibling variant, and its
// ambiguous case is the distinguishing feature without the input's context. Written first: fails until T086 adds the rule.

// rules/controls/numeric-input.rule.json: an up/down spinner at the right.
[Trait("Story", "US2")]
public sealed class NumericInputRuleTests
{
    private const string Rule = "controls/numeric-input.rule.json";

    [Theory]
    [MemberData(nameof(BaselineRules.AllStyles), MemberType = typeof(BaselineRules))]
    public void A_labelled_input_with_a_spinner_is_a_numeric_input(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Inputs(style);
        AssertPositive(ScoreOf(scene, "numeric"), "NumericInput", style, scene.Latent, "numeric");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void An_input_holding_text_is_not_a_numeric_input(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Inputs(style), "text");
        Assert.False(BaselineRules.IsCredibly(s, "NumericInput"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_password_input_is_not_a_numeric_input(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Inputs(style), "password");
        Assert.False(BaselineRules.IsCredibly(s, "NumericInput"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void An_empty_unlabelled_field_with_a_spinner_is_not_confirmed(MatrixStyle style)
    {
        Require(Rule);
        AssertAmbiguous(ScoreOf(ControlScenes.Ambiguous("spinner-unlabelled", style), "box"), "NumericInput", style.ToString());
    }
}
