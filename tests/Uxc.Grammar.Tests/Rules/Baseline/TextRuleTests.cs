using Cssimg.Decoding;
using Uxc.Core.Geometry;
using Uxc.Core.Inference;
using Uxc.Grammar.Features;
using Uxc.Grammar.Features.TextRoles;
using Uxc.Grammar.Scoring;
using Uxc.Primitives.Shapes;
using Uxc.Testing;
using Uxc.Testing.Builders;
using Uxc.Vom;
using static Uxc.Grammar.Tests.Rules.Baseline.BaselineRules;

namespace Uxc.Grammar.Tests.Rules.Baseline;

// Per-rule tests for the text rules of T065 (rules/text/label, heading, paragraph), following the rule test matrix where
// it is relevant to text: 1×/2× and both palettes for every case, and the neighbouring control in every border and radius
// style including white-on-white (the label must find a latent input too). Written first: fails until T065.
internal static class TextRoles
{
    public static ElementScoring Of(Scene scene, string part) =>
        Score(scene.Context)[At(scene.Context, scene.Boxes[part], e => e.PrimitiveType == PrimitiveType.TextRegion).Id];
}

[Trait("Story", "US1")]
public sealed class LabelRuleTests
{
    private const string Rule = "text/label.rule.json";

    [Theory]
    [MemberData(nameof(BaselineRules.AllStyles), MemberType = typeof(BaselineRules))]
    public void Text_directly_above_an_input_is_a_label(MatrixStyle style)
    {
        RequireRule(Rule);
        Scene scene = BaselineScenes.Text(style);
        ElementScoring s = TextRoles.Of(scene, "label");

        Assert.True(IsCredibly(s, "Label"), $"{style}: {Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.AllStyles), MemberType = typeof(BaselineRules))]
    public void Both_form_labels_are_labels(MatrixStyle style)
    {
        RequireRule(Rule);
        Scene scene = BaselineScenes.Form(style);

        Assert.True(IsCredibly(TextRoles.Of(scene, "label1"), "Label"), $"{style}: {Explain(TextRoles.Of(scene, "label1"))}");
        Assert.True(IsCredibly(TextRoles.Of(scene, "label2"), "Label"), $"{style}: {Explain(TextRoles.Of(scene, "label2"))}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void Headings_help_text_and_input_values_are_not_labels(MatrixStyle style)
    {
        RequireRule(Rule);
        Scene text = BaselineScenes.Text(style), form = BaselineScenes.Form(style);

        foreach ((Scene scene, string part) in new[] { (text, "heading"), (text, "help"), (form, "value1") })
        {
            ElementScoring s = TextRoles.Of(scene, part);
            Assert.False(IsCredibly(s, "Label"), $"{style} {part}: {Explain(s)}");
        }
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_short_line_far_from_any_control_is_not_confirmed_as_a_label(MatrixStyle style)
    {
        RequireRule(Rule);
        ElementScoring s = TextRoles.Of(BaselineScenes.Text(style), "stray");

        Assert.False(s.Confidence.State == ConfidenceState.Confirmed && s.Winner?.CandidateType == "Label",
            $"{style}: label-sized text with no control to label is not a confirmed label; {Explain(s)}");
    }
}

[Trait("Story", "US1")]
public sealed class HeadingRuleTests
{
    private const string Rule = "text/heading.rule.json";

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void Text_twice_the_size_and_heavier_at_the_top_is_a_heading(MatrixStyle style)
    {
        RequireRule(Rule);
        ElementScoring s = TextRoles.Of(BaselineScenes.Text(style), "heading");

        Assert.True(IsCredibly(s, "Heading"), $"{style}: {Explain(s)}");
        Assert.Equal(ConfidenceState.Confirmed, s.Confidence.State);
    }

    private static readonly Lazy<InferenceContext> Login = new(() => Context(
        new ImageSharpDecoder().Decode(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic", "mockup.png")), 1));

    [Fact]
    public void A_title_below_its_cards_logo_still_leads_the_card_and_is_a_heading()
    {
        // login-basic: the decorative logo blob stands above "Sign in"; a graphic does not displace a title.
        RequireRule(Rule);
        VomElement title = At(Login.Value, new Box(471, 265, 92, 26), e => e.PrimitiveType == PrimitiveType.TextRegion);
        FeatureValue leads = new FeatureRegistry().RegisterTextRoles().Evaluate("leadsContainer", title, Login.Value, FeatureParameters.Empty);
        ElementScoring s = Score(Login.Value)[title.Id];

        Assert.Equal(1, leads.Value);
        Assert.Contains("below graphic", leads.Detail, StringComparison.Ordinal);
        Assert.True(IsCredibly(s, "Heading"), Explain(s));
        Assert.Equal(ConfidenceState.Confirmed, s.Confidence.State);
    }

    private static readonly Lazy<InferenceContext> Typography = new(() => Context(
        new ImageSharpDecoder().Decode(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "typography", "mockup.png")), 1));

    [Fact]
    public void A_lone_field_labelled_right_above_is_a_form_stack_and_a_text_input()
    {
        // The typography golden's one field ("Email address" over "ada@example.com"): no other field to repeat it, yet its
        // own label above it in the column makes the label/control stack a form is made of.
        VomElement field = At(Typography.Value, new Box(120, 278, 360, 40));
        FeatureValue stack = BaselineRules.Features.Evaluate("alignedFormStructure", field, Typography.Value, FeatureParameters.Empty);
        ElementScoring s = Score(Typography.Value)[field.Id];

        Assert.True(stack.Value >= 0.9, stack.Detail);
        Assert.True(IsCredibly(s, "TextInput"), Explain(s));
        Assert.Equal(ConfidenceState.Confirmed, s.Confidence.State);
    }

    [Fact]
    public void The_login_card_is_a_card_its_button_no_list_highlight()
    {
        // The white card holding the logo, "Sign in", the form and its blue button: the button, inset 40 px, is no list row's
        // highlight (rowSelectionHighlight counted it, and the card stayed below Modal, Ambiguous).
        VomElement card = At(Login.Value, new Box(431, 151, 418, 478));
        FeatureValue highlight = BaselineRules.Features.Evaluate("rowSelectionHighlight", card, Login.Value, FeatureParameters.Empty);
        ElementScoring s = Score(Login.Value)[card.Id];

        Assert.Equal(0, highlight.Value);
        Assert.True(IsCredibly(s, "Card"), Explain(s));
        Assert.Equal(ConfidenceState.Confirmed, s.Confidence.State);
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void Text_or_a_control_above_a_line_keeps_it_from_leading(MatrixStyle style)
    {
        Scene scene = BaselineScenes.Text(style);
        FeatureRegistry registry = new FeatureRegistry().RegisterTextRoles();
        foreach (string part in new[] { "label", "help" })   // below the heading; below the input
        {
            VomElement line = At(scene.Context, scene.Boxes[part], e => e.PrimitiveType == PrimitiveType.TextRegion);
            FeatureValue v = registry.Evaluate("leadsContainer", line, scene.Context, FeatureParameters.Empty);
            Assert.True(v.Value == 0, $"{style} {part}: {v.Detail}");
        }
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void Body_sized_text_is_not_a_heading(MatrixStyle style)
    {
        RequireRule(Rule);
        Scene scene = BaselineScenes.Text(style);

        foreach (string part in new[] { "label", "help", "stray" })
        {
            ElementScoring s = TextRoles.Of(scene, part);
            Assert.False(IsCredibly(s, "Heading"), $"{style} {part}: {Explain(s)}");
        }
    }
}

[Trait("Story", "US1")]
public sealed class ParagraphRuleTests
{
    private const string Rule = "text/paragraph.rule.json";

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_body_text_line_below_an_input_is_a_paragraph(MatrixStyle style)
    {
        RequireRule(Rule);
        ElementScoring s = TextRoles.Of(BaselineScenes.Text(style), "help");

        Assert.True(IsCredibly(s, "Paragraph"), $"{style}: {Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void Headings_and_labels_are_not_paragraphs(MatrixStyle style)
    {
        RequireRule(Rule);
        Scene scene = BaselineScenes.Text(style);

        foreach (string part in new[] { "heading", "label" })
        {
            ElementScoring s = TextRoles.Of(scene, part);
            Assert.False(IsCredibly(s, "Paragraph"), $"{style} {part}: {Explain(s)}");
        }
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_short_stray_line_keeps_both_text_readings(MatrixStyle style)
    {
        RequireRule(Rule);
        ElementScoring s = TextRoles.Of(BaselineScenes.Text(style), "stray");

        // Label-sized but attached to nothing: the paragraph and label readings are both kept for explanation (FR-184).
        Assert.Contains(s.Candidates, c => c.CandidateType == "Paragraph");
        Assert.Contains(s.Candidates, c => c.CandidateType == "Label");
    }
}
