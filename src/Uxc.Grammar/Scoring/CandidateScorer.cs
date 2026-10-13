using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Grammar.Features;
using Uxc.Grammar.Rules;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Vom;

namespace Uxc.Grammar.Scoring;

/// <summary>Why a candidate's standing differs from plain ranking; recorded in <c>candidates.json</c>.</summary>
public static class CandidateReasons
{
    /// <summary>
    /// The top interactive and the top non-interactive candidates were within the ambiguity margin, so the
    /// non-interactive one won (FR-212, research R-021). Set on both.
    /// </summary>
    public const string NonInteractivePreferred = "nonInteractivePreferred";

    /// <summary>Another candidate of a different type, itself at least Probable, was within the ambiguity margin of the winner.</summary>
    public const string AmbiguousWith = "ambiguousWith";

    /// <summary>
    /// The score includes a repetition bonus from a confidently classified sibling of the same pattern group (FR-079; T166),
    /// followed by the bonus and the source element (<c>propagated:+0.1 from vom:00011</c>).
    /// </summary>
    public const string Propagated = "propagated";
}

/// <summary>One rule's interpretation of one VOM element (data-model §7, <c>SemanticCandidate</c>; FR-047).</summary>
public sealed record SemanticCandidate
{
    /// <summary>The element.</summary>
    public required ElementId ElementId { get; init; }

    /// <summary>The rule's <c>target</c>.</summary>
    public required string CandidateType { get; init; }

    /// <summary>The rule id.</summary>
    public required string RuleId { get; init; }

    /// <summary>The rule version.</summary>
    public required string RuleVersion { get; init; }

    /// <summary>The rule priority (a tie-breaker only).</summary>
    public required int Priority { get; init; }

    /// <summary>Whether the target type is interactive (FR-212).</summary>
    public required bool Interactive { get; init; }

    /// <summary>The score and the state it maps to under the rule's own thresholds.</summary>
    public required Confidence Confidence { get; init; }

    /// <summary>Supporting evidence, in rule order.</summary>
    public required IReadOnlyList<EvidenceItem> Evidence { get; init; }

    /// <summary>Counter-evidence, in rule order.</summary>
    public required IReadOnlyList<EvidenceItem> CounterEvidence { get; init; }

    /// <summary>The <c>px:</c> regions behind the element.</summary>
    public required IReadOnlyList<ElementId> SourceRegions { get; init; }

    /// <summary>The element whose classification was propagated to this one (FR-079), if any.</summary>
    public ElementId? PropagatedFrom { get; init; }

    /// <summary>Reasons from <see cref="CandidateReasons"/> (with a detail after a colon where useful), in order.</summary>
    public IReadOnlyList<string> Reasons { get; init; } = [];
}

/// <summary>Every candidate for one element, ranked, with the winner and the element's final confidence.</summary>
/// <param name="ElementId">The element.</param>
/// <param name="Candidates">All candidates: the winner first, then by score, priority and rule id.</param>
/// <param name="Winner">The winning candidate, or <see langword="null"/> when no rule produced one.</param>
/// <param name="Confidence">The element's confidence: the winner's, marked Ambiguous where a competitor is within the margin; Unknown 0 without candidates.</param>
public sealed record ElementScoring(ElementId ElementId, IReadOnlyList<SemanticCandidate> Candidates, SemanticCandidate? Winner, Confidence Confidence);

/// <summary>The scoring of every element of a VOM, in element id order.</summary>
public sealed class CandidateScoring
{
    private readonly Dictionary<ElementId, ElementScoring> _byId;

    internal CandidateScoring(IReadOnlyList<ElementScoring> elements)
    {
        Elements = elements;
        _byId = elements.ToDictionary(e => e.ElementId);
    }

    /// <summary>One entry per VOM element, in id order (elements without candidates included).</summary>
    public IReadOnlyList<ElementScoring> Elements { get; }

