using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Cssimg.Core.Pixels;
using Uxc.Cli;
using Uxc.Containers;
using Uxc.Containers.Model;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Golden.Tests.Harness;
using Uxc.Grammar.Features;
using Uxc.Grammar.Latent;
using Uxc.Grammar.Rules;
using Uxc.Ingestion;
using Uxc.Layout;
using Uxc.Primitives;
using Uxc.Semantic;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;
using Uxc.Spatial;
using Uxc.Testing;
using Uxc.Text.Lines;
using Uxc.Text.Ocr;
using Uxc.Vom;

namespace Uxc.Golden.Tests;

// US5 acceptance tests (tasks.md T118; spec User Story 5 "Infer Layout Independently from Control Type", scenarios 1–5) on
// the T117 goldens (layout-mix, overlay-heavy) and the curated projectmock. Scenarios 1–3 and 5 read the published output
// (contracts/cli.md §9; layouts match by box at IoU ≥ 0.7, named <LayoutKind>Layout). Scenario 4 holds the geometry fixed:
// the analysis stages run in-process, every SemanticControl.type of the in-memory model is changed, layout inference is
// re-run and projected onto the changed model, and layout.json must be byte-identical (no dependency on US14 overrides).
//
// Written first, per the tasks.md conventions: these tests FAIL until layout inference lands (T120–T123). They carry the
// trait Story=US5; run the rest with
// --filter "Story!=US1&Story!=US2&Story!=US3&Story!=US4&Story!=US5".
[Trait("Story", "US5")]
public sealed class US5_LayoutTests
{
    private static readonly string Synthetic = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic");

    private static readonly string Projectmock = TestPaths.Curated("projectmock");

    private static readonly string[] Us5Goldens = ["layout-mix", "overlay-heavy"];

    private sealed record Compilation(int Exit, string Stderr, string OutDirectory, GoldenExpectation Expectation)
    {
        private readonly Lazy<CompiledRun> _run = new(() => CompiledRun.Load(OutDirectory));

        public CompiledRun Run => _run.Value;

        public override string ToString() => $"exit {Exit}; stderr: {Stderr.Trim()}";
    }

    private static readonly ConcurrentDictionary<string, Lazy<Task<Compilation>>> Compiled = new(StringComparer.Ordinal);

