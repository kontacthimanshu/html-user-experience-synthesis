using Uxc.Core.Geometry;
using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

// Per-rule tests for rules/controls/progress-bar.rule.json (T092), following the rule test matrix for a control with an
// intrinsic fill: a labelled track with a 40 % accent fill and no thumb, at radii 0, 4, 12 (capped) and pill; a slider and
// a plain line as negatives; a filled track with a square marker as the ambiguous case. As for the slider, the
// classification may sit on any part spanning at least half the bar. Written first: fails until T092 adds the rule.
[Trait("Story", "US2")]
public sealed class ProgressBarRuleTests
{
    private const string Rule = "controls/progress-bar.rule.json";

    private static Box Around(Box b, int s) => new(b.X - (4 * s), b.Y - (4 * s), b.Width + (8 * s), b.Height + (8 * s));

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_labelled_partly_filled_track_without_a_thumb_is_a_progress_bar(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Ranges(style);
        (Uxc.Vom.VomElement? hit, string account) = CredibleWithin(BaselineRules.Score(scene.Context), scene.Context, Around(scene.Boxes["progress"], style.Scale), "ProgressBar");
        Assert.True(hit is not null, $"{style}: no part of the bar is credibly a ProgressBar; {account}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_slider_is_not_a_progress_bar(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Ranges(style);
        (Uxc.Vom.VomElement? hit, string account) = CredibleWithin(BaselineRules.Score(scene.Context), scene.Context, Around(scene.Boxes["slider"], style.Scale), "ProgressBar", minWidthShare: 0);
        Assert.True(hit is null, $"{style}: a thumb makes it a slider; {account}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_plain_line_is_not_a_progress_bar(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Ranges(style);
        ElementScoring s = BaselineRules.Score(scene.Context)[BaselineRules.At(scene.Context, scene.Boxes["line"]).Id];
        Assert.False(BaselineRules.IsCredibly(s, "ProgressBar"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(ControlRules.FilledStyles), MemberType = typeof(ControlRules))]
    public void A_filled_track_with_a_square_marker_is_not_confirmed(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Ambiguous("square-marker", style);
        AssertAmbiguousWithin(BaselineRules.Score(scene.Context), scene.Context, Around(scene.Boxes["box"], style.Scale), "ProgressBar", style.ToString());
    }
}
