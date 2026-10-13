using Uxc.Core.Run;
using Uxc.Core.Serialization;

namespace Uxc.Core.Tests.Run;

// RunManifest portion of tasks.md T024 (written first, for T023).
public sealed class RunManifestTests
{
    private static readonly string A = "sha256:" + new string('a', 64);
    private static readonly string B = "sha256:" + new string('b', 64);

    private static RunManifest Sample(long ingestMs = 412) => new()
    {
        Deterministic = true,
        Digests = new ManifestDigests { Config = A, Fonts = A, Overrides = null, Rules = B },
        Inputs = new ManifestInputs { Mockup = A, Pxr = B, ScaleFactor = 1 },
        Versions = new ManifestVersions
        {
            Bootstrap = "5.3.8",
            BootstrapIcons = "1.13.1",
            Chrome = "153.0.8010.52",
            CssimgCommit = "876c7ce",
            Ocr = "tesseract",
            Traineddata = A,
            Uxc = "0.1.0",
        },
        Stages =
        [
            new StageRecord { Name = "ingest", DurationMs = ingestMs, Artefacts = ["artifacts/source.pxr"] },
            new StageRecord { Name = "primitives", DurationMs = 37, Artefacts = [] },
        ],
    };

    private static ArtifactEnvelope<RunManifest> Envelope(RunManifest payload) => new()
    {
        Schema = RunManifest.SchemaId,
        RunId = "r-7f3a",
        ProducedBy = "uxc 0.1.0",
        InputDigest = A,
        Payload = payload,
    };

    [Fact]
    public void Serialises_with_the_contract_keys_in_canonical_order()
    {
        string json = CanonicalJson.Serialize(Sample());

        // contracts/run-artifacts.md §5: overrides is written as null, not omitted.
        string[] keys = ["\"deterministic\"", "\"digests\"", "\"config\"", "\"fonts\"", "\"overrides\": null", "\"rules\"",
            "\"inputs\"", "\"mockup\"", "\"pxr\"", "\"scaleFactor\": 1", "\"stages\"", "\"artefacts\"", "\"durationMs\": 412",
            "\"name\": \"ingest\"", "\"versions\"", "\"bootstrap\"", "\"bootstrapIcons\"", "\"chrome\"", "\"cssimgCommit\"",
            "\"ocr\"", "\"traineddata\"", "\"uxc\""];
        int at = 0;
        foreach (string key in keys)
        {
            int next = json.IndexOf(key, at, StringComparison.Ordinal);
            Assert.True(next >= 0, $"{key} missing or out of order in:\n{json}");
            at = next;
        }
    }

    [Fact]
    public void Round_trips_through_the_artefact_envelope()
    {
        string json = CanonicalJson.Serialize(Envelope(Sample()));

        ArtifactEnvelope<RunManifest> read = RunManifest.Read(json);

        Assert.Equal(json, CanonicalJson.Serialize(read));
        Assert.Equal("r-7f3a", read.RunId);
        Assert.Equal(["artifacts/source.pxr"], read.Payload.Stages[0].Artefacts);
    }

    [Fact]
    public void Determinism_digest_excludes_stage_durations_only()
    {
        RunManifest fast = Sample(ingestMs: 412);
        RunManifest slow = Sample(ingestMs: 9_001);

        Assert.NotEqual(CanonicalJson.Serialize(fast), CanonicalJson.Serialize(slow));
        Assert.Equal(fast.DeterminismDigest(), slow.DeterminismDigest());   // FR-185: timing fields excluded

        RunManifest otherRules = fast with { Digests = fast.Digests with { Rules = A } };
        Assert.NotEqual(fast.DeterminismDigest(), otherRules.DeterminismDigest());
    }

    [Fact]
    public void Without_timings_zeroes_durations_and_keeps_everything_else()
    {
        RunManifest stripped = Sample().WithoutTimings();

        Assert.All(stripped.Stages, s => Assert.Equal(0, s.DurationMs));
        Assert.Equal(["ingest", "primitives"], stripped.Stages.Select(s => s.Name));
        Assert.Equal(["artifacts/source.pxr"], stripped.Stages[0].Artefacts);
    }

    [Fact]
    public void Ocr_engine_none_records_no_traineddata()
    {
        RunManifest none = Sample() with { Versions = Sample().Versions with { Ocr = "none", Traineddata = null } };

        string json = CanonicalJson.Serialize(Envelope(none));

        Assert.Contains("\"traineddata\": null", json, StringComparison.Ordinal);
        Assert.Null(RunManifest.Read(json).Payload.Versions.Traineddata);
    }

    [Theory]
    [InlineData("\"rules\": \"sha256:" + "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb\"", "\"rules\": \"md5:abc\"", "digests.rules")]
    [InlineData("\"pxr\": \"sha256:" + "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb\"", "\"pxr\": \"\"", "inputs.pxr")]
    [InlineData("\"scaleFactor\": 1", "\"scaleFactor\": 0", "inputs.scaleFactor")]
    [InlineData("\"durationMs\": 37", "\"durationMs\": -1", "stages[1].durationMs")]
    [InlineData("\"name\": \"primitives\"", "\"name\": \"\"", "stages[1].name")]
    public void Malformed_manifests_are_refused_naming_the_field(string original, string replacement, string field)
    {
        string json = CanonicalJson.Serialize(Envelope(Sample()));
        Assert.Contains(original, json, StringComparison.Ordinal);

        CanonicalJsonException e = Assert.Throws<CanonicalJsonException>(() => RunManifest.Read(json.Replace(original, replacement, StringComparison.Ordinal)));

        Assert.Contains(field, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Another_artefact_schema_is_refused()
    {
        string json = CanonicalJson.Serialize(Envelope(Sample()) with { Schema = "uxc/ledger@1" });

        Assert.Throws<CanonicalJsonException>(() => RunManifest.Read(json));
    }
}
