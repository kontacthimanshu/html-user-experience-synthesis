using System.Globalization;
using Uxc.Semantic.Model;
using Uxc.Text.Fonts;

namespace Uxc.Generation.Css;

/// <summary>
/// The bundled fonts a page uses (tasks.md T161; research R-009): each family and weight the text styles name, declared by
/// <c>@font-face</c> under its own identifier (<c>uxc-</c> + the vendor key) and shipped from <c>fonts/</c>. A bundled face made
/// as a metric-compatible twin of a system face (<see cref="SystemTwins"/>: Arimo of Arial) names that system face first: where
/// it is installed the text is drawn in the mock-up's own outlines, elsewhere in the bundled twin, with the same advances.
/// </summary>
public static class BundledFonts
{
    private static readonly Lazy<IReadOnlyList<FontMetricTable>> Tables = new(FontMetricTable.Embedded);

    /// <summary>The table of <paramref name="family"/> at <paramref name="weight"/>, if bundled.</summary>
    public static FontMetricTable? Table(string family, int weight) =>
        Tables.Value.FirstOrDefault(t => t.Family == family && t.Weight == weight) ?? Tables.Value.FirstOrDefault(t => t.Family == family && t.Weight == 400);

    /// <summary>
    /// Bundled faces that are metric-compatible twins of a system face, by vendor key: the system face is named first (the one
    /// exception to never relying on a host font, R-009: the twin has the same advances, so only the outlines differ).
    /// </summary>
    public static IReadOnlyDictionary<string, string> SystemTwins { get; } = new Dictionary<string, string>(StringComparer.Ordinal) { ["arimo"] = "Arial" };

    /// <summary>
    /// The <c>font-family</c> value for a bundled <paramref name="family"/>: its system twin if it has one, its identifier, then
    /// its generic family.
    /// </summary>
    public static string? FamilyValue(string family)
    {
        FontMetricTable? table = Tables.Value.FirstOrDefault(t => t.Family == family);
        if (table is null)
        {
            return null;
        }

        string generic = table.Key switch
        {
            "jetbrains-mono" => "monospace",
            "source-serif-4" => "serif",
            _ => "sans-serif",
        };
        return SystemTwins.TryGetValue(table.Key, out string? twin) ? $"{twin}, uxc-{table.Key}, {generic}" : $"uxc-{table.Key}, {generic}";
    }

    /// <summary>
    /// The <c>font-family</c> value of a text style: its bundled family's (<see cref="FamilyValue(string)"/>), or an installed
    /// face named first with its bundled fallback's value after it.
    /// </summary>
    public static string? FamilyValue(TextStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return style.FontFamily is not string family ? null
            : style.FallbackFamily is string fallback && FamilyValue(fallback) is string rest ? $"{family}, {rest}"
            : FamilyValue(family);
    }

    /// <summary>The faces <paramref name="model"/>'s text styles use, in family and weight order.</summary>
    public static IReadOnlyList<CssFontFace> Faces(SemanticUiModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return Faces(model.TextContent.Select(t => t.Style));
    }

    /// <summary>The faces <paramref name="styles"/> use, in family and weight order (the text-effect verification page, T189).</summary>
    public static IReadOnlyList<CssFontFace> Faces(IEnumerable<TextStyle> styles)
    {
        ArgumentNullException.ThrowIfNull(styles);
        return [.. styles
            .Select(s => (s.FallbackFamily ?? s.FontFamily) is string family ? Table(family, s.FontWeight ?? 400) : null)   // an installed face ships its bundled fallback
            .OfType<FontMetricTable>()
            .DistinctBy(t => (t.Key, t.Weight))
            .OrderBy(t => t.Key, StringComparer.Ordinal).ThenBy(t => t.Weight)
            .Select(t => new CssFontFace("uxc-" + t.Key, t.Weight, OutputPath(t)))];
    }

    // vendor/fonts/inter/inter-latin-700-normal.woff2 → fonts/inter/inter-latin-700-normal.woff2 (the manifest path and output path).
    private static string OutputPath(FontMetricTable t) =>
        t.File.StartsWith("vendor/", StringComparison.Ordinal) ? t.File["vendor/".Length..] : string.Create(CultureInfo.InvariantCulture, $"fonts/{t.Key}/{t.Key}-latin-{t.Weight}-normal.woff2");
}
