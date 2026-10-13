using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Grammar.Tests.Rules.Controls;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Media;

// Per-rule tests for rules/media/icon.rule.json (T094), following the rule test matrix (scale × palette): a 16 px stroke
// glyph beside another; a word of text and a photograph as negatives; a 40 px photographic square (icon or image) as the
// ambiguous case. Written first: fails until T094 adds the rule.
[Trait("Story", "US2")]
public sealed class IconRuleTests
{
    private const string Rule = "media/icon.rule.json";

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_small_stroke_glyph_is_an_icon(MatrixStyle style)
    {
        Require(Rule);
        AssertPositive(ScoreOf(ControlScenes.Media(style), "icon", shape: false), "Icon", style, latent: false, "icon");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_word_is_not_an_icon(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Inputs(style), "label", shape: false);
        Assert.False(BaselineRules.IsCredibly(s, "Icon"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_photograph_is_not_an_icon(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Media(style), "image");
        Assert.False(BaselineRules.IsCredibly(s, "Icon"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_small_photographic_square_is_not_confirmed(MatrixStyle style)
    {
        Require(Rule);
        AssertAmbiguous(ScoreOf(ControlScenes.Ambiguous("mid-patch", style), "box"), "Icon", style.ToString());
    }
}
