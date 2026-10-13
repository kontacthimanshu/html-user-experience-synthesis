using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

// Per-rule tests for the variant extension of rules/controls/button.rule.json (T093; FR-065: one rule, variants as states):
// every variant is still a Button, across scale × palette × radii 0, 4, 12 and pill; the badge is not a Button; and each
// `variant` state value is set on its own button and not on another. The positives for primary buttons are T061's
// (ButtonRuleTests); these add the five other variants. Written first: fails until T093 extends the rule.
[Trait("Story", "US2")]
public sealed class ButtonVariantRuleTests
{
    private const string Rule = "controls/button.rule.json";

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void Every_variant_is_a_button(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Buttons(style);
        foreach (string key in new[] { "primary", "secondary", "danger", "outlined", "icon-only" })
        {
            AssertPositive(ScoreOf(scene, key), "Button", style, latent: false, key);
        }

        // A link-style button has no box: its caption is the control, and only needs to be credible.
        ElementScoring link = ScoreOf(scene, "link-style", shape: false);
        Assert.True(BaselineRules.IsCredibly(link, "Button"), $"{style} link-style: {BaselineRules.Explain(link)}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_badge_is_not_a_button(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Buttons(style), "badge");
        Assert.False(BaselineRules.IsCredibly(s, "Button"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void The_primary_variant_is_set_on_the_accent_button_only(MatrixStyle style)
    {
        Scene scene = ControlScenes.Buttons(style);
        AssertState(Rule, "variant", "primary", scene.Context, Shape(scene.Context, scene.Boxes["primary"]), Shape(scene.Context, scene.Boxes["secondary"]), style.ToString());
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void Each_other_variant_is_set_on_its_button_and_not_on_the_primary(MatrixStyle style)
    {
        Scene scene = ControlScenes.Buttons(style);
        Uxc.Vom.VomElement primary = Shape(scene.Context, scene.Boxes["primary"]);
        foreach (string variant in new[] { "secondary", "danger", "outlined", "icon-only" })
        {
            AssertState(Rule, "variant", variant, scene.Context, Shape(scene.Context, scene.Boxes[variant]), primary, $"{style} {variant}");
        }

        AssertState(Rule, "variant", "link-style", scene.Context, BaselineRules.At(scene.Context, scene.Boxes["link-style"]), primary, $"{style} link-style");
    }
}
