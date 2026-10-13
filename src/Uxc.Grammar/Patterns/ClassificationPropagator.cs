using System.Globalization;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Spatial;

namespace Uxc.Grammar.Patterns;

/// <summary>
/// Classification propagation across pattern groups (tasks.md T166; FR-079, FR-080): a confident classification raises the
/// same reading of similar members of its group, guarded so that a member is never classified by its neighbour alone.
/// </summary>
/// <remarks>
/// <para>
/// <b>Source.</b> In each group, the member whose winner is Confirmed (not Ambiguous) with the highest score, then the lowest id.
/// Without one, nothing propagates.
/// </para>
/// <para>
/// <b>Targets.</b> Every other member (outliers are never members) that has a candidate of the source winner's rule scoring
/// below the source, when the rule's <c>propagation</c> allows it: enabled; the member's repetition similarity with the
/// source (the spatial graph's <see cref="RelationKind.RepeatedWith"/> measure) at least <c>minSimilarity</c>; and the
/// candidate's own counter-evidence (Σ weight × value) at most <c>maxCounterEvidence</c>. A member that materially differs
/// therefore inherits nothing (FR-080).
/// </para>
/// <para>
/// <b>Bonus.</b> The rule's <c>bonus</c>, never more than <see cref="MaxBonus"/>, added to the candidate's score (and never
/// past the source's). A candidate that was Unknown reaches at most Probable: one step at a time, so propagation alone never
/// confirms a reading. The candidate records <see cref="SemanticCandidate.PropagatedFrom"/> and the reason
/// <c>propagated:+bonus from source</c>; the element's winner and state are then decided again, exactly as the scorer decides
/// them (tie policy, ambiguity).
/// </para>
/// </remarks>
public sealed class ClassificationPropagator
{
    /// <summary>The largest bonus propagation adds, whatever a rule says (tasks.md T166).</summary>
    public const double MaxBonus = 0.1;

    // Just below a threshold: where an Unknown candidate stops when its bonus would confirm it.
    private const double BelowThreshold = 1e-4;

    /// <summary>The scoring with propagation applied over <paramref name="patterns"/>; unchanged when nothing propagates.</summary>
    public CandidateScoring Propagate(CandidateScoring scoring, IReadOnlyList<DetectedPattern> patterns, IReadOnlyList<GrammarRule> rules, SpatialGraph graph)
    {
        ArgumentNullException.ThrowIfNull(scoring);
        ArgumentNullException.ThrowIfNull(patterns);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(graph);
        Dictionary<string, GrammarRule> byId = rules.ToDictionary(r => r.Id, StringComparer.Ordinal);
        Dictionary<ElementId, ElementScoring> changed = [];
        HashSet<ElementId> scored = [.. scoring.Elements.Select(e => e.ElementId)];

        foreach (DetectedPattern pattern in patterns)
        {
            ElementScoring? source = pattern.MemberIds.Where(scored.Contains).Select(m => scoring[m])
                .Where(e => e.Winner is not null && e.Confidence.State == ConfidenceState.Confirmed)
                .OrderByDescending(e => e.Winner!.Confidence.Score).ThenBy(e => e.ElementId)
                .FirstOrDefault();
            if (source?.Winner is not SemanticCandidate winner || !byId.TryGetValue(winner.RuleId, out GrammarRule? rule) || !rule.Propagation.Enabled)
            {
                continue;
            }

            double bonus = Math.Min(MaxBonus, rule.Propagation.Bonus);
            foreach (ElementId member in pattern.MemberIds.Where(m => m != source.ElementId && scored.Contains(m)))
            {
                ElementScoring target = changed.GetValueOrDefault(member) ?? scoring[member];
                SemanticCandidate? candidate = target.Candidates.FirstOrDefault(c => c.RuleId == winner.RuleId);
                double similarity = graph.Find(member, RelationKind.RepeatedWith, source.ElementId)?.Measure ?? 0;
                double counter = candidate?.CounterEvidence.Sum(e => e.Weight * e.Value) ?? double.PositiveInfinity;
                if (candidate is null || candidate.PropagatedFrom is not null || candidate.Confidence.Score >= winner.Confidence.Score
                    || similarity < rule.Propagation.MinSimilarity || counter > rule.Propagation.MaxCounterEvidence)
                {
                    continue;
                }

                ConfidenceThresholds thresholds = CandidateScorer.Thresholds(rule);
                double score = Math.Min(winner.Confidence.Score, candidate.Confidence.Score + bonus);
                if (candidate.Confidence.State == ConfidenceState.Unknown && score >= thresholds.Confirmed)
                {
                    score = thresholds.Confirmed - BelowThreshold;   // one step: Unknown to Probable, never to Confirmed
                }

                score = Math.Round(score, 10);
                SemanticCandidate raised = candidate with
                {
                    Confidence = Confidence.Classify(score, thresholds),
                    PropagatedFrom = source.ElementId,
                    Reasons = [.. candidate.Reasons, string.Create(CultureInfo.InvariantCulture, $"{CandidateReasons.Propagated}:+{score - candidate.Confidence.Score:0.####} from {source.ElementId}")],
                };

                // Decided again as the scorer decides, without the reasons of the earlier decision.
                List<(SemanticCandidate, GrammarRule)> found = [.. target.Candidates
                    .Select(c => c.RuleId == candidate.RuleId ? raised : c)
                    .Where(c => byId.ContainsKey(c.RuleId))
                    .Select(c => (c with { Reasons = [.. c.Reasons.Where(r => !r.StartsWith(CandidateReasons.NonInteractivePreferred, StringComparison.Ordinal) && !r.StartsWith(CandidateReasons.AmbiguousWith, StringComparison.Ordinal))] }, byId[c.RuleId]))];
                changed[member] = CandidateScorer.Decide(member, found);
            }
        }

        return changed.Count == 0 ? scoring : new CandidateScoring([.. scoring.Elements.Select(e => changed.GetValueOrDefault(e.ElementId) ?? e)]);
    }
}
