using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using Uxc.Core.Geometry;

namespace Uxc.Core.Serialization;

/// <summary>An artefact could not be written or read canonically.</summary>
public sealed class CanonicalJsonException : Exception
{
    /// <summary>Creates the exception.</summary>
    public CanonicalJsonException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>
/// Marks a <see cref="double"/> property as source geometry: it is quantised to 1/64 px and printed
/// exactly (at most six decimals) instead of being rounded like a score (contracts/run-artifacts.md §1).
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, AllowMultiple = false)]
public sealed class GeometryValueAttribute : JsonConverterAttribute
{
    /// <summary>Creates the attribute.</summary>
    public GeometryValueAttribute()
        : base(typeof(GeometryDoubleConverter))
    {
    }
}

/// <summary>
/// The envelope every artefact carries (contracts/run-artifacts.md §1).
/// </summary>
/// <typeparam name="T">The payload type.</typeparam>
public sealed record ArtifactEnvelope<T>
{
    /// <summary>Artefact schema id, for example <c>uxc/ledger@1</c>.</summary>
    public required string Schema { get; init; }

    /// <summary>The run that produced the artefact.</summary>
    public required string RunId { get; init; }

    /// <summary>Producer and version, for example <c>uxc 0.1.0</c>.</summary>
    public required string ProducedBy { get; init; }

    /// <summary>Digest of the run input: <c>sha256:</c> followed by 64 lower-case hex digits.</summary>
    public required string InputDigest { get; init; }

    /// <summary>The artefact content.</summary>
    public required T Payload { get; init; }
}

/// <summary>
/// Canonical JSON for uxc artefacts (contracts/run-artifacts.md §1; research R-014): UTF-8 without a
/// BOM, <c>\n</c> line endings, 2-space indentation, ordinal-sorted object keys at every depth, arrays in
/// producer order, a final newline, and numbers without exponent notation. Identical values therefore
/// serialise to identical bytes, which the determinism tests hash (FR-185, SC-013).
/// </summary>
/// <remarks>
/// <para>
/// Numbers: integers are written as-is. Every <see cref="double"/> is a <em>score</em> (rounded to four
/// decimals) unless its property carries <see cref="GeometryValueAttribute"/>, which quantises it to
/// 1/64 px and prints it exactly. Negative zero is written as <c>0</c>; NaN and infinities are refused.
/// </para>
/// <para>
/// Object keys are sorted ordinally, as the contract requires. Dictionaries keyed by element id
/// therefore order <c>px:100000</c> before <c>px:99999</c>; that is still deterministic. Arrays keep the
/// order their producer gives them, which must be the data model's deterministic order.
/// </para>
/// <para>
/// Reading is strict. Artefacts are machine-written, so comments, trailing commas, wrong-case or
/// unknown keys, missing required members and wrong value types are all refused.
/// </para>
/// </remarks>
public static partial class CanonicalJson
{
    private static readonly JavaScriptEncoder Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;

    private static readonly JsonSerializerOptions WriteOptions = CreateOptions();

