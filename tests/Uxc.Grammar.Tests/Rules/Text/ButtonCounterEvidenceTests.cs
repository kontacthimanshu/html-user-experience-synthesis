using Uxc.Core.Inference;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Text;

// The button rule's US15 counter-evidence (tasks.md T183; extended by T187; FR-210, FR-211): rules/controls/button.rule.json
// weighs inDataColumn, repeatedVariedShortText and metadataRowPlacement against a button, so pills in a data column or a
// metadata row are not buttons, while the same pill shapes in a form footer stay buttons. Rule test matrix for a pill.
// Written first: fails until T187 extends the rule.
[Trait("Story", "US15")]
public sealed class ButtonCounterEvidenceTests
{
    private const string Rule = "controls/button.rule.json";

    private static readonly string[] Counter = ["inDataColumn", "repeatedVariedShortText", "metadataRowPlacement"];

    [Fact]
    public void The_button_rule_weighs_the_context_features_as_counter_evidence()
    {
        GrammarRule button = Rule(Rule);
        string[] declared = [.. button.CounterEvidence.Select(c => c.Feature)];

        Assert.All(Counter, f => Assert.True(declared.Contains(f), $"rules/{Rule} has no counter-evidence '{f}' (tasks.md T187); it has [{string.Join(", ", declared)}]"));
        Assert.All(button.CounterEvidence.Where(c => Counter.Contains(c.Feature)), c => Assert.InRange(c.Weight, 0.05, 1));
    }

    [Theory]
    [MemberData(nameof(TextRules.PillStyles), MemberType = typeof(TextRules))]
    public void Pills_in_a_data_column_are_not_buttons(MatrixStyle style)
    {
        TextRules.Require("text/status-label.rule.json");
        foreach (string pill in (string[])["status-1", "status-2", "status-3"])
        {
            ElementScoring s = ScoreOf(TextScenes.StatusTable(style), pill);
            Assert.False(BaselineRules.IsCredibly(s, "Button"), $"{style} {pill}: {BaselineRules.Explain(s)}");

            // Where the button reading is kept, the data column counts against it.
            SemanticCandidate? button = s.Candidates.FirstOrDefault(c => c.CandidateType == "Button");
            if (button is not null)
            {
                Assert.Contains(button.CounterEvidence, e => e.Feature == "inDataColumn" && e.Value > 0);
            }
        }
    }

    [Theory]
    [MemberData(nameof(TextRules.PillStyles), MemberType = typeof(TextRules))]
    public void A_pill_in_a_metadata_row_is_not_a_button(MatrixStyle style)
    {
        TextRules.Require("text/status-label.rule.json");
        ElementScoring s = ScoreOf(TextScenes.CardTags(style), "meta-pill");
        Assert.False(BaselineRules.IsCredibly(s, "Button"), $"{style}: {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(TextRules.PillStyles), MemberType = typeof(TextRules))]
    public void Repeated_varied_tags_are_not_buttons(MatrixStyle style)
    {
        TextRules.Require("text/tag-chip.rule.json");
        foreach (string tag in (string[])["tag-1", "tag-2", "tag-3"])
        {
            ElementScoring s = ScoreOf(TextScenes.CardTags(style), tag);
            Assert.False(BaselineRules.IsCredibly(s, "Button"), $"{style} {tag}: {BaselineRules.Explain(s)}");
        }
    }

    [Theory]
    [MemberData(nameof(TextRules.PillStyles), MemberType = typeof(TextRules))]
    public void The_primary_pill_in_a_form_footer_stays_a_button(MatrixStyle style)
    {
        // The counter-evidence must not cost real buttons their reading: the filled primary pill under a form.
        GrammarRule button = Rule(Rule);
        Assert.True(button.CounterEvidence.Any(c => c.Feature == "inDataColumn"), $"rules/{Rule} has no inDataColumn counter-evidence yet (tasks.md T187)");
        ElementScoring s = ScoreOf(TextScenes.FormFooter(style), "footer-primary");
        Assert.True(BaselineRules.IsCredibly(s, "Button"), $"{style}: {BaselineRules.Explain(s)}");
        Assert.True(s.Confidence.State >= ConfidenceState.Probable, $"{style}: {BaselineRules.Explain(s)}");
    }
}
