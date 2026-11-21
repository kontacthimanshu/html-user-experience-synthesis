using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uxc.Cli;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Golden.Tests.Harness;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;
using Uxc.Spatial;
using Uxc.Testing;
using Uxc.Vom;

namespace Uxc.Golden.Tests;

// US6 acceptance tests (tasks.md T125; spec User Story 6 "Preserve Absolute and Relational Geometry", scenarios 1–4) on the
// T124 golden two-aligned-inputs, plus a scan of every golden's generated uxc.css: position:absolute only on an element whose
// layout node is an AbsoluteOverlay (FR-154–FR-156). Everything is read back from the published output (contracts/cli.md §9).
//
// Written first, per the tasks.md conventions: the semantic elements' own sourceGeometry fails until T127 (SemanticControl does
// not carry it yet); the rest pass on today's pipeline. They carry the trait Story=US6; run the rest with
// --filter "Story!=US1&Story!=US2&Story!=US3&Story!=US4&Story!=US5&Story!=US6".
[Trait("Story", "US6")]
public sealed partial class US6_DualGeometryTests
{
    private const string Aligned = "two-aligned-inputs";

    private static readonly string Synthetic = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic");

    private sealed record Compilation(int Exit, string Stderr, string OutDirectory, GoldenExpectation Expectation)
    {
        private readonly Lazy<CompiledRun> _run = new(() => CompiledRun.Load(OutDirectory));

        public CompiledRun Run => _run.Value;

        public string Artifact(string name) => Path.Combine(OutDirectory, "artifacts", name);

        public override string ToString() => $"exit {Exit}; stderr: {Stderr.Trim()}";
    }

    private static readonly ConcurrentDictionary<string, Lazy<Task<Compilation>>> Compiled = new(StringComparer.Ordinal);

