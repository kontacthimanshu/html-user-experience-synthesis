using System.Text.Json;
using System.Text.Json.Serialization;

namespace Uxc.Grammar.Rules;

/// <summary>What a rule recognises (<c>kind</c>).</summary>
public enum RuleKind
{
    /// <summary>Interactive controls and form inputs.</summary>
    [JsonStringEnumMemberName("control")]
    Control,

    /// <summary>Structural regions.</summary>
    [JsonStringEnumMemberName("container")]
    Container,

    /// <summary>Text roles and styled non-interactive text.</summary>
    [JsonStringEnumMemberName("text")]
    Text,

    /// <summary>Image-like regions.</summary>
    [JsonStringEnumMemberName("media")]
    Media,
}

/// <summary>The element types a rule inspects (<c>appliesTo</c>): the primitive types, plus inferred latent elements.</summary>
public enum RuleTarget
{
    /// <summary>A rectangle.</summary>
    Rectangle,

    /// <summary>A rounded rectangle.</summary>
    RoundedRectangle,

    /// <summary>A circle.</summary>
    Circle,

    /// <summary>An ellipse.</summary>
    Ellipse,

    /// <summary>A line.</summary>
    Line,

    /// <summary>A polygon.</summary>
    Polygon,

    /// <summary>A text region.</summary>
    TextRegion,

    /// <summary>An icon region.</summary>
    IconRegion,

    /// <summary>An image region.</summary>
    ImageRegion,

    /// <summary>A gradient region.</summary>
    GradientRegion,

    /// <summary>A composite region.</summary>
    CompositeRegion,

    /// <summary>An unknown region.</summary>
    UnknownRegion,

    /// <summary>An inferred (latent) element (research R-006).</summary>
    Latent,
}

/// <summary>What relative measurements are relative to (<c>resolution.relativeTo</c>; FR-114).</summary>
public enum RelativeTo
{
    /// <summary>The local text x-height.</summary>
    [JsonStringEnumMemberName("fontXHeight")]
    FontXHeight,

    /// <summary>The median size of siblings.</summary>
    [JsonStringEnumMemberName("siblingMedian")]
    SiblingMedian,

    /// <summary>The page width.</summary>
    [JsonStringEnumMemberName("pageWidth")]
    PageWidth,

    /// <summary>The local element density.</summary>
    [JsonStringEnumMemberName("localDensity")]
    LocalDensity,
}

/// <summary>A reference to a named feature extractor (schema <c>$defs.featureRef</c>).</summary>
public record FeatureRef
{
    /// <summary>The extractor's name in the feature registry.</summary>
    public required string Feature { get; init; }

    /// <summary>Extractor parameters, as given.</summary>
    public IReadOnlyDictionary<string, JsonElement>? Params { get; init; }

    /// <summary>The predicate threshold on the feature value, if declared.</summary>
    public double? Min { get; init; }

    /// <summary>The predicate threshold, defaulting to 0.5.</summary>
    [JsonIgnore]
    public double EffectiveMin => Min ?? 0.5;
}

/// <summary>A feature with a weight (schema <c>$defs.weightedFeature</c>).</summary>
public sealed record WeightedFeature : FeatureRef
{
    /// <summary>The weight in [0, 1].</summary>
    public required double Weight { get; init; }
}

/// <summary>Confidence thresholds (data-model §7).</summary>
public sealed record RuleThresholds
{
    /// <summary>The score from which a candidate is Probable.</summary>
    public required double Probable { get; init; }

    /// <summary>The score from which a candidate is Confirmed.</summary>
    public required double Confirmed { get; init; }

    /// <summary>Competing candidates within this margin are Ambiguous. Default 0.05.</summary>
    public double AmbiguityMargin { get; init; } = 0.05;
}

/// <summary>How measurements are scaled (FR-114–FR-117).</summary>
public sealed record RuleResolution
{
    /// <summary>The scale relative measurements use. Default <see cref="RelativeTo.FontXHeight"/>.</summary>
    public RelativeTo RelativeTo { get; init; } = RelativeTo.FontXHeight;

