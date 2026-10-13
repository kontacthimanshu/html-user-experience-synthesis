using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

// Per-rule tests for rules/controls/link.rule.json (T092), following the rule test matrix (scale × palette; a link has no
// box, so border and radius apply to its neighbours): underlined accent text; a dark label above an input and a body line
// as negatives; accent text with no underline in a row of buttons (a link or a link-style button) as the ambiguous case.
// Written first: fails until T092 adds the rule.
[Trait("Story", "US2")]
public sealed class LinkRuleTests
{
    private const string Rule = "controls/link.rule.json";

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void Underlined_accent_text_is_a_link(MatrixStyle style)
    {
        Require(Rule);
        AssertPositive(ScoreOf(ControlScenes.Buttons(style), "link", shape: false), "Link", style, latent: false, "link");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_label_is_not_a_link(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Inputs(style), "label", shape: false);
        Assert.False(BaselineRules.IsCredibly(s, "Link"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_body_line_is_not_a_link(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = BaselineScenes.Text(style);
        ElementScoring s = BaselineRules.Score(scene.Context)[BaselineRules.At(scene.Context, scene.Boxes["help"]).Id];
        Assert.False(BaselineRules.IsCredibly(s, "Link"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void Accent_text_without_an_underline_in_a_button_row_is_not_confirmed(MatrixStyle style)
    {
        Require(Rule);
        AssertAmbiguous(ScoreOf(ControlScenes.Buttons(style), "link-style", shape: false), "Link", style.ToString());
    }
}
