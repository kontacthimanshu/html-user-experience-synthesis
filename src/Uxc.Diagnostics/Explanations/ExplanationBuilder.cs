using System.Globalization;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Core.Serialization;
using Uxc.Grammar.Scoring;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;

namespace Uxc.Diagnostics.Explanations;

/// <summary>One weighted piece of evidence, with what it contributed to the score.</summary>
/// <param name="Feature">The feature.</param>
/// <param name="Value">Its value, 0 to 1.</param>
/// <param name="Weight">Its weight in the rule.</param>
/// <param name="Contribution">Its contribution to the score: + value × weight, or − for counter-evidence.</param>
/// <param name="Detail">The measurement behind it.</param>
public sealed record ExplainedEvidence(string Feature, double Value, double Weight, double Contribution, string Detail);

/// <summary>The winning reading of an element.</summary>
/// <param name="Type">The candidate type.</param>
/// <param name="RuleId">The rule that produced it.</param>
/// <param name="RuleVersion">That rule's version.</param>
/// <param name="Score">The score.</param>
/// <param name="State">The element's state (Ambiguous where a competitor is too close).</param>
/// <param name="PropagatedFrom">The element whose classification raised it (FR-079), if any.</param>
/// <param name="Evidence">The supporting evidence, in rule order.</param>
/// <param name="CounterEvidence">The counter-evidence, in rule order.</param>
public sealed record ExplainedWinner(
    string Type, string RuleId, string RuleVersion, double Score, ConfidenceState State, ElementId? PropagatedFrom,
    IReadOnlyList<ExplainedEvidence> Evidence, IReadOnlyList<ExplainedEvidence> CounterEvidence);

/// <summary>A competing reading.</summary>
/// <param name="Type">The candidate type.</param>
/// <param name="RuleId">The rule that produced it.</param>
/// <param name="RuleVersion">That rule's version.</param>
/// <param name="Score">The score.</param>
/// <param name="State">Its state under its own rule's thresholds.</param>
public sealed record ExplainedCandidate(string Type, string RuleId, string RuleVersion, double Score, ConfidenceState State);

/// <summary>
/// One semantic element's explanation (contracts/run-artifacts.md <c>explanations.json</c>; FR-184).
/// </summary>
/// <param name="VomId">The VOM element.</param>
/// <param name="Type">The semantic type it was given.</param>
/// <param name="Winner">The winning reading; null when no rule produced a candidate.</param>
/// <param name="Competing">The other readings, highest score first (then rule id).</param>
/// <param name="SourceRegions">The <c>px:</c> regions that end in this element, in id order.</param>
/// <param name="Ledger">Their dispositions: <c>px:00117 Classified → sem:00042</c>, joined by <c>; </c>.</param>
/// <param name="Overrides">The overrides applied to it: <c>overridden by reviewer: kind=value</c>, with the reviewer's note when given (T197).</param>
public sealed record Explanation(
    ElementId VomId, string Type, ExplainedWinner? Winner, IReadOnlyList<ExplainedCandidate> Competing,
    IReadOnlyList<ElementId> SourceRegions, string Ledger, IReadOnlyList<string> Overrides);

/// <summary>
/// Builds <c>explanations.json</c> (tasks.md T171; spec US12): for every control and every drawn container, the winning reading
/// with its evidence and counter-evidence (each with its contribution), rule id and version and state; the competing readings
/// sorted by score; the source regions and their ledger dispositions; and the overrides applied. Deterministic: entries by
/// semantic id, candidates by score then rule id, regions by id.
/// </summary>
public static class ExplanationBuilder
{
    /// <summary>The file name in the artefacts directory.</summary>
    public const string FileName = "explanations.json";

    /// <summary>The schema id.</summary>
    public const string SchemaId = "uxc/explanations@1";

