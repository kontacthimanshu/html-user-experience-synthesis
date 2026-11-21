using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cssimg.Core.Pixels;
using Uxc.Cli;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Ledger;
using Uxc.Golden.Tests.Harness;
using Uxc.Ingestion;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;
using Uxc.Testing;
using Uxc.Vom;

namespace Uxc.Golden.Tests;

// US8 acceptance (tasks.md T140; spec US8 scenarios 1–4 and the edge case "an unknown region with recognisable children"):
// the real `uxc generate` on the golden unknown-widget (T139: a star-rating-like widget, a decorative gradient blob, and a
// dashed, notched panel holding a label-like line and a primary button), read back from the published output only
// (contracts/cli.md §9). Boxes match at IoU ≥ 0.7 (T047).
//
// Written first, per the tasks.md conventions: these tests FAIL until unknown-region emission and the ledger report land
// (T142–T143) and the detection gaps the golden exposes are closed. They carry the trait Story=US8; run the rest with
// --filter "Story!=US8".
[Trait("Story", "US8")]
public sealed class US8_UnknownPreservationTests
{
    private static readonly UserStory Us8 = UserStory.Parse("US8");

    private static readonly string Golden = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "unknown-widget");

    // A render pixel matches the source when ΔE00 ≤ 2.3 (one just-noticeable difference); a region is preserved when 95 % of
    // its pixels match (anti-aliased edges and the stars' clip-path rasterisation may differ by a little).
    private const double Jnd = 2.3;

    private const double PreservedShare = 0.95;

    private sealed record Compilation(int Exit, string Stdout, string Stderr, string OutDirectory, GoldenExpectation Expectation)
    {
        public CompiledRun Run { get; } = CompiledRun.Load(OutDirectory);

        public JsonNode Report => JsonNode.Parse(Stdout)!;

        public override string ToString() => $"exit {Exit}; stderr: {Stderr.Trim()}";
    }

    private static readonly ConcurrentDictionary<string, Lazy<Task<Compilation>>> Compiled = new(StringComparer.Ordinal);

    private static readonly Lazy<string> RunRoot = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "uxc-us8-e2e");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        return root;
    });

    private static readonly Lazy<PixelMatrix> Source = new(() => new ImageIngestor().Ingest(Path.Combine(Golden, "mockup.png")).Matrix);

    // `run` names an independent compile of the same mock-up (scenario 3 compares two).
    private static async Task<Compilation> Compile(string run = "first")
    {
        Compilation c = await Compiled.GetOrAdd(run, r => new(async () =>
        {
            string output = Path.Combine(RunRoot.Value, $"unknown-widget-{r}-" + Guid.NewGuid().ToString("N"));
            StringWriter stdout = new(), stderr = new();
            int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Path.Combine(Golden, "mockup.png"), "--out", output, "--json"], stdout, stderr);
            return new Compilation(exit, stdout.ToString(), stderr.ToString(), output, GoldenExpectation.Load(Golden));
        })).Value;
        Assert.True(c.Exit is 0 or 1, c.ToString());
        return c;
    }

    private static Box Expected(Compilation c, string id) =>
        c.Expectation.Controls.FirstOrDefault(x => x.Id == id)?.Box ?? c.Expectation.Containers.Single(x => x.Id == id).Box!.Value;

    private static JsonElement Extra(Compilation c, string id, string key) =>
        (c.Expectation.Controls.FirstOrDefault(x => x.Id == id)?.Extra ?? c.Expectation.Containers.Single(x => x.Id == id).Extra)[key];

    // The VOM element that best covers the expected item (IoU ≥ 0.7), or null.
    private static VomElement? ElementAt(Compilation c, string id)
    {
        Box box = Expected(c, id);
        return c.Run.Output.Vom.Elements.Where(e => e.ParentId is not null && e.Bounds.IoU(box) >= 0.7)
            .OrderByDescending(e => e.Bounds.IoU(box)).ThenBy(e => e.Id).FirstOrDefault();
    }

    // The semantic element (control or container) standing for a VOM element.
    private static ElementId? SemanticOf(Compilation c, ElementId vom) =>
        c.Run.Output.Model.Controls.FirstOrDefault(x => x.VomId == vom)?.Id ?? c.Run.Output.Model.Containers.FirstOrDefault(x => x.VomId == vom)?.Id;

    // The semantic control matched to expected item `id` (IoU ≥ 0.7), required to have the expected type.
    private static SemanticControl Control(Compilation c, string id)
    {
        ItemMatch m = ExpectationMatcher.MatchControls(c.Expectation, c.Run.Output.Controls, Us8).Matches.Single(x => x.ExpectedId == id);
        Assert.True(m.Actual is not null, $"{id} ({m.ExpectedType} at {m.ExpectedBox}) was not produced as any control");
        Assert.True(m.TypeCorrect, $"{id}: expected {m.ExpectedType}, got {m.Actual!.Type} (IoU {m.IoU:0.##})");
        return c.Run.ControlOf[m.Actual!];
    }

    private static UnknownKind KindOf(string expected) => expected switch
    {
        "UnknownControl" => UnknownKind.Control,
        "UnknownVisualRegion" => UnknownKind.VisualRegion,
        _ => throw new ArgumentOutOfRangeException(nameof(expected), expected, "not an unknown kind"),
    };

    // ---- Scenario 1: an unidentified component is UnknownControl or UnknownVisualRegion ---------------------------------

    [Theory]
    [InlineData("rating")]
    [InlineData("blob")]
    [InlineData("lucky")]
    public async Task An_unidentified_component_is_an_unknown_control_or_unknown_visual_region(string id)
    {
        Compilation c = await Compile();
        VomElement? element = ElementAt(c, id);
        Assert.True(element is not null, $"{id} has no element of its own at {Expected(c, id)}");

        // Nothing claims it as a specialised type.
        Assert.DoesNotContain(c.Run.Output.Model.Controls, x => x.VomId == element!.Id && x.Type != ControlType.Unknown);
        Assert.DoesNotContain(c.Run.Output.Model.Containers, x => x.VomId == element!.Id && x.Type != ContainerType.Unknown);

        // It is listed as an unknown region of an accepted kind, with the reason it stays generic.
        UnknownRegion region = Assert.Single(c.Run.Output.Model.UnknownRegions, u => u.VomId == element!.Id);
        UnknownKind[] accepted = [.. Extra(c, id, "unknownKind").EnumerateArray().Select(k => KindOf(k.GetString()!))];
        Assert.Contains(region.Kind, accepted);
        Assert.False(string.IsNullOrWhiteSpace(region.Reason), $"{id}: no reason recorded");
    }

    [Fact]
    public async Task The_decorative_blob_is_one_region_not_a_scatter_of_edge_fragments()
    {
        // Its anti-aliased organic edge is part of it: no other unknown region or control lies inside its box.
        Compilation c = await Compile();
        VomElement blob = ElementAt(c, "blob") ?? throw new InvalidOperationException("the blob has no element of its own");
        Box box = Expected(c, "blob");
        string[] fragments = [.. c.Run.Output.Model.UnknownRegions.Where(u => u.VomId != blob.Id && box.Contains(u.Bounds)).Select(u => $"{u.VomId} at {u.Bounds}")];

        Assert.True(fragments.Length == 0, $"{fragments.Length} fragments inside the blob: {string.Join(", ", fragments.Take(5))}");
    }

    [Fact]
    public async Task The_dashed_border_of_the_unknown_container_is_part_of_it_not_separate_regions()
    {
        // The panel's dashes are its border (edge case of scenario 2): none of them is an element of its own.
        Compilation c = await Compile();
        VomElement panel = ElementAt(c, "lucky") ?? throw new InvalidOperationException("the unknown container has no element of its own");
        Box box = Expected(c, "lucky");
        Box[] inside = [.. c.Expectation.Controls.Where(x => x.Id is "lucky-label" or "spin").Select(x => x.Box)];
        string[] dashes = [.. c.Run.Output.Vom.Elements
            .Where(e => e.Id != panel.Id && box.Contains(e.Bounds) && !inside.Any(b => Overlaps(b, e.Bounds)) && e.Bounds.Area < 200)
            .Select(e => $"{e.Id} at {e.Bounds}")];

        Assert.True(dashes.Length == 0, $"{dashes.Length} border fragments: {string.Join(", ", dashes.Take(5))}");
    }

    // ---- Scenario 2: position, size, shape, colour, border, radius and appearance are preserved ---------------------------

    [Theory]
    [InlineData("rating")]
    [InlineData("blob")]
    [InlineData("lucky")]
    public async Task An_unknown_region_looks_the_same_in_the_render(string id)
    {
        // Region-level ΔE check: within the source box, the validation render matches the mock-up pixel for pixel (ΔE00 ≤
        // 2.3) almost everywhere, so its position, size, shape, colours, border, radius and internal appearance all survived.
        Compilation c = await Compile();
        Assert.True(c.Run.Output.RenderPng is not null, "the run was not validated: no render to compare");
        PixelMatrix render = new ImageIngestor().Ingest(c.Run.PathOf("artifacts/render/page-at-source-width.png")).Matrix, source = Source.Value;
        Box box = Expected(c, id);

        int matching = 0;
        for (int y = box.Y; y < box.Bottom; y++)
        {
            for (int x = box.X; x < box.Right; x++)
            {
                matching += DeltaE.Ciede2000(ColorOf(render[x, y]), ColorOf(source[x, y])) <= Jnd ? 1 : 0;
            }
        }

        double share = (double)matching / box.Area;
        Assert.True(share >= PreservedShare, $"{id}: only {share:P1} of its {box.Area} pixels match the source (ΔE00 ≤ {Jnd})");
    }

    [Theory]
    [InlineData("rating", 5, 26)]   // inside the panel, left of the first star
    [InlineData("lucky", 12, 136)]  // inside the panel, below the button
    public async Task An_unknown_regions_recorded_fill_and_border_are_in_the_render(string id, int dx, int dy)
    {
        Compilation c = await Compile();
        Assert.True(c.Run.Output.RenderPng is not null, "the run was not validated: no render to compare");
        PixelMatrix render = new ImageIngestor().Ingest(c.Run.PathOf("artifacts/render/page-at-source-width.png")).Matrix;
        Box box = Expected(c, id);
        JsonElement style = Extra(c, id, "style");

        Color fill = Color.Parse(style.GetProperty("fill").GetString()!);
        Color inside = ColorOf(render[box.X + dx, box.Y + dy]);
        Assert.True(DeltaE.Ciede2000(inside, fill) <= Jnd, $"{id}: fill {inside} in the render, {fill} in the source");

        // The border at mid-left (both are solid there: the panel's dashes start at its corners).
        Color border = Color.Parse(style.GetProperty("border").GetString()!);
        Color edge = ColorOf(render[box.X, box.Y + 12]);
        Assert.True(DeltaE.Ciede2000(edge, border) <= Jnd * 2, $"{id}: border {edge} in the render, {border} in the source");
    }

    // ---- Edge case: an unknown region with recognisable children keeps them semantic -------------------------------------

    [Fact]
    public async Task The_unknown_containers_children_stay_semantic_inside_it()
    {
        Compilation c = await Compile();
        SemanticControl spin = Control(c, "spin"), label = Control(c, "lucky-label");
        Assert.Equal(Core.Inference.ConfidenceState.Confirmed, ConfidenceStateOf(spin));

        // The button is a real <button> with its caption, not part of a raster crop of the panel.
        Assert.Contains(">Spin the wheel</button>", c.Run.Html, StringComparison.Ordinal);

        // Relationship kept: both are generated inside the panel's own element.
        VomElement panel = ElementAt(c, "lucky") ?? throw new InvalidOperationException("the unknown container has no element of its own");
        ElementId panelSem = SemanticOf(c, panel.Id) ?? throw new InvalidOperationException("the unknown container has no semantic element");
        string panelNode = Assert.Single(c.Run.Output.SourceMap, e => e.SemanticId == panelSem).Node;
        foreach (SemanticControl child in new[] { spin, label })
        {
            string node = Assert.Single(c.Run.Output.SourceMap, e => e.SemanticId == child.Id).Node;
            Assert.StartsWith(panelNode + "/", node, StringComparison.Ordinal);
        }
    }

    private static Core.Inference.ConfidenceState ConfidenceStateOf(SemanticControl c) => c.Confidence.State;

    // ---- Scenario 3: suppression is explicit and reproducible ---------------------------------------------------------------

    [Fact]
    public async Task Suppressed_background_is_explicit_in_the_ledger_and_the_run_report()
    {
        Compilation c = await Compile();
        LedgerRegion[] suppressed = [.. c.Run.Output.Ledger.Regions.Where(r => r.Disposition == Disposition.SuppressedBackground)];

        Assert.NotEmpty(suppressed);   // at least the page background
        Assert.All(suppressed, r => Assert.False(string.IsNullOrWhiteSpace(r.Reason), $"{r.RegionId} suppressed without a reason"));
        Assert.Equal(suppressed.Length, c.Report["data"]?["ledger"]?["suppressedBackground"]?.GetValue<int>() ?? c.Report["ledger"]?["suppressedBackground"]?.GetValue<int>());
        // None of the unknown items was suppressed: each kept a region of its own.
        foreach (string id in new[] { "rating", "blob", "lucky" })
        {
            Box box = Expected(c, id);
            Assert.DoesNotContain(c.Run.Output.Vom.Elements, e => e.Bounds.IoU(box) >= 0.7
                && suppressed.Any(r => c.Run.Output.SourceMap.Any(s => s.VomId == e.Id && s.RegionIds.Contains(r.RegionId))));
        }
    }

    [Fact]
    public async Task Suppression_is_reproducible_across_runs()
    {
        Compilation first = await Compile("first"), second = await Compile("second");
        static string[] Suppressed(Compilation c) => [.. c.Run.Output.Ledger.Regions
            .Where(r => r.Disposition == Disposition.SuppressedBackground).Select(r => $"{r.RegionId} {r.Reason}").Order(StringComparer.Ordinal)];

        Assert.Equal(Suppressed(first), Suppressed(second));
    }

    // ---- Scenario 4: every source region is accounted for --------------------------------------------------------------------

    [Fact]
    public async Task Every_source_region_has_exactly_one_terminal_disposition()
    {
        Compilation c = await Compile();
        LedgerPayload ledger = c.Run.Output.Ledger;

        Assert.True(ledger.Complete, "the ledger is not complete");
        Assert.Equal(ledger.Regions.Count, ledger.Regions.Select(r => r.RegionId).Distinct().Count());
        Assert.All(ledger.Regions, r => Assert.True(r.Disposition is not (Disposition.Recognized or Disposition.Split), $"{r.RegionId} ended {r.Disposition}"));
        LedgerCounts n = ledger.Counts;
        Assert.Equal(ledger.Regions.Count, n.Merged + n.Classified + n.SuppressedBackground + n.GenericPreserved);
    }

    [Theory]
    [InlineData("rating")]
    [InlineData("blob")]
    [InlineData("lucky")]
    public async Task An_unknown_items_regions_end_generically_preserved(string id)
    {
        Compilation c = await Compile();
        Assert.Equal("GenericPreserved", Extra(c, id, "disposition").GetString());
        VomElement element = ElementAt(c, id) ?? throw new InvalidOperationException($"{id} has no element of its own");
        ElementId sem = SemanticOf(c, element.Id) ?? throw new InvalidOperationException($"{id} has no semantic element");

        LedgerRegion[] regions = [.. c.Run.Output.Ledger.Regions.Where(r => r.TargetId == sem)];
        Assert.NotEmpty(regions);
        Assert.All(regions, r => Assert.Equal(Disposition.GenericPreserved, r.Disposition));
    }

    // ---- The golden as a whole -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Every_us8_item_matches_by_type_and_box()
    {
        Compilation c = await Compile();
        MatchReport controls = ExpectationMatcher.MatchControls(c.Expectation, c.Run.Output.Controls, Us8);
        MatchReport containers = ExpectationMatcher.MatchContainers(c.Expectation, c.Run.Output.Containers, Us8);

        Assert.Empty(controls.Misses.Where(x => x.ExpectedType != "Unknown").Select(x => $"{x.ExpectedId} ({x.ExpectedType})"));
        Assert.Empty(controls.WrongType.Select(x => $"{x.ExpectedId}: expected {x.ExpectedType}, got {x.Actual!.Type}"));
        Assert.Empty(containers.Misses.Concat(containers.WrongType).Select(x => $"{x.ExpectedId}: expected {x.ExpectedType}, got {x.Actual?.Type ?? "nothing"}"));
    }

    private static Color ColorOf(Rgba p) => new(p.R, p.G, p.B);

    private static bool Overlaps(Box a, Box b) => a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;
}