    private static readonly Lazy<string> RunRoot = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "uxc-us5-e2e");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        return root;
    });

    private static string DirOf(string golden) => golden == "projectmock" ? Projectmock : Path.Combine(Synthetic, golden);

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

    // ---- lookups over the published output ------------------------------------------------------------------------------

    private static string Describe(Compilation c) =>
        string.Join("; ", c.Run.Output.Layouts.Select(l => $"{l.Type} {l.Box}"));

    // The actual layout matched to expected layout `id` (by box, IoU ≥ 0.7), required to have the expected kind.
    private static ItemMatch Layout(Compilation c, string id)
    {
        ItemMatch m = ExpectationMatcher.MatchLayouts(c.Expectation, c.Run.Output.Layouts, UserStory.All).Matches.Single(x => x.ExpectedId == id);
        Assert.True(m.Actual is not null, $"layout {id} ({m.ExpectedType} at {m.ExpectedBox}) was not inferred; layouts: {Describe(c)}");
        Assert.True(m.TypeCorrect, $"layout {id}: expected {m.ExpectedType}, got {m.Actual!.Type} at {m.Actual.Box}");
        return m;
    }

    // The layout node whose children's union is the matched layout's box.
    private static LayoutNode Node(Compilation c, string id)
    {
        Box box = Layout(c, id).Actual!.Box;
        return c.Run.Output.Model.Layout.Where(n => n.SourceGeometry.Count > 0)
            .Single(n => n.SourceGeometry.Skip(1).Aggregate(n.SourceGeometry[0].Box, (u, g) => u.Union(g.Box)) == box && n.Kind.ToString() + "Layout" == Layout(c, id).ExpectedType);
    }

    public static TheoryData<string, string, string> ExpectedLayouts()
    {
        TheoryData<string, string, string> data = [];
        foreach (string golden in Us5Goldens)
        {
            GoldenExpectation e = GoldenExpectation.Load(DirOf(golden));
            foreach (ExpectedLayout l in e.Layouts)
            {
                data.Add(golden, l.Id ?? l.Container!, l.Kind);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ExpectedLayouts))]
    public async Task Every_expected_layout_is_inferred_with_its_kind(string golden, string id, string kind)
    {
        Compilation c = await Compile(golden);
        Assert.Equal(kind, Layout(c, id).Actual!.Type);
    }

    // ---- scenario 1: horizontal ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Comparable_y_and_consistent_horizontal_spacing_make_a_horizontal_layout()
    {
        Compilation c = await Compile("layout-mix");
        LayoutNode columns = Node(c, "columns");

        Assert.Equal(LayoutKind.Horizontal, columns.Kind);
        Assert.Equal(2, columns.OrderedChildren.Count);
        Assert.InRange(columns.Gaps.Column, 23, 25);
        Assert.Equal(columns.SourceGeometry[0].Box.Width, columns.SourceGeometry[1].Box.Width);
    }

    // ---- scenario 2: vertical --------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("layout-mix", "profile-form")]
    [InlineData("layout-mix", "billing-form")]
    [InlineData("overlay-heavy", "activity")]
    public async Task Comparable_x_and_consistent_vertical_spacing_make_a_vertical_layout(string golden, string id)
    {
        Compilation c = await Compile(golden);
        LayoutNode node = Node(c, id);

        Assert.Equal(LayoutKind.Vertical, node.Kind);
        Assert.True(node.OrderedChildren.Count >= 2);
        int[] lefts = [.. node.SourceGeometry.Select(g => g.Box.X)];
        Assert.True(lefts.Max() - lefts.Min() <= 2, $"{id}: lefts {string.Join(", ", lefts)}");
    }

    // ---- scenario 3: grid ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Repeated_row_and_column_alignment_makes_a_grid_with_its_tracks()
    {
        Compilation c = await Compile("layout-mix");
        LayoutNode grid = Node(c, "card-grid");

        Assert.Equal(LayoutKind.Grid, grid.Kind);
        Assert.NotNull(grid.Grid);
        Assert.Equal((2, 3), (grid.Grid!.Rows, grid.Grid.Columns));
        Assert.All(grid.Grid.Tracks, t => Assert.InRange(t, 383, 385));
        Assert.Equal(6, grid.OrderedChildren.Count);
        Assert.NotNull(grid.Realisation);   // T121: the choice and its reason, in layout.json
        Assert.False(string.IsNullOrWhiteSpace(grid.Realisation!.Reason));
        Assert.InRange(grid.Gaps.Column, 23, 25);
        Assert.InRange(grid.Gaps.Row, 23, 25);
    }

    // ---- layout-derived containers (T122) --------------------------------------------------------------------------------

    [Fact]
    public async Task The_card_grid_materialises_as_rows_of_columns_derived_from_its_layout_node()
    {
        Compilation c = await Compile("layout-mix");
        SemanticUiModel model = c.Run.Output.Model;
        LayoutNode grid = Node(c, "card-grid");
        Dictionary<ElementId, SemanticContainer> byId = model.Containers.ToDictionary(x => x.Id);
        SemanticContainer[] rows = [.. byId[grid.ContainerId].ChildIds.Where(byId.ContainsKey).Select(id => byId[id]).Where(x => x.Type == ContainerType.Row)];

        Assert.Equal(2, rows.Length);
        Assert.All(rows, r => Assert.Equal(3, r.ChildIds.Count));
        SemanticContainer[] columns = [.. rows.SelectMany(r => r.ChildIds).Select(id => byId[id])];
        Assert.All(columns, col => Assert.Equal(ContainerType.Column, col.Type));
        Assert.Equal(grid.OrderedChildren, columns.Select(col => Assert.Single(col.ChildIds)));

        // FR-074: every Row, Column and FlexGroup is a layout projection (a lay: node and source geometry), never an element.
        Assert.All(model.Containers.Where(x => x.Type is ContainerType.Row or ContainerType.Column or ContainerType.FlexGroup), x =>
        {
            Assert.Null(x.VomId);
            Assert.Contains(model.Layout, n => n.Id == x.LayoutNodeId);
            Assert.NotNull(x.SourceGeometry);
        });
        Assert.Empty(model.Problems());
    }

    // ---- scenario 4: independent of control types ------------------------------------------------------------------------

    [Theory]
    [InlineData("layout-mix")]
    [InlineData("projectmock")]
    public void Changing_every_control_type_with_the_geometry_fixed_leaves_layout_json_byte_identical(string golden)
    {
        Analysis a = Analyse(Path.Combine(DirOf(golden), "mockup.png"));
        ArtifactHeader header = new("r-us5-scenario4", "uxc tests", a.Model.MockupId);
        byte[] published = ArtifactSerializer.Serialize(Artifacts.Layout, header, a.Model.Layout);

        // The re-run projection reproduces the pipeline's layout.json, so the comparison below is the pipeline's.
        Assert.Equal(published, ArtifactSerializer.Serialize(Artifacts.Layout, header, Relayout(a, a.Model)));

        ControlType[] types = Enum.GetValues<ControlType>();
        SemanticUiModel changed = a.Model with
        {
            Controls = [.. a.Model.Controls.Select(ctl => ctl with { Type = types[(Array.IndexOf(types, ctl.Type) + 1) % types.Length] })],
        };
        Assert.NotEmpty(changed.Controls);
        Assert.All(changed.Controls.Zip(a.Model.Controls), p => Assert.NotEqual(p.Second.Type, p.First.Type));

        Assert.Equal(published, ArtifactSerializer.Serialize(Artifacts.Layout, header, Relayout(a, changed)));
    }

    // ---- scenario 5: overlays --------------------------------------------------------------------------------------------

    public static TheoryData<string, string> Overlays()
    {
        TheoryData<string, string> data = [];
        foreach (string golden in Us5Goldens)
        {
            foreach (ExpectedLayout l in GoldenExpectation.Load(DirOf(golden)).Layouts.Where(l => l.Kind == "AbsoluteOverlayLayout"))
            {
                data.Add(golden, l.Id!);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Overlays))]
    public async Task An_overlay_is_an_absolute_overlay_layout_of_its_own(string golden, string id)
    {
        Compilation c = await Compile(golden);
        LayoutNode overlay = Node(c, id);

        Assert.Equal(LayoutKind.AbsoluteOverlay, overlay.Kind);
        Assert.Single(overlay.OrderedChildren);
    }

    [Theory]
    [InlineData("layout-mix")]
    [InlineData("overlay-heavy")]
    public async Task The_page_stays_in_flow_and_only_the_overlays_are_positioned_absolutely(string golden)
    {
        Compilation c = await Compile(golden);
        LayoutNode page = Node(c, "page");
        int overlays = c.Expectation.Layouts.Count(l => l.Kind == "AbsoluteOverlayLayout");
        string css = await File.ReadAllTextAsync(Path.Combine(c.OutDirectory, "styles", "uxc.css"));

        Assert.Equal(LayoutKind.Vertical, page.Kind);
        Assert.DoesNotContain(c.Run.Output.Model.Layout, n => n.ContainerId == c.Run.Output.Model.Page.Id && n.Kind == LayoutKind.AbsoluteOverlay);
        Assert.InRange(Regex.Count(css, @"position:\s*absolute"), 0, overlays);
    }

    // ---- the curated projectmock -----------------------------------------------------------------------------------------

    [Fact]
    public async Task Projectmock_form_is_vertical_with_a_two_column_row_and_a_right_aligned_button_row()
    {
        Compilation c = await Compile("projectmock");
        string html = await File.ReadAllTextAsync(Path.Combine(c.OutDirectory, "index.html"));

        Assert.Equal(LayoutKind.Vertical, Node(c, "form").Kind);

        LayoutNode row = Node(c, "row-env-regions");
        Assert.Equal(LayoutKind.Horizontal, row.Kind);
        Assert.Equal(2, row.OrderedChildren.Count);
        Assert.True(Regex.Count(html, "class=\"col-12 col-md-6\"") >= 2, "the Environments | Default regions row is two col-12 col-md-6 columns");

        LayoutNode buttons = Node(c, "button-row");
        Assert.Equal(LayoutKind.Horizontal, buttons.Kind);
        Assert.Equal(Alignment.End, buttons.Alignment.Main);
    }

    // ---- scenario 4's in-process analysis --------------------------------------------------------------------------------

    private sealed record Analysis(Uxc.Vom.Vom Vom, SpatialGraph Graph, SemanticUiModel Model);

    private static readonly ConcurrentDictionary<string, Analysis> Analyses = new(StringComparer.Ordinal);

    // The pipeline's analysis stages (CompilePipeline): primitives, VOM, spatial graph, latent boundaries, containers,
    // text, layout and the semantic model; no OCR (layout reads no text).
    private static Analysis Analyse(string mockup) => Analyses.GetOrAdd(mockup, path =>
    {
        PixelMatrix matrix = new ImageIngestor().Ingest(path).Matrix;
        RegionLedger ledger = new();
        PrimitiveDetection detection = new PrimitiveDetector(new SegmentationConfig()).Detect(matrix, ledger);
        Uxc.Vom.Vom vom = new VomBuilder().Build(detection, 1);
        SpatialGraph graph = new SpatialGraphBuilder().Build(vom);
        InferenceContext context = new(vom, graph, new RelationalGeometryBuilder().Build(vom, graph), pixels: matrix);
        FeatureRegistry features = new();
        foreach (Type t in typeof(IFeatureExtractor).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false, IsPublic: true } && typeof(IFeatureExtractor).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            features.Register((IFeatureExtractor)Activator.CreateInstance(t)!);
        }

        RuleSet rules = new RuleLoader().Load([Path.Combine(TestPaths.RepositoryRoot, "rules")]);
        context = new LatentPass(features).Run(context, rules).Context;
        ContainerHierarchy containers = new ContainerInferrer(features).Run(context, rules);
        context = containers.Context;
        TextLayout text = new TextLineDetector().Detect(context.Vom, detection, matrix);
        using NoOcrRecognizer none = new();
        LayoutTree layout = Infer(context.Vom, context.Graph);
        SemanticUiModel model = new SemanticModelBuilder().Build(
            new SemanticInputs(matrix.SourceDigest, context, containers.Scoring, TextRecognition.Recognize(none, text, 0.8), text, layout, Containers: containers), ledger);
        return new Analysis(context.Vom, context.Graph, model);
    });

    // Layout inference over the fixed geometry, projected onto `model`'s containers: layout.json's payload.
    private static IReadOnlyList<LayoutNode> Relayout(Analysis a, SemanticUiModel model) =>
        SemanticModelBuilder.ProjectLayout(Infer(a.Vom, a.Graph), model, a.Vom);

    // The pipeline's layout inferrer (T120).
    private static LayoutTree Infer(Uxc.Vom.Vom vom, SpatialGraph graph) => new LayoutInferrer().Infer(vom, graph);
}
