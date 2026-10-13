using System.Text;
using Uxc.Core.Serialization;

namespace Uxc.Core.Tests.Serialization;

// Canonical JSON portion of tasks.md T024 (written first, for T020).
public sealed class CanonicalJsonTests
{
    private sealed record Sample
    {
        public string Zebra { get; init; } = "z";

        public double Score { get; init; }

        [GeometryValue]
        public double X { get; init; }

        public int Count { get; init; }

        public IReadOnlyList<string> Alpha { get; init; } = [];

        public Dictionary<string, int> Map { get; init; } = [];
    }

    private sealed record Payload
    {
        public required int Value { get; init; }
    }

    [Fact]
    public void Keys_are_ordinal_sorted_at_every_depth_with_two_space_indent_and_lf()
    {
        Sample s = new() { Map = new() { ["b"] = 2, ["B"] = 1, ["a"] = 3 } };

        string json = CanonicalJson.Serialize(s);

        Assert.Equal(
            "{\n" +
            "  \"alpha\": [],\n" +
            "  \"count\": 0,\n" +
            "  \"map\": {\n" +
            "    \"B\": 1,\n" +     // ordinal: upper-case before lower-case
            "    \"a\": 3,\n" +
            "    \"b\": 2\n" +
            "  },\n" +
            "  \"score\": 0,\n" +
            "  \"x\": 0,\n" +
            "  \"zebra\": \"z\"\n" +
            "}\n",
            json);
        Assert.DoesNotContain('\r', json);
    }

