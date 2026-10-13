using Uxc.Core.Inference;
using Uxc.Grammar.Scoring;
using Uxc.Primitives.Shapes;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Baseline.BaselineRules;

namespace Uxc.Grammar.Tests.Rules.Baseline;

// Per-rule tests for rules/controls/text-input.rule.json (T063), following the full rule test matrix: positive across
// 1×/2×, border or none, radii 0/4/12/pill, both palettes and white-on-white; the bare-rectangle negative; the button as a
// negative; and an ambiguous labelled box with centred content. Written first: fails until T063–T065 add the rules.
[Trait("Story", "US1")]
public sealed class TextInputRuleTests
{
    private const string Rule = "controls/text-input.rule.json";

    [Theory]
    [MemberData(nameof(BaselineRules.AllStyles), MemberType = typeof(BaselineRules))]
    public void A_labelled_input_holding_a_value_is_a_text_input(MatrixStyle style)
    {
        RequireRule(Rule);
        Scene scene = BaselineScenes.Form(style);
        ElementScoring s = Score(scene.Context)[At(scene.Context, scene.Boxes["input1"], e => e.PrimitiveType != PrimitiveType.TextRegion).Id];

        Assert.True(IsCredibly(s, "TextInput"), $"{style}: {Explain(s)}");
        if (style.Radius is RadiusStyle.None or RadiusStyle.Small && !scene.Latent)
        {
            Assert.True(s.Confidence.State == ConfidenceState.Confirmed, $"{style}: a plain labelled input must be Confirmed; {Explain(s)}");
        }
    }

    [Theory]
    [MemberData(nameof(BaselineRules.AllStyles), MemberType = typeof(BaselineRules))]
    public void An_empty_labelled_input_repeating_the_first_is_a_text_input(MatrixStyle style)
    {
        RequireRule(Rule);
        Scene scene = BaselineScenes.Form(style);
        ElementScoring s = Score(scene.Context)[At(scene.Context, scene.Boxes["input2"], e => e.PrimitiveType != PrimitiveType.TextRegion).Id];

        Assert.True(IsCredibly(s, "TextInput"), $"{style}: {Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_bare_rectangle_is_not_a_text_input(MatrixStyle style)
    {
        RequireRule(Rule);
        Scene scene = BaselineScenes.BareRectangle(style);
        ElementScoring s = Score(scene.Context)[At(scene.Context, scene.Boxes["rect"]).Id];

        Assert.False(IsCredibly(s, "TextInput"), $"{style}: one visual characteristic alone must not make a text input (FR-044); {Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void The_button_is_not_a_text_input(MatrixStyle style)
    {
        RequireRule(Rule);
        Scene scene = BaselineScenes.Form(style);
        ElementScoring s = Score(scene.Context)[At(scene.Context, scene.Boxes["button"]).Id];

        Assert.False(IsCredibly(s, "TextInput"), $"{style}: {Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_labelled_box_with_centred_content_is_not_confirmed_as_either_control(MatrixStyle style)
    {
        RequireRule(Rule);
        Scene scene = BaselineScenes.LabelledCentredBox(style);
        ElementScoring s = Score(scene.Context)[At(scene.Context, scene.Boxes["box"], e => e.PrimitiveType != PrimitiveType.TextRegion).Id];

        Assert.False(s.Confidence.State == ConfidenceState.Confirmed && s.Winner?.CandidateType is "TextInput" or "Button",
            $"{style}: conflicting evidence must not confirm one reading; {Explain(s)}");
        Assert.Contains(s.Candidates, c => c.CandidateType == "TextInput");   // the reading is kept for explanation
    }
}

// Per-rule tests for rules/controls/button.rule.json (T064), following the rule test matrix. Written first.
[Trait("Story", "US1")]
public sealed class ButtonRuleTests
{
    private const string Rule = "controls/button.rule.json";

    [Theory]
    [MemberData(nameof(BaselineRules.AllStyles), MemberType = typeof(BaselineRules))]
    public void A_filled_box_with_a_centred_caption_in_a_form_is_a_button(MatrixStyle style)
    {
        RequireRule(Rule);
        Scene scene = BaselineScenes.Form(style);
        ElementScoring s = Score(scene.Context)[At(scene.Context, scene.Boxes["button"]).Id];

        Assert.True(IsCredibly(s, "Button"), $"{style}: {Explain(s)}");
        if (style.Radius is RadiusStyle.None or RadiusStyle.Small)
        {
            Assert.True(s.Confidence.State == ConfidenceState.Confirmed, $"{style}: a plain primary button must be Confirmed; {Explain(s)}");
        }
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_bare_rectangle_is_not_a_button(MatrixStyle style)
    {
        RequireRule(Rule);
        Scene scene = BaselineScenes.BareRectangle(style);
        ElementScoring s = Score(scene.Context)[At(scene.Context, scene.Boxes["rect"]).Id];

        Assert.False(IsCredibly(s, "Button"), $"{style}: {Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_labelled_input_is_not_a_button(MatrixStyle style)
    {
        RequireRule(Rule);
        Scene scene = BaselineScenes.Form(style);
        ElementScoring s = Score(scene.Context)[At(scene.Context, scene.Boxes["input1"], e => e.PrimitiveType != PrimitiveType.TextRegion).Id];

        Assert.False(IsCredibly(s, "Button"), $"{style}: {Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_labelled_box_with_centred_content_keeps_the_button_reading(MatrixStyle style)
    {
        RequireRule(Rule);
        Scene scene = BaselineScenes.LabelledCentredBox(style);
        ElementScoring s = Score(scene.Context)[At(scene.Context, scene.Boxes["box"], e => e.PrimitiveType != PrimitiveType.TextRegion).Id];

        Assert.Contains(s.Candidates, c => c.CandidateType == "Button");
        Assert.False(s.Confidence.State == ConfidenceState.Confirmed && s.Winner?.CandidateType == "Button", $"{style}: {Explain(s)}");
    }
}
