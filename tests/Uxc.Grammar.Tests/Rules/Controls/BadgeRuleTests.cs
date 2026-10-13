using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

// Per-rule tests for rules/controls/badge.rule.json (T092), following the rule test matrix for a filled control: a small
// accent pill with a short caption beside a line of text; a filled button (radius 0, 4, 12 and pill) and an on toggle as
// negatives; a lone pill with a caption (badge or small button) as the ambiguous case.
// Written first: fails until T092 adds the rule.
[Trait("Story", "US2")]
public sealed class BadgeRuleTests
{
    private const string Rule = "controls/badge.rule.json";

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_small_pill_with_a_caption_beside_text_is_a_badge(MatrixStyle style)
    {
        Require(Rule);
        AssertPositive(ScoreOf(ControlScenes.Buttons(style), "badge"), "Badge", style, latent: false, "badge");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_filled_button_is_not_a_badge(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Buttons(style), "primary");
        Assert.False(BaselineRules.IsCredibly(s, "Badge"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.SmallControlStyles), MemberType = typeof(ControlRules))]
    public void A_toggle_is_not_a_badge(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Choices(style), "toggle-on");
        Assert.False(BaselineRules.IsCredibly(s, "Badge"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_lone_pill_with_a_caption_is_not_confirmed(MatrixStyle style)
    {
        Require(Rule);
        AssertAmbiguous(ScoreOf(ControlScenes.Ambiguous("lone-pill", style), "box"), "Badge", style.ToString());
    }
}
