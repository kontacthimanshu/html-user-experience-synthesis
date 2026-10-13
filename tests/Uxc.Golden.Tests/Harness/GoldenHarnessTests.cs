using Cssimg.Pxr;
using Uxc.Core.Configuration;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Grammar.Features;
using Uxc.Grammar.Features.Geometric;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Primitives;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;
using Uxc.Spatial;
using Uxc.Testing;
using Uxc.Vom;

namespace Uxc.Golden.Tests.Harness;

// GoldenHarness (tasks.md T055). The compile pipeline arrives with US1 (T077), so these tests inject a stand-in built
// from the real projectmock VOM, ledger and scored candidates, reporting the expectation's own boxes as its output.
public sealed class GoldenHarnessTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-harness-" + Guid.NewGuid().ToString("N"));

    public GoldenHarnessTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private const string Html = """
        <!doctype html><html><head><title>p</title></head><body class="uxc-page">
        <form class="uxc-form-1"><label for="sem-00002" class="form-label">Name</label><input id="sem-00002" class="form-control uxc-textinput-3" type="text"></form>
        </body></html>
        """;

    // ---- A realistic stand-in pipeline --------------------------------------------------------------------------

    private static readonly Lazy<PipelineOutput> Projectmock = new(Build);

    private static PipelineOutput Build()
    {
        string dir = TestPaths.Curated("projectmock");
        byte[] pxr = File.ReadAllBytes(Path.Combine(dir, "source.pxr"));
        RegionLedger ledger = new();
        Uxc.Vom.Vom vom = new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(PxrDecoder.Decode(pxr), ledger), 1);
        SpatialGraph graph = new SpatialGraphBuilder().Build(vom);
        InferenceContext context = new(vom, graph, new RelationalGeometryBuilder().Build(vom, graph));
        GrammarRule rule = new()
        {
            Id = "text-input", Version = "0.0.1", Target = "TextInput", AppliesTo = [RuleTarget.RoundedRectangle],
            Requires = [new FeatureRef { Feature = "rectangleLike" }],
            Evidence = [new() { Feature = "singleLineHeight", Weight = 0.3 }, new() { Feature = "labelAbove", Weight = 0.4 }, new() { Feature = "visibleBoundary", Weight = 0.3 }],
            CounterEvidence = [new() { Feature = "centeredContent", Weight = 0.2 }],
            Thresholds = new() { Probable = 0.6, Confirmed = 0.8 },
        };
        CandidateScoring scoring = new CandidateScorer(new FeatureRegistry().RegisterGeometric()).Score([rule], context);

        // Every Confirmed winner becomes a control; every region gets a terminal disposition.
        List<SemanticControl> controls = [];
        List<SourceMapEntry> map = [];
        int n = 2;
        foreach (ElementScoring s in scoring.Elements.Where(s => s.Confidence.State == ConfidenceState.Confirmed))
        {
            ElementId sem = new(IdStage.Sem, n++);
            controls.Add(new SemanticControl { Id = sem, VomId = s.ElementId, Type = ControlType.TextInput, Confidence = s.Confidence });
            map.Add(new SourceMapEntry($"body>form>input:nth-of-type({n - 2})", null, sem, s.ElementId, vom[s.ElementId].SourceRegions));
        }

        foreach (ElementId region in ledger.Regions.Where(r => ledger.CurrentDisposition(r) == Disposition.Recognized).ToArray())
        {
            ledger.PreserveGeneric(region, new ElementId(IdStage.Sem, 1), "test");
        }

        SemanticContainer page = new() { Id = new(IdStage.Sem, 1), Type = ContainerType.Page, ChildIds = [.. controls.Select(c => c.Id)], Confidence = new(1, ConfidenceState.Confirmed) };
        GoldenExpectation e = GoldenExpectation.Load(dir);
        return new PipelineOutput
        {
            SourcePxr = pxr,
            Primitives = [.. vom.Elements.Select(el => new KeyPrimitive(el.PrimitiveType.ToString(), el.Bounds))],
            Html = Html,
            RenderPng = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3],
            Controls = [.. e.Controls.Select(c => new ActualItem(c.Type, c.Box, c.Text))],
            Containers = [.. e.Containers.Select(c => new ActualItem(c.Type, e.BoxOf(c.Id)!.Value))],
            Layouts = [.. e.Layouts.Select(l => new ActualItem(l.Kind, e.BoxOf(l)!.Value))],
            Similarity = 0.995,
            Vom = VomPayload.From(vom),
            Ledger = LedgerPayload.From(ledger),
            Candidates = CandidatesPayload.From(scoring),
            Model = new SemanticUiModel { Id = "m", MockupId = "sha256:" + new string('0', 64), Page = page, Controls = controls, Containers = [page] },
            SourceMap = map,
            StageTimings = new Dictionary<string, TimeSpan> { ["primitives"] = TimeSpan.FromMilliseconds(12) },
        };
    }

    // A copy of the curated projectmock golden (expected.json, mockup.png, source.pxr) to run and bless in isolation.
    private string Curated()
    {
        string dir = Path.Combine(_root, "projectmock");
        Directory.CreateDirectory(dir);
        foreach (string f in new[] { "expected.json", "mockup.png", "source.pxr" })
        {
            File.Copy(Path.Combine(TestPaths.Curated("projectmock"), f), Path.Combine(dir, f));
        }

        return dir;
    }

    private GoldenHarness Harness(Func<PipelineOutput, PipelineOutput>? change = null, bool bless = false) =>
        new((_, _) => Task.FromResult((change ?? (o => o))(Projectmock.Value)), bless, Path.Combine(_root, "runs"));

    // ---- Passing and reporting ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_faithful_compile_passes_provisionally_with_explicit_skips()
    {
        GoldenResult r = await Harness().RunAsync(Curated());

        Assert.True(r.Passed, string.Join("\n", r.Failures));
        Assert.True(r.Provisional);
        Assert.True(r.LedgerComplete);
        Assert.Equal((1.0, 1.0), (r.Controls.Overall.Precision, r.Controls.Overall.Recall));
        Assert.Contains(r.Notices, n => n.StartsWith("PROVISIONAL", StringComparison.Ordinal));
        Assert.Contains(r.Notices, n => n.Contains("no expected-primitives.json", StringComparison.Ordinal));
        Assert.Contains(r.Notices, n => n.Contains("no expected.html", StringComparison.Ordinal));
        Assert.Equal(SnapshotOutcome.Skipped, r.RenderSnapshot.Outcome);
        Assert.Equal(TimeSpan.FromMilliseconds(12), r.StageTimings["primitives"]);
        Assert.Contains("PASS (provisional)", r.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_pipeline_receives_the_golden_and_a_fresh_output_directory()
    {
        GoldenInput? seen = null;
        GoldenHarness harness = new((input, _) => { seen = input; return Task.FromResult(Projectmock.Value); }, bless: false, Path.Combine(_root, "runs"));
        string dir = Curated();

        await harness.RunAsync(dir);

        Assert.Equal(("projectmock", dir, Path.Combine(dir, "mockup.png"), Path.Combine(dir, "source.pxr")), (seen!.Name, seen.Directory, seen.MockupPath, seen.SourcePxrPath));
        Assert.Equal(15, seen.Expectation.Controls.Count);
        Assert.False(Directory.Exists(seen.OutputDirectory));   // a passing run's folder is removed
    }

    // ---- Expectation failures ------------------------------------------------------------------------------------

    [Fact]
    public async Task Missing_and_mistyped_controls_fail_naming_the_expectation()
    {
        GoldenResult r = await Harness(o => o with
        {
            Controls = [.. o.Controls.Where(c => c.Type != "Button").Select(c => c.Type == "TextArea" ? c with { Type = "TextInput" } : c)],
        }).RunAsync(Curated());

        Assert.False(r.Passed);
        Assert.Contains(r.Failures, f => f.StartsWith("control create (Button", StringComparison.Ordinal) && f.EndsWith("not found", StringComparison.Ordinal));
        Assert.Contains("control purpose: expected TextArea, got TextInput", r.Failures);
        Assert.Contains($"run kept for inspection: {Path.Combine(_root, "runs")}", string.Join("\n", r.Notices), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_items_asserted_at_the_story_count()
    {
        // The list box is asserted from US2: at US1 it may be anything, and containers (US4) are not yet asserted.
        GoldenResult r = await Harness(o => o with
        {
            Controls = [.. o.Controls.Select(c => c.Type == "ListBox" ? c with { Type = "Panel" } : c)],
            Containers = [o.Containers[0]],
        }).RunAsync(Curated(), UserStory.Parse("US1"));

        Assert.True(r.Passed, string.Join("\n", r.Failures));
        Assert.Equal(UserStory.Parse("US1"), r.Story);
    }

    [Fact]
    public async Task Fidelity_hard_gates_and_component_limits_fail()
    {
        GoldenResult r = await Harness(o => o with
        {
            Similarity = 0.97,
            HardGateFailures = ["px:00012 unmatched"],
            ComponentErrors = new Dictionary<string, double> { ["missingRegion"] = 0.02 },
        }).RunAsync(Curated());

        Assert.Equal(
            ["source: similarity 0.97 < minSimilarity 0.99", "source: hard gate: px:00012 unmatched", "source: missingRegion error 0.02 > max 0"],
            r.Failures);
    }

    [Fact]
    public async Task An_incomplete_ledger_fails()
    {
        GoldenResult r = await Harness(o => o with { Ledger = o.Ledger with { Complete = false, Counts = o.Ledger.Counts with { Recognized = 3 } } }).RunAsync(Curated());

        Assert.False(r.LedgerComplete);
        Assert.Contains("ledger: incomplete (3 region(s) without a terminal disposition)", r.Failures);
    }

    // ---- Invariants ------------------------------------------------------------------------------------------------

    [Fact]
    public void Sc002_a_specialised_control_without_evidence_fails_but_an_override_does_not()
    {
        PipelineOutput p = Projectmock.Value;
        ElementId orphan = p.Vom.Elements.First(e => !p.Candidates.ByElement.ContainsKey(e.Id)).Id;
        SemanticControl unexplained = new() { Id = new(IdStage.Sem, 90), VomId = orphan, Type = ControlType.Button, Confidence = new(0.9, ConfidenceState.Confirmed) };
        SemanticControl overridden = unexplained with { Id = new(IdStage.Sem, 91), Confidence = Confidence.FromOverride() };

        string[] failures = [.. GoldenHarness.SpecialisedControlsCarryEvidence(p with { Model = p.Model with { Controls = [.. p.Model.Controls, unexplained, overridden] } })];

        Assert.Equal([$"SC-002: sem:00090 (Button) from {orphan} has no inspectable evidence in candidates.json"], failures);
        Assert.Empty(GoldenHarness.SpecialisedControlsCarryEvidence(p));
        Assert.NotEmpty(p.Model.Controls);   // the check is not vacuous: real Confirmed controls carry evidence
    }

    [Fact]
    public void Sc025_every_source_map_entry_resolves_to_ledgered_regions_of_its_element()
    {
        PipelineOutput p = Projectmock.Value;
        SourceMapEntry good = p.SourceMap[0];
        ElementId otherRegion = p.Vom.Elements.First(e => e.Id != good.VomId && e.SourceRegions.Count > 0).SourceRegions[0];
        SourceMapEntry[] bad =
        [
            good with { Node = "a", SemanticId = new(IdStage.Sem, 999) },
            good with { Node = "b", VomId = new(IdStage.Vom, 99999) },
            good with { Node = "c", RegionIds = [otherRegion] },
            good with { Node = "d", RegionIds = [] },
        ];

        string[] failures = [.. GoldenHarness.SourceMapResolves(p with { SourceMap = bad })];

        Assert.Empty(GoldenHarness.SourceMapResolves(p));
        Assert.NotEmpty(p.SourceMap);
        Assert.Equal(4, failures.Length);
        Assert.Collection(failures,
            f => Assert.Contains("a → sem:00999 is not in the semantic model", f, StringComparison.Ordinal),
            f => Assert.Contains("b → vom:99999 is not in the VOM", f, StringComparison.Ordinal),
            f => Assert.Contains($"→ {otherRegion} does not resolve", f, StringComparison.Ordinal),
            f => Assert.Contains("d → ", f, StringComparison.Ordinal));
    }

    // ---- Bless mode and snapshots ------------------------------------------------------------------------------

    [Fact]
    public async Task Blessing_a_curated_golden_writes_snapshots_but_never_its_owner_supplied_inputs()
    {
        string dir = Curated();
        byte[] pxr = File.ReadAllBytes(Path.Combine(dir, "source.pxr")), mockup = File.ReadAllBytes(Path.Combine(dir, "mockup.png"));

        GoldenResult r = await Harness(o => o with { SourcePxr = [1, 2, 3] }, bless: true).RunAsync(dir);

        Assert.Contains(Path.Combine(dir, "expected-primitives.json"), r.Blessed);
        Assert.Contains(Path.Combine(dir, "expected.html"), r.Blessed);
        Assert.Equal(pxr, File.ReadAllBytes(Path.Combine(dir, "source.pxr")));
        Assert.Equal(mockup, File.ReadAllBytes(Path.Combine(dir, "mockup.png")));
        if (RenderSnapshot.CurrentPlatform is string platform)
        {
            Assert.Contains(Path.Combine(dir, RenderSnapshot.FileName(platform)), r.Blessed);
            Assert.All(RenderSnapshot.Platforms.Where(p => p != platform), p => Assert.False(File.Exists(Path.Combine(dir, RenderSnapshot.FileName(p)))));
        }

        Assert.StartsWith("body.uxc-page\n  form.uxc-form\n", File.ReadAllText(Path.Combine(dir, "expected.html")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Blessing_a_synthetic_golden_also_writes_source_pxr()
    {
        string dir = Curated();
        File.Delete(Path.Combine(dir, "source.pxr"));
        File.WriteAllText(Path.Combine(dir, "fixture.html"), "<!doctype html><meta name=\"uxc-viewport\" content=\"1099x913\">");

        GoldenResult r = await Harness(bless: true).RunAsync(dir);

        Assert.Contains(Path.Combine(dir, "source.pxr"), r.Blessed);
        Assert.Equal(Projectmock.Value.SourcePxr, File.ReadAllBytes(Path.Combine(dir, "source.pxr")));
    }

    [Fact]
    public async Task After_blessing_the_snapshots_are_compared_and_drift_fails()
    {
        string dir = Curated();
        await Harness(bless: true).RunAsync(dir);

        GoldenResult same = await Harness().RunAsync(dir);
        GoldenResult drifted = await Harness(o => o with
        {
            Html = o.Html.Replace("<form", "<div class=\"row\"><form", StringComparison.Ordinal),
            Primitives = [.. o.Primitives, .. o.Primitives.Where(p => p.Type == "TextRegion").Take(10)],
        }).RunAsync(dir);

        Assert.True(same.Passed, string.Join("\n", same.Failures));
        Assert.DoesNotContain(same.Notices, n => n.Contains("expected-primitives.json", StringComparison.Ordinal) || n.Contains("expected.html", StringComparison.Ordinal));
        Assert.Contains(drifted.Failures, f => f.StartsWith("html: structure differs from expected.html at line 2", StringComparison.Ordinal));
        Assert.Contains(drifted.Failures, f => f.StartsWith("primitives: TextRegion:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0.9995, true)]
    [InlineData(0.99, false)]
    public async Task The_platform_render_snapshot_is_compared_with_the_pipelines_comparer(double similarity, bool passes)
    {
        if (RenderSnapshot.CurrentPlatform is null)
        {
            return;   // not a CI platform: covered by the skip notice test above
        }

        string dir = Curated();
        await Harness(bless: true).RunAsync(dir);
        string? compared = null;

        GoldenResult r = await Harness(o => o with { CompareRender = path => { compared = path; return new RenderScore(similarity, []); } }).RunAsync(dir);

        Assert.Equal(Path.Combine(dir, RenderSnapshot.FileName(RenderSnapshot.CurrentPlatform)), compared);
        Assert.Equal(passes ? SnapshotOutcome.Passed : SnapshotOutcome.Failed, r.RenderSnapshot.Outcome);
        Assert.Equal(passes, r.Passed);
    }

    // ---- Incomplete goldens ------------------------------------------------------------------------------------

    [Fact]
    public async Task A_golden_without_its_inputs_is_refused()
    {
        string noMockup = Curated();
        File.Delete(Path.Combine(noMockup, "mockup.png"));
        string curatedWithoutPxr = Path.Combine(_root, "second");
        Directory.CreateDirectory(curatedWithoutPxr);
        File.Copy(Path.Combine(TestPaths.Curated("projectmock"), "expected.json"), Path.Combine(curatedWithoutPxr, "expected.json"));
        File.Copy(Path.Combine(TestPaths.Curated("projectmock"), "mockup.png"), Path.Combine(curatedWithoutPxr, "mockup.png"));

        await Assert.ThrowsAsync<InvalidDataException>(() => Harness().RunAsync(noMockup));
        InvalidDataException e = await Assert.ThrowsAsync<InvalidDataException>(() => Harness().RunAsync(curatedWithoutPxr));
        Assert.Contains("must supply its source.pxr", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Bless_mode_follows_the_environment_variable_unless_set_explicitly()
    {
        Assert.Equal(Environment.GetEnvironmentVariable(GoldenHarness.BlessVariable) == "1", new GoldenHarness((_, _) => Task.FromResult(Projectmock.Value)).Blessing);
        Assert.True(Harness(bless: true).Blessing);
        Assert.False(Harness(bless: false).Blessing);
    }
}
