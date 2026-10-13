using System.Globalization;
using System.Text.RegularExpressions;
using Uxc.Core.Geometry;

namespace Uxc.Golden.Tests.Harness;

/// <summary>Something the pipeline produced, to be matched against an expectation: a type and a box, and text when known.</summary>
/// <param name="Type">The produced type (control type, container type or layout kind).</param>
/// <param name="Box">Its box.</param>
/// <param name="Text">Its recognised text, when known.</param>
public sealed record ActualItem(string Type, Box Box, string? Text = null);

/// <summary>One expected item and what it matched.</summary>
/// <param name="ExpectedId">The expected item's id, or its index as <c>#n</c>.</param>
/// <param name="ExpectedType">The expected type.</param>
/// <param name="ExpectedBox">The expected box.</param>
/// <param name="Actual">The matched actual item, or null for a miss.</param>
/// <param name="IoU">The intersection over union with the match (0 for a miss).</param>
/// <param name="TextMismatch">The differing texts when both are known and differ after whitespace normalisation.</param>
public sealed record ItemMatch(string ExpectedId, string ExpectedType, Box ExpectedBox, ActualItem? Actual, double IoU, string? TextMismatch)
{
    /// <summary>Matched with the expected type.</summary>
    public bool TypeCorrect => Actual is not null && string.Equals(Actual.Type, ExpectedType, StringComparison.Ordinal);
}

/// <summary>Precision and recall for one type (or overall).</summary>
/// <param name="TruePositives">Expected items matched by an actual item of the same type.</param>
/// <param name="Expected">Asserted expected items of the type.</param>
/// <param name="Actual">Actual items of the type, excluding those matched to unasserted expectations.</param>
public sealed record TypeScore(int TruePositives, int Expected, int Actual)
{
    /// <summary>TP / actual (1 when nothing was produced).</summary>
    public double Precision => Actual == 0 ? 1 : (double)TruePositives / Actual;

    /// <summary>TP / expected (1 when nothing was expected).</summary>
    public double Recall => Expected == 0 ? 1 : (double)TruePositives / Expected;
}

/// <summary>The result of matching one kind of item (controls, containers or layouts).</summary>
public sealed record MatchReport(IReadOnlyList<ItemMatch> Matches, IReadOnlyList<ActualItem> Unmatched, IReadOnlyDictionary<string, TypeScore> PerType, TypeScore Overall)
{
    /// <summary>Expected items no actual item matched.</summary>
    public IEnumerable<ItemMatch> Misses => Matches.Where(m => m.Actual is null);

    /// <summary>Matched items with the wrong type.</summary>
    public IEnumerable<ItemMatch> WrongType => Matches.Where(m => m.Actual is not null && !m.TypeCorrect);

    /// <summary>The ways the report misses <paramref name="targets"/> (empty when met or when there are no targets).</summary>
    public IReadOnlyList<string> TargetFailures(SemanticTargets? targets)
    {
        List<string> failures = [];
        if (targets is null)
        {
            return failures;
        }

        void Check(string label, TypeScore score, PrecisionTarget target)
        {
            if (target.Precision is double p && score.Precision < p)
            {
                failures.Add(string.Create(CultureInfo.InvariantCulture, $"{label} precision {score.Precision:0.###} < {p:0.###}"));
            }

            if (target.Recall is double r && score.Recall < r)
            {
                failures.Add(string.Create(CultureInfo.InvariantCulture, $"{label} recall {score.Recall:0.###} < {r:0.###}"));
            }
        }

        if (targets.Overall is PrecisionTarget overall)
        {
            Check("overall", Overall, overall);
        }

        foreach ((string type, PrecisionTarget target) in targets.PerType.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            Check(type, PerType.TryGetValue(type, out TypeScore? s) ? s : new TypeScore(0, 0, 0), target);
        }

        return failures;
    }
}

/// <summary>
/// Matches produced items to expected ones by box (IoU ≥ <see cref="MinIoU"/>), then scores types per type
/// (tasks.md T047). Matching is type-blind, so a box found with the wrong type counts against that type's precision
/// and the expected type's recall rather than as a miss and a stray.
/// </summary>
/// <remarks>
/// Pairs are assigned greedily by descending IoU, ties broken by expected then actual index, so a report is
/// deterministic. Only expectations asserted at the story under test count; an actual item that matches an expectation
/// asserted later is set aside rather than counted as a false positive.
/// </remarks>
public static partial class ExpectationMatcher
{
    /// <summary>The minimum IoU for a match.</summary>
    public const double MinIoU = 0.7;

