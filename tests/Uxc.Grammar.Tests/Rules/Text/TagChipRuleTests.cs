using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Text;

// Per-rule tests for rules/text/tag-chip.rule.json (tasks.md T183, rule added by T187; FR-210, FR-211, FR-213), following the
// rule test matrix for a pill (scale × palette × radius 0/4/12/pill × border or none): short pills repeated with varied
// wording in a card body are tags, and a chip with a dismiss glyph is still a tag; the same pills in a form footer (real
// buttons) are not; a lone pill shaped like a button is the ambiguous case.
// Written first: fails until T187 adds the rule.
[Trait("Story", "US15")]
public sealed class TagChipRuleTests
{
    private const string Rule = "text/tag-chip.rule.json";

    [Theory]
    [MemberData(nameof(TextRules.PillStyles), MemberType = typeof(TextRules))]
    public void Repeated_varied_pills_in_a_card_body_are_tags(MatrixStyle style)
    {
        TextRules.Require(Rule);
        foreach (string tag in (string[])["tag-1", "tag-2", "tag-3"])
        {
            AssertPositive(ScoreOf(TextScenes.CardTags(style), tag), "Tag", style, latent: false, tag);
        }
    }

    [Theory]
    [MemberData(nameof(TextRules.PillStyles), MemberType = typeof(TextRules))]
    public void A_chip_with_a_dismiss_glyph_is_still_a_tag(MatrixStyle style)
    {
        TextRules.Require(Rule);
        AssertPositive(ScoreOf(TextScenes.CardTags(style), "chip"), "Tag", style, latent: false, "chip");
    }

    [Theory]
    [MemberData(nameof(TextRules.PillStyles), MemberType = typeof(TextRules))]
    public void Pills_in_a_form_footer_are_not_tags(MatrixStyle style)
    {
        TextRules.Require(Rule);
        foreach (string pill in (string[])["footer-primary", "footer-secondary"])
        {
            ElementScoring s = ScoreOf(TextScenes.FormFooter(style), pill);
            Assert.False(BaselineRules.IsCredibly(s, "Tag"), $"{style} {pill}: {BaselineRules.Explain(s)}");
        }
    }

    [Theory]
    [MemberData(nameof(TextRules.PillStyles), MemberType = typeof(TextRules))]
    public void A_status_pill_in_a_data_column_is_not_a_tag(MatrixStyle style)
    {
        TextRules.Require(Rule);
        ElementScoring s = ScoreOf(TextScenes.StatusTable(style), "status-1");
        Assert.False(BaselineRules.IsCredibly(s, "Tag"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(TextRules.PillStyles), MemberType = typeof(TextRules))]
    public void A_lone_button_shaped_pill_is_not_confirmed_as_a_tag(MatrixStyle style)
    {
        TextRules.Require(Rule);
        AssertAmbiguous(ScoreOf(TextScenes.LonePill(style), "pill"), "Tag", style.ToString());
    }
}
