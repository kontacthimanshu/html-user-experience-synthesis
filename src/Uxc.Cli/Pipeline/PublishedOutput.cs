using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Uxc.Core.Serialization;
using Uxc.Semantic.Model;

namespace Uxc.Cli.Pipeline;

/// <summary>
/// The published (default) output of <c>uxc generate</c>: what a run writes without <c>--internals</c>. It keeps the page, its
/// stylesheet and assets, the conversion fidelity (<c>artifacts/validation-report.json</c>, trimmed to the verdict and where the
/// page differs) and the source map (<c>artifacts/source-map.json</c>, trimmed to what the name editor and a reader need), and
/// leaves out every analysis artefact (the VOM, spatial graph, candidates, ledger, explanations, layout, tokens, semantic model,
/// generation inputs, run manifest and PXR matrices) and the internal ids that point into them.
/// </summary>
/// <remarks>
/// <c>uxc validate</c>, <c>uxc regenerate</c> and <c>uxc explain</c> read the analysis artefacts, so they need a run written
/// with <c>--internals</c>.
/// </remarks>
public static partial class PublishedOutput
{
    /// <summary>The source-map entry fields kept: what the "Edit names" tab reads and rewrites, and the element's tag and path.</summary>
    private static readonly string[] SourceMapFields = ["node", "id", "tag", "selector", "classes"];

    /// <summary>The fidelity report fields kept as they are.</summary>
    private static readonly string[] ReportFields = ["breakpoint", "breakpoints", "disclaimer", "notice", "passed", "threshold", "validated", "visualSimilarity"];

    /// <summary>The fields kept of each difference left unresolved, and of each region missing from the page.</summary>
    private static readonly string[] DifferenceFields = ["category", "region"];

    /// <summary>
    /// The published source map: each entry's node path, id, tag, selector and classes, and, for an element that renders a
    /// recognised element, the <c>region</c> of the mock-up it came from (source pixels). Semantic, VOM and region ids are dropped.
    /// </summary>
    public static byte[] SourceMap(byte[] full, SemanticUiModel model)
    {
        ArgumentNullException.ThrowIfNull(full);
        ArgumentNullException.ThrowIfNull(model);
        Dictionary<string, Uxc.Core.Geometry.Box> geometry = new(StringComparer.Ordinal);
        foreach (SemanticControl c in model.Controls.Where(c => c.SourceGeometry is not null))
        {
            geometry.TryAdd(c.Id.ToString(), c.SourceGeometry!.Value);
        }

        foreach (SemanticContainer c in model.Containers.Where(c => c.SourceGeometry is not null))
        {
            geometry.TryAdd(c.Id.ToString(), c.SourceGeometry!.Value);
        }

        JsonObject doc = Envelope(full);
        JsonArray entries = new();
        foreach (JsonObject entry in doc["payload"]!["entries"]!.AsArray().OfType<JsonObject>())
        {
            JsonObject kept = Keep(entry, SourceMapFields);
            if (entry["semanticId"]?.GetValue<string>() is string semantic && geometry.TryGetValue(semantic, out Uxc.Core.Geometry.Box box))
            {
                kept["region"] = JsonNode.Parse(CanonicalJson.Serialize(box));
            }

            entries.Add(kept);
        }

        doc["payload"] = new JsonObject { ["entries"] = entries };
        return CanonicalJson.SerializeToUtf8Bytes<JsonNode>(doc);
    }

    /// <summary>
    /// The published fidelity report: the visual similarity, the pass mark and verdict, the breakpoint checks, and the category and
    /// region of each difference left unresolved and of each region missing from the page. The error components and their
    /// weights, the correction iterations, correction targets, measured values, element ids, PXR paths, environment drift and
    /// text-effect fallbacks are dropped.
    /// </summary>
    public static byte[] ValidationReport(byte[] full)
    {
        ArgumentNullException.ThrowIfNull(full);
        JsonObject doc = Envelope(full);
        JsonObject payload = doc["payload"]!.AsObject();
        JsonObject kept = Keep(payload, ReportFields);
        kept["unresolvedDifferences"] = Regions(payload["unresolvedDifferences"]);
        kept["hardGateFailures"] = Regions(payload["hardGateFailures"]);
        doc["payload"] = kept;
        return CanonicalJson.SerializeToUtf8Bytes<JsonNode>(doc);
    }

    /// <summary>The stylesheet without its source-map comments (<c>/* sem:… vom:… */</c>), which name internal ids and positioning reasons.</summary>
    public static string Css(string css)
    {
        ArgumentNullException.ThrowIfNull(css);
        return SourceMapComment().Replace(css, string.Empty);
    }

    // CssRule's source-map text: ids, and for a positioning exception its recorded reason.
    [GeneratedRegex(@" /\* [a-z]+:\d+(?: [a-z]+:\d+)*(?: absolute: [a-z0-9 ,.()-]+)? \*/")]
    private static partial Regex SourceMapComment();

    private static JsonObject Envelope(byte[] json) => JsonNode.Parse(json)!.AsObject();

    private static JsonObject Keep(JsonObject source, IEnumerable<string> fields)
    {
        JsonObject kept = new();
        foreach (string field in fields)
        {
            if (source.TryGetPropertyValue(field, out JsonNode? value))
            {
                kept[field] = value?.DeepClone();
            }
        }

        return kept;
    }

    private static JsonArray Regions(JsonNode? list) =>
        [.. (list?.AsArray() ?? []).OfType<JsonObject>().Select(d => (JsonNode)Keep(d, DifferenceFields))];
}
