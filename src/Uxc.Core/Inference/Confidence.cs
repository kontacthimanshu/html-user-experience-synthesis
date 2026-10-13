using System.Globalization;
using System.Text.RegularExpressions;

namespace Uxc.Core.Inference;

/// <summary>
/// Confidence states for an inferred classification (FR-048; data-model §7). Only
/// <see cref="Confirmed"/> semantics are emitted as specialised HTML by default (FR-049).
/// </summary>
public enum ConfidenceState
{
    /// <summary>No rule reached its probable threshold: preserved as an unknown or generic region.</summary>
    Unknown,

    /// <summary>The top two candidates are within the ambiguity margin: generic output, both candidates kept.</summary>
    Ambiguous,

    /// <summary>At or above the probable threshold: generic output with a semantic hint.</summary>
    Probable,

    /// <summary>At or above the confirmed threshold, or set by a manual override: specialised output.</summary>
    Confirmed,
}

/// <summary>Where a confidence came from.</summary>
public enum ConfidenceSource
{
    /// <summary>Computed by the grammar engine from evidence.</summary>
    Inferred,

    /// <summary>Set by a reviewer's manual override (FR-194–FR-199).</summary>
    Override,
}

/// <summary>
/// Per-rule thresholds that map a score to a state (grammar-rule.schema.json <c>thresholds</c>).
/// Enforces <c>0 &lt; probable &lt; confirmed ≤ 1</c> and an ambiguity margin in [0, 0.5].
/// </summary>
public sealed record ConfidenceThresholds
{
    /// <summary>Creates thresholds; the default ambiguity margin (0.05) matches contracts/run-artifacts.md §6.</summary>
    public ConfidenceThresholds(double Probable, double Confirmed, double AmbiguityMargin = 0.05)
    {
        if (!double.IsFinite(Probable) || Probable <= 0 || Probable >= 1)
        {
            throw new ArgumentOutOfRangeException(nameof(Probable), Probable, "probable must be in (0, 1).");
        }

        if (!double.IsFinite(Confirmed) || Confirmed <= Probable || Confirmed > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(Confirmed), Confirmed, $"confirmed must be in (probable = {Probable.ToString(CultureInfo.InvariantCulture)}, 1].");
        }

        if (!double.IsFinite(AmbiguityMargin) || AmbiguityMargin < 0 || AmbiguityMargin > 0.5)
        {
            throw new ArgumentOutOfRangeException(nameof(AmbiguityMargin), AmbiguityMargin, "ambiguityMargin must be in [0, 0.5].");
        }

        this.Probable = Probable;
        this.Confirmed = Confirmed;
        this.AmbiguityMargin = AmbiguityMargin;
    }

    /// <summary>Score at or above which a candidate is <see cref="ConfidenceState.Probable"/>.</summary>
    public double Probable { get; }

    /// <summary>Score at or above which a candidate is <see cref="ConfidenceState.Confirmed"/>.</summary>
    public double Confirmed { get; }

    /// <summary>Score gap within which the top two candidates are <see cref="ConfidenceState.Ambiguous"/>.</summary>
    public double AmbiguityMargin { get; }
}

