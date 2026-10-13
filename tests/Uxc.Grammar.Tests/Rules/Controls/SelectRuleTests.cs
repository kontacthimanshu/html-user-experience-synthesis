using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

// Per-rule tests for rules/controls/select.rule.json (T089), following the full rule test matrix: a labelled input-like body
// holding a value with a chevron at its right, across every style including white-on-white; an input without a chevron and
// a filled button as negatives; a box with a centred caption and a chevron (select or drop-down button) as the ambiguous
// case; and the `selectedValue` state's visual grounding (the value text itself comes from OCR, T084).
// Written first: fails until T089 adds the rule.
[Trait("Story", "US2")]
public sealed class SelectRuleTests
{
    private const string Rule = "controls/select.rule.json";

    [Theory]
    [MemberData(nameof(BaselineRules.AllStyles), MemberType = typeof(BaselineRules))]
    public void A_labelled_input_like_body_with_a_chevron_is_a_select(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Selection(style);
        AssertPositive(ScoreOf(scene, "select"), "Select", style, scene.Latent, "select");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void An_input_without_a_chevron_is_not_a_select(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Inputs(style), "text");
        Assert.False(BaselineRules.IsCredibly(s, "Select"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_filled_button_is_not_a_select(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Buttons(style), "primary");
        Assert.False(BaselineRules.IsCredibly(s, "Select"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_centred_caption_with_a_chevron_is_not_confirmed(MatrixStyle style)
    {
        Require(Rule);
        AssertAmbiguous(ScoreOf(ControlScenes.Ambiguous("chevron-centred", style), "box"), "Select", style.ToString());
    }

    [Theory]
    [MemberData(nameof(BaselineRules.VisibleStyles), MemberType = typeof(BaselineRules))]
    public void A_selected_value_is_grounded_in_the_select_holding_text(MatrixStyle style)
    {
        Scene scene = ControlScenes.Selection(style);
        AssertState(Rule, "selectedValue", null, scene.Context, Shape(scene.Context, scene.Boxes["select"]), unstated: null, style.ToString());
    }
}
