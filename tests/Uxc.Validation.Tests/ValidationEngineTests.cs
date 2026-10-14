using System.Text;
using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Ledger;
using Uxc.Primitives;
using Uxc.Semantic.Serialization;
using Uxc.Testing.Builders;
using Uxc.Validation.Matching;
using Uxc.Vom;

namespace Uxc.Validation.Tests;

// Baseline validation (tasks.md T075; research R-011): synthetic source and "render" matrices, compared without a
// browser through ValidationEngine.Evaluate.
public sealed class ValidationEngineTests
{
    private static readonly ArtifactHeader Header = new("r-test", "uxc 0.1.0", "sha256:" + new string('a', 64));

    private static readonly Rgba Blue = MatrixBuilder.Hex("#336699"), Orange = MatrixBuilder.Hex("#FF4800");

    private static readonly ValidationEngine Engine = new(UxcConfig.Default);

    private static PixelMatrix Page(params (int X, int Y, int W, int H, Rgba Color)[] boxes)
    {
        MatrixBuilder b = new(200, 120, MatrixBuilder.White);
        foreach ((int x, int y, int w, int h, Rgba c) in boxes)
        {
            b.Fill(x, y, w, h, c);
        }

        return b.Build();
    }

    private static Uxc.Vom.Vom VomOf(PixelMatrix m) => new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(m, new RegionLedger()), 1);

    private static ErrorMeasurement Measure(PixelMatrix source, PixelMatrix render) => Engine.Evaluate(source, VomOf(source), render).Measurement;

    [Fact]
    public void An_identical_render_scores_one_and_passes()
    {
        PixelMatrix source = Page((10, 10, 60, 30, Blue), (100, 50, 40, 40, Orange));
        ErrorMeasurement m = Measure(source, source);

        Assert.Equal(ErrorComponents.Zero, m.Components);
        Assert.Equal(1, m.VisualSimilarity);
        Assert.Empty(m.HardGateFailures);
        Assert.Empty(m.Differences);

        ValidationReport report = Engine.Report(m, "artifacts/source.pxr", "artifacts/render/page-at-source-width.pxr");
        Assert.True(report.Passed);
        Assert.True(report.Validated);
        Assert.Equal(0.99, report.Threshold);
        Assert.Equal(ValidationReport.DisclaimerText, report.Disclaimer);
        Assert.Equal([new ValidationIteration(0, 1, [])], report.Iterations, (a, b) => a.N == b.N && a.Similarity == b.Similarity && a.CorrectionsApplied.Count == b.CorrectionsApplied.Count);
    }

    [Fact]
    public void A_shifted_element_gives_position_and_colour_error_and_a_position_difference()
    {
        PixelMatrix source = Page((10, 10, 60, 30, Blue));
        PixelMatrix render = Page((14, 10, 60, 30, Blue));
        ErrorMeasurement m = Measure(source, render);

        Assert.True(m.Components.Position > 0);
        Assert.True(m.Components.Color > 0);
        Assert.Equal(0, m.Components.Size);
        Assert.Equal(0, m.Components.MissingRegion);
        Assert.Empty(m.HardGateFailures);
        VisualDifference d = Assert.Single(m.Differences);
        Assert.Equal(DifferenceCategory.Position, d.Category);
        Assert.Equal("x=10 y=10", d.SourceValue);
        Assert.Equal("x=14 y=10", d.GeneratedValue);
        Assert.StartsWith("diff:", d.Id.Value, StringComparison.Ordinal);
        Assert.True(m.VisualSimilarity < 1);
    }

    [Fact]
    public void A_resized_element_gives_size_error_and_a_size_difference()
    {
        ErrorMeasurement m = Measure(Page((10, 10, 60, 30, Blue)), Page((10, 10, 66, 30, Blue)));

        Assert.True(m.Components.Size > 0);
        Assert.Contains(m.Differences, d => d.Category == DifferenceCategory.Size && d.SourceValue == "w=60 h=30" && d.GeneratedValue == "w=66 h=30");
    }

    [Fact]
    public void A_missing_element_fails_the_hard_gate_even_with_high_similarity()
    {
        PixelMatrix source = Page((10, 10, 60, 30, Blue), (150, 100, 4, 4, Orange));
        PixelMatrix render = Page((10, 10, 60, 30, Blue));
        ErrorMeasurement m = Measure(source, render);

        HardGateFailure f = Assert.Single(m.HardGateFailures);
        Assert.Equal(new Uxc.Core.Geometry.Box(150, 100, 4, 4), f.Region);
        Assert.True(m.Components.MissingRegion > 0);
        Assert.Contains(m.Differences, d => d.Category == DifferenceCategory.MissingRegion && d.SourceVomId == f.VomId);

        ValidationReport report = Engine.Report(m, "artifacts/source.pxr", "artifacts/render/page-at-source-width.pxr");
        Assert.True(report.VisualSimilarity >= report.Threshold, "the case under test: the score alone would pass");
        Assert.False(report.Passed);
    }

    [Fact]
    public void Colour_differences_below_the_antialiasing_floor_are_ignored()
    {
        PixelMatrix source = Page((10, 10, 60, 30, Blue));
        PixelMatrix render = Page((10, 10, 60, 30, MatrixBuilder.Hex("#336698")));   // ΔE00 well below 1

        Assert.Equal(0, ErrorModel.ColorError(source, render, aaFloorDeltaE: 1.0));
        Assert.True(ErrorModel.ColorError(source, render, aaFloorDeltaE: 0) > 0);
    }

    [Fact]
    public void Every_component_carries_its_configured_weight_so_the_reported_formula_holds()
    {
        // T148: all seven components are measured; the report's weights are the configured ones.
        ErrorMeasurement m = Measure(Page((10, 10, 60, 30, Blue)), Page((14, 12, 64, 30, Blue)));
        ErrorComponents w = m.Weights, c = m.Components;
        ErrorWeights configured = UxcConfig.Default.Validation.Weights;

        Assert.Equal((configured.Boundary, configured.Text, configured.UnexpectedRegion), (w.Boundary, w.Text, w.UnexpectedRegion));
        double sum = w.Color + w.Position + w.Size + w.Boundary + w.Text + w.MissingRegion + w.UnexpectedRegion;
        double e = ((w.Color * c.Color) + (w.Position * c.Position) + (w.Size * c.Size) + (w.Boundary * c.Boundary) + (w.Text * c.Text)
            + (w.MissingRegion * c.MissingRegion) + (w.UnexpectedRegion * c.UnexpectedRegion)) / sum;
        Assert.Equal(e, m.Error, 12);
    }

    [Fact]
    public void The_matcher_prefers_the_overlapping_element_of_the_same_colour()
    {
        PixelMatrix source = Page((10, 10, 60, 30, Blue));
        PixelMatrix render = Page((12, 10, 60, 30, Orange), (100, 10, 60, 30, Blue));
        VomMatching matching = VomMatcher.Match(VomOf(source), VomOf(render));

        VomPair pair = Assert.Single(matching.Pairs);
        Assert.Equal(new Uxc.Core.Geometry.Box(12, 10, 60, 30), pair.Render.Bounds);   // the only one overlapping enough
        Assert.Single(matching.UnmatchedRender);
    }

    [Fact]
    public void The_hungarian_assignment_finds_the_minimum_cost()
    {
        double[,] cost = { { 4, 1, 3 }, { 2, 0, 5 }, { 3, 2, 2 } };
        int[] assigned = HungarianAssignment.Solve(cost);

        Assert.Equal([1, 0, 2], assigned);   // 1 + 2 + 2 = 5, the optimum
    }

    [Fact]
    public void The_report_round_trips_byte_for_byte_and_is_deterministic()
    {
        PixelMatrix source = Page((10, 10, 60, 30, Blue), (150, 100, 4, 4, Orange));
        PixelMatrix render = Page((14, 10, 60, 30, Blue));
        byte[] first = ValidationReportArtifact.Serialize(Header, Engine.Report(Measure(source, render), "artifacts/source.pxr", "artifacts/render/page-at-source-width.pxr"));
        byte[] second = ValidationReportArtifact.Serialize(Header, Engine.Report(Measure(source, render), "artifacts/source.pxr", "artifacts/render/page-at-source-width.pxr"));
        Assert.Equal(first, second);

        string json = Encoding.UTF8.GetString(first);
        Assert.Contains("\"schema\": \"uxc/validation-report@1\"", json, StringComparison.Ordinal);
        Assert.Contains("\"disclaimer\": \"Visual similarity is a measured score, not a claim of perceptual equivalence.\"", json, StringComparison.Ordinal);
        Assert.Equal(first, ValidationReportArtifact.Serialize(Header, ValidationReportArtifact.Deserialize(json).Payload));
    }

    [Fact]
    public void A_not_validated_report_never_passes_and_carries_the_notice()
    {
        ValidationReport report = Engine.NotValidated("artifacts/source.pxr");
        string json = Encoding.UTF8.GetString(ValidationReportArtifact.Serialize(Header, report));

        Assert.False(report.Passed);
        Assert.False(report.Validated);
        Assert.StartsWith("NOT VALIDATED", report.Notice, StringComparison.Ordinal);
        Assert.DoesNotContain("renderPxr", json, StringComparison.Ordinal);
        Assert.Equal(json, Encoding.UTF8.GetString(ValidationReportArtifact.Serialize(Header, ValidationReportArtifact.Deserialize(json).Payload)));
    }

    [Fact]
    public void Unknown_report_fields_are_refused()
    {
        string json = Encoding.UTF8.GetString(ValidationReportArtifact.Serialize(Header, Engine.NotValidated("artifacts/source.pxr")))
            .Replace("\"passed\":", "\"surprise\": 1,\n    \"passed\":", StringComparison.Ordinal);

        Assert.Throws<Uxc.Core.Serialization.CanonicalJsonException>(() => ValidationReportArtifact.Deserialize(json));
    }

    [Fact]
    public void A_curated_mockup_compared_with_itself_matches_every_element()
    {
        PixelMatrix source = Cssimg.Pxr.PxrDecoder.Decode(File.ReadAllBytes(Path.Combine(Uxc.Testing.TestPaths.Curated("projectmock"), "source.pxr")));
        Uxc.Vom.Vom vom = VomOf(source);
        ValidationEvaluation e = Engine.Evaluate(source, vom, source);

        Assert.Equal(VomMatcher.Comparable(vom).Length, e.Matching.Pairs.Count);
        Assert.All(e.Matching.Pairs, p => Assert.Equal(p.Source.Bounds, p.Render.Bounds));
        Assert.Equal(1, e.Measurement.VisualSimilarity);
        Assert.Empty(e.Measurement.HardGateFailures);
    }

    [Fact]
    public void The_source_viewport_is_the_matrix_in_css_px_at_the_scale_factor()
    {
        (Rendering.Viewport viewport, double dsf) = ValidationEngine.SourceViewport(new MatrixBuilder(400, 240, MatrixBuilder.White).Build(), 2);

        Assert.Equal(new Rendering.Viewport(200, 120), viewport);
        Assert.Equal(2, dsf);
    }
}
