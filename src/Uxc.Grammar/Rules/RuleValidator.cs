using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uxc.Core.Errors;

namespace Uxc.Grammar.Rules;

/// <summary>One validation error: the file, the rule and the field (a JSON path relative to the rule), and the problem.</summary>
public sealed record RuleError(string File, string RuleId, string Field, string Problem)
{
    /// <inheritdoc />
    public override string ToString() => $"{File}: rule '{RuleId}', {Field}: {Problem}";
}

/// <summary>A rule set that failed validation (exit 4). <see cref="Errors"/> lists every error.</summary>
public sealed class RuleValidationException : UxcRefusal
{
    /// <summary>Creates the refusal for <paramref name="errors"/>.</summary>
    public RuleValidationException(IReadOnlyList<RuleError> errors)
        : base(ExitCode.InvalidRequest, Describe(errors),
            "rules satisfying rules/grammar-rule.schema.json, 0 < probable < confirmed ≤ 1, weights in [0, 1], registered feature names and unique ids",
            "correct the listed fields; 'uxc rules validate <dir>' lists every error")
    {
        Errors = errors;
    }

    /// <summary>Every validation error, in file order.</summary>
    public IReadOnlyList<RuleError> Errors { get; }

    private static string Describe(IReadOnlyList<RuleError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        string shown = string.Join("; ", errors.Take(5));
        return errors.Count > 5 ? $"{errors.Count} rule errors: {shown}; … and {errors.Count - 5} more" : $"{errors.Count} rule error(s): {shown}";
    }
}

/// <summary>
/// Checks a loaded rule set against the schema's constraints and the rules the schema cannot express (tasks.md T040).
/// </summary>
/// <remarks>
/// <para>
/// Per rule:
/// <list type="bullet">
/// <item><c>id</c> matches <c>^[a-z][a-z0-9-]*$</c> and the file name is <c>&lt;id&gt;.rule.json</c>;
/// <c>version</c> is <c>major.minor.patch</c>; <c>target</c> is not blank.</item>
/// <item><c>appliesTo</c> is non-empty with unique entries; <c>evidence</c> has at least one item.</item>
/// <item>Every feature reference names a registered extractor, matching <c>^[a-zA-Z][a-zA-Z0-9]*$</c>; weights and
/// <c>min</c> lie in [0, 1].</item>
/// <item>The evidence weights sum to at most 1 (data-model §7), so a score can only reach 1 with every feature at 1;
/// a sum other than 1 is a warning (<see cref="Warnings"/>), since it caps the attainable score.</item>
/// <item><c>0 &lt; probable &lt; confirmed ≤ 1</c>; <c>ambiguityMargin</c> in [0, 0.5].</item>
/// <item>Tolerances are finite and ≥ 0; state names are not blank and values are a string, boolean or number.</item>
/// <item><c>propagation</c>: <c>minSimilarity</c> and <c>maxCounterEvidence</c> in [0, 1], <c>bonus</c> in [0, 0.3].</item>
/// </list>
/// Across the set, two files in one directory may not share an id. The same id in a later directory is an
/// override, which the loader reports as a warning.
/// </para>
/// </remarks>
public sealed partial class RuleValidator
{
    /// <summary>The largest weight a secondary-only (absolute-pixel) feature may carry without a warning (FR-117).</summary>
    public const double MaxSecondaryWeight = 0.15;

    private readonly IReadOnlySet<string> _features;
    private readonly IReadOnlySet<string> _secondaryOnly;

    /// <summary>
    /// Creates a validator that accepts the feature names in <paramref name="knownFeatures"/> (the registry), and warns about
    /// the misuse of those in <paramref name="secondaryOnly"/> (the absolute-pixel features, T180).
    /// </summary>
    public RuleValidator(IEnumerable<string> knownFeatures, IEnumerable<string>? secondaryOnly = null)
    {
        ArgumentNullException.ThrowIfNull(knownFeatures);
        _features = new HashSet<string>(knownFeatures, StringComparer.Ordinal);
        _secondaryOnly = new HashSet<string>(secondaryOnly ?? [], StringComparer.Ordinal);
    }

    /// <summary>A validator over <paramref name="registry"/>: its names, and its secondary-only features.</summary>
    public static RuleValidator For(Features.FeatureRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        return new RuleValidator(registry.Names, registry.SecondaryOnly);
    }

