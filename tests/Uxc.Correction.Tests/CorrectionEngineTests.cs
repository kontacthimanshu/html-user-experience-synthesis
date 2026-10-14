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

// Baseline correction loop (tasks.md T076; research R-012). The "browser" is a flow model of the generated CSS: each
// element sits below the previous one by its source gap, plus an injected rendering bias, plus the correction's
// adjustment, exactly as the generated margins and sizes place it. Validation is the real ValidationEngine.
public sealed class CorrectionEngineTests
{
    private const int Width = 200, Height = 120;

    private static readonly Rgba Blue = MatrixBuilder.Hex("#336699"), Orange = MatrixBuilder.Hex("#FF4800");

    private static readonly Box A = new(10, 10, 60, 20), B = new(10, 40, 60, 20);

    private static readonly Confidence Sure = new(1, ConfidenceState.Confirmed);

    private sealed record Bias(int X = 0, int Y = 0, int W = 0, int H = 0);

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
        }

        public PixelMatrix Source { get; }

        public Uxc.Vom.Vom Vom { get; }

        public SemanticUiModel Model { get; }

        public ElementId SemA { get; }

        public ElementId SemB { get; }

        public int Renders { get; private set; }

        // Vertical flow on the page: A from the page top, B from A's rendered bottom.
        public (Box A, Box B) Layout(Bias biasA, Bias biasB, IReadOnlyDictionary<ElementId, StyleAdjustment> adjust)
        {
            StyleAdjustment a = adjust.GetValueOrDefault(SemA, StyleAdjustment.None), b = adjust.GetValueOrDefault(SemB, StyleAdjustment.None);
            Box ra = new(A.X + biasA.X + (int)a.Left, A.Y + biasA.Y + (int)a.Top, A.Width + biasA.W + (int)a.Width, A.Height + biasA.H + (int)a.Height);
            Box rb = new(B.X + biasB.X + (int)b.Left, ra.Bottom + (B.Y - A.Bottom) + biasB.Y + (int)b.Top, B.Width + biasB.W + (int)b.Width, B.Height + biasB.H + (int)b.Height);
            return (ra, rb);
        }

        public CorrectionAttempt<(Box, Box)> Render(Bias biasA, Bias biasB, IReadOnlyDictionary<ElementId, StyleAdjustment> adjust)
        {
            Renders++;
            (Box ra, Box rb) = Layout(biasA, biasB, adjust);
            return new(new ValidationEngine(UxcConfig.Default).Evaluate(Source, Vom, Draw(ra, rb)), (ra, rb));
        }

        public Regenerate<(Box, Box)> Regenerator(Bias biasA, Bias biasB) =>
            (adjust, _, _) => Task.FromResult(Render(biasA, biasB, adjust));

        private static PixelMatrix Draw(Box a, Box b) =>
            new MatrixBuilder(Width, Height, MatrixBuilder.White).Fill(a.X, a.Y, a.Width, a.Height, Blue).Fill(b.X, b.Y, b.Width, b.Height, Orange).Build();
    }

    private static readonly IReadOnlyDictionary<ElementId, StyleAdjustment> None = new Dictionary<ElementId, StyleAdjustment>();

    private static Task<CorrectionResult<(Box, Box)>> Run(Scene s, Bias a, Bias b, UxcConfig? config = null) =>
        new CorrectionEngine(config ?? UxcConfig.Default).RunAsync(s.Model, s.Render(a, b, None), s.Regenerator(a, b));

    [Fact]
    public void A_shift_inherited_through_the_flow_is_corrected_once_at_its_origin()
    {
        Scene s = new();
        CorrectionAttempt<(Box, Box)> initial = s.Render(new(Y: 3), new(), None);

        AppliedCorrection c = Assert.Single(GeometryMapping.Plan(s.Model, initial.Evaluation));   // B moved too, but only because A did
        Assert.Equal((s.SemA, "padding.top", -3.0), (c.SemanticId, c.Property, c.Delta));
        Assert.Contains(initial.Evaluation.Measurement.Differences, d => d.Id == c.DifferenceId && d.Category == Validation.DifferenceCategory.Position);
    }

    [Fact]
    public void A_followers_own_gap_error_is_corrected_as_its_gap()
    {
        Scene s = new();
        CorrectionAttempt<(Box, Box)> initial = s.Render(new(Y: 3), new(Y: 2), None);

        IReadOnlyList<AppliedCorrection> plan = GeometryMapping.Plan(s.Model, initial.Evaluation);
        Assert.Equal([(s.SemA, "padding.top", -3.0), (s.SemB, "gap.top", -2.0)], plan.Select(c => (c.SemanticId, c.Property, c.Delta)));
    }

    [Fact]
    public void A_size_error_corrects_the_size_and_its_followers_need_no_compensation()
    {
        Scene s = new();
        CorrectionAttempt<(Box, Box)> initial = s.Render(new(H: 4, W: -2), new(), None);

        IReadOnlyList<AppliedCorrection> plan = GeometryMapping.Plan(s.Model, initial.Evaluation);
        Assert.Equal([(s.SemA, "width", 2.0), (s.SemA, "height", -4.0)], plan.Select(c => (c.SemanticId, c.Property, c.Delta)));
    }

    [Fact]
    public async Task The_loop_stops_on_acceptance_with_the_corrected_output()
    {
        Scene s = new();
        CorrectionResult<(Box, Box)> r = await Run(s, new(Y: 3, H: 4), new(X: 2));

        Assert.Equal(CorrectionStop.Accepted, r.Stop);
        Assert.Equal((A, B), r.Best.Output);
        Assert.Equal([0, 1], r.Iterations.Select(i => i.N));
        Assert.True(r.Iterations[0].Similarity < r.Iterations[1].Similarity);
        Assert.Equal(1, r.Iterations[1].Similarity);
        Assert.Equal(r.Corrections.Select(c => c.Log), r.Iterations[1].CorrectionsApplied);
        Assert.All(r.Corrections, c => Assert.Matches(@"^diff:\d{5,}→sem:\d{5,}\.(gap|padding)\.(top|left)$|^diff:\d{5,}→sem:\d{5,}\.(width|height)$", c.Log));
        Assert.Equal(new StyleAdjustment(Top: -3, Height: -4), r.Adjustments[s.SemA]);
        Assert.Equal(new StyleAdjustment(Left: -2), r.Adjustments[s.SemB]);
    }

    [Fact]
    public async Task An_accepted_output_is_not_corrected()
    {
        Scene s = new();
        CorrectionResult<(Box, Box)> r = await Run(s, new(), new());

        Assert.Equal(CorrectionStop.Accepted, r.Stop);
        Assert.Equal(1, s.Renders);
        Assert.Empty(r.Corrections);
    }

    [Fact]
    public async Task An_iteration_that_lowers_similarity_is_reverted()
    {
        Scene s = new();
        CorrectionAttempt<(Box, Box)> initial = s.Render(new(Y: 3), new(), None);
        Regenerate<(Box, Box)> worse = (adjust, _, _) => Task.FromResult(s.Render(new(Y: 3), new(), new Dictionary<ElementId, StyleAdjustment> { [s.SemA] = new(Top: 6) }));

        CorrectionResult<(Box, Box)> r = await new CorrectionEngine(UxcConfig.Default).RunAsync(s.Model, initial, worse);

        Assert.Equal(CorrectionStop.Regression, r.Stop);
        Assert.Same(initial, r.Best);
        Assert.Empty(r.Adjustments);
        Assert.Empty(r.Corrections);
        Assert.Equal(2, r.Iterations.Count);   // the reverted iteration stays in the history
        Assert.True(r.Iterations[1].Similarity < r.Iterations[0].Similarity);
    }

    [Fact]
    public async Task The_loop_stops_when_an_iteration_improves_by_less_than_the_minimum()
    {
        Scene s = new();
        CorrectionAttempt<(Box, Box)> initial = s.Render(new(Y: 3), new(), None);
        Regenerate<(Box, Box)> stubborn = (_, _, _) => Task.FromResult(s.Render(new(Y: 3), new(), None));   // ignores every correction

        CorrectionResult<(Box, Box)> r = await new CorrectionEngine(UxcConfig.Default).RunAsync(s.Model, initial, stubborn);

        Assert.Equal(CorrectionStop.MinImprovement, r.Stop);
        Assert.Equal(2, r.Iterations.Count);
    }

    [Fact]
    public async Task The_loop_stops_after_max_iterations()
    {
        Scene s = new();
        UxcConfig config = UxcConfig.Default with { Correction = new() { MaxIterations = 3, MinImprovement = 0 } };
        CorrectionAttempt<(Box, Box)> initial = s.Render(new(Y: 3), new(), None);
        Regenerate<(Box, Box)> stubborn = (_, _, _) => Task.FromResult(s.Render(new(Y: 3), new(), None));

        CorrectionResult<(Box, Box)> r = await new CorrectionEngine(config).RunAsync(s.Model, initial, stubborn);

        Assert.Equal(CorrectionStop.MaxIterations, r.Stop);
        Assert.Equal([0, 1, 2, 3], r.Iterations.Select(i => i.N));
    }

    [Fact]
    public async Task Zero_max_iterations_disables_correction()
    {
        Scene s = new();
        CorrectionResult<(Box, Box)> r = await Run(s, new(Y: 3), new(), UxcConfig.Default with { Correction = new() { MaxIterations = 0 } });

        Assert.Equal(CorrectionStop.Disabled, r.Stop);
        Assert.Equal(1, s.Renders);
        Assert.Single(r.Iterations);
    }

    [Fact]
    public async Task The_corrected_report_records_every_iteration()
    {
        Scene s = new();
        CorrectionResult<(Box, Box)> r = await Run(s, new(Y: 3), new());
        ValidationReport report = new ValidationEngine(UxcConfig.Default).Report(r.Best.Evaluation.Measurement, "artifacts/source.pxr", "artifacts/render/page-at-source-width.pxr", r.Iterations);

        Assert.True(report.Passed);
        Assert.Equal(r.Iterations, report.Iterations);
        Assert.Empty(report.UnresolvedDifferences);
    }
}
