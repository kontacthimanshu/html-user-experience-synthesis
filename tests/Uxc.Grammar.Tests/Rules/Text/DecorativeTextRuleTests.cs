using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Text;

// Per-rule tests for rules/text/decorative-text.rule.json (tasks.md T183, rule added by T187; FR-216), following the rule test
// matrix where it applies to bare text (scale × palette): oversized letters at very low contrast are decorative text (a
// watermark); the same letters in the ink colour are a display heading, not decoration; large mid-grey letters are the
// ambiguous case, kept but not confirmed.
// Written first: fails until T187 adds the rule.
[Trait("Story", "US15")]
public sealed class DecorativeTextRuleTests
{
    private const string Rule = "text/decorative-text.rule.json";

    private static ElementScoring Text(MatrixStyle style, string key) => ScoreOf(TextScenes.Watermark(style), key, shape: false);

    [Theory]
    [MemberData(nameof(TextRules.TextStyles), MemberType = typeof(TextRules))]
    public void Oversized_low_contrast_letters_are_decorative_text(MatrixStyle style)
    {
        TextRules.Require(Rule);
        ElementScoring s = Text(style, "watermark");
        AssertPositive(s, "DecorativeText", style, latent: false, "watermark");
        Assert.False(s.Winner!.Interactive);
    }

    [Theory]
    [MemberData(nameof(TextRules.TextStyles), MemberType = typeof(TextRules))]
    public void The_same_letters_in_the_ink_colour_are_not_decorative(MatrixStyle style)
    {
        TextRules.Require(Rule);
        ElementScoring s = Text(style, "display");
        Assert.False(BaselineRules.IsCredibly(s, "DecorativeText"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(TextRules.TextStyles), MemberType = typeof(TextRules))]
    public void Large_mid_grey_letters_are_not_confirmed_as_decorative(MatrixStyle style)
    {
        TextRules.Require(Rule);
        AssertAmbiguous(Text(style, "grey"), "DecorativeText", style.ToString());
    }
}