    /// <summary>Whether absolute-pixel features may contribute (as secondary evidence only). Default true.</summary>
    public bool AllowAbsolutePx { get; init; } = true;
}

/// <summary>A visually grounded state rule (FR-102/103).</summary>
public sealed record StateRule
{
    /// <summary>The state name, e.g. <c>checked</c>.</summary>
    public required string State { get; init; }

    /// <summary>The predicate that sets it.</summary>
    public required FeatureRef When { get; init; }

    /// <summary>The state's value when set (string, boolean or number), if declared.</summary>
    public JsonElement? Value { get; init; }
}

/// <summary>Repetition propagation settings (FR-079/080).</summary>
public sealed record RulePropagation
{
    /// <summary>Whether propagation is on. Default true.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>The similarity from which siblings share evidence. Default 0.9.</summary>
    public double MinSimilarity { get; init; } = 0.9;

    /// <summary>The bonus propagated. Default 0.1.</summary>
    public double Bonus { get; init; } = 0.1;

    /// <summary>The counter-evidence above which propagation is blocked. Default 0.2.</summary>
    public double MaxCounterEvidence { get; init; } = 0.2;
}

/// <summary>
/// One data-driven recognition rule: every field of <c>rules/grammar-rule.schema.json</c> (Constitution:
/// Data-Driven Grammar Rules; FR-188–FR-191; research R-007).
/// </summary>
public sealed record GrammarRule
{
    /// <summary>The unique rule id.</summary>
    public required string Id { get; init; }

    /// <summary>The rule's semantic version.</summary>
    public required string Version { get; init; }

    /// <summary>The candidate type produced (e.g. <c>TextInput</c>).</summary>
    public required string Target { get; init; }

    /// <summary>What the rule recognises. Default <see cref="RuleKind.Control"/>.</summary>
    public RuleKind Kind { get; init; } = RuleKind.Control;

    /// <summary>Tie-breaker: higher wins equal confidence. Default 0.</summary>
    public int Priority { get; init; }

    /// <summary>The <c>interactive</c> flag as written, or <see langword="null"/> when omitted.</summary>
    [JsonPropertyName("interactive")]
    public bool? InteractiveDeclared { get; init; }

    /// <summary>Whether the target is interactive: as declared, else <see langword="false"/> for text rules and <see langword="true"/> otherwise (research R-021; FR-212).</summary>
    [JsonIgnore]
    public bool Interactive => InteractiveDeclared ?? Kind != RuleKind.Text;

    /// <summary>The element types the rule inspects.</summary>
    public required IReadOnlyList<RuleTarget> AppliesTo { get; init; }

    /// <summary>Hard predicates; all must hold.</summary>
    public IReadOnlyList<FeatureRef> Requires { get; init; } = [];

    /// <summary>Weighted evidence.</summary>
    public required IReadOnlyList<WeightedFeature> Evidence { get; init; }

    /// <summary>Weighted counter-evidence.</summary>
    public IReadOnlyList<WeightedFeature> CounterEvidence { get; init; } = [];

    /// <summary>Confidence thresholds.</summary>
    public required RuleThresholds Thresholds { get; init; }

    /// <summary>Named tolerances, relative to <see cref="Resolution"/> unless suffixed <c>Px</c>.</summary>
    public IReadOnlyDictionary<string, double> Tolerances { get; init; } = new Dictionary<string, double>();

    /// <summary>How measurements are scaled.</summary>
    public RuleResolution Resolution { get; init; } = new();

    /// <summary>Visually grounded state rules.</summary>
    public IReadOnlyList<StateRule> States { get; init; } = [];

    /// <summary>Repetition propagation settings.</summary>
    public RulePropagation Propagation { get; init; } = new();

    /// <summary>A human description.</summary>
    public string? Description { get; init; }
}