    [Fact]
    public void Arrays_keep_producer_order()
    {
        string json = CanonicalJson.Serialize(new Sample { Alpha = ["c", "a", "b"] });

        Assert.Contains("\"alpha\": [\n    \"c\",\n    \"a\",\n    \"b\"\n  ]", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0.123449, "0.1234")]
    [InlineData(0.123451, "0.1235")]
    [InlineData(0.99999, "1")]
    [InlineData(1e-9, "0")]
    [InlineData(-1e-9, "0")]          // no negative zero
    [InlineData(0.0001, "0.0001")]    // never exponent notation
    [InlineData(12345.6789, "12345.6789")]
    [InlineData(-0.5, "-0.5")]
    public void Scores_are_rounded_to_four_decimals(double value, string expected)
    {
        Assert.Contains($"\"score\": {expected},", CanonicalJson.Serialize(new Sample { Score = value }), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(10.0, "10")]
    [InlineData(10.015625, "10.015625")]   // exactly 1/64: printed exactly, not rounded to 4 decimals
    [InlineData(10.01, "10.015625")]       // quantised to the nearest 1/64
    [InlineData(-0.0078125, "0")]          // half of 1/64 rounds to even (0), and no negative zero
    [InlineData(1e-7, "0")]
    public void Geometry_values_are_quantised_to_one_sixty_fourth(double value, string expected)
    {
        Assert.Contains($"\"x\": {expected},", CanonicalJson.Serialize(new Sample { X = value }), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Non_finite_numbers_are_refused(double value)
    {
        Assert.Throws<CanonicalJsonException>(() => CanonicalJson.Serialize(new Sample { Score = value }));
        Assert.Throws<CanonicalJsonException>(() => CanonicalJson.Serialize(new Sample { X = value }));
    }

    [Fact]
    public void Output_is_utf8_without_bom_and_keeps_non_ascii_readable()
    {
        byte[] bytes = CanonicalJson.SerializeToUtf8Bytes(new Sample { Zebra = "Café — ő" });

        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        Assert.Contains("\"zebra\": \"Café — ő\"", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
    }

    [Fact]
    public void Serialisation_is_byte_stable()
    {
        Sample s = new() { Score = 0.5, X = 3.25, Alpha = ["x"], Map = new() { ["k"] = 1 } };

        Assert.Equal(CanonicalJson.SerializeToUtf8Bytes(s), CanonicalJson.SerializeToUtf8Bytes(s with { }));
    }

    [Fact]
    public void Envelope_round_trips()
    {
        ArtifactEnvelope<Payload> envelope = new()
        {
            Schema = "uxc/ledger@1",
            RunId = "r-7f3a",
            ProducedBy = "uxc 0.1.0",
            InputDigest = "sha256:" + new string('a', 64),
            Payload = new Payload { Value = 42 },
        };

        string json = CanonicalJson.Serialize(envelope);
        ArtifactEnvelope<Payload> read = CanonicalJson.ReadArtifact<Payload>(json, "uxc/ledger@1");

        Assert.Equal(42, read.Payload.Value);
        Assert.Equal(envelope.InputDigest, read.InputDigest);
        Assert.StartsWith("{\n  \"inputDigest\":", json, StringComparison.Ordinal);   // envelope keys sorted too
    }

    [Fact]
    public void Strict_reader_refuses_unknown_fields_at_any_depth()
    {
        string json = Envelope("""{ "value": 1, "extra": 2 }""");

        CanonicalJsonException e = Assert.Throws<CanonicalJsonException>(() => CanonicalJson.ReadArtifact<Payload>(json, "uxc/ledger@1"));

        Assert.Contains("extra", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Strict_reader_refuses_missing_required_fields()
    {
        Assert.Throws<CanonicalJsonException>(() => CanonicalJson.ReadArtifact<Payload>(Envelope("{}"), "uxc/ledger@1"));
        Assert.Throws<CanonicalJsonException>(() => CanonicalJson.ReadArtifact<Payload>("""{ "schema": "uxc/ledger@1", "payload": { "value": 1 } }""", "uxc/ledger@1"));
    }

    [Theory]
    [InlineData("uxc/vom@1")]      // a different artefact
    [InlineData("uxc/ledger@2")]   // a different major version
    public void Strict_reader_refuses_the_wrong_schema(string actualSchema)
    {
        string json = Envelope("""{ "value": 1 }""").Replace("uxc/ledger@1", actualSchema, StringComparison.Ordinal);

        CanonicalJsonException e = Assert.Throws<CanonicalJsonException>(() => CanonicalJson.ReadArtifact<Payload>(json, "uxc/ledger@1"));
        Assert.Contains(actualSchema, e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("sha256:abc")]
    [InlineData("md5:" + "0123456789abcdef0123456789abcdef")]
    [InlineData("SHA256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void Strict_reader_refuses_a_malformed_input_digest(string digest)
    {
        string json = Envelope("""{ "value": 1 }""").Replace("sha256:" + new string('a', 64), digest, StringComparison.Ordinal);

        Assert.Throws<CanonicalJsonException>(() => CanonicalJson.ReadArtifact<Payload>(json, "uxc/ledger@1"));
    }

    public static TheoryData<string> NonCanonicalArtefacts => new()
    {
        Envelope("""{ "value": 1 }""").Replace("\"runId\"", "// comment\n\"runId\"", StringComparison.Ordinal),   // comment
        Envelope("""{ "value": 1 }""").Replace(" }", ", }", StringComparison.Ordinal),                            // trailing comma
        Envelope("""{ "value": 1 }""").Replace("\"schema\"", "\"Schema\"", StringComparison.Ordinal),             // wrong case
    };

    [Theory]
    [MemberData(nameof(NonCanonicalArtefacts))]
    public void Artefacts_are_machine_written_so_comments_trailing_commas_and_wrong_case_are_refused(string json)
    {
        Assert.Throws<CanonicalJsonException>(() => CanonicalJson.ReadArtifact<Payload>(json, "uxc/ledger@1"));
    }

    [Fact]
    public void Expected_schema_must_itself_be_well_formed()
    {
        Assert.Throws<ArgumentException>(() => CanonicalJson.ReadArtifact<Payload>(Envelope("""{ "value": 1 }"""), "ledger"));
    }

    [Theory]
    [InlineData("\"runId\": \"r-1\"", "\"runId\": \"\"")]
    [InlineData("\"producedBy\": \"uxc 0.1.0\"", "\"producedBy\": \" \"")]
    public void Strict_reader_refuses_empty_run_metadata(string original, string replacement)
    {
        string json = Envelope("""{ "value": 1 }""").Replace(original, replacement, StringComparison.Ordinal);

        Assert.Throws<CanonicalJsonException>(() => CanonicalJson.ReadArtifact<Payload>(json, "uxc/ledger@1"));
    }

    [Fact]
    public void Strict_reader_refuses_a_null_payload()
    {
        Assert.Throws<CanonicalJsonException>(() => CanonicalJson.ReadArtifact<Payload>(Envelope("null"), "uxc/ledger@1"));
    }

    [Fact]
    public void WriteFile_writes_exactly_the_canonical_bytes()
    {
        string path = Path.Combine(Path.GetTempPath(), $"uxc-canonical-{Guid.NewGuid():N}.json");
        try
        {
            Sample s = new() { Map = new() { ["b"] = 2, ["a"] = 1 } };
            CanonicalJson.WriteFile(path, s);

            Assert.Equal(CanonicalJson.SerializeToUtf8Bytes(s), File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string Envelope(string payload) =>
        "{ \"schema\": \"uxc/ledger@1\", \"runId\": \"r-1\", \"producedBy\": \"uxc 0.1.0\", " +
        "\"inputDigest\": \"sha256:" + new string('a', 64) + "\", \"payload\": " + payload + " }";
}
