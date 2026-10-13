using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Correction.Mappings;
using Uxc.Generation.Css;
using Uxc.Primitives;
using Uxc.Semantic.Model;
using Uxc.Testing.Builders;
using Uxc.Validation;
using Uxc.Vom;

namespace Uxc.Correction.Tests;

// The correction loop's contract (tasks.md T147; research R-012; FR-173–FR-180; SC-019):
//  - each difference category maps to the property that can fix it (Position → gap/padding, Size → width/height; and, with
//    T150, Boundary → border, Text → typography, MissingRegion → re-emit generic, UnexpectedRegion → remove);
//  - the loop stops at max iterations, at minimum improvement, on acceptance, and on a regression, which it reverts;
//  - every applied correction references the diff: id of the difference that caused it.
// The stopping cases script the similarity of each regenerated output, so each stop is exercised alone. The categories T150
// added are checked by injecting one difference (with its target, its pair kept) into the shifted scene.
public sealed class CorrectionTests
{
    private static readonly Rgba Blue = MatrixBuilder.Hex("#336699");

    private static readonly Confidence Sure = new(1, ConfidenceState.Confirmed);

    private static readonly Box A = new(10, 10, 60, 20), B = new(10, 40, 60, 20);

    private sealed class Scene
    {
        public Scene()
        {
            Source = Draw(A, B);
            Vom = new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(Source, new RegionLedger()), 1);
            ElementId VomAt(Box b) => Vom.Elements.Single(e => e.Bounds == b).Id;
            ElementId page = Vom.Root.Id.WithStage(IdStage.Sem);
            SemA = VomAt(A).WithStage(IdStage.Sem);
            SemB = VomAt(B).WithStage(IdStage.Sem);
            SemanticContainer root = new() { Id = page, VomId = Vom.Root.Id, Type = ContainerType.Page, ChildIds = [SemA, SemB], Confidence = Sure };
            Model = new SemanticUiModel
            {
                Id = "m", MockupId = "x", Page = root, Containers = [root],
                Controls =
                [
                    new SemanticControl { Id = SemA, VomId = VomAt(A), Type = ControlType.Unknown, Confidence = Sure },
                    new SemanticControl { Id = SemB, VomId = VomAt(B), Type = ControlType.Unknown, Confidence = Sure },
                ],
                Layout = [new LayoutNode { Id = new(IdStage.Lay, 0), ContainerId = page, Kind = LayoutKind.Vertical, OrderedChildren = [SemA, SemB], Confidence = Sure }],
            };

            // The render: B six pixels low and ten wider, so there are Position and Size differences to correct.
            Shifted = new ValidationEngine(UxcConfig.Default).Evaluate(Source, Vom, Draw(A, new Box(B.X, B.Y + 6, B.Width + 10, B.Height)));
        }

        public PixelMatrix Source { get; }

        public Uxc.Vom.Vom Vom { get; }

        public SemanticUiModel Model { get; }

        public ElementId SemA { get; }

        public ElementId SemB { get; }

        public ValidationEvaluation Shifted { get; }

