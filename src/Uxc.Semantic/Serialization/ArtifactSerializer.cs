using System.Text;
using System.Text.Json.Serialization;
using Uxc.Core.Ids;
using Uxc.Core.Ledger;
using Uxc.Core.Run;
using Uxc.Core.Serialization;
using Uxc.Grammar.Scoring;
using Uxc.Semantic.Model;
using Uxc.Spatial;
using Uxc.Vom;

namespace Uxc.Semantic.Serialization;

/// <summary>
/// The payload of <c>vom.json</c>: <c>{ width, height, scaleFactor, elements, boundaryEvidence }</c> (contracts/run-artifacts.md
/// §2): the elements, and the evidence for every latent-boundary proposal, kept or not (data-model §6; tasks.md T104).
/// </summary>
public sealed record VomPayload(int Width, int Height, double ScaleFactor, IReadOnlyList<VomElement> Elements, IReadOnlyList<Uxc.Grammar.Latent.BoundaryEvidence>? BoundaryEvidence = null,
    IReadOnlyList<Uxc.Containers.Model.GroupEvidence>? GroupEvidence = null)
{
    /// <summary>
    /// The payload of <paramref name="vom"/>, elements in id order, with the latent pass's evidence and the container
    /// inferrer's group evidence (T114).
    /// </summary>
    public static VomPayload From(Uxc.Vom.Vom vom, IReadOnlyList<Uxc.Grammar.Latent.BoundaryEvidence>? boundaryEvidence = null, IReadOnlyList<Uxc.Containers.Model.GroupEvidence>? groupEvidence = null)
    {
        ArgumentNullException.ThrowIfNull(vom);
        return new(vom.Width, vom.Height, vom.ScaleFactor, [.. vom.Elements.OrderBy(e => e.Id)], boundaryEvidence ?? [], groupEvidence ?? []);
    }
}

/// <summary>The payload of <c>spatial-graph.json</c>: <c>{ nodes, edges }</c>.</summary>
public sealed record SpatialGraphPayload(IReadOnlyList<ElementId> Nodes, IReadOnlyList<SpatialRelationship> Edges)
{
    /// <summary>The payload of <paramref name="graph"/> over <paramref name="vom"/>: nodes in id order, edges in (from, kind, to) order.</summary>
    public static SpatialGraphPayload From(Uxc.Vom.Vom vom, SpatialGraph graph)
    {
        ArgumentNullException.ThrowIfNull(vom);
        ArgumentNullException.ThrowIfNull(graph);
        return new([.. vom.Elements.Select(e => e.Id).Order()], [.. graph.Edges]);
    }
}

/// <summary>The payload of <c>candidates.json</c>: every candidate of every element that has any, winner first.</summary>
public sealed record CandidatesPayload(IReadOnlyDictionary<ElementId, IReadOnlyList<SemanticCandidate>> ByElement)
{
    /// <summary>The payload of <paramref name="scoring"/>; elements without candidates are omitted.</summary>
    public static CandidatesPayload From(CandidateScoring scoring)
    {
        ArgumentNullException.ThrowIfNull(scoring);
        return new(scoring.Elements.Where(e => e.Candidates.Count > 0).ToDictionary(e => e.ElementId, e => e.Candidates));
    }
}

/// <summary>One region's current ledger entry in <c>ledger.json</c>.</summary>
public sealed record LedgerRegion(
    ElementId RegionId,
    Disposition Disposition,
    string Stage,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ElementId? TargetId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ElementId? SplitFrom = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SplitReason = null);

/// <summary>Regions per current disposition.</summary>
public sealed record LedgerCounts(int Recognized, int Merged, int Classified, int SuppressedBackground, int GenericPreserved);

/// <summary>The payload of <c>ledger.json</c>: <c>{ regions, counts, complete }</c> (data-model §16).</summary>
public sealed record LedgerPayload(IReadOnlyList<LedgerRegion> Regions, LedgerCounts Counts, bool Complete)
{
    /// <summary>
    /// The payload of <paramref name="ledger"/>: each region's latest entry, in region id order, with the region it was split
    /// from (T106) when it was cut out of another; counts of those dispositions; complete when every region has a terminal
    /// disposition.
    /// </summary>
    public static LedgerPayload From(RegionLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        Dictionary<ElementId, LedgerEntry> latest = [], split = [];
        foreach (LedgerEntry e in ledger.Entries)
        {
            latest[e.RegionId] = e;
            if (e.Disposition == Disposition.Split)
            {
                split[e.RegionId] = e;
            }
        }

        LedgerRegion[] regions = [.. ledger.Regions.Order().Where(latest.ContainsKey).Select(id => latest[id])
            .Select(e => new LedgerRegion(e.RegionId, e.Disposition, e.Stage, e.TargetId, e.Reason,
                split.GetValueOrDefault(e.RegionId)?.TargetId, split.GetValueOrDefault(e.RegionId)?.Reason))];
        LedgerReport report = LedgerReport.From(ledger, 0);   // one source for the counts the run report prints (T143)
        return new(regions, new(report.Recognized, report.Merged, report.Classified, report.SuppressedBackground, report.GenericPreserved), report.Complete);
    }
}

