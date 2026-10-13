using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

// Per-rule tests for rules/controls/toggle.rule.json (T090), following the rule test matrix for a small control (a capsule
// is always a pill, so the radius axis applies to its neighbours, not to it): labelled on and off capsules; the badge pill
// and a filled button as negatives; an unlabelled capsule as the ambiguous case; and the `on` and `off` states.
// Written first: fails until T090 adds the rule.
[Trait("Story", "US2")]
public sealed class ToggleRuleTests
{
    private const string Rule = "controls/toggle.rule.json";

    [Theory]
    [MemberData(nameof(ControlRules.SmallControlStyles), MemberType = typeof(ControlRules))]
    public void Labelled_capsules_with_a_knob_are_toggles_on_or_off(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Choices(style);
        foreach (string key in new[] { "toggle-on", "toggle-off" })
        {
            AssertPositive(ScoreOf(scene, key), "Toggle", style, latent: false, key);
        }
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_badge_pill_and_a_button_are_not_toggles(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Buttons(style);
        foreach (string key in new[] { "badge", "primary" })
        {
            ElementScoring s = ScoreOf(scene, key);
            Assert.False(BaselineRules.IsCredibly(s, "Toggle"), $"{style} {key}: {BaselineRules.Explain(s)}");
        }
    }

    [Theory]
    [MemberData(nameof(ControlRules.SmallControlStyles), MemberType = typeof(ControlRules))]
    public void An_unlabelled_capsule_is_not_confirmed(MatrixStyle style)
    {
        Require(Rule);
        AssertAmbiguous(ScoreOf(ControlScenes.Ambiguous("lone-capsule", style), "box"), "Toggle", style.ToString());
    }

    [Theory]
    [MemberData(nameof(ControlRules.SmallControlStyles), MemberType = typeof(ControlRules))]
    public void On_is_set_when_the_knob_is_at_the_right_only(MatrixStyle style)
    {
        Scene scene = ControlScenes.Choices(style);
        AssertState(Rule, "on", null, scene.Context, Shape(scene.Context, scene.Boxes["toggle-on"]), Shape(scene.Context, scene.Boxes["toggle-off"]), style.ToString());
    }

    [Theory]
    [MemberData(nameof(ControlRules.SmallControlStyles), MemberType = typeof(ControlRules))]
    public void Off_is_set_when_the_knob_is_at_the_left_only(MatrixStyle style)
    {
        // Declared too (T090): a switch shown off is grounded as off, not merely left without an on state.
        Scene scene = ControlScenes.Choices(style);
        AssertState(Rule, "off", null, scene.Context, Shape(scene.Context, scene.Boxes["toggle-off"]), Shape(scene.Context, scene.Boxes["toggle-on"]), style.ToString());
    }
}
