using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Uxc.Core.Errors;

namespace Uxc.Core.Configuration;

/// <summary>
/// A configuration file was refused: an unknown key, a malformed document or an out-of-range value.
/// The CLI maps this to exit code 4 (contracts/cli.md §8; contracts/run-artifacts.md §6).
/// </summary>
/// <remarks>
/// A <see cref="UxcRefusal"/> with exit code <see cref="ExitCode.InvalidRequest"/>: it names what was
/// found (including the key path), what was required and a way forward.
/// </remarks>
public sealed class ConfigurationRefusedException : UxcRefusal
{
    /// <summary>Creates a refusal for configuration <paramref name="source"/>.</summary>
    public ConfigurationRefusedException(string source, string found, string required, string instead, Exception? inner = null)
        : base(ExitCode.InvalidRequest, found, required, instead, $"Configuration '{source}' refused.", inner)
    {
        Source = source;
    }

    /// <summary>The file path or label of the refused configuration.</summary>
    public new string Source { get; }
}

/// <summary>
/// Loads <see cref="UxcConfig"/> from JSON (contracts/run-artifacts.md §6). Comments and trailing
/// commas are allowed; unknown keys at any depth, wrong-case keys, wrong value types and out-of-range
/// values are refused with a <see cref="ConfigurationRefusedException"/> naming the key path.
/// </summary>
public static class UxcConfigLoader
{
    private static readonly string[] StackBelowValues = ["sm", "md", "lg", "xl", "xxl"];
    private static readonly string[] OcrEngines = ["tesseract", "none"];

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict,
    };

    /// <summary>Loads and validates the configuration file at <paramref name="path"/>.</summary>
    public static UxcConfig Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ConfigurationRefusedException(path, "the file could not be read: " + e.Message,
                "a readable JSON configuration file", "check the --config path, or omit --config to use the built-in defaults", e);
        }

        return Parse(text, path);
    }

    /// <summary>Parses and validates configuration JSON; <paramref name="source"/> names it in errors.</summary>
    public static UxcConfig Parse(string json, string source)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(source);

        UxcConfig? config;
        try
        {
            config = JsonSerializer.Deserialize<UxcConfig>(json, Options);
        }
        catch (JsonException e)
        {
            string at = string.IsNullOrEmpty(e.Path) ? string.Empty : $" at {e.Path}";
            throw new ConfigurationRefusedException(source, $"invalid configuration JSON{at}: {e.Message.TrimEnd('.')}",
                $"a JSON object using only the keys of {UxcConfig.SchemaId} (contracts/run-artifacts.md §6), with values of the documented types",
                "remove or correct the reported key; keys are case-sensitive camelCase", e);
        }

        if (config is null)
        {
            throw new ConfigurationRefusedException(source, "the document is 'null'", "a JSON object", "use '{}' for all defaults");
        }

        Validate(config, source);
        return config;
    }

    private static void Validate(UxcConfig c, string source)
    {
        void Refuse(string path, object? value, string required) =>
            throw new ConfigurationRefusedException(source, $"{path} = {Format(value)}", required,
                "correct the value, or remove the key to use its default");

        if (c.Schema != UxcConfig.SchemaId)
        {
            Refuse("schema", c.Schema, $"'{UxcConfig.SchemaId}'");
        }

        Require(c.Segmentation, "segmentation", source);
        Require(c.Grammar, "grammar", source);
        Require(c.LatentBoundaries, "latentBoundaries", source);
        Require(c.Responsive, "responsive", source);
        Require(c.Validation, "validation", source);
        Require(c.Correction, "correction", source);
        Require(c.Fonts, "fonts", source);
        Require(c.Ocr, "ocr", source);
        Require(c.Output, "output", source);
        Require(c.Limits, "limits", source);
        Require(c.Responsive.Breakpoints, "responsive.breakpoints", source);
        Require(c.Validation.Weights, "validation.weights", source);
        Require(c.Fonts.Fallbacks, "fonts.fallbacks", source);
        Require(c.Fonts.SystemFaces, "fonts.systemFaces", source);

        if (!(c.Segmentation.DeltaE00Tolerance >= 0))
        {
            Refuse("segmentation.deltaE00Tolerance", c.Segmentation.DeltaE00Tolerance, "a number ≥ 0");
        }

        if (c.Segmentation.MinRegionArea < 1)
        {
            Refuse("segmentation.minRegionArea", c.Segmentation.MinRegionArea, "an integer ≥ 1");
        }

        if (!(c.Segmentation.MeaningfulContrastDeltaE >= 0))
        {
            Refuse("segmentation.meaningfulContrastDeltaE", c.Segmentation.MeaningfulContrastDeltaE, "a number ≥ 0");
        }

        if (!(c.Grammar.AmbiguityMargin is >= 0 and <= 0.5))
        {
            Refuse("grammar.ambiguityMargin", c.Grammar.AmbiguityMargin, "a number in [0, 0.5]");
        }

        if (!StackBelowValues.Contains(c.Responsive.StackBelow, StringComparer.Ordinal))
        {
            Refuse("responsive.stackBelow", c.Responsive.StackBelow, "one of sm, md, lg, xl, xxl");
        }

        Breakpoints b = c.Responsive.Breakpoints;
        if (!(b.Sm > 0 && b.Sm < b.Md && b.Md < b.Lg && b.Lg < b.Xl && b.Xl < b.Xxl))
        {
            Refuse("responsive.breakpoints", $"sm {b.Sm}, md {b.Md}, lg {b.Lg}, xl {b.Xl}, xxl {b.Xxl}",
                "positive widths with sm < md < lg < xl < xxl");
        }

        if (!(c.Validation.Threshold is > 0 and <= 1))
        {
            Refuse("validation.threshold", c.Validation.Threshold, "a number in (0, 1]");
        }

        if (!(c.Validation.AaFloorDeltaE >= 0))
        {
            Refuse("validation.aaFloorDeltaE", c.Validation.AaFloorDeltaE, "a number ≥ 0");
        }

        if (!(c.Validation.TextEffectMaxError is > 0 and <= 1))
        {
            Refuse("validation.textEffectMaxError", c.Validation.TextEffectMaxError, "a number in (0, 1]");
        }

        foreach ((string name, double value) in c.Validation.Weights.All)
        {
            if (!(value >= 0) || !double.IsFinite(value))
            {
                Refuse($"validation.weights.{name}", value, "a finite number ≥ 0");
            }
        }

        if (c.Validation.Weights.All.Sum(w => w.Value) <= 0)
        {
            Refuse("validation.weights", "all zero", "at least one positive weight");
        }

        if (c.Correction.MaxIterations < 0)
        {
            Refuse("correction.maxIterations", c.Correction.MaxIterations, "an integer ≥ 0 (0 disables correction)");
        }

        if (!(c.Correction.MinImprovement >= 0))
        {
            Refuse("correction.minImprovement", c.Correction.MinImprovement, "a number ≥ 0");
        }

        if (c.Fonts.Fallbacks.Count == 0 || c.Fonts.Fallbacks.Any(string.IsNullOrWhiteSpace))
        {
            Refuse("fonts.fallbacks", string.Join(", ", c.Fonts.Fallbacks), "a non-empty list of font family names");
        }

        if (c.Fonts.SystemFaces.FirstOrDefault(f => string.IsNullOrWhiteSpace(f) || !f.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is ' ' or '-')) is string bad)
        {
            Refuse("fonts.systemFaces", bad, "font family names of letters, digits, spaces and hyphens (written unquoted in CSS)");
        }

        if (!OcrEngines.Contains(c.Ocr.Engine, StringComparer.Ordinal))
        {
            Refuse("ocr.engine", c.Ocr.Engine, "'tesseract' or 'none'");
        }

        if (!(c.Ocr.LineAcceptance is > 0 and <= 1))
        {
            Refuse("ocr.lineAcceptance", c.Ocr.LineAcceptance, "a number in (0, 1]");
        }

        if (string.IsNullOrWhiteSpace(c.Ocr.Traineddata))
        {
            Refuse("ocr.traineddata", c.Ocr.Traineddata, "a non-empty path");
        }

        if (!(c.Output.RasterFallbackWarnRatio is >= 0 and <= 1))
        {
            Refuse("output.rasterFallbackWarnRatio", c.Output.RasterFallbackWarnRatio, "a number in [0, 1]");
        }

        if (c.Limits.MaxDimension < 1)
        {
            Refuse("limits.maxDimension", c.Limits.MaxDimension, "an integer ≥ 1");
        }
    }

    private static void Require(object? section, string path, string source)
    {
        if (section is null)
        {
            throw new ConfigurationRefusedException(source, $"{path} = null", "an object (or omit the key to use the defaults)",
                "remove the key or give it a value");
        }
    }

    private static string Format(object? value) => value switch
    {
        null => "null",
        string s => $"'{s}'",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };
}
