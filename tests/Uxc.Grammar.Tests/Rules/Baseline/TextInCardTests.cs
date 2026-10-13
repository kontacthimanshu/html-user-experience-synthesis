using Uxc.Core.Geometry;
using Uxc.Grammar.Features;
using Uxc.Grammar.Features.TextRoles;
using Uxc.Grammar.Scoring;
using Uxc.Primitives.Shapes;
using Uxc.Testing.Builders;
using Uxc.Vom;
using static Uxc.Grammar.Tests.Rules.Baseline.BaselineRules;

namespace Uxc.Grammar.Tests.Rules.Baseline;

/// <summary>
/// Text inside a card, panel or form box is beside its controls, not inside one (<c>insideControl</c>, found by T068 on
/// the login golden, whose labels sit in a card): only a box of control height around a line holds it as a value or
/// caption. The same form as <see cref="BaselineScenes.Form"/>, drawn inside a bordered card.
/// </summary>
public sealed class TextInCardTests
{
    [Theory]
    [MemberData(nameof(BaselineRules.VisibleStyles), MemberType = typeof(BaselineRules))]
    public void Labels_in_a_card_are_not_inside_a_control_and_are_labels(MatrixStyle style)
    {
        (InferenceContext context, Dictionary<string, Box> boxes) = Card(style);
        CandidateScoring scoring = Score(context);

        foreach (string label in new[] { "label1", "label2" })
        {
            VomElement text = Text(context, boxes[label]);
            Assert.True(new InsideControlFeature().Evaluate(text, context, FeatureParameters.Empty).Value == 0, $"{style} {label}: inside {text.ParentId}");
            Assert.True(IsCredibly(scoring[text.Id], "Label"), $"{style} {label}: {Explain(scoring[text.Id])}");
        }
    }

    [Theory]
    [MemberData(nameof(BaselineRules.VisibleStyles), MemberType = typeof(BaselineRules))]
    public void A_value_in_an_input_and_a_caption_in_a_button_are_still_inside_their_controls(MatrixStyle style)
    {
        (InferenceContext context, Dictionary<string, Box> boxes) = Card(style);

        foreach (string part in new[] { "value1", "caption" })
        {
            Assert.Equal(1, new InsideControlFeature().Evaluate(Text(context, boxes[part]), context, FeatureParameters.Empty).Value);
        }
    }

    private static VomElement Text(InferenceContext context, Box box) => At(context, box, e => e.PrimitiveType == PrimitiveType.TextRegion);

    private static (InferenceContext, Dictionary<string, Box>) Card(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 400, 300);
        b.Border(10 * s, 10 * s, 380 * s, 280 * s, style.BorderColor, s);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal);

        Word(b, s, 34, 50, "lono", style.Ink);
        boxes["label1"] = WordBox(s, 34, 50, "lono");
        Control(b, style, 34, 58, 300, 36, out _);
        Word(b, s, 46, 81, "nol", style.Ink);
        boxes["value1"] = WordBox(s, 46, 81, "nol");

        Word(b, s, 34, 120, "nolo", style.Ink);
        boxes["label2"] = WordBox(s, 34, 120, "nolo");
        Control(b, style, 34, 128, 300, 36, out _);

        MatrixStyle accent = style with { Bordered = false, FillEqualsParent = false };
        b.RoundedRect(34 * s, 190 * s, 120 * s, 36 * s, accent.RadiusPx(36), style.Accent);
        Word(b, s, 80, 212, "non", MatrixBuilder.White);
        boxes["caption"] = WordBox(s, 80, 212, "non");

        return (Context(b.Build(), s), boxes);
    }
}
