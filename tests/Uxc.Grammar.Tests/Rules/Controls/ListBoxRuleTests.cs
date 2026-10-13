using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

// Per-rule tests for rules/controls/list-box.rule.json (T092; FR-218), following the full rule test matrix: labelled boxes of
// stacked rows with highlighted selections and a scrollbar, single- and multi-select, across every style including
// white-on-white; a select (single line, chevron) and a textarea as negatives; stacked rows with no highlight and no
// scrollbar as the ambiguous case; and the `multiple` state. Written first: fails until T092 adds the rule.
[Trait("Story", "US2")]
public sealed class ListBoxRuleTests
{
    private const string Rule = "controls/list-box.rule.json";

    [Theory]
    [MemberData(nameof(BaselineRules.AllStyles), MemberType = typeof(BaselineRules))]
    public void Stacked_rows_with_highlighted_selections_and_a_scrollbar_are_list_boxes(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = ControlScenes.Selection(style);
        foreach (string key in new[] { "single", "multi" })
        {
            AssertPositive(ScoreOf(scene, key), "ListBox", style, scene.Latent, key);
        }
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_select_is_not_a_list_box(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Selection(style), "select");
        Assert.False(BaselineRules.IsCredibly(s, "ListBox"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_text_area_is_not_a_list_box(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(ControlScenes.Inputs(style), "textarea");
        Assert.False(BaselineRules.IsCredibly(s, "ListBox"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void Plain_stacked_rows_without_highlight_or_scrollbar_are_not_confirmed(MatrixStyle style)
    {
        Require(Rule);
        AssertAmbiguous(ScoreOf(ControlScenes.Ambiguous("plain-rows", style), "box"), "ListBox", style.ToString());
    }

    [Theory]
    [MemberData(nameof(BaselineRules.VisibleStyles), MemberType = typeof(BaselineRules))]
    public void Multiple_is_set_when_more_than_one_row_is_highlighted(MatrixStyle style)
    {
        Scene scene = ControlScenes.Selection(style);
        AssertState(Rule, "multiple", null, scene.Context, Shape(scene.Context, scene.Boxes["multi"]), Shape(scene.Context, scene.Boxes["single"]), style.ToString());
    }
}