    /// <summary>The explanations of <paramref name="model"/>'s elements, keyed by semantic id.</summary>
    public static SortedDictionary<ElementId, Explanation> Build(SemanticUiModel model, CandidateScoring scoring, RegionLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(scoring);
        ArgumentNullException.ThrowIfNull(ledger);
        Dictionary<ElementId, ElementScoring> byVom = scoring.Elements.ToDictionary(e => e.ElementId);

        // Each region's final disposition (its last terminal entry), grouped by the semantic element it ends in.
        Dictionary<ElementId, List<LedgerEntry>> bySemantic = [];
        foreach (LedgerEntry final in ledger.Entries.Where(e => e.IsTerminal).GroupBy(e => e.RegionId).Select(g => g.Last()))
        {
            if (final.TargetId is ElementId target && target.Stage == IdStage.Sem)
            {
                (bySemantic.TryGetValue(target, out List<LedgerEntry>? list) ? list : bySemantic[target] = []).Add(final);
            }
        }

        SortedDictionary<ElementId, Explanation> entries = [];
        IEnumerable<(ElementId Id, ElementId Vom, string Type)> elements = [
            .. model.Controls.Select(c => (c.Id, c.VomId, c.Type.ToString())),
            .. model.Containers.Where(c => c.VomId is not null).Select(c => (c.Id, c.VomId!.Value, c.Type.ToString())),
        ];
        foreach ((ElementId id, ElementId vom, string type) in elements)
        {
            ElementScoring? scored = byVom.GetValueOrDefault(vom);
            SemanticCandidate? winner = scored?.Winner;
            ExplainedCandidate[] competing = [.. (scored?.Candidates ?? []).Where(c => !ReferenceEquals(c, winner))
                .OrderByDescending(c => c.Confidence.Score).ThenBy(c => c.RuleId, StringComparer.Ordinal)
                .Select(c => new ExplainedCandidate(c.CandidateType, c.RuleId, c.RuleVersion, c.Confidence.Score, c.Confidence.State))];
            LedgerEntry[] regions = [.. (bySemantic.GetValueOrDefault(id) ?? []).OrderBy(e => e.RegionId)];
            entries[id] = new Explanation(
                vom, type,
                winner is null ? null : new ExplainedWinner(winner.CandidateType, winner.RuleId, winner.RuleVersion, winner.Confidence.Score,
                    scored!.Confidence.State, winner.PropagatedFrom, [.. winner.Evidence.Select(Explain)], [.. winner.CounterEvidence.Select(Explain)]),
                competing,
                [.. regions.Select(e => e.RegionId)],
                string.Join("; ", regions.Select(e => string.Create(CultureInfo.InvariantCulture, $"{e.RegionId} {e.Disposition} → {e.TargetId}"))),
                [.. model.OverridesApplied.Where(o => o.TargetId == id).Select(OverrideNote)]);
        }

        return entries;
    }

    /// <summary>An applied override as an explanation lists it (contracts/overrides.md: "overridden by reviewer").</summary>
    public static string OverrideNote(AppliedOverride o) => o is null ? throw new ArgumentNullException(nameof(o)) :
        $"overridden by reviewer: {Uxc.Semantic.Overrides.OverridesLoader.KindName(o.Kind)}={o.Value}" + (o.Note is string note ? $" ({note})" : string.Empty);

    /// <summary>The canonical bytes of the artefact.</summary>
    public static byte[] Serialize(ArtifactHeader header, IReadOnlyDictionary<ElementId, Explanation> entries)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(entries);
        return CanonicalJson.SerializeToUtf8Bytes(new ArtifactEnvelope<IReadOnlyDictionary<ElementId, Explanation>>
        {
            Schema = SchemaId, RunId = header.RunId, ProducedBy = header.ProducedBy, InputDigest = header.InputDigest, Payload = entries,
        });
    }

    private static ExplainedEvidence Explain(EvidenceItem e) => new(e.Feature, e.Value, e.Weight, Math.Round(e.Contribution, 10), e.Detail);
}