/// <summary>
/// A confidence score in [0, 1] with its state and source (data-model §1).
/// </summary>
/// <remarks>
/// <see cref="Classify"/> maps one candidate's score to Confirmed, Probable or Unknown. Ambiguity
/// depends on the competing candidates, which only the scorer sees (tasks.md T043), so the scorer
/// marks it with <see cref="AsAmbiguous"/>.
/// </remarks>
public readonly record struct Confidence
{
    /// <summary>Creates a confidence; <paramref name="score"/> must be finite and in [0, 1].</summary>
    [System.Text.Json.Serialization.JsonConstructor]
    public Confidence(double score, ConfidenceState state, ConfidenceSource source = ConfidenceSource.Inferred)
    {
        if (!double.IsFinite(score) || score < 0 || score > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(score), score, "A confidence score must be a finite value in [0, 1].");
        }

        Score = score;
        State = state;
        Source = source;
    }

    /// <summary>The score in [0, 1].</summary>
    public double Score { get; }

    /// <summary>The state derived from the score, thresholds and competitors.</summary>
    public ConfidenceState State { get; }

    /// <summary>Whether the engine inferred this or a reviewer overrode it.</summary>
    public ConfidenceSource Source { get; }

    /// <summary>
    /// Maps a single candidate's score to a state (data-model §7): at or above <c>confirmed</c> is
    /// Confirmed, at or above <c>probable</c> is Probable, anything lower is Unknown.
    /// </summary>
    public static Confidence Classify(double score, ConfidenceThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(thresholds);
        ConfidenceState state =
            score >= thresholds.Confirmed ? ConfidenceState.Confirmed
            : score >= thresholds.Probable ? ConfidenceState.Probable
            : ConfidenceState.Unknown;
        return new Confidence(score, state);
    }

    /// <summary>A reviewer override: Confirmed with score 1 and <see cref="ConfidenceSource.Override"/>.</summary>
    public static Confidence FromOverride() => new(1.0, ConfidenceState.Confirmed, ConfidenceSource.Override);

    /// <summary>The same score marked Ambiguous; used by the scorer when the top two candidates are within the margin.</summary>
    public Confidence AsAmbiguous() => new(Score, ConfidenceState.Ambiguous, Source);

    /// <inheritdoc />
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Score:0.####} ({State}{(Source == ConfidenceSource.Override ? ", override" : string.Empty)})");
}

/// <summary>
/// One piece of evidence or counter-evidence behind a classification, as shown by <c>uxc explain</c>
/// (FR-047, FR-181; data-model §1).
/// </summary>
/// <remarks>
/// <see cref="Contribution"/> is <c>value × weight</c>, negated for counter-evidence. Feature names follow
/// grammar-rule.schema.json (<c>^[a-zA-Z][a-zA-Z0-9]*$</c>); value and weight are in [0, 1].
/// </remarks>
public sealed partial record EvidenceItem
{
    /// <summary>Creates an item; prefer <see cref="Evidence"/> and <see cref="CounterEvidence"/>. Public for deserialisation.</summary>
    [System.Text.Json.Serialization.JsonConstructor]
    public EvidenceItem(string feature, double value, double weight, string detail, bool isCounterEvidence)
    {
        ArgumentNullException.ThrowIfNull(feature);
        ArgumentNullException.ThrowIfNull(detail);
        if (!FeatureName().IsMatch(feature))
        {
            throw new ArgumentException($"'{feature}' is not a feature name. Expected letters and digits starting with a letter, for example 'labelAbove'.", nameof(feature));
        }

        if (!double.IsFinite(value) || value < 0 || value > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "An evidence value must be a finite value in [0, 1].");
        }

        if (!double.IsFinite(weight) || weight < 0 || weight > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(weight), weight, "An evidence weight must be a finite value in [0, 1].");
        }

        Feature = feature;
        Value = value;
        Weight = weight;
        Detail = detail;
        IsCounterEvidence = isCounterEvidence;
    }

    /// <summary>The feature-extractor name, for example <c>labelAbove</c>.</summary>
    public string Feature { get; }

    /// <summary>The extractor's output in [0, 1].</summary>
    public double Value { get; }

    /// <summary>The rule's weight for this feature, in [0, 1].</summary>
    public double Weight { get; }

    /// <summary>Human-readable explanation of what was measured.</summary>
    public string Detail { get; }

    /// <summary>True for counter-evidence, whose contribution is subtracted.</summary>
    public bool IsCounterEvidence { get; }

    /// <summary><c>value × weight</c>, negative for counter-evidence (derived, so not serialised).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double Contribution => IsCounterEvidence ? -(Value * Weight) : Value * Weight;

    /// <summary>Creates supporting evidence.</summary>
    public static EvidenceItem Evidence(string feature, double value, double weight, string detail) =>
        new(feature, value, weight, detail, isCounterEvidence: false);

    /// <summary>Creates counter-evidence.</summary>
    public static EvidenceItem CounterEvidence(string feature, double value, double weight, string detail) =>
        new(feature, value, weight, detail, isCounterEvidence: true);

    [GeneratedRegex("^[a-zA-Z][a-zA-Z0-9]*$", RegexOptions.CultureInvariant)]
    private static partial Regex FeatureName();
}
