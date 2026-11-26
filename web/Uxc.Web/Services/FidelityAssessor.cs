using System.Globalization;
using System.Text.Json;
using Uxc.Web.Models;

namespace Uxc.Web.Services;

/// <summary>The portal's decision about one conversion.</summary>
/// <param name="Guaranteed">The conversion met the guarantee and may be sold.</param>
/// <param name="Similarity">The measured visual similarity (0..1), when measured.</param>
/// <param name="Reasons">Why the guarantee was not met (empty when guaranteed).</param>
/// <param name="ConversionFailed">The conversion did not complete (as opposed to completing below the threshold).</param>
/// <param name="HasPreview">A screenshot of the generated page exists.</param>
public sealed record FidelityVerdict(bool Guaranteed, double? Similarity, IReadOnlyList<FidelityReason> Reasons, bool ConversionFailed, bool HasPreview);

/// <summary>
/// Decides whether a conversion may be sold, and if not, explains why in customer language. A conversion is sold when
/// uxc completed (exit 0, or 1 for "not accepted"), the page was validated by rendering, the measured visual similarity
/// is at least the threshold, and the page exists. Anything else, including any output the portal cannot read, is not
/// sold. uxc's own acceptance also requires its hard gate (no meaningful region of the mock-up missing from the render);
/// the portal does not: the score decides. Missing regions are listed only among the reasons of a conversion below it.
/// </summary>
public static partial class FidelityAssessor
{
    /// <summary>The screenshot of the generated page inside a uxc output directory.</summary>
    public static string PreviewPath(string outputDirectory) => Path.Combine(outputDirectory, "artifacts", "render", "page-at-source-width.png");

    /// <summary>Assesses <paramref name="outcome"/>, reading details from <paramref name="outputDirectory"/>.</summary>
    public static FidelityVerdict Assess(ConversionOutcome outcome, string outputDirectory, double threshold)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        bool preview = File.Exists(PreviewPath(outputDirectory));
        if (outcome.Unavailable)
        {
            return Failed(preview, new FidelityReason("Our converter is temporarily unavailable",
                "The conversion service could not be started. This is a problem on our side, not with your mock-up. You have not been charged; please try again later."));
        }

        if (outcome.TimedOut)
        {
            return Failed(preview, new FidelityReason("The conversion took too long",
                "Your mock-up could not be converted within the time limit. Very large or very detailed images take longest: cropping it to one screen, or exporting it at 1x, usually helps. You have not been charged."));
        }

        JsonElement? envelope = ParseEnvelope(outcome.Stdout);
        JsonElement data = envelope is JsonElement e && e.TryGetProperty("data", out JsonElement d) && d.ValueKind == JsonValueKind.Object ? d : default;
        double? similarity = Number(data, "visualSimilarity");

        if (outcome.ExitCode is not (0 or 1))
        {
            return Failed(preview, ErrorReason(outcome.ExitCode, envelope));
        }

        List<FidelityReason> reasons = [];
        bool validated = Bool(data, "validated") == true;
        bool passed = Bool(data, "passed") == true;
        int hardGate = (int)(Number(data, "hardGateFailures") ?? 0);
        Report report = ReadReport(outputDirectory);

        if (!validated || similarity is null)
        {
            reasons.Add(new FidelityReason("The result could not be measured",
                "The generated page could not be rendered and compared with your mock-up, so its fidelity is unknown. We only charge for measured results."));
        }
        else if (similarity < threshold)
        {
            reasons.Add(new FidelityReason(
                string.Create(CultureInfo.InvariantCulture, $"Measured fidelity is {Percent(similarity.Value)}, below the guaranteed {Percent(threshold)}"),
                "We rendered the generated page in a browser and compared it with your mock-up pixel by pixel. After automatic correction, the match was still below the guarantee. The differences found are listed below."));
        }

        if (hardGate > 0 || report.HardGate.Count > 0)
        {
            int count = Math.Max(hardGate, report.HardGate.Count);
            string kinds = string.Join(", ", report.HardGate.Where(h => h.Kind.Length > 0).Select(h => Humanize(h.Kind)).Distinct(StringComparer.Ordinal).Take(5));
            reasons.Add(new FidelityReason(
                count == 1 ? "A part of the mock-up is missing from the page" : $"{count} parts of the mock-up are missing from the page",
                $"Meaningful content of your mock-up{(kinds.Length > 0 ? $" ({kinds})" : string.Empty)} did not appear in the rendered page{Where(report.HardGate)}."));
        }

