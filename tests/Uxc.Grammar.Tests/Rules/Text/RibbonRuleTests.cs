using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Text;

// Per-rule tests for rules/text/ribbon.rule.json (tasks.md T183, rule added by T187; FR-210, FR-214, US15 scenario 7), following
// the rule test matrix where it applies (scale × palette × card border or none; the band is never rounded): a band rotated 45°
// across a card corner carrying rotated glyphs is a ribbon; the same band without glyphs (a decorative stripe) and an
// unrotated pill in the corner are not.
// Written first: fails until T187 adds the rule.
[Trait("Story", "US15")]
public sealed class RibbonRuleTests
{
    private const string Rule = "text/ribbon.rule.json";

    [Theory]
    [MemberData(nameof(TextRules.CardStyles), MemberType = typeof(TextRules))]
    public void A_rotated_band_with_glyphs_across_a_card_corner_is_a_ribbon(MatrixStyle style)
    {
        TextRules.Require(Rule);
        AssertPositive(ScoreOf(TextScenes.Corners(style), "ribbon"), "Ribbon", style, latent: false, "ribbon");
        Assert.False(ScoreOf(TextScenes.Corners(style), "ribbon").Winner!.Interactive, "a ribbon is non-interactive text");
    }

    [Theory]
    [MemberData(nameof(TextRules.CardStyles), MemberType = typeof(TextRules))]
    public void A_band_without_glyphs_is_not_a_ribbon(MatrixStyle style)
    {
        TextRules.Require(Rule);
        ElementScoring s = ScoreOf(TextScenes.Corners(style), "stripe");
        Assert.False(BaselineRules.IsCredibly(s, "Ribbon"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(TextRules.CardStyles), MemberType = typeof(TextRules))]
    public void An_unrotated_pill_in_a_corner_is_not_a_ribbon(MatrixStyle style)
    {
        TextRules.Require(Rule);
        ElementScoring s = ScoreOf(TextScenes.Corners(style), "corner-pill");
        Assert.False(BaselineRules.IsCredibly(s, "Ribbon"), $"{style}: {BaselineRules.Explain(s)}");
    }
}
