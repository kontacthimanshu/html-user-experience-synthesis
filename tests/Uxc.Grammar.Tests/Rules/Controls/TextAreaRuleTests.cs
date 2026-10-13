using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

// Per-rule tests for rules/controls/text-area.rule.json (T085), following the full rule test matrix: the labelled multi-line
// box with a resize grip across every style including white-on-white; a single-line input and a bare rectangle as
// negatives; a labelled tall box with one centred word (textarea or large button) as the ambiguous case.
// Written first: fails until T085 adds the rule.
[Trait("Story", "US2")]
public sealed class TextAreaRuleTests
{
    private const string Rule = "controls/text-area.rule.json";

    [Theory]
    [MemberData(nameof(BaselineRules.AllStyles), MemberType = typeof(BaselineRules))]
    public void A_labelled_multi_line_box_with_a_grip_is_a_text_area(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Inputs(style);
        AssertPositive(ScoreOf(scene, "textarea"), "TextArea", style, scene.Latent, "textarea");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_single_line_input_is_not_a_text_area(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Inputs(style), "text");
        Assert.False(BaselineRules.IsCredibly(s, "TextArea"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_bare_rectangle_is_not_a_text_area(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(BaselineScenes.BareRectangle(style), "rect");
        Assert.False(BaselineRules.IsCredibly(s, "TextArea"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_labelled_tall_box_with_one_centred_word_is_not_confirmed_as_a_text_area(MatrixStyle style)
    {
        Require(Rule);
        AssertAmbiguous(ScoreOf(ControlScenes.Ambiguous("tall-centred", style), "box"), "TextArea", style.ToString());
    }
}
