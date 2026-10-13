using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Text;

// Per-rule tests for rules/text/status-label.rule.json (tasks.md T183, rule added by T187; FR-210, FR-211), following the rule
// test matrix for a pill: pills in a table's data column with varied wording, and a pill in a card's metadata row, are status
// labels; pills in a form footer are not; a lone button-shaped pill is the ambiguous case.
// Written first: fails until T187 adds the rule.
[Trait("Story", "US15")]
public sealed class StatusLabelRuleTests
{
    private const string Rule = "text/status-label.rule.json";

    [Theory]
    [MemberData(nameof(TextRules.PillStyles), MemberType = typeof(TextRules))]
    public void Pills_in_a_data_column_are_status_labels(MatrixStyle style)
    {
        TextRules.Require(Rule);
        foreach (string pill in (string[])["status-1", "status-2", "status-3"])
        {
            AssertPositive(ScoreOf(TextScenes.StatusTable(style), pill), "StatusLabel", style, latent: false, pill);
        }
    }

    [Theory]
    [MemberData(nameof(TextRules.PillStyles), MemberType = typeof(TextRules))]
    public void A_pill_in_a_metadata_row_is_a_status_label(MatrixStyle style)
    {
        TextRules.Require(Rule);
        ElementScoring s = ScoreOf(TextScenes.CardTags(style), "meta-pill");
        Assert.True(BaselineRules.IsCredibly(s, "StatusLabel") || BaselineRules.IsCredibly(s, "Tag"),
            $"{style}: a metadata-row pill is non-interactive styled text (status label or tag); {BaselineRules.Explain(s)}");
        Assert.False(s.Winner?.Interactive ?? false, $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(TextRules.PillStyles), MemberType = typeof(TextRules))]
    public void Pills_in_a_form_footer_are_not_status_labels(MatrixStyle style)
    {
        TextRules.Require(Rule);
        foreach (string pill in (string[])["footer-primary", "footer-secondary"])
        {
            ElementScoring s = ScoreOf(TextScenes.FormFooter(style), pill);
            Assert.False(BaselineRules.IsCredibly(s, "StatusLabel"), $"{style} {pill}: {BaselineRules.Explain(s)}");
        }
    }

    [Theory]
    [MemberData(nameof(TextRules.PillStyles), MemberType = typeof(TextRules))]
    public void A_lone_button_shaped_pill_is_not_confirmed_as_a_status_label(MatrixStyle style)
    {
        TextRules.Require(Rule);
        AssertAmbiguous(ScoreOf(TextScenes.LonePill(style), "pill"), "StatusLabel", style.ToString());
    }
}
