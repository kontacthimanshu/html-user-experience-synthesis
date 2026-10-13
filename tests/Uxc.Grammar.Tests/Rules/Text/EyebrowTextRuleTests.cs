using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Text;

// Per-rule tests for rules/text/eyebrow-text.rule.json (tasks.md T183, rule added by T187; FR-210, FR-215), following the rule
// test matrix where it applies to bare text (scale × palette): small spaced text directly above a heading is an eyebrow; the
// heading itself, a caption below it and a label above an input are not; the eyebrow is never a heading.
// Written first: fails until T187 adds the rule.
[Trait("Story", "US15")]
public sealed class EyebrowTextRuleTests
{
    private const string Rule = "text/eyebrow-text.rule.json";

    private static ElementScoring Text(MatrixStyle style, string key) => ScoreOf(TextScenes.Eyebrow(style), key, shape: false);

    [Theory]
    [MemberData(nameof(TextRules.TextStyles), MemberType = typeof(TextRules))]
    public void Small_spaced_text_directly_above_a_heading_is_an_eyebrow(MatrixStyle style)
    {
        TextRules.Require(Rule);
        ElementScoring s = Text(style, "eyebrow");
        AssertPositive(s, "EyebrowText", style, latent: false, "eyebrow");
        Assert.NotEqual("Heading", s.Winner?.CandidateType);   // an eyebrow is never a heading itself
    }

    [Theory]
    [MemberData(nameof(TextRules.TextStyles), MemberType = typeof(TextRules))]
    public void The_heading_a_caption_and_an_input_label_are_not_eyebrows(MatrixStyle style)
    {
        TextRules.Require(Rule);
        foreach (string key in (string[])["heading", "caption", "label"])
        {
            ElementScoring s = Text(style, key);
            Assert.False(BaselineRules.IsCredibly(s, "EyebrowText"), $"{style} {key}: {BaselineRules.Explain(s)}");
        }
    }

    [Theory]
    [MemberData(nameof(TextRules.TextStyles), MemberType = typeof(TextRules))]
    public void The_label_above_an_input_stays_a_label(MatrixStyle style)
    {
        TextRules.Require(Rule);
        ElementScoring s = Text(style, "label");
        Assert.True(BaselineRules.IsCredibly(s, "Label"), $"{style}: the eyebrow rule must not take a form label; {BaselineRules.Explain(s)}");
    }
}
