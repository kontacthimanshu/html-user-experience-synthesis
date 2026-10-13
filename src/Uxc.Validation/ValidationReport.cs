using System.Text;
using System.Text.Json.Serialization;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Run;
using Uxc.Core.Serialization;
using Uxc.Primitives.Shapes;
using Uxc.Semantic.Serialization;

namespace Uxc.Validation;

/// <summary>One value per visual error component (research R-011): used for the components and for their weights.</summary>
public sealed record ErrorComponents(double Color, double Position, double Size, double Boundary, double Text, double MissingRegion, double UnexpectedRegion)
{
    /// <summary>All zero.</summary>
    public static ErrorComponents Zero { get; } = new(0, 0, 0, 0, 0, 0, 0);
}

/// <summary>The categories of <see cref="VisualDifference"/> (data-model §13).</summary>
public enum DifferenceCategory
{
    /// <summary>Colour.</summary>
    Color,

    /// <summary>Position.</summary>
    Position,

    /// <summary>Size.</summary>
    Size,

    /// <summary>Border colour, width or radius.</summary>
    Boundary,

    /// <summary>Text.</summary>
    Text,

    /// <summary>A source region with no render counterpart.</summary>
    MissingRegion,

    /// <summary>A render region with no source counterpart.</summary>
    UnexpectedRegion,
}

/// <summary>Where a correction for a difference applies: a semantic element's property.</summary>
/// <param name="SemanticId">The semantic element.</param>
/// <param name="Property">The property, for example <c>padding.left</c>.</param>
public sealed record CorrectionTarget(ElementId SemanticId, string Property);

/// <summary>A measured difference between source and render (data-model §13).</summary>
public sealed record VisualDifference
{
    /// <summary>The <c>diff:</c> id.</summary>
    public required ElementId Id { get; init; }

    /// <summary>The category.</summary>
    public required DifferenceCategory Category { get; init; }

    /// <summary>The source region concerned (the render region for an unexpected region).</summary>
    public required Box Region { get; init; }

    /// <summary>The size of the difference, in [0, 1], on the scale of its error component.</summary>
    public required double Magnitude { get; init; }

    /// <summary>The source value, for example <c>x=12 y=40</c>.</summary>
    public required string SourceValue { get; init; }

    /// <summary>The generated value, absent when nothing was generated.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GeneratedValue { get; init; }

    /// <summary>The source VOM element.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ElementId? SourceVomId { get; init; }

    /// <summary>The render VOM element.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ElementId? RenderVomId { get; init; }

    /// <summary>Where a correction applies, once mapped to the semantic model.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CorrectionTarget? CorrectionTarget { get; init; }

    /// <summary>True once a correction removed the difference.</summary>
    public required bool Resolved { get; init; }

    /// <summary>The correction iteration that resolved it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ResolvedByIteration { get; init; }
}

/// <summary>A meaningful source region with no matched render region: a hard-gate failure (research R-011).</summary>
/// <param name="VomId">The source VOM element.</param>
/// <param name="PrimitiveType">Its primitive type.</param>
/// <param name="Region">Its bounds.</param>
public sealed record HardGateFailure(ElementId VomId, PrimitiveType PrimitiveType, Box Region);

/// <summary>One validation pass: iteration 0 is the uncorrected output.</summary>
/// <param name="N">The iteration number.</param>
/// <param name="Similarity">The visual similarity after this iteration.</param>
/// <param name="CorrectionsApplied">The corrections applied before it, as <c>diff:… → sem:….property</c>.</param>
public sealed record ValidationIteration(int N, double Similarity, IReadOnlyList<string> CorrectionsApplied);

/// <summary>A version or digest that differs from the run being revalidated (<c>uxc validate --accept-drift</c>).</summary>
public sealed record EnvironmentDrift(string Item, string Recorded, string Current);

/// <summary>A text effect that CSS could not reproduce and that was raster-preserved (FR-214, SC-027).</summary>
public sealed record TextEffectFallback(ElementId SemanticId, string Effect, string FallbackReason);

/// <summary>
/// The payload of <c>validation-report.json</c> (data-model §14; contracts/run-artifacts.md §2–§4).
/// <c>passed = validated ∧ visualSimilarity ≥ threshold ∧ hardGateFailures = ∅</c>.
/// </summary>
public sealed record ValidationReport
{
    /// <summary>The fixed disclaimer every report carries (FR-172).</summary>
    public const string DisclaimerText = "Visual similarity is a measured score, not a claim of perceptual equivalence.";

    /// <summary>The notice of a run that was not browser-validated (contracts/cli.md §1, <c>--no-validate</c>).</summary>
    public const string NotValidatedNotice =
        "NOT VALIDATED — output has not been browser-rendered and compared; it does not meet the Definition of Done (constitution Principle IX).";

    /// <summary>Present only when <see cref="Validated"/> is false: the NOT VALIDATED text.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Notice { get; init; }

    /// <summary><c>source</c>, or the breakpoint name.</summary>
    public required string Breakpoint { get; init; }

    /// <summary>The source PXR, relative to the output directory.</summary>
    public required string SourcePxr { get; init; }

    /// <summary>The render PXR, relative to the output directory; absent when not validated.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RenderPxr { get; init; }