        bool pageExists = File.Exists(Path.Combine(outputDirectory, "index.html"));
        bool guaranteed = validated && similarity >= threshold && pageExists;
        if (guaranteed)
        {
            return new FidelityVerdict(true, similarity, [], ConversionFailed: false, preview);
        }

        if (!passed || reasons.Count > 0)
        {
            bool hardGateReported = hardGate > 0 || report.HardGate.Count > 0;
            foreach (IGrouping<string, Region> group in report.Differences
                .Where(x => !(hardGateReported && x.Category == "MissingRegion"))   // already explained by the hard-gate reason
                .GroupBy(x => x.Category, StringComparer.Ordinal).OrderByDescending(g => g.Count()))
            {
                reasons.Add(DifferenceReason(group.Key, group.ToList()));
            }

            if (Bool(data, "rasterFallbackExceeded") == true)
            {
                double share = Number(data, "rasterFallbackAreaRatio") ?? 0;
                reasons.Add(new FidelityReason("Much of the mock-up could not be recognised as HTML",
                    string.Create(CultureInfo.InvariantCulture,
                        $"About {share * 100:0}% of the image was not recognised as text, controls or layout and would have to be kept as pictures. Photographic, hand-drawn or heavily textured designs convert less faithfully than flat UI designs.")));
            }
        }

        if (!pageExists)
        {
            reasons.Add(new FidelityReason("The page could not be completed",
                "The conversion was measured, but the generated page is missing from the result, so there is nothing to deliver. You have not been charged."));
        }

        if (reasons.Count == 0)
        {
            reasons.Add(new FidelityReason("The result did not pass our final check",
                "The conversion completed, but it did not pass every check that our guarantee requires. You have not been charged."));
        }