    private static readonly JsonSerializerOptions ReadOptions = CreateOptions(strict: true);

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = true,
        IndentCharacter = ' ',
        IndentSize = 2,
        NewLine = "\n",
        Encoder = Encoder,
    };

    // Options per source-generated resolver: the same canonical rules, with the resolver's metadata instead of reflection.
    private static readonly ConditionalWeakTable<IJsonTypeInfoResolver, JsonSerializerOptions[]> ResolverOptions = [];

    private static (JsonSerializerOptions Write, JsonSerializerOptions Read) OptionsFor(IJsonTypeInfoResolver? resolver)
    {
        if (resolver is null)
        {
            return (WriteOptions, ReadOptions);
        }

        JsonSerializerOptions[] pair = ResolverOptions.GetValue(resolver, r => [CreateOptions(resolver: r), CreateOptions(strict: true, resolver: r)]);
        return (pair[0], pair[1]);
    }

    /// <summary>Serialises <paramref name="value"/> to canonical UTF-8 bytes (no BOM, final newline).</summary>
    public static byte[] SerializeToUtf8Bytes<T>(T value) => SerializeToUtf8Bytes(value, resolver: null);

    /// <summary>
    /// Serialises <paramref name="value"/> to canonical UTF-8 bytes using <paramref name="resolver"/>'s metadata (a
    /// source-generated <see cref="JsonSerializerContext"/>), or reflection when it is <see langword="null"/>. The
    /// canonical rules (converters, naming, number formats) are the same either way.
    /// </summary>
    public static byte[] SerializeToUtf8Bytes<T>(T value, IJsonTypeInfoResolver? resolver)
    {
        JsonNode? node;
        try
        {
            node = JsonSerializer.SerializeToNode(value, OptionsFor(resolver).Write);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
        {
            throw new CanonicalJsonException($"{typeof(T).Name} cannot be serialised canonically: {e.Message}", e);
        }

        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, WriterOptions))
        {
            WriteSorted(writer, node);
        }

        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }

    /// <summary>Serialises <paramref name="value"/> to canonical JSON text.</summary>
    public static string Serialize<T>(T value) => Encoding.UTF8.GetString(SerializeToUtf8Bytes(value));

    /// <summary>Writes <paramref name="value"/> canonically to <paramref name="path"/>.</summary>
    public static void WriteFile<T>(string path, T value) => File.WriteAllBytes(path, SerializeToUtf8Bytes(value));

    /// <summary>Strictly deserialises <paramref name="json"/>; unknown, missing-required or mistyped members are refused.</summary>
    public static T Deserialize<T>(string json) => Deserialize<T>(json, resolver: null);

    /// <summary>Strictly deserialises <paramref name="json"/> with <paramref name="resolver"/>'s metadata (or reflection when null).</summary>
    public static T Deserialize<T>(string json, IJsonTypeInfoResolver? resolver)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            return JsonSerializer.Deserialize<T>(json, OptionsFor(resolver).Read)
                ?? throw new CanonicalJsonException($"Expected a {typeof(T).Name} object, found 'null'.");
        }
        catch (JsonException e)
        {
            string at = string.IsNullOrEmpty(e.Path) ? string.Empty : $" at {e.Path}";
            throw new CanonicalJsonException($"Not a canonical {typeof(T).Name}{at}: {e.Message.TrimEnd('.')}.", e);
        }
        catch (Exception e) when (e is ArgumentException or FormatException)
        {
            // A value the model itself refuses (its constructor or init validation), for example a score above 1.
            throw new CanonicalJsonException($"Not a valid {typeof(T).Name}: {e.Message.TrimEnd('.')}.", e);
        }
    }

    /// <summary>
    /// Strictly reads an artefact and checks its envelope: the schema must equal <paramref name="expectedSchema"/>
    /// (same artefact and major version), and the input digest must be <c>sha256:</c> + 64 lower-case hex digits.
    /// </summary>
    public static ArtifactEnvelope<T> ReadArtifact<T>(string json, string expectedSchema) => ReadArtifact<T>(json, expectedSchema, resolver: null);

    /// <summary>As <see cref="ReadArtifact{T}(string, string)"/>, with <paramref name="resolver"/>'s metadata (or reflection when null).</summary>
    public static ArtifactEnvelope<T> ReadArtifact<T>(string json, string expectedSchema, IJsonTypeInfoResolver? resolver)
    {
        ArgumentNullException.ThrowIfNull(expectedSchema);
        if (!SchemaId().IsMatch(expectedSchema))
        {
            throw new ArgumentException($"'{expectedSchema}' is not a schema id. Expected 'uxc/<artefact>@<major>', for example 'uxc/ledger@1'.", nameof(expectedSchema));
        }

        ArtifactEnvelope<T> envelope = Deserialize<ArtifactEnvelope<T>>(json, resolver);

        if (envelope.Schema != expectedSchema)
        {
            throw new CanonicalJsonException(
                $"Found schema '{envelope.Schema}', required '{expectedSchema}'. The artefact was written by a different stage or schema version; regenerate it with the current uxc.");
        }

        if (!Run.Digest.IsValid(envelope.InputDigest))
        {
            throw new CanonicalJsonException($"Found inputDigest '{envelope.InputDigest}', required 'sha256:' followed by 64 lower-case hex digits.");
        }

        if (string.IsNullOrWhiteSpace(envelope.RunId) || string.IsNullOrWhiteSpace(envelope.ProducedBy))
        {
            throw new CanonicalJsonException("Found an empty runId or producedBy, required non-empty values.");
        }

        if (envelope.Payload is null)
        {
            throw new CanonicalJsonException("Found a null payload, required an object.");
        }

        return envelope;
    }

    private static JsonSerializerOptions CreateOptions(bool strict = false, IJsonTypeInfoResolver? resolver = null)
    {
        JsonSerializerOptions options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DictionaryKeyPolicy = null,                 // dictionary keys (ids, names) are data: keep them verbatim
            PropertyNameCaseInsensitive = false,
            Encoder = Encoder,
            NumberHandling = JsonNumberHandling.Strict,
            ReadCommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true,
        };
        options.Converters.Add(new ScoreDoubleConverter());
        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        if (strict)
        {
            options.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
        }

        if (resolver is not null)
        {
            options.TypeInfoResolver = resolver;
            options.MakeReadOnly();
        }
        else
        {
            options.MakeReadOnly(populateMissingResolver: true);
        }
        return options;
    }

    private static void WriteSorted(Utf8JsonWriter writer, JsonNode? node)
    {
        switch (node)
        {
            case null:
                writer.WriteNullValue();
                break;

            case JsonObject obj:
                writer.WriteStartObject();
                foreach (KeyValuePair<string, JsonNode?> property in obj.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Key);
                    WriteSorted(writer, property.Value);
                }

                writer.WriteEndObject();
                break;

            case JsonArray array:
                writer.WriteStartArray();
                foreach (JsonNode? item in array)
                {
                    WriteSorted(writer, item);
                }

                writer.WriteEndArray();
                break;

            default:
                // Scalars keep the exact text their converter produced.
                node.WriteTo(writer);
                break;
        }
    }

    [GeneratedRegex("^uxc/[a-z][a-z0-9-]*@[1-9][0-9]*$", RegexOptions.CultureInvariant)]
    private static partial Regex SchemaId();
}

