using System.Text.Json;
using Uxc.Core.Geometry;
using Uxc.Semantic.Model;

namespace Uxc.Validation;

/// <summary>An item a golden expects, or one the run produced: its semantic type and its box in source pixels.</summary>
/// <param name="Type">The control or container type, as the model names it (for example <c>TextInput</c>, <c>Card</c>).</param>
/// <param name="Box">Its box.</param>
public sealed record SemanticItem(string Type, Box Box);

/// <summary>Precision and recall for one semantic type.</summary>
/// <param name="Type">The type.</param>
/// <param name="TruePositives">Expected items of the type matched (IoU ≥ 0.7) by a produced item of the same type.</param>
/// <param name="Expected">Expected items of the type.</param>
/// <param name="Actual">Produced items of the type.</param>
/// <param name="Precision"><c>TruePositives / Actual</c> (1 when nothing of the type was produced).</param>
/// <param name="Recall"><c>TruePositives / Expected</c> (1 when nothing of the type was expected).</param>
public sealed record TypeAccuracy(string Type, int TruePositives, int Expected, int Actual, double Precision, double Recall);

/// <summary>The semantic accuracy of a run against its golden expectations (SC-017): never combined with the visual similarity.</summary>
/// <param name="Expectations">Where the expectations came from (the <c>expected.json</c> path as given).</param>
/// <param name="PerType">One entry per type expected or produced, in ordinal type order.</param>
public sealed record SemanticAccuracyReport(string Expectations, IReadOnlyList<TypeAccuracy> PerType);

/// <summary>
/// Semantic accuracy (tasks.md T153; SC-017; contracts/run-artifacts.md §4): per-type precision and recall of the Semantic UI
/// Model against a golden's <c>expected.json</c>, reported apart from <c>visualSimilarity</c> and only when expectations are
/// supplied.
/// </summary>
/// <remarks>
/// Expected items are the golden's controls and the containers that have a box. Produced items are the model's controls (their
/// VOM boxes) and containers (their VOM boxes, or the source geometry of a layout-derived one). Items are matched one-to-one at
/// IoU ≥ <see cref="MinIoU"/>, highest IoU first, regardless of type — the golden harness's rule — and a match counts for a type
/// when both sides have it.
/// </remarks>
public static class SemanticAccuracy
{
    /// <summary>The overlap at which a produced item matches an expected one.</summary>
    public const double MinIoU = 0.7;

    /// <summary>The items a golden's <c>expected.json</c> expects: its controls, and its containers that have a box.</summary>
    public static IReadOnlyList<SemanticItem> LoadExpectations(string expectedJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedJson);
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(expectedJson));
        List<SemanticItem> items = [];
        foreach (string section in new[] { "controls", "containers" })
        {
            if (!doc.RootElement.TryGetProperty(section, out JsonElement list))
            {
                continue;
            }

            foreach (JsonElement item in list.EnumerateArray())
            {
                if (item.TryGetProperty("type", out JsonElement type) && item.TryGetProperty("box", out JsonElement b) && b.ValueKind == JsonValueKind.Object)
                {
                    items.Add(new SemanticItem(type.GetString()!, new Box(b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32())));
                }
            }
        }

        return items;
    }

    /// <summary>The items <paramref name="model"/> produced, boxed in <paramref name="vom"/>.</summary>
    public static IReadOnlyList<SemanticItem> Produced(SemanticUiModel model, Uxc.Vom.Vom vom)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(vom);
        HashSet<Core.Ids.ElementId> ids = [.. vom.Elements.Select(e => e.Id)];
        return
        [
            .. model.Controls.Where(c => ids.Contains(c.VomId)).Select(c => new SemanticItem(c.Type.ToString(), vom[c.VomId].Bounds)),
            .. model.Containers.Select(c => (c.Type, Box: c.VomId is { } v && ids.Contains(v) ? vom[v].Bounds : c.SourceGeometry))
                .Where(c => c.Box is not null).Select(c => new SemanticItem(c.Type.ToString(), c.Box!.Value)),
        ];
    }

    /// <summary>Per-type precision and recall of <paramref name="produced"/> against <paramref name="expected"/>.</summary>
    public static SemanticAccuracyReport Measure(string expectations, IReadOnlyList<SemanticItem> expected, IReadOnlyList<SemanticItem> produced)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(produced);

        // One-to-one, highest IoU first (ties: expected order, then produced order), regardless of type.
        IEnumerable<(int I, int J, double IoU)> candidates = expected.SelectMany((e, i) => produced.Select((a, j) => (I: i, J: j, IoU: e.Box.IoU(a.Box))))
            .Where(c => c.IoU >= MinIoU).OrderByDescending(c => c.IoU).ThenBy(c => c.I).ThenBy(c => c.J);
        HashSet<int> usedExpected = [], usedProduced = [];
        Dictionary<string, int> truePositives = new(StringComparer.Ordinal);
        foreach ((int i, int j, double _) in candidates)
        {
            if (!usedExpected.Add(i))
            {
                continue;
            }

            if (!usedProduced.Add(j))
            {
                usedExpected.Remove(i);
                continue;
            }

            if (string.Equals(expected[i].Type, produced[j].Type, StringComparison.Ordinal))
            {
                truePositives[expected[i].Type] = truePositives.GetValueOrDefault(expected[i].Type) + 1;
            }
        }

        TypeAccuracy[] perType = [.. expected.Select(e => e.Type).Concat(produced.Select(a => a.Type)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(type =>
            {
                int tp = truePositives.GetValueOrDefault(type), e = expected.Count(x => x.Type == type), a = produced.Count(x => x.Type == type);
                return new TypeAccuracy(type, tp, e, a, a == 0 ? 1 : (double)tp / a, e == 0 ? 1 : (double)tp / e);
            })];
        return new SemanticAccuracyReport(expectations, perType);
    }
}