        private static PixelMatrix Draw(Box a, Box b) =>
            new MatrixBuilder(200, 120, MatrixBuilder.White).Fill(a.X, a.Y, a.Width, a.Height, Blue).Fill(b.X, b.Y, b.Width, b.Height, Blue).Build();
    }

    // The scene's shifted evaluation, reported at `similarity` (its differences and matching unchanged, so it stays correctable).
    private static ValidationEvaluation At(ValidationEvaluation e, double similarity) =>
        e with { Measurement = e.Measurement with { Error = 1 - similarity } };

    private static UxcConfig Config(int maxIterations = 5, double minImprovement = 0.001, double threshold = 0.99) => UxcConfig.Default with
    {
        Correction = UxcConfig.Default.Correction with { MaxIterations = maxIterations, MinImprovement = minImprovement },
        Validation = UxcConfig.Default.Validation with { Threshold = threshold },
    };

    // Runs the loop from the scene at `start`, each regeneration n reported at scores[n - 1]; the output is the iteration number.
    private static async Task<CorrectionResult<int>> Scripted(Scene s, UxcConfig config, double start, params double[] scores)
    {
        int calls = 0;
        return await new CorrectionEngine(config).RunAsync(s.Model, new CorrectionAttempt<int>(At(s.Shifted, start), 0), (adjustments, n, _) =>
        {
            calls++;
            Assert.True(calls <= scores.Length, $"regenerated more often ({calls}) than scripted");
            return Task.FromResult(new CorrectionAttempt<int>(At(s.Shifted, scores[n - 1]), n));
        });
    }

    // ---- Stopping -------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_loop_stops_after_max_iterations_keeping_the_best()
    {
        CorrectionResult<int> r = await Scripted(new Scene(), Config(maxIterations: 3), 0.90, 0.91, 0.92, 0.93);

        Assert.Equal(CorrectionStop.MaxIterations, r.Stop);
        Assert.Equal([0, 1, 2, 3], r.Iterations.Select(i => i.N));
        Assert.Equal(3, r.Best.Output);
        Assert.Equal(0.93, r.Iterations[^1].Similarity);
    }

    [Fact]
    public async Task The_loop_stops_when_an_iteration_improves_by_less_than_the_minimum_and_keeps_it()
    {
        CorrectionResult<int> r = await Scripted(new Scene(), Config(minImprovement: 0.001), 0.90, 0.9005);

        Assert.Equal(CorrectionStop.MinImprovement, r.Stop);
        Assert.Equal(1, r.Best.Output);
        Assert.Equal(2, r.Iterations.Count);
    }

    [Fact]
    public async Task The_loop_stops_on_acceptance()
    {
        CorrectionResult<int> r = await Scripted(new Scene(), Config(threshold: 0.99), 0.90, 0.995);

        Assert.Equal(CorrectionStop.Accepted, r.Stop);
        Assert.Equal(1, r.Best.Output);
        Assert.Equal([0.90, 0.995], r.Iterations.Select(i => i.Similarity));
    }

    [Fact]
    public async Task An_iteration_that_lowers_similarity_stops_the_loop_and_is_reverted()
    {
        Scene s = new();
        CorrectionResult<int> r = await Scripted(s, Config(), 0.90, 0.92, 0.91);

        Assert.Equal(CorrectionStop.Regression, r.Stop);
        Assert.Equal(1, r.Best.Output);                                   // the reverted iteration 2 is never kept
        Assert.Equal([0.90, 0.92, 0.91], r.Iterations.Select(i => i.Similarity));   // but it is recorded
        IReadOnlyList<AppliedCorrection> first = GeometryMapping.Plan(s.Model, At(s.Shifted, 0.90));
        Assert.Equal(first.Count, r.Corrections.Count);                   // only iteration 1's corrections stay in effect
        Assert.Equal(GeometryMapping.Apply(new Dictionary<ElementId, StyleAdjustment>(), first), r.Adjustments);
    }

    [Fact]
    public async Task An_iteration_that_loses_a_source_region_is_reverted_even_if_it_scores_higher()
    {
        // Iteration 1 scores higher but its render misses a region the start renders: acceptance would reject it outright.
        Scene s = new();
        HardGateFailure lost = new(new ElementId(IdStage.Vom, 77), Primitives.Shapes.PrimitiveType.TextRegion, new Box(30, 70, 40, 12));
        int calls = 0;
        CorrectionResult<int> r = await new CorrectionEngine(Config()).RunAsync(s.Model, new CorrectionAttempt<int>(At(s.Shifted, 0.90), 0), (_, n, _) =>
        {
            calls++;
            ValidationEvaluation better = At(s.Shifted, 0.95);
            return Task.FromResult(new CorrectionAttempt<int>(better with { Measurement = better.Measurement with { HardGateFailures = [lost] } }, n));
        });

        Assert.Equal(CorrectionStop.Regression, r.Stop);
        Assert.Equal(0, r.Best.Output);
        Assert.Empty(r.Corrections);
        Assert.Equal(1, calls);
        Assert.Equal([0.90, 0.95], r.Iterations.Select(i => i.Similarity));   // recorded, but not kept
    }

    [Fact]
    public async Task An_accepted_output_is_not_regenerated()
    {
        CorrectionResult<int> r = await Scripted(new Scene(), Config(threshold: 0.99), 0.995);

        Assert.Equal(CorrectionStop.Accepted, r.Stop);
        Assert.Equal(0, r.Best.Output);
        Assert.Single(r.Iterations);
    }

    // ---- Every correction cites its difference (SC-019) ----------------------------------------------------------------------

    [Fact]
    public async Task Every_applied_correction_references_the_diff_id_that_caused_it()
    {
        Scene s = new();
        CorrectionResult<int> r = await Scripted(s, Config(maxIterations: 2), 0.90, 0.91, 0.92);
        HashSet<ElementId> differences = [.. s.Shifted.Measurement.Differences.Select(d => d.Id)];

        Assert.NotEmpty(r.Corrections);
        Assert.All(r.Corrections, c =>
        {
            Assert.Equal(IdStage.Diff, c.DifferenceId.Stage);
            Assert.Contains(c.DifferenceId, differences);
        });
        Assert.All(r.Iterations.Skip(1).SelectMany(i => i.CorrectionsApplied), log => Assert.Matches(@"^diff:\d{5}→sem:\d{5}\.[a-z.-]+$", log));
    }

    // ---- Category → property ------------------------------------------------------------------------------------------------

    [Fact]
    public void Position_maps_to_gap_or_padding_and_size_to_width_or_height()
    {
        Scene s = new();
        Dictionary<ElementId, DifferenceCategory> category = s.Shifted.Measurement.Differences.ToDictionary(d => d.Id, d => d.Category);
        IReadOnlyList<AppliedCorrection> plan = GeometryMapping.Plan(s.Model, s.Shifted);

        Assert.Contains(plan, c => category[c.DifferenceId] == DifferenceCategory.Position);
        Assert.Contains(plan, c => category[c.DifferenceId] == DifferenceCategory.Size);
        Assert.All(plan, c => Assert.Contains(c.Property, category[c.DifferenceId] == DifferenceCategory.Position
            ? new[] { "gap.top", "gap.left", "padding.top", "padding.left" }
            : new[] { "width", "height" }));
    }

    // One injected difference of `category` on B in the shifted scene (its pair kept, so the source values are known), with its
    // correction target; returns the corrections the loop's first iteration planned that cite it.
    // `alone`: the difference without the scene's own (its Position and Size), so no geometry correction moves B.
    private static async Task<AppliedCorrection[]> Corrections(Scene s, DifferenceCategory category, CorrectionTarget target, ElementId? sourceVom, bool alone = false)
    {
        VisualDifference difference = new()
        {
            Id = new ElementId(IdStage.Diff, 90), Category = category, Region = B, Magnitude = 0.5,
            SourceValue = sourceVom is null ? "none" : "source", GeneratedValue = "render", SourceVomId = sourceVom, CorrectionTarget = target, Resolved = false,
        };
        ValidationEvaluation start = s.Shifted with { Measurement = s.Shifted.Measurement with { Error = 0.1, Differences = [.. alone ? [] : s.Shifted.Measurement.Differences, difference] } };
        CorrectionResult<int> r = await new CorrectionEngine(Config(maxIterations: 1)).RunAsync(s.Model, new CorrectionAttempt<int>(start, 0),
            (_, n, _) => Task.FromResult(new CorrectionAttempt<int>(start with { Measurement = start.Measurement with { Error = 0.05 } }, n)));
        return [.. r.Corrections.Where(c => c.DifferenceId == difference.Id)];
    }

    private static ElementId VomOfB(Scene s) => s.Model.Controls.Single(c => c.Id == s.SemB).VomId;

    [Theory]
    [InlineData("border-color")]
    [InlineData("border-width")]
    [InlineData("border-style")]
    [InlineData("border-radius")]
    public async Task Boundary_maps_to_the_sources_border(string property)
    {
        Scene s = new();
        AppliedCorrection c = Assert.Single(await Corrections(s, DifferenceCategory.Boundary, new(s.SemB, property), VomOfB(s)));

        Assert.Equal(s.SemB, c.SemanticId);
        Assert.Equal(property, c.Property);
        StyleAdjustment a = c.Adjustment!;
        // The scene's boxes have no border: the source's border is none (widths zero) or its radii.
        Assert.True(property == "border-radius" ? a.BorderRadius is not null : a.BorderWidths is { Top: 0, Right: 0, Bottom: 0, Left: 0 }, $"{property}: {a}");
    }

    [Theory]
    [InlineData("font-size")]
    [InlineData("line-height")]
    [InlineData("text-align")]
    public async Task Text_maps_to_typography(string property)
    {
        // B renders 6 px low and 10 px wider, and nothing else moves it: line-height corrects by twice the offset; the others
        // change nothing here (same height, same left), so no correction is made for them.
        Scene s = new();
        AppliedCorrection[] corrections = await Corrections(s, DifferenceCategory.Text, new(s.SemB, property), VomOfB(s), alone: true);

        if (property == "line-height")
        {
            AppliedCorrection c = Assert.Single(corrections);
            Assert.Equal(-12, c.Adjustment!.LineHeight);
            Assert.Equal("line-height", c.Property);
        }
        else
        {
            Assert.Empty(corrections);
        }
    }

    [Fact]
    public async Task A_text_offset_the_geometry_corrections_already_close_is_not_corrected_again()
    {
        // B renders 6 px low with a Position difference: its padding moves it up 6 px. A line-height change for the same offset
        // would move the line another 6 px, past where the source draws it.
        Scene s = new();
        Assert.Empty(await Corrections(s, DifferenceCategory.Text, new(s.SemB, "line-height"), VomOfB(s)));

        IReadOnlyList<AppliedCorrection> geometry = GeometryMapping.Plan(s.Model, s.Shifted, out IReadOnlySet<(ElementId Id, bool Vertical)> placed);
        Assert.Contains(geometry, c => c.SemanticId == s.SemB && c.Property.EndsWith(".top", StringComparison.Ordinal));
        Assert.Contains((VomOfB(s), true), placed);
    }

    [Fact]
    public async Task A_missing_region_is_re_emitted_as_a_generic_region()
    {
        Scene s = new();
        AppliedCorrection c = Assert.Single(await Corrections(s, DifferenceCategory.MissingRegion, new(s.SemB, "emit-generic"), VomOfB(s)));

        Assert.Equal("emit-generic", c.Property);
        Assert.True(c.Adjustment!.EmitGeneric);
    }

    [Fact]
    public async Task An_unexpected_region_is_removed_only_from_an_element_with_no_source_match_or_link()
    {
        // A layout-derived wrapper (no VOM element, so no ledger regions) over empty space: removable. B, linked to the source: never.
        Scene s = new();
        SemanticContainer wrapper = new()
        {
            Id = new ElementId(IdStage.Sem, 900), Type = ContainerType.Row, ChildIds = [], Confidence = Sure,
            SourceGeometry = new Box(120, 80, 60, 30), LayoutNodeId = new ElementId(IdStage.Lay, 900),
        };
        Scene withWrapper = new();
        SemanticUiModel model = withWrapper.Model with
        {
            Containers = [withWrapper.Model.Page with { ChildIds = [.. withWrapper.Model.Page.ChildIds, wrapper.Id] }, wrapper],
            Page = withWrapper.Model.Page with { ChildIds = [.. withWrapper.Model.Page.ChildIds, wrapper.Id] },
        };

        AppliedCorrection removed = Assert.Single(await CorrectionsFor(withWrapper, model, new(wrapper.Id, "remove")));
        Assert.True(removed.Adjustment!.Hidden);
        Assert.Empty(await Corrections(s, DifferenceCategory.UnexpectedRegion, new(s.SemB, "remove"), sourceVom: null));
    }

    private static async Task<AppliedCorrection[]> CorrectionsFor(Scene s, SemanticUiModel model, CorrectionTarget target)
    {
        VisualDifference difference = new()
        {
            Id = new ElementId(IdStage.Diff, 91), Category = DifferenceCategory.UnexpectedRegion, Region = new Box(120, 80, 60, 30), Magnitude = 0.1,
            SourceValue = "none", GeneratedValue = "render", CorrectionTarget = target, Resolved = false,
        };
        ValidationEvaluation start = s.Shifted with { Measurement = s.Shifted.Measurement with { Error = 0.1, Differences = [.. s.Shifted.Measurement.Differences, difference] } };
        CorrectionResult<int> r = await new CorrectionEngine(Config(maxIterations: 1)).RunAsync(model, new CorrectionAttempt<int>(start, 0),
            (_, n, _) => Task.FromResult(new CorrectionAttempt<int>(start with { Measurement = start.Measurement with { Error = 0.05 } }, n)));
        return [.. r.Corrections.Where(c => c.DifferenceId == difference.Id)];
    }
}
