using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Testing.Builders;
using Uxc.Vom;
using static Uxc.Grammar.Tests.Rules.Baseline.BaselineRules;

namespace Uxc.Grammar.Tests.Rules.Baseline;

// The baseline-rule scenes are what they claim to be across the whole rule test matrix, independent of any rule: every
// named part is a VOM element of the right kind, so a rule-test failure means a rule problem, not a scene problem.
public sealed class BaselineSceneTests
{
    [Theory]
    [MemberData(nameof(BaselineRules.AllStyles), MemberType = typeof(BaselineRules))]
    public void The_form_scene_has_its_texts_controls_and_button(MatrixStyle style)
    {
        Scene scene = BaselineScenes.Form(style);

        foreach (string text in new[] { "label1", "value1", "label2" })
        {
            At(scene.Context, scene.Boxes[text], e => e.PrimitiveType == PrimitiveType.TextRegion);
        }

        foreach (string input in new[] { "input1", "input2" })
        {
            VomElement e = At(scene.Context, scene.Boxes[input], e => e.PrimitiveType != PrimitiveType.TextRegion);
            Assert.Equal(scene.Latent, e.BoundaryKind == BoundaryKind.Latent);
        }

        At(scene.Context, scene.Boxes["button"], e => e.PrimitiveType is PrimitiveType.Rectangle or PrimitiveType.RoundedRectangle);
    }

    [Theory]
    [MemberData(nameof(BaselineRules.AllStyles), MemberType = typeof(BaselineRules))]
    public void The_text_scene_has_its_four_text_roles(MatrixStyle style)
    {
        Scene scene = BaselineScenes.Text(style);

        foreach (string text in new[] { "heading", "label", "help", "stray" })
        {
            At(scene.Context, scene.Boxes[text], e => e.PrimitiveType == PrimitiveType.TextRegion);
        }

        At(scene.Context, scene.Boxes["input"], e => e.PrimitiveType != PrimitiveType.TextRegion);
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void The_negative_and_ambiguous_scenes_have_their_box(MatrixStyle style)
    {
        At(BaselineScenes.BareRectangle(style).Context, BaselineScenes.BareRectangle(style).Boxes["rect"], e => e.PrimitiveType != PrimitiveType.TextRegion);
        Scene ambiguous = BaselineScenes.LabelledCentredBox(style);
        At(ambiguous.Context, ambiguous.Boxes["box"], e => e.PrimitiveType != PrimitiveType.TextRegion);
    }

    [Fact]
    public void The_built_in_registry_holds_every_geometric_feature()
    {
        Assert.Superset(new HashSet<string>(Uxc.Grammar.Features.Geometric.GeometricFeatures.All.Select(f => f.Name)), new HashSet<string>(Registry().Names));
    }
}
