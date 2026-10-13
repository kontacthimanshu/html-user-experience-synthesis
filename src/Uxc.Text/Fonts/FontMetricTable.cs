using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Uxc.Text.Fonts;

/// <summary>
/// The reference metrics of one vendored face, as committed by <c>tools/Uxc.Tools.FontMetrics</c> (tasks.md T157) in
/// <c>src/Uxc.Text/Fonts/metrics/&lt;key&gt;-&lt;weight&gt;.json</c>. Every length is a share of the em.
/// </summary>
/// <param name="Family">The CSS family name (<c>Inter</c>, <c>JetBrains Mono</c>, …).</param>
/// <param name="Key">The vendor folder name (<c>inter</c>, <c>jetbrains-mono</c>, …).</param>
/// <param name="Weight">The CSS weight (400–700).</param>
/// <param name="XHeight">From the baseline to the top of an <c>x</c>.</param>
/// <param name="CapHeight">From the baseline to the top of an <c>H</c>.</param>
/// <param name="Ascent">The font's ascent.</param>
/// <param name="Descent">The font's descent.</param>
/// <param name="StrokeWeight">The ink across a vertical stem (the <c>l</c> at mid-height).</param>
/// <param name="Advances">The advance of every printable ASCII character and of the bullet (U+2022).</param>
/// <param name="File">The measured WOFF2, relative to the repository root (<c>vendor/fonts/…</c>).</param>
/// <param name="Sha256">That file's SHA-256, lowercase hex.</param>
public sealed record FontMetricTable(
    string Family, string Key, int Weight, double XHeight, double CapHeight, double Ascent, double Descent, double StrokeWeight,
    IReadOnlyDictionary<char, double> Advances, string File, string Sha256)
{
    /// <summary>The bullet's (U+2022) ink box, when measured: what a browser masks a password with.</summary>
    public BulletInk? Bullet { get; init; }

    /// <summary>The advance of a space: a word gap's main part.</summary>
    public double SpaceAdvance => Advances.GetValueOrDefault(' ');

    /// <summary>The mean advance of the letters a–z and A–Z: the width of a character the table does not list.</summary>
    public double MeanLetterAdvance => Advances.Where(a => char.IsAsciiLetter(a.Key)).Select(a => a.Value).DefaultIfEmpty(0.5).Average();

    /// <summary>Reads one committed table.</summary>
    public static FontMetricTable Parse(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement r = doc.RootElement;
        Dictionary<char, double> advances = [];
        foreach (JsonProperty a in r.GetProperty("advances").EnumerateObject())
        {
            advances[a.Name[0]] = a.Value.GetDouble();
        }

        return new FontMetricTable(
            r.GetProperty("family").GetString()!, r.GetProperty("key").GetString()!, r.GetProperty("weight").GetInt32(),
            r.GetProperty("xHeight").GetDouble(), r.GetProperty("capHeight").GetDouble(), r.GetProperty("ascent").GetDouble(),
            r.GetProperty("descent").GetDouble(), r.GetProperty("strokeWeight").GetDouble(), advances,
            r.GetProperty("file").GetString()!, r.GetProperty("sha256").GetString()!)
        {
            Bullet = r.TryGetProperty("bullet", out JsonElement b)
                ? new BulletInk(b.GetProperty("left").GetDouble(), b.GetProperty("top").GetDouble(), b.GetProperty("bottom").GetDouble())
                : null,
        };
    }

    /// <summary>Every table in <paramref name="directory"/> (<c>*.json</c>), in key and weight order.</summary>
    public static IReadOnlyList<FontMetricTable> Load(string directory) =>
        Order(Directory.EnumerateFiles(directory, "*.json").Select(f => Parse(System.IO.File.ReadAllText(f))));

    /// <summary>The tables embedded in this assembly at build time (the committed <c>Fonts/metrics</c>), in key and weight order.</summary>
    public static IReadOnlyList<FontMetricTable> Embedded()
    {
        Assembly assembly = typeof(FontMetricTable).Assembly;
        return Order(assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal))
            .Select(n =>
            {
                using Stream stream = assembly.GetManifestResourceStream(n)!;
                using StreamReader reader = new(stream);
                return Parse(reader.ReadToEnd());
            }));
    }

    /// <summary>The prefix of the embedded tables' resource names (see Uxc.Text.csproj).</summary>
    public const string ResourcePrefix = "Uxc.Text.Fonts.metrics.";

    private static FontMetricTable[] Order(IEnumerable<FontMetricTable> tables) =>
        [.. tables.OrderBy(t => t.Key, StringComparer.Ordinal).ThenBy(t => t.Weight)];

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Family} {Weight}");
}

/// <summary>A glyph's ink box as shares of the em: its left edge from the pen position, its top and bottom above the baseline.</summary>
/// <param name="Left">The ink's left edge, right of the pen (negative: left of it).</param>
/// <param name="Top">The ink's top, above the baseline.</param>
/// <param name="Bottom">The ink's bottom, above the baseline (negative: below it).</param>
public sealed record BulletInk(double Left, double Top, double Bottom);