/// <summary>Writes a score: rounded to four decimals, fixed-point, no negative zero, finite only.</summary>
internal sealed class ScoreDoubleConverter : JsonConverter<double>
{
    public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetDouble();

    public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) =>
        writer.WriteRawValue(Format(value), skipInputValidation: false);

    internal static string Format(double value)
    {
        if (!double.IsFinite(value))
        {
            throw new CanonicalJsonException($"Cannot write the non-finite number {value.ToString(CultureInfo.InvariantCulture)}; artefact numbers must be finite.");
        }

        double rounded = Math.Round(value, 4, MidpointRounding.ToEven) + 0.0; // "+ 0.0" removes negative zero
        return rounded.ToString("0.####", CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// Writes source geometry: quantised to 1/64 px and printed exactly (at most six decimals). Use it as
/// <c>[JsonConverter(typeof(GeometryDoubleConverter))]</c> on types serialised with a source-generated context, which
/// does not support <see cref="GeometryValueAttribute"/> (SYSLIB1223).
/// </summary>
public sealed class GeometryDoubleConverter : JsonConverter<double>
{
    /// <inheritdoc />
    public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetDouble();

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (!double.IsFinite(value))
        {
            throw new CanonicalJsonException($"Cannot write the non-finite geometry value {value.ToString(CultureInfo.InvariantCulture)}.");
        }

        // Every multiple of 1/64 has at most six decimals, so "0.######" prints it exactly.
        double quantised = SubPixel.Quantise(value);
        writer.WriteRawValue(quantised.ToString("0.######", CultureInfo.InvariantCulture), skipInputValidation: false);
    }
}