    /// <summary>Every error in <paramref name="set"/>, in load order (empty when valid).</summary>
    public IReadOnlyList<RuleError> Validate(RuleSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        List<RuleError> errors = [];
        Dictionary<(int Directory, string Id), LoadedRule> seen = [];
        foreach (LoadedRule loaded in set.Loaded)
        {
            if (seen.TryGetValue((loaded.DirectoryIndex, loaded.Rule.Id), out LoadedRule? first))
            {
                errors.Add(new RuleError(loaded.Path, loaded.Rule.Id, "id",
                    $"duplicate id: already defined in '{first.Path}' in the same rule directory"));
            }
            else
            {
                seen[(loaded.DirectoryIndex, loaded.Rule.Id)] = loaded;
            }

            errors.AddRange(Check(loaded));
        }

        return errors;
    }

    /// <summary>Throws <see cref="RuleValidationException"/> (exit 4) unless <paramref name="set"/> is valid.</summary>
    public void ValidateOrThrow(RuleSet set)
    {
        IReadOnlyList<RuleError> errors = Validate(set);
        if (errors.Count > 0)
        {
            throw new RuleValidationException(errors);
        }
    }

    /// <summary>
    /// Non-fatal findings for the effective rules of <paramref name="set"/>: evidence weights that do not sum to 1, and a
    /// secondary-only (absolute-pixel) feature used in <c>requires</c> or weighing more than <see cref="MaxSecondaryWeight"/>
    /// (FR-115–FR-117: fixed pixel sizes may only be secondary evidence). The fallback rule (target
    /// <see cref="Scoring.CandidateScorer.FallbackTarget"/>) has zero weights by design and is skipped.
    /// </summary>
    public IReadOnlyList<RuleWarning> Warnings(RuleSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        List<RuleWarning> warnings = [];
        foreach (LoadedRule loaded in set.Rules.Where(r => r.Rule.Target != Scoring.CandidateScorer.FallbackTarget))
        {
            double sum = EvidenceWeight(loaded.Rule);
            if (Math.Abs(sum - 1) > WeightEpsilon && sum <= 1 + WeightEpsilon)
            {
                warnings.Add(new RuleWarning(loaded.Rule.Id,
                    $"{loaded.Path}: evidence weights sum to {sum.ToString("0.####", CultureInfo.InvariantCulture)}, not 1, so the score cannot exceed that"));
            }

            for (int i = 0; i < loaded.Rule.Requires.Count; i++)
            {
                if (_secondaryOnly.Contains(loaded.Rule.Requires[i].Feature))
                {
                    warnings.Add(new RuleWarning(loaded.Rule.Id,
                        $"{loaded.Path}: requires[{i}] '{loaded.Rule.Requires[i].Feature}' is an absolute-pixel feature: it may be secondary evidence only, never required (FR-115, FR-117)"));
                }
            }

            for (int i = 0; i < loaded.Rule.Evidence.Count; i++)
            {
                WeightedFeature e = loaded.Rule.Evidence[i];
                if (_secondaryOnly.Contains(e.Feature) && e.Weight > MaxSecondaryWeight + WeightEpsilon)
                {
                    warnings.Add(new RuleWarning(loaded.Rule.Id, string.Create(CultureInfo.InvariantCulture,
                        $"{loaded.Path}: evidence[{i}] '{e.Feature}' is an absolute-pixel feature weighing {e.Weight}: secondary evidence may weigh at most {MaxSecondaryWeight} (FR-117)")));
                }
            }
        }

        return warnings;
    }

    // Weights are decimal fractions summed in binary floating point.
    private const double WeightEpsilon = 1e-9;

    private static double EvidenceWeight(GrammarRule rule) => rule.Evidence.Sum(e => e.Weight);

    private IEnumerable<RuleError> Check(LoadedRule loaded)
    {
        GrammarRule r = loaded.Rule;
        List<RuleError> errors = [];
        void Error(string field, string problem) => errors.Add(new RuleError(loaded.Path, r.Id, field, problem));
        static string N(double v) => v.ToString(CultureInfo.InvariantCulture);

        if (!IdPattern().IsMatch(r.Id))
        {
            Error("id", $"'{r.Id}' must match ^[a-z][a-z0-9-]*$ (lower-case letters, digits and hyphens, starting with a letter)");
        }
        else if (!string.Equals(Path.GetFileName(loaded.Path), r.Id + RuleLoader.Suffix, StringComparison.Ordinal))
        {
            Error("id", $"the file '{Path.GetFileName(loaded.Path)}' must be named '{r.Id}{RuleLoader.Suffix}'");
        }

        if (!VersionPattern().IsMatch(r.Version))
        {
            Error("version", $"'{r.Version}' must be a semantic version major.minor.patch");
        }

        if (string.IsNullOrWhiteSpace(r.Target))
        {
            Error("target", "must not be blank");
        }

        if (r.AppliesTo.Count == 0 || r.AppliesTo.Distinct().Count() != r.AppliesTo.Count)
        {
            Error("appliesTo", "must list at least one element type, without repeats");
        }

        void Feature(FeatureRef f, string field)
        {
            if (!FeaturePattern().IsMatch(f.Feature))
            {
                Error(field + ".feature", $"'{f.Feature}' must match ^[a-zA-Z][a-zA-Z0-9]*$");
            }
            else if (!_features.Contains(f.Feature))
            {
                Error(field + ".feature", $"unknown feature '{f.Feature}': not in the feature-extractor registry");
            }

            if (f.Min is double min && !(min is >= 0 and <= 1))
            {
                Error(field + ".min", $"{N(min)} must be in [0, 1]");
            }
        }

        for (int i = 0; i < r.Requires.Count; i++)
        {
            Feature(r.Requires[i], $"requires[{i}]");
        }

        void Weighted(IReadOnlyList<WeightedFeature> list, string name)
        {
            for (int i = 0; i < list.Count; i++)
            {
                Feature(list[i], $"{name}[{i}]");
                if (!(list[i].Weight is >= 0 and <= 1))
                {
                    Error($"{name}[{i}].weight", $"{N(list[i].Weight)} must be in [0, 1]");
                }
            }
        }

        if (r.Evidence.Count == 0)
        {
            Error("evidence", "must contain at least one weighted feature");
        }

        Weighted(r.Evidence, "evidence");
        Weighted(r.CounterEvidence, "counterEvidence");
        if (r.Evidence.All(e => e.Weight is >= 0 and <= 1) && EvidenceWeight(r) > 1 + WeightEpsilon)   // no cascade from a bad weight
        {
            Error("evidence", $"the weights sum to {N(Math.Round(EvidenceWeight(r), 6))}; they must sum to at most 1");
        }

        RuleThresholds t = r.Thresholds;
        bool probableOk = t.Probable is > 0 and <= 1, confirmedOk = t.Confirmed is > 0 and <= 1;
        if (!probableOk)
        {
            Error("thresholds.probable", $"{N(t.Probable)} must be in (0, 1]");
        }

        if (!confirmedOk)
        {
            Error("thresholds.confirmed", $"{N(t.Confirmed)} must be in (0, 1]");
        }

        if (probableOk && confirmedOk && !(t.Probable < t.Confirmed))
        {
            Error("thresholds", $"probable ({N(t.Probable)}) must be less than confirmed ({N(t.Confirmed)})");
        }

        if (!(t.AmbiguityMargin is >= 0 and <= 0.5))
        {
            Error("thresholds.ambiguityMargin", $"{N(t.AmbiguityMargin)} must be in [0, 0.5]");
        }

        foreach ((string name, double value) in r.Tolerances.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (!(value >= 0) || !double.IsFinite(value))
            {
                Error($"tolerances.{name}", $"{N(value)} must be a finite number ≥ 0");
            }
        }

        for (int i = 0; i < r.States.Count; i++)
        {
            StateRule s = r.States[i];
            if (string.IsNullOrWhiteSpace(s.State))
            {
                Error($"states[{i}].state", "must not be blank");
            }

            Feature(s.When, $"states[{i}].when");
            if (s.Value is JsonElement v && v.ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False))
            {
                Error($"states[{i}].value", $"must be a string, boolean or number, not {v.ValueKind.ToString().ToLowerInvariant()}");
            }
        }

        RulePropagation p = r.Propagation;
        if (!(p.MinSimilarity is >= 0 and <= 1))
        {
            Error("propagation.minSimilarity", $"{N(p.MinSimilarity)} must be in [0, 1]");
        }

        if (!(p.Bonus is >= 0 and <= 0.3))
        {
            Error("propagation.bonus", $"{N(p.Bonus)} must be in [0, 0.3]");
        }

        if (!(p.MaxCounterEvidence is >= 0 and <= 1))
        {
            Error("propagation.maxCounterEvidence", $"{N(p.MaxCounterEvidence)} must be in [0, 1]");
        }

        return errors;
    }

    [GeneratedRegex("^[a-z][a-z0-9-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^\d+\.\d+\.\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();

    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9]*$", RegexOptions.CultureInvariant)]
    private static partial Regex FeaturePattern();
}
