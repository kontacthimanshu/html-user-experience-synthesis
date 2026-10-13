using Uxc.Core.Inference;
using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Text;

// The non-interactive tie policy of tasks.md T043 (CandidateScorer; FR-212, research R-021) on real scenes with the built-in
// rules and the US15 text rules (T183): a lone button-shaped pill, whose interactive and non-interactive readings are close,
// resolves to the non-interactive reading, with both candidates kept and marked nonInteractivePreferred; a clear button in a
// form footer is not overturned; and whatever the outcome, the element is never a credible interactive control on a tie.
// The policy's arithmetic is unit-tested in Scoring/CandidateScorerTests; these tests prove it with the rules that use it.
// Written first: fails until T187 adds the text rules.
[Trait("Story", "US15")]
public sealed class NonInteractiveTiePolicyTests
{
    private static ElementScoring LonePill(MatrixStyle style)
    {
        TextRules.Require("text/tag-chip.rule.json");
        TextRules.Require("text/status-label.rule.json");
        return ScoreOf(TextScenes.LonePill(style), "pill");
    }

    [Theory]
    [MemberData(nameof(TextRules.PillStyles), MemberType = typeof(TextRules))]
    public void A_close_call_resolves_to_the_non_interactive_reading_and_keeps_the_button(MatrixStyle style)
    {
        ElementScoring s = LonePill(style);
        SemanticCandidate? button = s.Candidates.FirstOrDefault(c => c.CandidateType == "Button");
        SemanticCandidate? passive = s.Candidates.FirstOrDefault(c => !c.Interactive);

        Assert.True(button is not null && passive is not null, $"{style}: both readings must be produced; {BaselineRules.Explain(s)}");
        Assert.False(s.Winner!.Interactive, $"{style}: {BaselineRules.Explain(s)}");
        double lead = button!.Confidence.Score - passive!.Confidence.Score;
        if (lead >= 0 && lead <= 0.05 + 1e-12)
        {
            // The button led, within the margin: the policy decided, and says so on both candidates. (When the non-interactive
            // reading leads outright, the policy has nothing to decide.)
            Assert.Contains(CandidateReasons.NonInteractivePreferred, button.Reasons);
            Assert.Contains(CandidateReasons.NonInteractivePreferred, s.Winner.Reasons);
        }
    }

    [Theory]
    [MemberData(nameof(TextRules.PillStyles), MemberType = typeof(TextRules))]
    public void A_tie_never_leaves_a_credible_interactive_control(MatrixStyle style)
    {
        ElementScoring s = LonePill(style);
        Assert.False(s.Winner is { Interactive: true } && s.Confidence.State >= ConfidenceState.Probable,
            $"{style}: the ambiguous pill must be emitted as non-interactive text (FR-212); {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(TextRules.PillStyles), MemberType = typeof(TextRules))]
    public void A_clear_button_is_not_overturned(MatrixStyle style)
    {
        TextRules.Require("text/tag-chip.rule.json");
        ElementScoring s = ScoreOf(TextScenes.FormFooter(style), "footer-primary");

        Assert.Equal("Button", s.Winner?.CandidateType);
        Assert.DoesNotContain(CandidateReasons.NonInteractivePreferred, s.Winner!.Reasons);
    }
}
