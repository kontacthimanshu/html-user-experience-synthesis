using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;

namespace Uxc.Core.Serialization;

/// <summary>Writes an <see cref="ElementId"/> as its canonical text (<c>"vom:00042"</c>), also as a dictionary key.</summary>
public sealed class ElementIdJsonConverter : JsonConverter<ElementId>
{
    /// <inheritdoc />
    public override ElementId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Parse(reader.TokenType == JsonTokenType.String ? reader.GetString() : null);

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, ElementId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.Value);
    }

    /// <inheritdoc />
    public override ElementId ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Parse(reader.GetString());

    /// <inheritdoc />
    public override void WriteAsPropertyName(Utf8JsonWriter writer, ElementId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WritePropertyName(value.Value);
    }

    private static ElementId Parse(string? text) =>
        ElementId.TryParse(text, out ElementId id) ? id : throw new JsonException($"'{text}' is not an element id, for example 'vom:00042'.");
}

/// <summary>Writes a <see cref="Color"/> as <c>"#RRGGBB"</c> or <c>"#RRGGBBAA"</c> (contracts/run-artifacts.md §1).</summary>
public sealed class ColorJsonConverter : JsonConverter<Color>
{
    /// <inheritdoc />
    public override Color Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        string? text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        return Color.TryParse(text, out Color color) && text == color.ToHex()
            ? color
            : throw new JsonException($"'{text}' is not a canonical colour: '#RRGGBB' or '#RRGGBBAA' in upper-case hex.");
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, Color value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToHex());
    }
}

/// <summary>
/// Writes a <see cref="Box"/> as <c>{ x, y, width, height }</c>, plus <c>subPixel { dx, dy, dw, dh }</c> only when
/// non-zero. Derived edges are never stored (data-model §1, FR-017).
/// </summary>
public sealed class BoxJsonConverter : JsonConverter<Box>
{
    /// <inheritdoc />
    public override Box Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("A box must be an object { x, y, width, height }.");
        }

        int? x = null, y = null, width = null, height = null;
        SubPixel subPixel = SubPixel.Zero;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string name = reader.GetString()!;
            reader.Read();
            switch (name)
            {
                case "x": x = reader.GetInt32(); break;
                case "y": y = reader.GetInt32(); break;
                case "width": width = reader.GetInt32(); break;
                case "height": height = reader.GetInt32(); break;
                case "subPixel": subPixel = ReadSubPixel(ref reader); break;
                default: throw new JsonException($"Unknown box member '{name}'.");
            }
        }

        if (x is not int bx || y is not int by || width is not int bw || height is not int bh)
        {
            throw new JsonException("A box needs x, y, width and height.");
        }

        try
        {
            return new Box(bx, by, bw, bh, subPixel);
        }
        catch (ArgumentOutOfRangeException e)
        {
            throw new JsonException($"Invalid box: {e.Message}", e);
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, Box value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartObject();
        writer.WriteNumber("height", value.Height);
        if (!value.SubPixel.IsZero)
        {
            writer.WriteStartObject("subPixel");
            Geometry(writer, "dh", value.SubPixel.Dh);
            Geometry(writer, "dw", value.SubPixel.Dw);
            Geometry(writer, "dx", value.SubPixel.Dx);
            Geometry(writer, "dy", value.SubPixel.Dy);
            writer.WriteEndObject();
        }

        writer.WriteNumber("width", value.Width);
        writer.WriteNumber("x", value.X);
        writer.WriteNumber("y", value.Y);
        writer.WriteEndObject();
    }

    private static void Geometry(Utf8JsonWriter writer, string name, double value)
    {
        writer.WritePropertyName(name);
        writer.WriteRawValue(SubPixel.Quantise(value).ToString("0.######", CultureInfo.InvariantCulture));
    }

    private static SubPixel ReadSubPixel(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("subPixel must be an object { dx, dy, dw, dh }.");
        }

        double dx = 0, dy = 0, dw = 0, dh = 0;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string name = reader.GetString()!;
            reader.Read();
            double v = reader.GetDouble();
            switch (name)
            {
                case "dx": dx = v; break;
                case "dy": dy = v; break;
                case "dw": dw = v; break;
                case "dh": dh = v; break;
                default: throw new JsonException($"Unknown subPixel member '{name}'.");
            }
        }

        return new SubPixel(dx, dy, dw, dh);
    }
}
