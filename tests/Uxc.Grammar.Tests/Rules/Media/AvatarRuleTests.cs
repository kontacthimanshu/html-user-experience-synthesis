using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Grammar.Tests.Rules.Controls;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Media;

// Per-rule tests for rules/media/avatar.rule.json (T094), following the rule test matrix (scale × palette): a 48 px textured
// circle beside a name; a selected radio (small, flat) and a rectangular photograph as negatives; a 24 px textured circle
// beside a name (avatar or icon) as the ambiguous case. Written first: fails until T094 adds the rule.
[Trait("Story", "US2")]
public sealed class AvatarRuleTests
{
    private const string Rule = "media/avatar.rule.json";

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_large_textured_circle_beside_a_name_is_an_avatar(MatrixStyle style)
    {
        Require(Rule);
        AssertPositive(ScoreOf(ControlScenes.Media(style), "avatar"), "Avatar", style, latent: false, "avatar");
    }

    [Theory]
    [MemberData(nameof(ControlRules.SmallControlStyles), MemberType = typeof(ControlRules))]
    public void A_selected_radio_is_not_an_avatar(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Choices(style), "radio-on");
        Assert.False(BaselineRules.IsCredibly(s, "Avatar"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_rectangular_photograph_is_not_an_avatar(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Media(style), "image");
        Assert.False(BaselineRules.IsCredibly(s, "Avatar"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_small_textured_circle_is_not_confirmed(MatrixStyle style)
    {
        Require(Rule);
        AssertAmbiguous(ScoreOf(ControlScenes.Ambiguous("small-textured-circle", style), "box"), "Avatar", style.ToString());
    }
}