/// <summary>
/// One element of <c>index.html</c> (contracts/run-artifacts.md §2, <c>source-map.json</c>; SC-025): its id, tag, node path,
/// CSS selector and classes, and, when it renders a semantic element, that element, its VOM element and source regions.
/// </summary>
/// <param name="Node">The node path, for example <c>/html/body/main[1]/div[1]/label[2]</c> (1-based among same-name siblings).</param>
/// <param name="Id">The element's <c>id</c> (every body element has one).</param>
/// <param name="Tag">The element name, for example <c>input</c>.</param>
/// <param name="Selector">The selector that styles or addresses it: its per-element class (<c>.uxc-textinput-3</c>), else its id (<c>#sem-00036-div-1</c>).</param>
/// <param name="Classes">All its classes, in document order (Bootstrap's, the per-element class, shared pattern classes).</param>
/// <param name="RegionIds">The <c>px:</c> regions finally accounted to the semantic element in the ledger, in id order (none for an element that renders none).</param>
/// <param name="SemanticId">The semantic element it renders, if any (none for a layout wrapper or an option).</param>
/// <param name="VomId">The VOM element, if any (none for a row derived from layout alone).</param>
public sealed record SourceMapEntry(
    string Node,
    string Id,
    string Tag,
    string Selector,
    IReadOnlyList<string> Classes,
    IReadOnlyList<ElementId> RegionIds,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ElementId? SemanticId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ElementId? VomId = null);

/// <summary>The payload of <c>source-map.json</c>: <c>{ entries }</c>, one per body element (the body included), in document order.</summary>
public sealed record SourceMapPayload(IReadOnlyList<SourceMapEntry> Entries);

/// <summary>Identifies who wrote an artefact: the envelope fields besides schema and payload.</summary>
/// <param name="RunId">The run id.</param>
/// <param name="ProducedBy">Producer and version, for example <c>uxc 0.1.0</c>.</param>
/// <param name="InputDigest">The input digest, <c>sha256:</c> + 64 lower-case hex digits.</param>
public sealed record ArtifactHeader(string RunId, string ProducedBy, string InputDigest);

/// <summary>One artefact kind: its file name, schema id and payload type.</summary>
/// <typeparam name="T">The payload type.</typeparam>
public sealed class ArtifactKind<T>
{
    internal ArtifactKind(string fileName, string schema)
    {
        FileName = fileName;
        Schema = schema;
    }

    /// <summary>The file name in the run directory.</summary>
    public string FileName { get; }

    /// <summary>The schema id, for example <c>uxc/vom@1</c>.</summary>
    public string Schema { get; }

    /// <inheritdoc />
    public override string ToString() => $"{FileName} ({Schema})";
}

/// <summary>The serialised intermediate models of contracts/run-artifacts.md §2 written by this layer.</summary>
public static class Artifacts
{
    /// <summary><c>vom.json</c>.</summary>
    public static ArtifactKind<VomPayload> Vom { get; } = new("vom.json", "uxc/vom@1");

    /// <summary><c>spatial-graph.json</c>.</summary>
    public static ArtifactKind<SpatialGraphPayload> SpatialGraph { get; } = new("spatial-graph.json", "uxc/spatial-graph@1");

    /// <summary><c>candidates.json</c>.</summary>
    public static ArtifactKind<CandidatesPayload> Candidates { get; } = new("candidates.json", "uxc/candidates@1");

    /// <summary><c>semantic-model.json</c>.</summary>
    public static ArtifactKind<SemanticUiModel> SemanticModel { get; } = new("semantic-model.json", "uxc/semantic-model@1");

    /// <summary><c>layout.json</c>.</summary>
    public static ArtifactKind<IReadOnlyList<LayoutNode>> Layout { get; } = new("layout.json", "uxc/layout@1");

