using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uxc.Core.Errors;
using Uxc.Grammar.Rules;
using Uxc.Vom;

namespace Uxc.Grammar.Features;

/// <summary>A feature's value in [0, 1] with a human-readable detail for explanations (FR-184).</summary>
public sealed record FeatureValue
{
    /// <summary>Creates a value, clamped to [0, 1].</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is NaN: an extractor defect, not a score.</exception>
    public FeatureValue(double value, string detail)
    {
        if (double.IsNaN(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "A feature value must be a number.");
        }

        ArgumentNullException.ThrowIfNull(detail);
        Value = Math.Clamp(value, 0, 1);
        Detail = detail;
    }

    /// <summary>The value in [0, 1].</summary>
    public double Value { get; }

    /// <summary>What was measured, for explanations.</summary>
    public string Detail { get; }
}

/// <summary>
/// What an extractor is given besides the element and context: the reference's <c>params</c>, and the rule's
/// <c>tolerances</c> and <c>resolution</c> (FR-114–FR-117).
/// </summary>
public sealed record FeatureParameters
{
    /// <summary>No parameters, no tolerances, default resolution.</summary>
    public static FeatureParameters Empty { get; } = new();

    /// <summary>The reference's <c>params</c>.</summary>
    public IReadOnlyDictionary<string, JsonElement> Params { get; init; } = new Dictionary<string, JsonElement>();

    /// <summary>The rule's named tolerances.</summary>
    public IReadOnlyDictionary<string, double> Tolerances { get; init; } = new Dictionary<string, double>();

    /// <summary>What relative measurements are relative to.</summary>
    public RelativeTo RelativeTo { get; init; } = RelativeTo.FontXHeight;

    /// <summary>Whether absolute-pixel measurements may contribute (secondary evidence only, FR-117).</summary>
    public bool AllowAbsolutePx { get; init; } = true;

    /// <summary>Parameters for <paramref name="feature"/> as used in <paramref name="rule"/>.</summary>
    public static FeatureParameters For(FeatureRef feature, GrammarRule rule)
    {
        ArgumentNullException.ThrowIfNull(feature);
        ArgumentNullException.ThrowIfNull(rule);
        return new FeatureParameters
        {
            Params = feature.Params ?? new Dictionary<string, JsonElement>(),
            Tolerances = rule.Tolerances,
            RelativeTo = rule.Resolution.RelativeTo,
            AllowAbsolutePx = rule.Resolution.AllowAbsolutePx,
        };
    }

    /// <summary>Parameters from <c>params</c> alone.</summary>
    public static FeatureParameters From(IReadOnlyDictionary<string, JsonElement> parameters) => new() { Params = parameters };

    /// <summary>A numeric parameter, or <paramref name="fallback"/>.</summary>
    public double GetDouble(string name, double fallback) =>
        Params.TryGetValue(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;

    /// <summary>A string parameter, or <paramref name="fallback"/>.</summary>
    public string GetString(string name, string fallback) =>
        Params.TryGetValue(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : fallback;

    /// <summary>A boolean parameter, or <paramref name="fallback"/>.</summary>
    public bool GetBool(string name, bool fallback) =>
        Params.TryGetValue(name, out JsonElement v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;

    /// <summary>A rule tolerance, or <paramref name="fallback"/>.</summary>
    public double Tolerance(string name, double fallback) => Tolerances.TryGetValue(name, out double v) ? v : fallback;
}

/// <summary>
/// A named, deterministic measurement of one VOM element in context, used by grammar rules as evidence,
/// counter-evidence, predicates and state conditions (research R-007; FR-191). Adding an extractor touches no rule.
/// </summary>
public interface IFeatureExtractor
{
    /// <summary>The registry name (matches <c>^[a-zA-Z][a-zA-Z0-9]*$</c>), referenced by rules.</summary>
    string Name { get; }

    /// <summary>Measures <paramref name="element"/>; the value is in [0, 1].</summary>
    FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters);

    /// <summary>
    /// True for a measurement in absolute pixels (tasks.md T180; FR-115–FR-117): secondary evidence only, never the basis
    /// of a recognition. <see cref="Rules.RuleValidator"/> warns when a rule requires such a feature or weighs it above
    /// <see cref="Rules.RuleValidator.MaxSecondaryWeight"/>. False for relative measurements (the default).
    /// </summary>
    bool SecondaryOnly => false;
}

/// <summary>An unknown feature name at evaluation time (exit 4: the rule set references something not registered).</summary>
public sealed class UnknownFeatureException(string name, IEnumerable<string> known)
    : UxcRefusal(ExitCode.InvalidRequest, $"unknown feature '{name}'",
        "a feature registered in the feature-extractor registry (" + string.Join(", ", known.Take(12)) + (known.Count() > 12 ? ", …" : string.Empty) + ")",
        "correct the feature name in the rule, or register an extractor with that name");

/// <summary>The feature-extractor registry: names to extractors, in ordinal name order.</summary>
public sealed partial class FeatureRegistry
{
    private readonly SortedDictionary<string, IFeatureExtractor> _extractors = new(StringComparer.Ordinal);

    /// <summary>The registered names, sorted ordinally (the set <c>RuleValidator</c> accepts).</summary>
    public IReadOnlyList<string> Names => [.. _extractors.Keys];

    /// <summary>Registers <paramref name="extractor"/>.</summary>
    /// <exception cref="ArgumentException">The name is malformed or already registered.</exception>
    public FeatureRegistry Register(IFeatureExtractor extractor)
    {
        ArgumentNullException.ThrowIfNull(extractor);
        if (!NamePattern().IsMatch(extractor.Name))
        {
            throw new ArgumentException($"Feature name '{extractor.Name}' must match ^[a-zA-Z][a-zA-Z0-9]*$.", nameof(extractor));
        }

        if (!_extractors.TryAdd(extractor.Name, extractor))
        {
            throw new ArgumentException($"A feature named '{extractor.Name}' is already registered.", nameof(extractor));
        }

        return this;
    }

    /// <summary>The names of the registered secondary-only (absolute-pixel) features, sorted ordinally (T180).</summary>
    public IReadOnlyList<string> SecondaryOnly => [.. _extractors.Where(e => e.Value.SecondaryOnly).Select(e => e.Key)];

    /// <summary>The extractor named <paramref name="name"/>, if registered.</summary>
    public bool TryGet(string name, out IFeatureExtractor extractor) => _extractors.TryGetValue(name, out extractor!);

    /// <summary>Evaluates feature <paramref name="name"/> on <paramref name="element"/>.</summary>
    /// <exception cref="UnknownFeatureException">No extractor has that name.</exception>
    public FeatureValue Evaluate(string name, VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(parameters);
        if (!_extractors.TryGetValue(name, out IFeatureExtractor? extractor))
        {
            throw new UnknownFeatureException(name, _extractors.Keys);
        }

        return extractor.Evaluate(element, context, parameters);
    }

    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9]*$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{_extractors.Count} features");
}