        return new FidelityVerdict(false, similarity, reasons, ConversionFailed: false, preview);
    }

    /// <summary>A percentage with two decimals, rounded down so that 98.996% never shows as 99.00%.</summary>
    public static string Percent(double ratio)
    {
        double floored = Math.Floor(ratio * 10000) / 100;
        return floored.ToString("0.00", CultureInfo.InvariantCulture) + "%";
    }

    private static FidelityVerdict Failed(bool preview, FidelityReason reason) => new(false, null, [reason], ConversionFailed: true, preview);

    private static FidelityReason ErrorReason(int exitCode, JsonElement? envelope)
    {
        string? message = null;
        string? required = null;
        string? instead = null;
        if (envelope is JsonElement e && e.TryGetProperty("error", out JsonElement error) && error.ValueKind == JsonValueKind.Object)
        {
            message = Scrub(Text(error, "message"));
            required = Scrub(Text(error, "required"));
            instead = Scrub(Text(error, "instead"));
        }

        return exitCode switch
        {
            2 => new FidelityReason("Your image could not be read",
                Join("The image was refused by the converter.", message is null ? null : $"Details: {message}", required is null ? null : $"Required: {required}.", instead is null ? null : $"Suggestion: {instead}.")),
            3 => new FidelityReason("Part of your mock-up could not be accounted for",
                "Our converter stopped rather than produce a page with content silently missing. This is a limitation on our side; you have not been charged."),
            5 => new FidelityReason("Our converter is temporarily unavailable",
                "A component the converter needs (its browser or text-recognition data) is unavailable. This is a problem on our side; you have not been charged. Please try again later."),
            _ => new FidelityReason("The conversion failed unexpectedly",
                "Something went wrong inside the converter. This is a problem on our side, not with your mock-up. You have not been charged."),
        };
    }

    private static FidelityReason DifferenceReason(string category, IReadOnlyList<Region> regions)
    {
        int n = regions.Count;
        string areas = n == 1 ? "1 area" : $"{n} areas";
        string where = Where(regions);
        return category switch
        {
            "Color" => new FidelityReason($"Colours differ in {areas}",
                $"Colours of the generated page do not match the mock-up{where}. Gradients, photographs, textures, transparency and soft shadows are the usual causes, because CSS cannot always reproduce them pixel for pixel."),
            "Position" => new FidelityReason($"Elements are out of place in {areas}",
                $"Some elements render shifted from where they sit in the mock-up{where}. Free-form or overlapping layouts that do not follow a grid are the usual cause."),
            "Size" => new FidelityReason($"Element sizes differ in {areas}",
                $"Some elements render larger or smaller than in the mock-up{where}, often text that wraps differently or a control with an unusual size."),
            "Boundary" => new FidelityReason($"Borders or corners differ in {areas}",
                $"Border colours, widths or corner radii do not match the mock-up exactly{where}."),
            "Text" => new FidelityReason($"Text differs in {areas}",
                $"Text in the generated page does not match the mock-up{where}. Unusual fonts, very small or blurred text, handwriting and text over images are hard to read and reproduce exactly."),
            "MissingRegion" => new FidelityReason(n == 1 ? "Something in the mock-up is missing from the page" : $"{n} things in the mock-up are missing from the page",
                $"Parts of the mock-up have no counterpart in the rendered page{where}."),
            "UnexpectedRegion" => new FidelityReason(n == 1 ? "The page shows something the mock-up does not" : $"The page shows {n} things the mock-up does not",
                $"The rendered page contains content that is not in the mock-up{where}."),
            _ => new FidelityReason($"Differences found in {areas}", $"The generated page differs from the mock-up{where}."),
        };
    }

    private static string Where(IEnumerable<Region> regions)
    {
        List<Region> list = [.. regions.Take(4)];
        if (list.Count == 0)
        {
            return string.Empty;
        }

        string text = string.Join("; ", list.Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.Width} × {r.Height} px at ({r.X}, {r.Y})")));
        return $" (for example {text})";
    }

    private static string Humanize(string primitiveType)
    {
        if (primitiveType.Length == 0)
        {
            return "content";
        }

        System.Text.StringBuilder s = new();
        foreach (char c in primitiveType)
        {
            if (char.IsUpper(c) && s.Length > 0)
            {
                s.Append(' ');
            }

            s.Append(char.ToLowerInvariant(c));
        }

        return s.ToString();
    }

    private static JsonElement? ParseEnvelope(string stdout)
    {
        int start = stdout.IndexOf('{', StringComparison.Ordinal);
        int end = stdout.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            return null;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(stdout.AsMemory(start, end - start + 1));
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Report ReadReport(string outputDirectory)
    {
        string path = Path.Combine(outputDirectory, "artifacts", "validation-report.json");
        if (!File.Exists(path))
        {
            return new Report([], []);
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(path));
            JsonElement payload = doc.RootElement.TryGetProperty("payload", out JsonElement p) ? p : doc.RootElement;
            List<Region> differences = [];
            if (payload.TryGetProperty("unresolvedDifferences", out JsonElement diffs) && diffs.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement x in diffs.EnumerateArray())
                {
                    differences.Add(ToRegion(Text(x, "category") ?? "Other", x));
                }
            }

            List<Region> hardGate = [];
            if (payload.TryGetProperty("hardGateFailures", out JsonElement gates) && gates.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement x in gates.EnumerateArray())
                {
                    hardGate.Add(ToRegion(Text(x, "primitiveType") ?? string.Empty, x));
                }
            }

            return new Report(differences, hardGate);
        }
        catch (JsonException)
        {
            return new Report([], []);
        }
    }

    private static Region ToRegion(string label, JsonElement x)
    {
        JsonElement r = x.TryGetProperty("region", out JsonElement region) && region.ValueKind == JsonValueKind.Object ? region : default;
        return new Region(label, (int)(Number(r, "x") ?? 0), (int)(Number(r, "y") ?? 0), (int)(Number(r, "width") ?? 0), (int)(Number(r, "height") ?? 0));
    }

    private static double? Number(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static bool? Bool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

    private static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>Removes server file paths from a uxc message before a customer sees it.</summary>
    internal static string? Scrub(string? text) =>
        text is null ? null : AbsolutePath().Replace(text, "your file").Trim();

    [System.Text.RegularExpressions.GeneratedRegex(@"(?:[A-Za-z]:[\\/]|\\\\|/)(?:[^\s'""<>|]+[\\/])+[^\s'""<>|,;]*", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex AbsolutePath();

    private static string Join(params string?[] parts) => string.Join(" ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    private sealed record Region(string Category, int X, int Y, int Width, int Height)
    {
        public string Kind => Category;
    }

    private sealed record Report(IReadOnlyList<Region> Differences, IReadOnlyList<Region> HardGate);
}