    /// <summary>The error components, each in [0, 1]; absent when not validated.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ErrorComponents? Components { get; init; }

    /// <summary>
    /// The weights the error <see cref="Error"/> was computed with. A component that is not measured yet has weight 0,
    /// so <c>error = Σ wₖ·Eₖ / Σ wₖ</c> holds over exactly these values.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ErrorComponents? Weights { get; init; }

    /// <summary>The weighted error E; absent when not validated.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Error { get; init; }

    /// <summary><c>1 − E</c>; absent when not validated (nothing was measured).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? VisualSimilarity { get; init; }

    /// <summary>The acceptance threshold.</summary>
    public required double Threshold { get; init; }

    /// <summary>Meaningful source regions with no render match; any entry fails acceptance.</summary>
    public required IReadOnlyList<HardGateFailure> HardGateFailures { get; init; }

    /// <summary>The acceptance decision.</summary>
    public required bool Passed { get; init; }

    /// <summary>False when validation was skipped (<c>--no-validate</c>).</summary>
    public required bool Validated { get; init; }

    /// <summary>One entry per validation pass, iteration 0 first.</summary>
    public required IReadOnlyList<ValidationIteration> Iterations { get; init; }

    /// <summary>The differences still present after the last iteration, in id order.</summary>
    public required IReadOnlyList<VisualDifference> UnresolvedDifferences { get; init; }

    /// <summary>Drift accepted by <c>uxc validate --accept-drift</c>; otherwise empty.</summary>
    public required IReadOnlyList<EnvironmentDrift> EnvironmentDrift { get; init; }

    /// <summary>Text effects that were raster-preserved.</summary>
    public required IReadOnlyList<TextEffectFallback> TextEffectFallbacks { get; init; }

    /// <summary>
    /// The regression checks at the requested extra breakpoints (T151; research R-013): overflow, overlapping controls and clipped
    /// text, without a fidelity score. They do not change <see cref="Passed"/>, which is about fidelity at the source breakpoint.
    /// </summary>
    public IReadOnlyList<BreakpointCheck> Breakpoints { get; init; } = [];

    /// <summary>
    /// Per-type precision and recall against golden expectations (T153; SC-017), present only when expectations were supplied;
    /// never combined with <see cref="VisualSimilarity"/>.
    /// </summary>
    public SemanticAccuracyReport? SemanticAccuracy { get; init; }

    /// <summary>Always <see cref="DisclaimerText"/>.</summary>
    public required string Disclaimer { get; init; }
}

/// <summary>Source-generated metadata for the validation report envelope.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ArtifactEnvelope<ValidationReport>))]
internal sealed partial class ValidationJsonContext : JsonSerializerContext;

/// <summary>Writes and strictly reads <c>validation-report.json</c> (<c>uxc/validation-report@1</c>).</summary>
public static class ValidationReportArtifact
{
    /// <summary>The file name in the artefacts directory.</summary>
    public const string FileName = "validation-report.json";

    /// <summary>The schema id.</summary>
    public const string SchemaId = "uxc/validation-report@1";

    /// <summary>The canonical bytes of <paramref name="report"/>.</summary>
    /// <exception cref="ArgumentException">The header's input digest is malformed or its run id or producer is blank.</exception>
    public static byte[] Serialize(ArtifactHeader header, ValidationReport report)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(report);
        ArgumentException.ThrowIfNullOrWhiteSpace(header.RunId);
        ArgumentException.ThrowIfNullOrWhiteSpace(header.ProducedBy);
        if (!Digest.IsValid(header.InputDigest))
        {
            throw new ArgumentException($"'{header.InputDigest}' is not an input digest: 'sha256:' followed by 64 lower-case hex digits.", nameof(header));
        }

        ArtifactEnvelope<ValidationReport> envelope = new() { Schema = SchemaId, RunId = header.RunId, ProducedBy = header.ProducedBy, InputDigest = header.InputDigest, Payload = report };
        return CanonicalJson.SerializeToUtf8Bytes(envelope, ValidationJsonContext.Default);
    }

    /// <summary>Strictly reads a validation report.</summary>
    /// <exception cref="CanonicalJsonException">Malformed JSON, another schema, an unknown member or an invalid value.</exception>
    public static ArtifactEnvelope<ValidationReport> Deserialize(string json) =>
        CanonicalJson.ReadArtifact<ValidationReport>(json, SchemaId, ValidationJsonContext.Default);

    /// <summary>Writes the report into <paramref name="artifactsDirectory"/>; returns its path.</summary>
    public static string WriteFile(string artifactsDirectory, ArtifactHeader header, ValidationReport report)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(artifactsDirectory);
        Directory.CreateDirectory(artifactsDirectory);
        string path = Path.Combine(artifactsDirectory, FileName);
        File.WriteAllBytes(path, Serialize(header, report));
        return path;
    }

    /// <summary>Strictly reads the report in <paramref name="artifactsDirectory"/>.</summary>
    public static ArtifactEnvelope<ValidationReport> ReadFile(string artifactsDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(artifactsDirectory);
        return Deserialize(File.ReadAllText(Path.Combine(artifactsDirectory, FileName), Encoding.UTF8));
    }
}