    /// <summary>Matches controls asserted at <paramref name="story"/>.</summary>
    public static MatchReport MatchControls(GoldenExpectation expectation, IReadOnlyList<ActualItem> actual, UserStory story)
    {
        ArgumentNullException.ThrowIfNull(expectation);
        return Match(
            [.. expectation.Controls.Select((c, i) => (c.Id ?? $"#{i}", c.Type, c.Box, c.Text, c.IsAssertedAt(story)))],
            actual);
    }

    /// <summary>Matches containers asserted at <paramref name="story"/>; a container's box is its own or its children's union.</summary>
    public static MatchReport MatchContainers(GoldenExpectation expectation, IReadOnlyList<ActualItem> actual, UserStory story)
    {
        ArgumentNullException.ThrowIfNull(expectation);
        return Match(
            [.. expectation.Containers.Select(c => (c.Id, c.Type, expectation.BoxOf(c.Id)!.Value, (string?)null, c.IsAssertedAt(story)))],
            actual);
    }

    /// <summary>Matches layouts asserted at <paramref name="story"/> by the box they cover; the type is the layout kind.</summary>
    public static MatchReport MatchLayouts(GoldenExpectation expectation, IReadOnlyList<ActualItem> actual, UserStory story)
    {
        ArgumentNullException.ThrowIfNull(expectation);
        return Match(
            [.. expectation.Layouts.Select((l, i) => (l.Id ?? l.Container ?? $"#{i}", l.Kind, expectation.BoxOf(l)!.Value, (string?)null, l.IsAssertedAt(story)))],
            actual);
    }

    private static MatchReport Match(IReadOnlyList<(string Id, string Type, Box Box, string? Text, bool Asserted)> expected, IReadOnlyList<ActualItem> actual)
    {
        ArgumentNullException.ThrowIfNull(actual);

        // Greedy assignment on IoU: best pairs first, deterministic ties.
        List<(double IoU, int E, int A)> pairs = [];
        for (int e = 0; e < expected.Count; e++)
        {
            for (int a = 0; a < actual.Count; a++)
            {
                double iou = expected[e].Box.IoU(actual[a].Box);
                if (iou >= MinIoU)
                {
                    pairs.Add((iou, e, a));
                }
            }
        }

        int[] actualOf = [.. Enumerable.Repeat(-1, expected.Count)];
        bool[] taken = new bool[actual.Count];
        foreach ((double _, int e, int a) in pairs.OrderByDescending(p => p.IoU).ThenBy(p => p.E).ThenBy(p => p.A))
        {
            if (actualOf[e] < 0 && !taken[a])
            {
                actualOf[e] = a;
                taken[a] = true;
            }
        }

        List<ItemMatch> matches = [];
        HashSet<int> setAside = [];
        for (int e = 0; e < expected.Count; e++)
        {
            (string id, string type, Box box, string? text, bool asserted) = expected[e];
            ActualItem? hit = actualOf[e] >= 0 ? actual[actualOf[e]] : null;
            if (!asserted)
            {
                if (hit is not null)
                {
                    setAside.Add(actualOf[e]);
                }

                continue;
            }

            string? mismatch = text is not null && hit?.Text is string got && Normalise(text) != Normalise(got) ? $"expected \"{text}\", got \"{got}\"" : null;
            matches.Add(new ItemMatch(id, type, box, hit, hit is null ? 0 : box.IoU(hit.Box), mismatch));
        }

        ActualItem[] counted = [.. actual.Where((_, i) => !setAside.Contains(i))];
        Dictionary<string, TypeScore> perType = [];
        foreach (string type in matches.Select(m => m.ExpectedType).Concat(counted.Select(a => a.Type)).Distinct().Order(StringComparer.Ordinal))
        {
            perType[type] = new TypeScore(
                matches.Count(m => m.ExpectedType == type && m.TypeCorrect),
                matches.Count(m => m.ExpectedType == type),
                counted.Count(a => a.Type == type));
        }

        TypeScore overall = new(matches.Count(m => m.TypeCorrect), matches.Count, counted.Length);
        return new MatchReport(matches, [.. actual.Where((_, i) => !taken[i])], perType, overall);
    }

    private static string Normalise(string text) => Whitespace().Replace(text.Trim(), " ");

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();
}
