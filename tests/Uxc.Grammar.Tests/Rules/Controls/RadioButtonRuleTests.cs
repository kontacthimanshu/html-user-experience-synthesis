using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

// Per-rule tests for rules/controls/radio-button.rule.json (T087), following the rule test matrix for a fixed-shape small
// control (scale × palette × border or none × radius 0/4; a circle has no radius axis): selected and unselected radios
// in a vertical and a horizontal labelled group; a large textured circle (an avatar, spec edge case) and an unchecked
// checkbox as negatives; one selected circle with no label or siblings as the ambiguous case; and the `selected` state.
// Written first: fails until T087 adds the rule.
[Trait("Story", "US2")]
public sealed class RadioButtonRuleTests
{
    private const string Rule = "controls/radio-button.rule.json";

    [Theory]
    [MemberData(nameof(ControlRules.SmallControlStyles), MemberType = typeof(ControlRules))]
    public void Labelled_circles_in_a_group_are_radio_buttons_selected_or_not(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Choices(style);
        foreach (string key in new[] { "radio-on", "radio-off", "radio-h-on", "radio-h-off" })
        {
            AssertPositive(ScoreOf(scene, key), "RadioButton", style, latent: false, key);
        }
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_large_textured_circle_is_not_a_radio_button(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Media(style), "avatar");
        Assert.False(BaselineRules.IsCredibly(s, "RadioButton"), $"{style}: a large or textured circle is an avatar, not a radio; {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.SmallControlStyles), MemberType = typeof(ControlRules))]
    public void An_unchecked_checkbox_is_not_a_radio_button(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Choices(style), "unchecked");
        Assert.False(BaselineRules.IsCredibly(s, "RadioButton"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.SmallControlStyles), MemberType = typeof(ControlRules))]
    public void A_lone_selected_circle_is_not_confirmed(MatrixStyle style)
    {
        Require(Rule);
        AssertAmbiguous(ScoreOf(ControlScenes.Ambiguous("lone-radio", style), "box"), "RadioButton", style.ToString());
    }

    [Theory]
    [MemberData(nameof(ControlRules.SmallControlStyles), MemberType = typeof(ControlRules))]
    public void Selected_is_set_on_the_dotted_circle_only(MatrixStyle style)
    {
        Scene scene = ControlScenes.Choices(style);
        AssertState(Rule, "selected", null, scene.Context, Shape(scene.Context, scene.Boxes["radio-on"]), Shape(scene.Context, scene.Boxes["radio-off"]), $"{style} vertical");
        AssertState(Rule, "selected", null, scene.Context, Shape(scene.Context, scene.Boxes["radio-h-on"]), Shape(scene.Context, scene.Boxes["radio-h-off"]), $"{style} horizontal");
    }
}
