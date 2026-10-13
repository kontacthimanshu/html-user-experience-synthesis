using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

// Per-rule tests for rules/controls/checkbox.rule.json (T088), following the rule test matrix for a small control:
// checked, unchecked and indeterminate labelled squares at radius 0 and 4; an unselected radio and a bare rectangle as
// negatives; a fully rounded box with a check (radius 12 or pill on a 16 px square: a circle) as the ambiguous case; and the
// `checked` and `indeterminate` states. Written first: fails until T088 adds the rule.
[Trait("Story", "US2")]
public sealed class CheckboxRuleTests
{
    private const string Rule = "controls/checkbox.rule.json";

    [Theory]
    [MemberData(nameof(ControlRules.SmallControlStyles), MemberType = typeof(ControlRules))]
    public void Labelled_small_squares_are_checkboxes_in_every_state(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Choices(style);
        foreach (string key in new[] { "checked", "unchecked", "mixed" })
        {
            AssertPositive(ScoreOf(scene, key), "Checkbox", style, latent: false, key);
        }
    }

    [Theory]
    [MemberData(nameof(ControlRules.SmallControlStyles), MemberType = typeof(ControlRules))]
    public void An_unselected_radio_is_not_a_checkbox(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Choices(style), "radio-off");
        Assert.False(BaselineRules.IsCredibly(s, "Checkbox"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_bare_rectangle_is_not_a_checkbox(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(BaselineScenes.BareRectangle(style), "rect");
        Assert.False(BaselineRules.IsCredibly(s, "Checkbox"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_fully_rounded_box_with_a_check_is_not_confirmed(MatrixStyle style)
    {
        Require(Rule);
        AssertAmbiguous(ScoreOf(ControlScenes.Ambiguous("round-check", style), "box"), "Checkbox", style.ToString());
    }

    [Theory]
    [MemberData(nameof(ControlRules.SmallControlStyles), MemberType = typeof(ControlRules))]
    public void Checked_is_set_on_the_ticked_square_only(MatrixStyle style)
    {
        Scene scene = ControlScenes.Choices(style);
        AssertState(Rule, "checked", null, scene.Context, Shape(scene.Context, scene.Boxes["checked"]), Shape(scene.Context, scene.Boxes["unchecked"]), style.ToString());
    }

    [Theory]
    [MemberData(nameof(ControlRules.SmallControlStyles), MemberType = typeof(ControlRules))]
    public void Indeterminate_is_set_on_the_barred_square_only(MatrixStyle style)
    {
        Scene scene = ControlScenes.Choices(style);
        AssertState(Rule, "indeterminate", null, scene.Context, Shape(scene.Context, scene.Boxes["mixed"]), Shape(scene.Context, scene.Boxes["checked"]), style.ToString());
    }
}
