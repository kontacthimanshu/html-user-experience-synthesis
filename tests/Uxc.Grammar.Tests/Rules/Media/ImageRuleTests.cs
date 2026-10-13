using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Grammar.Tests.Rules.Controls;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Media;

// Per-rule tests for rules/media/image.rule.json (T094), following the rule test matrix (scale × palette, with the page's
// radii varying around it): a photograph-like patch; a bare flat rectangle and a filled button as negatives; a 40 px
// photographic square (image or icon) as the ambiguous case. Written first: fails until T094 adds the rule.
[Trait("Story", "US2")]
public sealed class ImageRuleTests
{
    private const string Rule = "media/image.rule.json";

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_photographic_patch_is_an_image(MatrixStyle style)
    {
        Require(Rule);
        AssertPositive(ScoreOf(ControlScenes.Media(style), "image"), "Image", style, latent: false, "image");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_flat_rectangle_is_not_an_image(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(BaselineScenes.BareRectangle(style), "rect");
        Assert.False(BaselineRules.IsCredibly(s, "Image"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_filled_button_is_not_an_image(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Buttons(style), "primary");
        Assert.False(BaselineRules.IsCredibly(s, "Image"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_small_photographic_square_is_not_confirmed(MatrixStyle style)
    {
        Require(Rule);
        AssertAmbiguous(ScoreOf(ControlScenes.Ambiguous("mid-patch", style), "box"), "Image", style.ToString());
    }
}
