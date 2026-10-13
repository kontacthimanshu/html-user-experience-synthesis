using Uxc.Core.Geometry;
using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

// Per-rule tests for rules/controls/slider.rule.json (T091), following the rule test matrix for a control with an intrinsic
// fill (scale × palette × every radius of its neighbours): a labelled pill track with an accent fill and a round thumb; a
// plain line with no thumb (FR-073) and a progress bar as negatives; a filled track with a square marker (slider or progress)
// as the ambiguous case. The detector may split a track at its thumb, so the classification is looked for on any element of
// the slider that spans at least half its width. Written first: fails until T091 adds the rule.
[Trait("Story", "US2")]
public sealed class SliderRuleTests
{
    private const string Rule = "controls/slider.rule.json";

    private static Box Around(Box b, int s) => new(b.X - (4 * s), b.Y - (4 * s), b.Width + (8 * s), b.Height + (8 * s));

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_labelled_track_with_a_round_thumb_is_a_slider(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Ranges(style);
        CandidateScoring scoring = BaselineRules.Score(scene.Context);
        (Uxc.Vom.VomElement? hit, string account) = CredibleWithin(scoring, scene.Context, Around(scene.Boxes["slider"], style.Scale), "Slider");
        Assert.True(hit is not null, $"{style}: no part of the slider is credibly a Slider; {account}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_line_with_no_thumb_is_not_a_slider(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Ranges(style);
        ElementScoring s = BaselineRules.Score(scene.Context)[BaselineRules.At(scene.Context, scene.Boxes["line"]).Id];
        Assert.False(BaselineRules.IsCredibly(s, "Slider"), $"{style}: a line is not a slider without a thumb (FR-073); {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_progress_bar_is_not_a_slider(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Ranges(style);
        CandidateScoring scoring = BaselineRules.Score(scene.Context);
        (Uxc.Vom.VomElement? hit, string account) = CredibleWithin(scoring, scene.Context, Around(scene.Boxes["progress"], style.Scale), "Slider", minWidthShare: 0);
        Assert.True(hit is null, $"{style}: {account}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_filled_track_with_a_square_marker_is_not_confirmed(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Ambiguous("square-marker", style);
        AssertAmbiguousWithin(BaselineRules.Score(scene.Context), scene.Context, Around(scene.Boxes["box"], style.Scale), "Slider", style.ToString());
    }
}