    /// <summary>The scoring of element <paramref name="id"/>.</summary>
    public ElementScoring this[ElementId id] => _byId[id];

    /// <summary>
    /// The scoring of <paramref name="other"/>'s elements, taking from this scoring every element it has (container inference,
    /// T114: an element keeps the scoring of the page it was found in; only the inserted groups are scored in the grouped page).
    /// </summary>
    public CandidateScoring Over(CandidateScoring other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new([.. other.Elements.Select(e => _byId.TryGetValue(e.ElementId, out ElementScoring? mine) ? mine : e)]);
    }
}

/// <summary>
/// Scores grammar rules against VOM elements and picks a winner per element (research R-007; data-model §7;
/// tasks.md T043).
/// </summary>
/// <remarks>
/// <para>
/// <b>Eligibility.</b> A rule applies to an element when its <c>appliesTo</c> lists the element's primitive type, or
/// <c>Latent</c> for an inferred element. An inferred element answers only to <c>Latent</c>, so a rule opts in to
/// white-on-white inference explicitly. Every <c>requires</c> predicate must reach its <c>min</c> (default 0.5) or the
/// rule produces no candidate.
/// </para>
/// <para>
/// <b>Score.</b> <c>clamp(Σ w·f(evidence) − Σ w·f(counter), 0, 1)</c>, rounded to 10 decimals so that weights which
/// sum to a threshold in exact arithmetic (0.15 + 0.15 + … = 0.8) reach it despite binary floating point.
/// </para>
/// <para>
/// <b>Winner.</b> Highest score, then higher priority, then rule id (ordinal). Then the <b>non-interactive tie
/// policy</b> (FR-212, research R-021): when the leader is interactive and the best non-interactive candidate is within
/// the leader rule's <c>ambiguityMargin</c>, the non-interactive candidate wins; both are marked
/// <see cref="CandidateReasons.NonInteractivePreferred"/> and kept.
/// </para>
/// <para>
/// <b>State.</b> The winner's score maps to Confirmed / Probable / Unknown with its rule's thresholds. A winner at
/// least Probable becomes <b>Ambiguous</b> when a candidate of a different target type, itself at least Probable under
/// its own rule, is within the winner rule's <c>ambiguityMargin</c> (the interactive candidate a tie policy already
/// settled excepted): two credible readings that close must not emit a specialised control (FR-049, FR-184).
/// Candidates of the same target type from different rules corroborate rather than compete.
/// </para>
/// <para>
/// <b>Fallback.</b> A rule whose target is <see cref="FallbackTarget"/> (<c>rules/controls/unknown-control.rule.json</c>,
/// tasks.md T095) documents what the engine does when no rule reaches Probable; it is loaded and validated like any
/// other but never scored, so it never adds a candidate, let alone a winner.
/// </para>
/// <para>
/// <b>Order.</b> Rules are evaluated in rule id ordinal order and elements in element id order; candidates are kept
/// for every element, so <c>candidates.json</c> is byte-stable (FR-185).
/// </para>
/// </remarks>
public sealed class CandidateScorer
{
    /// <summary>The target of the fallback rule, which documents the engine's Unknown outcome and is never scored.</summary>
    public const string FallbackTarget = "Unknown";

    private readonly FeatureRegistry _registry;

    /// <summary>Creates a scorer evaluating features with <paramref name="registry"/>.</summary>
    public CandidateScorer(FeatureRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
    }

