using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Uxc.Core.Geometry;

namespace Uxc.Golden.Tests.Harness;

/// <summary>
/// A user story id (<c>US1</c> … <c>US15</c>) ordered by the delivery order of tasks.md, not by number: P1 stories
/// US1–US8, then US11, then P2 US9, US10, US12, US13, US15, then P3 US14. An expectation's <c>assertFrom</c> is checked
/// by every story at or after it in this order.
/// </summary>
public readonly partial record struct UserStory : IComparable<UserStory>
{
    private static readonly int[] DeliveryOrder = [1, 2, 3, 4, 5, 6, 7, 8, 11, 9, 10, 12, 13, 15, 14];

    private UserStory(int number) => Number = number;

    /// <summary>The story number.</summary>
    public int Number { get; }

    /// <summary>The position in delivery order (0 = US1).</summary>
    public int Order => Array.IndexOf(DeliveryOrder, Number);

    /// <summary>The last story: every expectation is asserted.</summary>
    public static UserStory All => new(14);

    /// <summary>Parses <c>US&lt;n&gt;</c> for a story in the plan.</summary>
    /// <exception cref="FormatException">Not a planned story id.</exception>
    public static UserStory Parse(string text)
    {
        Match m = Pattern().Match(text ?? string.Empty);
        int n = m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : -1;
        return Array.IndexOf(DeliveryOrder, n) >= 0
            ? new UserStory(n)
            : throw new FormatException($"'{text}' is not a planned user story; expected US1 … US15, for example 'US4'.");
    }

    /// <inheritdoc />
    public int CompareTo(UserStory other) => Order.CompareTo(other.Order);

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"US{Number}");

    [GeneratedRegex("^US([1-9][0-9]?)$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}

/// <summary>Something an expectation asserts from a given story on.</summary>
public interface IStoryScoped
{
    /// <summary>The story from which the item is asserted; null means always.</summary>
    string? AssertFrom { get; }
}

/// <summary>Story-scoping helpers.</summary>
public static class StoryScope
{
    /// <summary>Whether <paramref name="item"/> is asserted when testing <paramref name="story"/>.</summary>
    public static bool IsAssertedAt(this IStoryScoped item, UserStory story)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.AssertFrom is not string from || UserStory.Parse(from).CompareTo(story) <= 0;
    }
}

/// <summary>An expected control in <c>expected.json</c>: type and box are required; anything else is kept in <see cref="Extra"/>.</summary>
public sealed record ExpectedControl : IStoryScoped
{
    /// <summary>A reference id used by containers and layouts.</summary>
    public string? Id { get; init; }

    /// <summary>The expected semantic type, for example <c>TextInput</c>.</summary>
    public required string Type { get; init; }

    /// <summary>The expected box (outer bounds; ink bounds for text).</summary>
    public required Box Box { get; init; }

    /// <summary>The expected text, when asserted.</summary>
    public string? Text { get; init; }

    /// <summary>The expected visual state (a string or an object), when asserted.</summary>
    public JsonElement? State { get; init; }

    /// <inheritdoc />
    public string? AssertFrom { get; init; }

    /// <summary>Further documented fields (labelFor, valueBox, options, evidence, …) kept verbatim.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement> Extra { get; init; } = [];
}

/// <summary>An expected container; its box is given or is the union of its children's boxes.</summary>
public sealed record ExpectedContainer : IStoryScoped
{
    /// <summary>The container id.</summary>
    public required string Id { get; init; }

    /// <summary>The expected container type, for example <c>FormGroup</c>.</summary>
    public required string Type { get; init; }

    /// <summary>The box, when given explicitly.</summary>
    public Box? Box { get; init; }

    /// <summary>Child control or container ids.</summary>
    public IReadOnlyList<string> Children { get; init; } = [];

    /// <inheritdoc />
    public string? AssertFrom { get; init; }

    /// <summary>Further fields kept verbatim.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement> Extra { get; init; } = [];
}

/// <summary>An expected layout for a container (by <see cref="Container"/>) or for a group of children (by <see cref="Children"/>).</summary>
public sealed record ExpectedLayout : IStoryScoped
{
    /// <summary>The layout's own id, when it names a group.</summary>
    public string? Id { get; init; }

    /// <summary>The container laid out.</summary>
    public string? Container { get; init; }

    /// <summary>The layout kind, for example <c>VerticalLayout</c>.</summary>
    public required string Kind { get; init; }

    /// <summary>The children laid out, when not a whole container.</summary>
    public IReadOnlyList<string> Children { get; init; } = [];

    /// <inheritdoc />
    public string? AssertFrom { get; init; }

    /// <summary>Further fields (alignment, equalColumns, responsive, …) kept verbatim.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement> Extra { get; init; } = [];
}

/// <summary>A precision/recall target.</summary>
public sealed record PrecisionTarget
{
    /// <summary>Minimum precision in [0, 1].</summary>
    public double? Precision { get; init; }

    /// <summary>Minimum recall in [0, 1].</summary>
    public double? Recall { get; init; }
}

/// <summary>Optional semantic precision targets: overall and per type.</summary>
public sealed record SemanticTargets
{
    /// <summary>Overall targets.</summary>
    public PrecisionTarget? Overall { get; init; }

    /// <summary>Per-type targets, keyed by expected type.</summary>
    public IReadOnlyDictionary<string, PrecisionTarget> PerType { get; init; } = new Dictionary<string, PrecisionTarget>();
}

/// <summary>Fidelity metrics a golden must meet.</summary>
public sealed record GoldenMetrics
{
    /// <summary>The default for <see cref="SnapshotSimilarity"/>.</summary>
    public const double DefaultSnapshotSimilarity = 0.999;

    /// <summary>Minimum similarity of the render to the source mock-up.</summary>
    public required double MinSimilarity { get; init; }

    /// <summary>Minimum similarity of the render to the blessed render of the same platform.</summary>
    public double SnapshotSimilarity { get; init; } = DefaultSnapshotSimilarity;

    /// <summary>Maximum error per component (color, position, size, boundary, text, missingRegion, unexpectedRegion).</summary>
    public IReadOnlyDictionary<string, double> MaxComponentErrors { get; init; } = new Dictionary<string, double>();

    /// <summary>
    /// The failures of a source-vs-render result: similarity below <see cref="MinSimilarity"/>, any hard-gate failure,
    /// and every component above its maximum (components without a maximum are not limited).
    /// </summary>
    public IReadOnlyList<string> SourceFailures(double similarity, IReadOnlyList<string> hardGateFailures, IReadOnlyDictionary<string, double> componentErrors)
    {
        ArgumentNullException.ThrowIfNull(hardGateFailures);
        ArgumentNullException.ThrowIfNull(componentErrors);
        List<string> failures = [];
        if (similarity < MinSimilarity)
        {
            failures.Add(string.Create(CultureInfo.InvariantCulture, $"similarity {similarity:0.####} < minSimilarity {MinSimilarity:0.####}"));
        }

        failures.AddRange(hardGateFailures.Select(h => $"hard gate: {h}"));
        foreach ((string component, double max) in MaxComponentErrors.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (componentErrors.TryGetValue(component, out double error) && error > max)
            {
                failures.Add(string.Create(CultureInfo.InvariantCulture, $"{component} error {error:0.####} > max {max:0.####}"));
            }
        }

        return failures;
    }
}

/// <summary>The golden's review status: until a human confirms it, passes are provisional.</summary>
public sealed record GoldenReview
{
    /// <summary><c>draft</c> or <c>confirmed</c>.</summary>
    public required string Status { get; init; }

    /// <summary>Who confirmed it.</summary>
    public string? ConfirmedBy { get; init; }

    /// <summary>Further fields kept verbatim.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement> Extra { get; init; } = [];
}

/// <summary>
/// The <c>expected.json</c> of a golden (tasks.md T047): expected controls, containers, layouts and states, fidelity
/// metrics, and optional semantic precision targets. Curated goldens document more per item than the harness asserts;
/// those fields are kept in each item's <c>Extra</c> rather than refused.
/// </summary>
public sealed record GoldenExpectation
{
    /// <summary>The file name in a golden directory.</summary>
    public const string FileName = "expected.json";

    /// <summary>The review status; absent means confirmed (synthetic goldens are exact by construction).</summary>
    public GoldenReview? Review { get; init; }

    /// <summary>Expected controls.</summary>
    public IReadOnlyList<ExpectedControl> Controls { get; init; } = [];

    /// <summary>Expected containers.</summary>
    public IReadOnlyList<ExpectedContainer> Containers { get; init; } = [];

    /// <summary>Expected layouts.</summary>
    public IReadOnlyList<ExpectedLayout> Layouts { get; init; } = [];

    /// <summary>Fidelity metrics.</summary>
    public required GoldenMetrics Metrics { get; init; }

    /// <summary>Optional semantic precision targets.</summary>
    public SemanticTargets? SemanticTargets { get; init; }

    /// <summary>Other top-level fields (comments, source description) kept verbatim.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement> Extra { get; init; } = [];

    /// <summary>True while a human has not confirmed the expectation: passes are reported as provisional.</summary>
    public bool IsProvisional => Review is { Status: not "confirmed" };

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
        RespectNullableAnnotations = true,
    };

    /// <summary>Loads <c>expected.json</c> from <paramref name="goldenDirectory"/>.</summary>
    public static GoldenExpectation Load(string goldenDirectory) =>
        Parse(File.ReadAllText(Path.Combine(goldenDirectory, FileName)), Path.Combine(goldenDirectory, FileName));

    /// <summary>Parses and checks an expectation.</summary>
    /// <exception cref="InvalidDataException">Malformed JSON, a missing required field, or an inconsistent reference.</exception>
    public static GoldenExpectation Parse(string json, string source = FileName)
    {
        GoldenExpectation e;
        try
        {
            e = JsonSerializer.Deserialize<GoldenExpectation>(json, Options) ?? throw new InvalidDataException($"{source}: null");
        }
        catch (JsonException x)
        {
            throw new InvalidDataException($"{source}{(x.Path is null ? string.Empty : " at " + x.Path)}: {x.Message}", x);
        }

        List<string> problems = e.Problems();
        return problems.Count == 0 ? e : throw new InvalidDataException($"{source}: {string.Join("; ", problems)}");
    }

    private List<string> Problems()
    {
        List<string> problems = [];
        HashSet<string> ids = [];
        foreach (string id in Controls.Select(c => c.Id).Concat(Containers.Select(c => c.Id)).Concat(Layouts.Select(l => l.Id)).OfType<string>())
        {
            if (!ids.Add(id))
            {
                problems.Add($"duplicate id '{id}'");
            }
        }

        foreach (IStoryScoped item in Controls.Cast<IStoryScoped>().Concat(Containers).Concat(Layouts))
        {
            if (item.AssertFrom is string from)
            {
                try
                {
                    _ = UserStory.Parse(from);
                }
                catch (FormatException x)
                {
                    problems.Add(x.Message);
                }
            }
        }

        foreach (string child in Containers.SelectMany(c => c.Children).Concat(Layouts.SelectMany(l => l.Children)))
        {
            if (!ids.Contains(child))
            {
                problems.Add($"child '{child}' is not a control, container or layout id");
            }
        }

        foreach (ExpectedLayout l in Layouts)
        {
            if (l.Container is string c && !ids.Contains(c))
            {
                problems.Add($"layout container '{c}' is not a container id");
            }

            if (l.Container is null && l.Children.Count == 0)
            {
                problems.Add($"layout '{l.Id ?? l.Kind}' names neither a container nor children");
            }
        }

        foreach (ExpectedContainer c in Containers.Where(c => c.Box is null))
        {
            if (BoxOf(c.Id) is null)
            {
                problems.Add($"container '{c.Id}' has no box and no children with boxes");
            }
        }

        if (Metrics.MinSimilarity is < 0 or > 1 || Metrics.SnapshotSimilarity is < 0 or > 1)
        {
            problems.Add("metrics similarities must be in [0, 1]");
        }

        return problems;
    }

    /// <summary>
    /// The box of a control, container or layout id: a control's box; a container's explicit box, else the union of
    /// its children's boxes (recursively); a named layout's box (see <see cref="BoxOf(ExpectedLayout)"/>); null when
    /// it has none.
    /// </summary>
    public Box? BoxOf(string id) => BoxOf(id, []);

    private Box? BoxOf(string id, HashSet<string> visiting)
    {
        if (Controls.FirstOrDefault(c => c.Id == id) is ExpectedControl control)
        {
            return control.Box;
        }

        if (!visiting.Add(id))
        {
            return null;   // a reference cycle
        }

        if (Containers.FirstOrDefault(c => c.Id == id) is ExpectedContainer container)
        {
            return container.Box ?? Union(container.Children.Select(child => BoxOf(child, visiting)));
        }

        return Layouts.FirstOrDefault(l => l.Id == id) is ExpectedLayout layout
            ? layout.Container is string c ? BoxOf(c, visiting) : Union(layout.Children.Select(child => BoxOf(child, visiting)))
            : null;
    }

    /// <summary>The box a layout covers: its container's box, else the union of its children.</summary>
    public Box? BoxOf(ExpectedLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return layout.Container is string c ? BoxOf(c) : Union(layout.Children.Select(BoxOf));
    }

    private static Box? Union(IEnumerable<Box?> boxes)
    {
        Box? union = null;
        foreach (Box b in boxes.OfType<Box>())
        {
            union = union is Box u ? u.Union(b) : b;
        }

        return union;
    }
}
