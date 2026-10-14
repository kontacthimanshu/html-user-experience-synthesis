using System.Globalization;
using System.Text;
using System.Text.Json;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;

namespace Uxc.Golden.Tests.Harness;

/// <summary>
/// A finished <c>uxc generate</c> output directory (contracts/cli.md §9), loaded into what the golden harness checks.
/// It reads only the published artefacts, so it exercises the same files a user gets.
/// </summary>
public sealed class CompiledRun
{
    private CompiledRun(string directory, PipelineOutput output, IReadOnlyDictionary<ActualItem, SemanticControl> controlOf, JsonElement validationReport)
    {
        Directory = directory;
        Output = output;
        ControlOf = controlOf;
        ValidationReport = validationReport;
    }

    /// <summary>The output directory.</summary>
    public string Directory { get; }

    /// <summary>The run as the harness sees it.</summary>
    public PipelineOutput Output { get; }

    /// <summary>The semantic control behind each produced control item.</summary>
    public IReadOnlyDictionary<ActualItem, SemanticControl> ControlOf { get; }

    /// <summary>The payload of <c>artifacts/validation-report.json</c>.</summary>
    public JsonElement ValidationReport { get; }

    /// <summary>The generated <c>index.html</c>.</summary>
    public string Html => Output.Html;

    /// <summary>A file of the run, by its path relative to the output directory.</summary>
    public string PathOf(string relative) => Path.Combine(Directory, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    /// Loads the run in <paramref name="directory"/>: the strict artefacts through <see cref="ArtifactSerializer"/>, and the
    /// validation report and source map by their contract field names.
    /// </summary>
    public static CompiledRun Load(string directory)
    {
        string Artifact(string name) => Path.Combine(directory, "artifacts", name);
        VomPayload vom = ArtifactSerializer.ReadFile(Artifacts.Vom, Path.Combine(directory, "artifacts")).Payload;
        SemanticUiModel model = ArtifactSerializer.ReadFile(Artifacts.SemanticModel, Path.Combine(directory, "artifacts")).Payload;
        Dictionary<ElementId, Box> bounds = vom.Elements.ToDictionary(e => e.Id, e => e.Bounds);

        Dictionary<ActualItem, SemanticControl> controlOf = new(ReferenceEqualityComparer.Instance);
        List<ActualItem> controls = [];
        foreach (SemanticControl c in model.Controls.Where(c => bounds.ContainsKey(c.VomId)))
        {
            ActualItem item = new(c.Type.ToString(), bounds[c.VomId], c.Text);
            controls.Add(item);
            controlOf[item] = c;
        }

        using JsonDocument report = JsonDocument.Parse(File.ReadAllText(Artifact("validation-report.json")));
        JsonElement validation = report.RootElement.GetProperty("payload").Clone();
        string render = Path.Combine(directory, "artifacts", "render", "page-at-source-width.png");

        PipelineOutput output = new()
        {
            SourcePxr = File.ReadAllBytes(Artifact("source.pxr")),
            Primitives = [.. vom.Elements.Select(e => new KeyPrimitive(e.PrimitiveType.ToString(), e.Bounds))],
            Html = File.ReadAllText(Path.Combine(directory, "index.html"), Encoding.UTF8),
            RenderPng = File.Exists(render) ? File.ReadAllBytes(render) : null,
            Controls = controls,
            Containers = [.. model.Containers.Select(c => (c, Box: c.SourceGeometry ?? (c.VomId is ElementId v && bounds.TryGetValue(v, out Box b) ? b : (Box?)null)))
                .Where(x => x.Box is not null).Select(x => new ActualItem(x.c.Type.ToString(), x.Box!.Value))],
            Layouts = [.. model.Layout.Where(l => l.SourceGeometry.Count > 0)
                .Select(l => new ActualItem(l.Kind + "Layout", l.SourceGeometry.Skip(1).Aggregate(l.SourceGeometry[0].Box, (u, g) => u.Union(g.Box))))],
            // An unvalidated run (--no-validate) measured nothing: it counts as 0, which no similarity floor accepts.
            Similarity = validation.TryGetProperty("visualSimilarity", out JsonElement similarity) ? similarity.GetDouble() : 0,
            HardGateFailures = [.. validation.GetProperty("hardGateFailures").EnumerateArray().Select(Describe)],
            ComponentErrors = validation.TryGetProperty("components", out JsonElement components)
                ? components.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetDouble(), StringComparer.Ordinal)
                : new Dictionary<string, double>(),
            Vom = vom,
            Ledger = ArtifactSerializer.ReadFile(Artifacts.Ledger, Path.Combine(directory, "artifacts")).Payload,
            Candidates = ArtifactSerializer.ReadFile(Artifacts.Candidates, Path.Combine(directory, "artifacts")).Payload,
            Model = model,
            SourceMap = ReadSourceMap(Artifact("source-map.json")),
        };
        return new CompiledRun(directory, output, controlOf, validation);
    }

    // A hard-gate failure as text for reports, whatever its shape (a string, or an object naming a region and box).
    private static string Describe(JsonElement failure) => failure.ValueKind == JsonValueKind.String ? failure.GetString()! : failure.GetRawText();

    /// <summary>The boxes named by the hard-gate failures, where they give one (<c>box</c> or <c>region</c> objects).</summary>
    public IEnumerable<Box> HardGateBoxes()
    {
        foreach (JsonElement f in ValidationReport.GetProperty("hardGateFailures").EnumerateArray())
        {
            if (f.ValueKind == JsonValueKind.Object && (f.TryGetProperty("box", out JsonElement b) || f.TryGetProperty("region", out b)) && b.ValueKind == JsonValueKind.Object)
            {
                yield return new Box(b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32());
            }
        }
    }

    private static IReadOnlyList<SourceMapEntry> ReadSourceMap(string path)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        // The traced entries (SC-025), one per semantic element: wrappers and options trace to nothing, rows derived from
        // layout alone to no VOM element.
        return [.. doc.RootElement.GetProperty("payload").GetProperty("entries").EnumerateArray()
            .Where(e => e.TryGetProperty("semanticId", out _) && e.TryGetProperty("vomId", out _))
            .DistinctBy(e => e.GetProperty("semanticId").GetString())
            .Select(e => new SourceMapEntry(
            e.GetProperty("node").GetString()!,
            e.TryGetProperty("selector", out JsonElement s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null,
            ElementId.Parse(e.GetProperty("semanticId").GetString()!),
            ElementId.Parse(e.GetProperty("vomId").GetString()!),
            [.. e.GetProperty("regionIds").EnumerateArray().Select(r => ElementId.Parse(r.GetString()!))]))];
    }

    /// <summary>A short description for assertion messages.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{Directory}: {Output.Model.Controls.Count} controls, similarity {Output.Similarity:0.####}, ledger complete {Output.Ledger.Complete}");
}
