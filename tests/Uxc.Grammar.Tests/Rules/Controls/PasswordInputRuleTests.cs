using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

// Per-rule tests for a text-input variant of T086, following the full rule test matrix. The variant extends the text-input
// evidence with one distinguishing feature, so its negatives are the plain text input and a sibling variant, and its
// ambiguous case is the distinguishing feature without the input's context. Written first: fails until T086 adds the rule.

// rules/controls/password-input.rule.json: masked dots.
[Trait("Story", "US2")]
public sealed class PasswordInputRuleTests
{
    private const string Rule = "controls/password-input.rule.json";

    [Theory]
    [MemberData(nameof(BaselineRules.AllStyles), MemberType = typeof(BaselineRules))]
    public void A_labelled_input_of_masked_dots_is_a_password_input(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Inputs(style);
        AssertPositive(ScoreOf(scene, "password"), "PasswordInput", style, scene.Latent, "password");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void An_input_holding_text_stays_a_text_input(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Inputs(style), "text");
        Assert.False(BaselineRules.IsCredibly(s, "PasswordInput"), $"{style}: {BaselineRules.Explain(s)}");
        Assert.True(BaselineRules.IsCredibly(s, "TextInput"), $"{style}: the variant must not take the plain input; {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_search_input_is_not_a_password_input(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Inputs(style), "search");
        Assert.False(BaselineRules.IsCredibly(s, "PasswordInput"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void Masked_dots_with_no_label_or_form_are_not_confirmed(MatrixStyle style)
    {
        Require(Rule);
        AssertAmbiguous(ScoreOf(ControlScenes.Ambiguous("dots-unlabelled", style), "box"), "PasswordInput", style.ToString());
    }
}
