using Uxc.Core.Serialization;

namespace Uxc.Core.Run;

/// <summary>
/// The payload of <c>run-manifest.json</c> (<c>uxc/run-manifest@1</c>): the versions and digests needed to
/// reproduce a run (FR-187; contracts/run-artifacts.md §5; data-model §16). The run id lives in the
/// <see cref="ArtifactEnvelope{T}"/>. There is deliberately no wall-clock start time: the manifest is
/// part of the byte-identical output (FR-185), and only <see cref="StageRecord.DurationMs"/> is exempt.
/// </summary>
public sealed record RunManifest
{
    /// <summary>The artefact schema id.</summary>
    public const string SchemaId = "uxc/run-manifest@1";

    /// <summary>True when the run used no non-deterministic option (for example <c>--parallel</c> without a deterministic merge).</summary>
    public required bool Deterministic { get; init; }

    /// <summary>Digests of the run's configuration inputs.</summary>
    public required ManifestDigests Digests { get; init; }

    /// <summary>Digests of the source mock-up and its PXR.</summary>
    public required ManifestInputs Inputs { get; init; }

    /// <summary>Versions of every component that affects the output.</summary>
    public required ManifestVersions Versions { get; init; }

    /// <summary>The stages in execution order.</summary>
    public required IReadOnlyList<StageRecord> Stages { get; init; }

    /// <summary>A copy with every <see cref="StageRecord.DurationMs"/> set to 0, the form compared for determinism.</summary>
    public RunManifest WithoutTimings() => this with { Stages = [.. Stages.Select(s => s with { DurationMs = 0 })] };

    /// <summary>The digest of <see cref="WithoutTimings"/>: equal for two runs that differ only in timing (FR-185; research R-014).</summary>
    public string DeterminismDigest() => Digest.OfCanonicalJson(WithoutTimings());

    /// <summary>
    /// Reads and validates a <c>run-manifest.json</c> document.
    /// </summary>
    /// <exception cref="CanonicalJsonException">Malformed JSON, another schema, or an invalid field (named in the message).</exception>
    public static ArtifactEnvelope<RunManifest> Read(string json)
    {
        ArtifactEnvelope<RunManifest> envelope = CanonicalJson.ReadArtifact<RunManifest>(json, SchemaId);
        envelope.Payload.Validate();
        return envelope;
    }

    /// <summary>Throws <see cref="CanonicalJsonException"/> naming the first invalid field.</summary>
    public void Validate()
    {
        RequireDigest("digests.config", Digests.Config);
        RequireDigest("digests.fonts", Digests.Fonts);
        if (Digests.Overrides is not null)
        {
            RequireDigest("digests.overrides", Digests.Overrides);
        }

        RequireDigest("digests.rules", Digests.Rules);
        RequireDigest("inputs.mockup", Inputs.Mockup);
        RequireDigest("inputs.pxr", Inputs.Pxr);
        if (!(Inputs.ScaleFactor > 0) || !double.IsFinite(Inputs.ScaleFactor))
        {
            Refuse("inputs.scaleFactor", Inputs.ScaleFactor.ToString(System.Globalization.CultureInfo.InvariantCulture), "a finite number > 0");
        }

        RequireText("versions.bootstrap", Versions.Bootstrap);
        RequireText("versions.bootstrapIcons", Versions.BootstrapIcons);
        RequireText("versions.chrome", Versions.Chrome);
        RequireText("versions.cssimgCommit", Versions.CssimgCommit);
        RequireText("versions.ocr", Versions.Ocr);
        RequireText("versions.uxc", Versions.Uxc);
        if (Versions.Traineddata is not null)
        {
            RequireDigest("versions.traineddata", Versions.Traineddata);
        }

        for (int i = 0; i < Stages.Count; i++)
        {
            StageRecord stage = Stages[i];
            RequireText($"stages[{i}].name", stage.Name);
            if (stage.DurationMs < 0)
            {
                Refuse($"stages[{i}].durationMs", stage.DurationMs.ToString(System.Globalization.CultureInfo.InvariantCulture), "an integer ≥ 0");
            }

            for (int j = 0; j < stage.Artefacts.Count; j++)
            {
                RequireText($"stages[{i}].artefacts[{j}]", stage.Artefacts[j]);
            }
        }
    }

    private static void RequireDigest(string field, string value)
    {
        if (!Digest.IsValid(value))
        {
            Refuse(field, $"'{value}'", "'sha256:' followed by 64 lower-case hex digits");
        }
    }

    private static void RequireText(string field, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            Refuse(field, $"'{value}'", "a non-empty string");
        }
    }

    private static void Refuse(string field, string found, string required) =>
        throw new CanonicalJsonException($"Run manifest field {field}: found {found}, required {required}.");
}

/// <summary>Digests of the run's configuration inputs (contracts/run-artifacts.md §5).</summary>
public sealed record ManifestDigests
{
    /// <summary>The effective processing configuration.</summary>
    public required string Config { get; init; }

    /// <summary>The bundled font set (directory digest of <c>vendor/fonts</c>).</summary>
    public required string Fonts { get; init; }

    /// <summary>The overrides file, or <see langword="null"/> when none was given (written as <c>null</c>).</summary>
    public required string? Overrides { get; init; }

    /// <summary>The grammar rule set (directory digest of the rule files).</summary>
    public required string Rules { get; init; }
}

/// <summary>The source inputs (contracts/run-artifacts.md §5).</summary>
public sealed record ManifestInputs
{
    /// <summary>The mock-up file as supplied.</summary>
    public required string Mockup { get; init; }

    /// <summary>The PXR text the pipeline consumed.</summary>
    public required string Pxr { get; init; }

    /// <summary>The device scale factor (<c>--scale</c>; research R-004).</summary>
    public required double ScaleFactor { get; init; }
}

/// <summary>Versions of every component that affects the output (contracts/run-artifacts.md §5).</summary>
public sealed record ManifestVersions
{
    /// <summary>Bootstrap release.</summary>
    public required string Bootstrap { get; init; }

    /// <summary>Bootstrap Icons release.</summary>
    public required string BootstrapIcons { get; init; }

    /// <summary>Pinned Chrome for Testing version.</summary>
    public required string Chrome { get; init; }

    /// <summary>The cssimg submodule commit.</summary>
    public required string CssimgCommit { get; init; }

    /// <summary>The OCR engine and version, or <c>none</c>.</summary>
    public required string Ocr { get; init; }

    /// <summary>Digest of the OCR traineddata, or <see langword="null"/> when OCR is off.</summary>
    public required string? Traineddata { get; init; }

    /// <summary>The uxc version.</summary>
    public required string Uxc { get; init; }
}

/// <summary>One executed stage. <see cref="DurationMs"/> is the only field excluded from determinism hashing.</summary>
public sealed record StageRecord
{
    /// <summary>The stage name (for example <c>ingest</c>).</summary>
    public required string Name { get; init; }

    /// <summary>Wall-clock duration in milliseconds.</summary>
    public required long DurationMs { get; init; }

    /// <summary>Run-relative paths of the artefacts the stage wrote, with <c>/</c> separators.</summary>
    public required IReadOnlyList<string> Artefacts { get; init; }
}