    private static readonly Lazy<string> RunRoot = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "uxc-us6-e2e");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        return root;
    });

    // Every golden with a mock-up: the synthetic ones and the curated projectmock.
    public static TheoryData<string> AllGoldens()
    {
        TheoryData<string> data = [];
        foreach (string dir in Directory.EnumerateDirectories(Synthetic).Where(d => File.Exists(Path.Combine(d, "mockup.png"))).Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileName(dir));
        }

        data.Add("projectmock");
        return data;
    }

    private static string DirOf(string golden) => golden == "projectmock" ? TestPaths.Curated("projectmock") : Path.Combine(Synthetic, golden);

    private static async Task<Compilation> Compile(string golden)
    {
        Compilation c = await Compiled.GetOrAdd(golden, g => new(async () =>
        {
            string output = Path.Combine(RunRoot.Value, g + "-" + Guid.NewGuid().ToString("N"));
            StringWriter stdout = new(), stderr = new();
            int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Path.Combine(DirOf(g), "mockup.png"), "--out", output, "--json"], stdout, stderr);
            return new Compilation(exit, stderr.ToString(), output, GoldenExpectation.Load(DirOf(g)));
        })).Value;
        Assert.True(c.Exit is 0 or 1, c.ToString());
        return c;
    }

    // The VOM element drawn exactly at expected item `id`'s box (a field), else the best match at IoU ≥ 0.7 (a text's ink).
    private static VomElement Element(Compilation c, string id)
    {
        Box box = c.Expectation.BoxOf(id)!.Value;
        VomElement? best = c.Run.Output.Vom.Elements.Where(e => e.Bounds.IoU(box) >= 0.7).OrderByDescending(e => e.Bounds.IoU(box)).ThenBy(e => e.Id).FirstOrDefault();
        Assert.True(best is not null, $"{id} at {box} has no VOM element");
        return best!;
    }

    // ---- scenario 1: absolute geometry ----------------------------------------------------------------------------------

    [Theory]
    [InlineData("email")]
    [InlineData("password")]
    public async Task A_detected_control_keeps_its_exact_x_y_width_and_height(string id)
    {
        Compilation c = await Compile(Aligned);
        Box expected = c.Expectation.BoxOf(id)!.Value;

        Assert.Contains(c.Run.Output.Vom.Elements, e => e.Bounds == expected);
        Assert.Equal(expected, Element(c, id).Bounds);
    }

    // ---- scenario 2: relational geometry --------------------------------------------------------------------------------

    public static TheoryData<string, string, string> Relations()
    {
        TheoryData<string, string, string> data = [];
        foreach (JsonElement r in GoldenExpectation.Load(DirOf(Aligned)).Extra["relations"].EnumerateArray())
        {
            data.Add(r.GetProperty("from").GetString()!, r.GetProperty("kind").GetString()!, r.GetProperty("to").GetString()!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Relations))]
    public async Task The_spatial_graph_records_the_relation_between_aligned_controls(string from, string kind, string to)
    {
        Compilation c = await Compile(Aligned);
        SpatialGraphPayload graph = ArtifactSerializer.ReadFile(Artifacts.SpatialGraph, Path.Combine(c.OutDirectory, "artifacts")).Payload;
        ElementId a = Element(c, from).Id, b = Element(c, to).Id;
        RelationKind k = Enum.Parse<RelationKind>(kind);

        Assert.True(graph.Edges.Any(e => e.From == a && e.To == b && e.Kind == k),
            $"{from} ({a}) {kind} {to} ({b}) is not recorded; edges from {a}: {string.Join(", ", graph.Edges.Where(e => e.From == a && e.To == b).Select(e => e.Kind))}");
    }

    // ---- scenario 3: absolute geometry available after relational layout -------------------------------------------------

    [Fact]
    public async Task Layout_nodes_keep_each_childs_exact_source_box()
    {
        Compilation c = await Compile(Aligned);
        SemanticUiModel model = c.Run.Output.Model;
        Dictionary<ElementId, ElementId?> vomOf = model.Controls.Select(x => (x.Id, (ElementId?)x.VomId)).Concat(model.Containers.Select(x => (x.Id, x.VomId))).ToDictionary(x => x.Item1, x => x.Item2);
        Dictionary<ElementId, Box> bounds = c.Run.Output.Vom.Elements.ToDictionary(e => e.Id, e => e.Bounds);

        Assert.NotEmpty(model.Layout);
        Assert.All(model.Layout.SelectMany(n => n.SourceGeometry), g =>
        {
            if (vomOf.GetValueOrDefault(g.Id) is ElementId v)
            {
                Assert.Equal(bounds[v], g.Box);
            }
        });
    }

    [Fact]
    public async Task Every_semantic_element_carries_its_source_geometry_resolving_to_its_vom_box()
    {
        // FR-089, SC-010 (T127): every control and container states its source box; one drawn in the VOM states that element's.
        Compilation c = await Compile(Aligned);
        Dictionary<string, JsonElement> boxes = c.Run.Output.Vom.Elements.ToDictionary(e => e.Id.ToString(), e => JsonSerializer.SerializeToElement(e.Bounds));
        using JsonDocument doc = JsonDocument.Parse(await File.ReadAllTextAsync(c.Artifact("semantic-model.json")));
        JsonElement payload = doc.RootElement.GetProperty("payload");
        List<string> missing = [];
        foreach (JsonElement element in payload.GetProperty("controls").EnumerateArray().Concat(payload.GetProperty("containers").EnumerateArray()))
        {
            string id = element.GetProperty("id").GetString()!;
            if (!element.TryGetProperty("sourceGeometry", out JsonElement geometry) || geometry.ValueKind == JsonValueKind.Null)
            {
                missing.Add($"{id}: no sourceGeometry");
                continue;
            }

            if (element.TryGetProperty("vomId", out JsonElement vom) && vom.ValueKind == JsonValueKind.String
                && JsonSerializer.Deserialize<Box>(geometry.GetRawText()) != JsonSerializer.Deserialize<Box>(boxes[vom.GetString()!].GetRawText()))
            {
                missing.Add($"{id}: sourceGeometry is not {vom.GetString()}'s box");
            }
        }

        Assert.Empty(missing);
    }

    // ---- scenario 4: flow, not absolute positioning ----------------------------------------------------------------------

    [Fact]
    public async Task A_page_that_flow_can_express_has_no_absolute_positioning()
    {
        Compilation c = await Compile(Aligned);
        string css = await File.ReadAllTextAsync(Path.Combine(c.OutDirectory, "styles", "uxc.css"));

        Assert.DoesNotMatch(@"position:\s*absolute", css);
        Assert.DoesNotContain(c.Run.Output.Model.Layout, n => n.Kind == LayoutKind.AbsoluteOverlay);
        Assert.Contains(c.Run.Output.Model.Layout, n => n.ContainerId == c.Run.Output.Model.Page.Id && n.Kind == LayoutKind.Vertical);
    }

    [Theory]
    [MemberData(nameof(AllGoldens))]
    public async Task Absolute_positioning_appears_only_on_absolute_overlays(string golden)
    {
        Compilation c = await Compile(golden);
        string css = await File.ReadAllTextAsync(Path.Combine(c.OutDirectory, "styles", "uxc.css"));
        HashSet<string> overlays = [.. c.Run.Output.Model.Layout.Where(n => n.Kind == LayoutKind.AbsoluteOverlay).Select(n => n.ContainerId.ToString())];

        string[] offenders = [.. Rule().Matches(css).Where(m => Absolute().IsMatch(m.Groups["body"].Value))
            .Select(m => m.Groups["sem"].Value).Where(sem => !overlays.Contains(sem))];
        Assert.True(offenders.Length == 0, $"{golden}: position:absolute on {string.Join(", ", offenders)}, which are no AbsoluteOverlay");
    }

    // A rule's declarations and the semantic id of its trailing source-map comment.
    [GeneratedRegex(@"\{(?<body>[^}]*)\}\s*/\*\s*(?<sem>sem:\d+)")]
    private static partial Regex Rule();

    [GeneratedRegex(@"position:\s*absolute")]
    private static partial Regex Absolute();
}