    /// <summary>Scores the effective rules of <paramref name="rules"/> against every element of <paramref name="context"/>.</summary>
    public CandidateScoring Score(RuleSet rules, InferenceContext context)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return Score([.. rules.Rules.Select(r => r.Rule)], context);
    }

    /// <summary>Scores <paramref name="rules"/> against every element of <paramref name="context"/>.</summary>
    /// <exception cref="UnknownFeatureException">A rule references an unregistered feature.</exception>
    public CandidateScoring Score(IEnumerable<GrammarRule> rules, InferenceContext context)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(context);

        GrammarRule[] ordered = [.. rules.Where(r => r.Target != FallbackTarget).OrderBy(r => r.Id, StringComparer.Ordinal)];
        VomElement[] elements = [.. context.Vom.Elements.OrderBy(e => e.Id)];
        Dictionary<ElementId, List<(SemanticCandidate Candidate, GrammarRule Rule)>> byElement = elements.ToDictionary(e => e.Id, _ => new List<(SemanticCandidate, GrammarRule)>());
        foreach (GrammarRule rule in ordered)
        {
            foreach (VomElement element in elements)
            {
                if (Evaluate(rule, element, context) is SemanticCandidate candidate)
                {
                    byElement[element.Id].Add((candidate, rule));
                }
            }
        }

        return new CandidateScoring([.. elements.Select(e => Decide(e.Id, byElement[e.Id]))]);
    }

    /// <summary>Whether <paramref name="rule"/> inspects <paramref name="element"/> (<c>appliesTo</c>).</summary>
    public static bool Applies(GrammarRule rule, VomElement element)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(element);
        RuleTarget target = element.BoundaryKind == BoundaryKind.Latent ? RuleTarget.Latent : ToTarget(element.PrimitiveType);
        return rule.AppliesTo.Contains(target);
    }

    /// <summary>The candidate <paramref name="rule"/> produces for <paramref name="element"/>, or <see langword="null"/> when it does not apply or a requirement fails.</summary>
    public SemanticCandidate? Evaluate(GrammarRule rule, VomElement element, InferenceContext context)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(context);
        if (!Applies(rule, element))
        {
            return null;
        }

        foreach (FeatureRef requirement in rule.Requires)
        {
            if (Measure(requirement, rule, element, context).Value < requirement.EffectiveMin)
            {
                return null;
            }
        }

        EvidenceItem[] evidence = [.. rule.Evidence.Select(f => Item(f, rule, element, context, counter: false))];
        EvidenceItem[] counter = [.. rule.CounterEvidence.Select(f => Item(f, rule, element, context, counter: true))];
        double raw = evidence.Sum(e => e.Contribution) + counter.Sum(e => e.Contribution);
        double score = Math.Round(Math.Clamp(raw, 0, 1), 10);
        return new SemanticCandidate
        {
            ElementId = element.Id,
            CandidateType = rule.Target,
            RuleId = rule.Id,
            RuleVersion = rule.Version,
            Priority = rule.Priority,
            Interactive = rule.Interactive,
            Confidence = Confidence.Classify(score, Thresholds(rule)),
            Evidence = evidence,
            CounterEvidence = counter,
            SourceRegions = element.SourceRegions,
        };
    }

    private FeatureValue Measure(FeatureRef feature, GrammarRule rule, VomElement element, InferenceContext context) =>
        _registry.Evaluate(feature.Feature, element, context, FeatureParameters.For(feature, rule));

    private EvidenceItem Item(WeightedFeature feature, GrammarRule rule, VomElement element, InferenceContext context, bool counter)
    {
        FeatureValue value = Measure(feature, rule, element, context);
        return counter
            ? EvidenceItem.CounterEvidence(feature.Feature, value.Value, feature.Weight, value.Detail)
            : EvidenceItem.Evidence(feature.Feature, value.Value, feature.Weight, value.Detail);
    }

    internal static ConfidenceThresholds Thresholds(GrammarRule rule) =>
        new(rule.Thresholds.Probable, rule.Thresholds.Confirmed, rule.Thresholds.AmbiguityMargin);

    internal static ElementScoring Decide(ElementId id, List<(SemanticCandidate Candidate, GrammarRule Rule)> found)
    {
        if (found.Count == 0)
        {
            return new ElementScoring(id, [], null, new Confidence(0, ConfidenceState.Unknown));
        }

        List<(SemanticCandidate Candidate, GrammarRule Rule)> ranked = [.. found
            .OrderByDescending(c => c.Candidate.Confidence.Score)
            .ThenByDescending(c => c.Candidate.Priority)
            .ThenBy(c => c.Candidate.RuleId, StringComparer.Ordinal)];
        (SemanticCandidate Candidate, GrammarRule Rule) winner = ranked[0];
        double margin = winner.Rule.Thresholds.AmbiguityMargin;

        // Non-interactive tie policy (FR-212): a close non-interactive reading beats an interactive leader.
        string? settledRule = null;
        if (winner.Candidate.Interactive
            && ranked.FirstOrDefault(c => !c.Candidate.Interactive) is { Candidate: not null } passive
            && winner.Candidate.Confidence.Score - passive.Candidate.Confidence.Score <= margin + 1e-12)
        {
            settledRule = winner.Candidate.RuleId;
            Mark(ranked, winner.Candidate.RuleId, CandidateReasons.NonInteractivePreferred);
            Mark(ranked, passive.Candidate.RuleId, CandidateReasons.NonInteractivePreferred);
            winner = ranked.Single(c => c.Candidate.RuleId == passive.Candidate.RuleId);
            ranked.Remove(winner);
            ranked.Insert(0, winner);
        }

        // Ambiguity: another type, itself credible, within the margin of a credible winner.
        Confidence confidence = winner.Candidate.Confidence;
        if (confidence.State >= ConfidenceState.Probable)
        {
            (SemanticCandidate Candidate, GrammarRule Rule) rival = ranked.Skip(1).FirstOrDefault(c =>
                c.Candidate.RuleId != settledRule
                && !string.Equals(c.Candidate.CandidateType, winner.Candidate.CandidateType, StringComparison.Ordinal)
                && c.Candidate.Confidence.State >= ConfidenceState.Probable
                && Math.Abs(winner.Candidate.Confidence.Score - c.Candidate.Confidence.Score) <= margin + 1e-12);
            if (rival.Candidate is not null)
            {
                confidence = confidence.AsAmbiguous();
                Mark(ranked, winner.Candidate.RuleId, $"{CandidateReasons.AmbiguousWith}:{rival.Candidate.RuleId}");
                Mark(ranked, rival.Candidate.RuleId, $"{CandidateReasons.AmbiguousWith}:{winner.Candidate.RuleId}");
            }
        }

        SemanticCandidate[] candidates = [.. ranked.Select(c => c.Candidate)];
        return new ElementScoring(id, candidates, candidates[0], confidence);
    }

    private static void Mark(List<(SemanticCandidate Candidate, GrammarRule Rule)> ranked, string ruleId, string reason)
    {
        int i = ranked.FindIndex(c => c.Candidate.RuleId == ruleId);
        ranked[i] = (ranked[i].Candidate with { Reasons = [.. ranked[i].Candidate.Reasons, reason] }, ranked[i].Rule);
    }

    private static RuleTarget ToTarget(PrimitiveType type) => type switch
    {
        PrimitiveType.Rectangle => RuleTarget.Rectangle,
        PrimitiveType.RoundedRectangle => RuleTarget.RoundedRectangle,
        PrimitiveType.Circle => RuleTarget.Circle,
        PrimitiveType.Ellipse => RuleTarget.Ellipse,
        PrimitiveType.Line => RuleTarget.Line,
        PrimitiveType.Polygon => RuleTarget.Polygon,
        PrimitiveType.TextRegion => RuleTarget.TextRegion,
        PrimitiveType.IconRegion => RuleTarget.IconRegion,
        PrimitiveType.ImageRegion => RuleTarget.ImageRegion,
        PrimitiveType.GradientRegion => RuleTarget.GradientRegion,
        PrimitiveType.CompositeRegion => RuleTarget.CompositeRegion,
        _ => RuleTarget.UnknownRegion,
    };
}