    /// <summary><c>design-tokens.json</c>.</summary>
    public static ArtifactKind<DesignTokenSet> DesignTokens { get; } = new("design-tokens.json", "uxc/design-tokens@1");

    /// <summary><c>ledger.json</c>.</summary>
    public static ArtifactKind<LedgerPayload> Ledger { get; } = new("ledger.json", "uxc/ledger@1");

    /// <summary><c>source-map.json</c>.</summary>
    public static ArtifactKind<SourceMapPayload> SourceMap { get; } = new("source-map.json", "uxc/source-map@1");
}

/// <summary>Source-generated metadata for every artefact envelope (no reflection on the artefact path).</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ArtifactEnvelope<VomPayload>))]
[JsonSerializable(typeof(ArtifactEnvelope<SpatialGraphPayload>))]
[JsonSerializable(typeof(ArtifactEnvelope<CandidatesPayload>))]
[JsonSerializable(typeof(ArtifactEnvelope<SemanticUiModel>))]
[JsonSerializable(typeof(ArtifactEnvelope<IReadOnlyList<LayoutNode>>))]
[JsonSerializable(typeof(ArtifactEnvelope<DesignTokenSet>))]
[JsonSerializable(typeof(ArtifactEnvelope<LedgerPayload>))]
[JsonSerializable(typeof(ArtifactEnvelope<SourceMapPayload>))]
internal sealed partial class ArtifactJsonContext : JsonSerializerContext;

/// <summary>
/// Writes and reads the intermediate artefacts in canonical JSON envelopes (contracts/run-artifacts.md §1–§2;
/// tasks.md T046), with source-generated metadata. Writing the same values twice gives identical bytes (FR-185);
/// reading is strict, refusing another schema, unknown members and malformed values.
/// </summary>
public static class ArtifactSerializer
{
    /// <summary>The canonical bytes of <paramref name="payload"/> as a <paramref name="kind"/> artefact.</summary>
    /// <exception cref="ArgumentException">The header's input digest is malformed or its run id or producer is blank.</exception>
    public static byte[] Serialize<T>(ArtifactKind<T> kind, ArtifactHeader header, T payload)
    {
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentException.ThrowIfNullOrWhiteSpace(header.RunId);
        ArgumentException.ThrowIfNullOrWhiteSpace(header.ProducedBy);
        if (!Digest.IsValid(header.InputDigest))
        {
            throw new ArgumentException($"'{header.InputDigest}' is not an input digest: 'sha256:' followed by 64 lower-case hex digits.", nameof(header));
        }

        ArtifactEnvelope<T> envelope = new() { Schema = kind.Schema, RunId = header.RunId, ProducedBy = header.ProducedBy, InputDigest = header.InputDigest, Payload = payload };
        return CanonicalJson.SerializeToUtf8Bytes(envelope, ArtifactJsonContext.Default);
    }

    /// <summary>Strictly reads a <paramref name="kind"/> artefact from <paramref name="json"/>.</summary>
    /// <exception cref="CanonicalJsonException">Malformed JSON, another schema, an unknown member or an invalid value.</exception>
    public static ArtifactEnvelope<T> Deserialize<T>(ArtifactKind<T> kind, string json)
    {
        ArgumentNullException.ThrowIfNull(kind);
        return CanonicalJson.ReadArtifact<T>(json, kind.Schema, ArtifactJsonContext.Default);
    }

    /// <summary>Writes a <paramref name="kind"/> artefact into <paramref name="runDirectory"/>; returns its path.</summary>
    public static string WriteFile<T>(ArtifactKind<T> kind, string runDirectory, ArtifactHeader header, T payload)
    {
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentException.ThrowIfNullOrWhiteSpace(runDirectory);
        Directory.CreateDirectory(runDirectory);
        string path = Path.Combine(runDirectory, kind.FileName);
        File.WriteAllBytes(path, Serialize(kind, header, payload));
        return path;
    }

    /// <summary>Strictly reads the <paramref name="kind"/> artefact in <paramref name="runDirectory"/>.</summary>
    public static ArtifactEnvelope<T> ReadFile<T>(ArtifactKind<T> kind, string runDirectory)
    {
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentException.ThrowIfNullOrWhiteSpace(runDirectory);
        return Deserialize(kind, File.ReadAllText(Path.Combine(runDirectory, kind.FileName), Encoding.UTF8));
    }
}
