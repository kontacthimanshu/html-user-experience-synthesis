using Cssimg.Core.Pixels;
using Cssimg.Decoding;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Grammar.Features;
using Uxc.Grammar.Patterns;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing;

namespace Uxc.Grammar.Tests.Patterns;

/// <summary>
/// <see cref="ClassificationPropagator"/> (tasks.md T166; FR-079, FR-080) on the dashboard golden's real scoring: the filter
/// fields' strongest reading raises its similar siblings by at most the rule's bonus, never past itself; the outlier card
/// inherits nothing; propagation follows each rule's settings; and an Unknown reading is never confirmed in one step.
/// </summary>
public sealed class ClassificationPropagatorTests
{
    private static readonly Box Region = new(40, 108, 240, 38), Channel = new(304, 108, 240, 38), Period = new(568, 108, 240, 38), OutlierCard = new(856, 354, 384, 152);

    private static readonly Lazy<InferenceContext> Dashboard = new(() =>
        BaselineRules.Context(new ImageSharpDecoder().Decode(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "dashboard", "mockup.png")), 1));

    private static IReadOnlyList<GrammarRule> Rules(Func<GrammarRule, GrammarRule>? textInput = null) =>
        [.. BaselineRules.RuleSet.Rules.Select(r => r.Rule).Select(r => r.Target == "TextInput" && textInput is not null ? textInput(r) : r)];

    private static (CandidateScoring Before, CandidateScoring After) Run(IReadOnlyList<GrammarRule> rules)
    {
        InferenceContext c = Dashboard.Value;
        CandidateScoring before = new CandidateScorer(BaselineRules.Features).Score(rules, c);
        IReadOnlyList<DetectedPattern> patterns = new PatternGroupDetector().Detect(c.Vom, c.Graph, before);
        return (before, new ClassificationPropagator().Propagate(before, patterns, rules, c.Graph));
    }

    private static ElementId At(Box box) => BaselineRules.At(Dashboard.Value, box).Id;

    private static SemanticCandidate TextInput(CandidateScoring s, Box box) => s[At(box)].Candidates.Single(x => x.CandidateType == "TextInput");

    [Fact]
    public void The_strongest_reading_raises_its_similar_siblings_by_at_most_the_bonus_and_never_past_itself()
    {
        (CandidateScoring before, CandidateScoring after) = Run(Rules());
        SemanticCandidate source = TextInput(before, Region);

        foreach (Box sibling in (Box[])[Channel, Period])
        {
            SemanticCandidate was = TextInput(before, sibling), now = TextInput(after, sibling);
            Assert.Equal(At(Region), now.PropagatedFrom);
            Assert.InRange(now.Confidence.Score - was.Confidence.Score, 0.0001, ClassificationPropagator.MaxBonus + 1e-9);
            Assert.True(now.Confidence.Score <= source.Confidence.Score, "never past the source");
            Assert.Contains(now.Reasons, r => r.StartsWith(CandidateReasons.Propagated + ":", StringComparison.Ordinal));
            Assert.Equal("TextInput", after[At(sibling)].Winner?.CandidateType);
        }

        Assert.Null(TextInput(after, Region).PropagatedFrom);   // the source is not raised by itself
    }

    [Fact]
    public void An_outlier_inherits_nothing()
    {
        (_, CandidateScoring after) = Run(Rules());

        Assert.All(after[At(OutlierCard)].Candidates, x => Assert.Null(x.PropagatedFrom));
    }

    [Fact]
    public void A_rule_can_switch_propagation_off_or_block_it_by_counter_evidence()
    {
        (CandidateScoring offBefore, CandidateScoring off) = Run(Rules(r => r with { Propagation = r.Propagation with { Enabled = false } }));
        Assert.Equal(TextInput(offBefore, Channel), TextInput(off, Channel));

        (CandidateScoring blockedBefore, CandidateScoring blocked) = Run(Rules(r => r with { Propagation = r.Propagation with { MaxCounterEvidence = -1 } }));
        Assert.Equal(TextInput(blockedBefore, Channel), TextInput(blocked, Channel));

        (CandidateScoring dissimilarBefore, CandidateScoring dissimilar) = Run(Rules(r => r with { Propagation = r.Propagation with { MinSimilarity = 1.01 } }));
        Assert.Equal(TextInput(dissimilarBefore, Period), TextInput(dissimilar, Period));
    }

    [Fact]
    public void An_unknown_reading_is_never_confirmed_in_one_step()
    {
        // Thresholds that leave the siblings' 0.8 Unknown and would confirm 0.9: the bonus stops just below Confirmed.
        (CandidateScoring before, CandidateScoring after) = Run(Rules(r => r with { Thresholds = r.Thresholds with { Probable = 0.85, Confirmed = 0.88 } }));

        Assert.Equal(ConfidenceState.Confirmed, TextInput(before, Region).Confidence.State);
        Assert.Equal(ConfidenceState.Unknown, TextInput(before, Channel).Confidence.State);
        SemanticCandidate raised = TextInput(after, Channel);
        Assert.Equal(ConfidenceState.Probable, raised.Confidence.State);
        Assert.True(raised.Confidence.Score < 0.88, $"{raised.Confidence.Score}");
    }
}
