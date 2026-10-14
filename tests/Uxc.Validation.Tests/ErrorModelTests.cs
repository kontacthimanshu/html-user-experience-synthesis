using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Ledger;
using Uxc.Ingestion;
using Uxc.Primitives;
using Uxc.Testing;
using Uxc.Testing.Builders;
using Uxc.Validation.Matching;
using Uxc.Vom;

namespace Uxc.Validation.Tests;

// The error model's formulas (tasks.md T146; research R-011): each component recomputed independently from the matcher's
// pairs (or from the pixels) and compared with what ErrorModel reports; the weight normalisation E = Σwₖ·Eₖ / Σwₖ; the
// threshold comparison on the reported (four-decimal) score with the hard gate; and the disclaimer.
//
// BoundaryError, TextError and UnexpectedRegionError and the use of all seven weights arrive with T148: those cases carry the
// trait Story=US11 (test-first) and fail until then.
public sealed class ErrorModelTests
{
    private static readonly Rgba White = MatrixBuilder.White, Blue = MatrixBuilder.Hex("#336699"), Grey = MatrixBuilder.Hex("#ADB5BD"), Red = MatrixBuilder.Hex("#DC3545");

    private static Uxc.Vom.Vom VomOf(PixelMatrix m) => new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(m, new RegionLedger()), 1);

    private static ValidationEvaluation Evaluate(PixelMatrix source, PixelMatrix render, UxcConfig? config = null) =>
        new ValidationEngine(config ?? UxcConfig.Default).Evaluate(source, VomOf(source), render);

    // A page of filled boxes, each optionally with a border.
    private static PixelMatrix Page(params (int X, int Y, int W, int H, Rgba Fill, Rgba? Border)[] boxes)
    {
        MatrixBuilder b = new(400, 240, White);
        foreach ((int x, int y, int w, int h, Rgba fill, Rgba? border) in boxes)
        {
            b.Fill(x, y, w, h, fill);
            if (border is Rgba edge)
            {
                b.Border(x, y, w, h, edge, 2);
            }
        }

        return b.Build();
    }

    private static PixelMatrix Uniform(int w, int h, Rgba colour) => new MatrixBuilder(w, h, colour).Build();

    private static Color ColourOf(Rgba p) => new(p.R, p.G, p.B);

    // ---- ColorError -------------------------------------------------------------------------------------------------------------

    [Fact]
    public void What_lies_within_a_text_line_is_part_of_it_not_an_element_to_match()
    {
        // login-basic's email hint: its touching letters enclose a patch of the field's white, an element of its own in the
        // source that the render draws differently. The line is matched whole; the patch is no missing region.
        PixelMatrix source = new ImageIngestor().Ingest(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic", "mockup.png")).Matrix;
        Uxc.Vom.Vom vom = VomOf(source);
        VomElement line = vom.Elements.Single(e => e.PrimitiveType == Primitives.Shapes.PrimitiveType.TextRegion && e.Bounds.Contains(new Uxc.Core.Geometry.Box(500, 362, 10, 8)));
        VomElement[] inside = [.. vom.Elements.Where(e => e.ParentId == line.Id)];

        VomElement[] comparable = VomMatcher.Comparable(vom);

        Assert.NotEmpty(inside);
        Assert.Contains(line, comparable);
        Assert.DoesNotContain(comparable, e => inside.Contains(e));
        Assert.DoesNotContain(VomMatcher.Match(vom, vom).UnmatchedSource, e => inside.Contains(e));
    }

    [Fact]
    public void A_masked_value_is_compared_whole_not_dot_by_dot()
    {
        // login-basic's password dots: sub-pixel fringes join some into pairs in the source, which the browser's own bullets do
        // not repeat. Given the mask's area, no dot is matched alone, on either side, so none is reported missing.
        PixelMatrix source = new ImageIngestor().Ingest(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic", "mockup.png")).Matrix;
        Uxc.Vom.Vom vom = VomOf(source);
        Uxc.Core.Geometry.Box mask = new(484, 444, 46, 6);
        VomElement[] dots = [.. VomMatcher.Comparable(vom).Where(e => mask.Contains(e.Bounds))];
        Uxc.Vom.Vom blank = VomOf(new MatrixBuilder(source.Width, source.Height, White).Border(471, 429, 340, 38, Grey).Build());   // the field without its dots

        Assert.True(dots.Length >= 2, $"{dots.Length} dot elements");
        Assert.Contains(VomMatcher.Match(vom, blank).UnmatchedSource, e => dots.Contains(e));
        VomMatching whole = VomMatcher.Match(vom, blank, [mask]);
        Assert.DoesNotContain(whole.UnmatchedSource, e => dots.Contains(e));
        Assert.DoesNotContain(whole.Pairs, p => dots.Contains(p.Source));
        Assert.DoesNotContain(VomMatcher.Match(blank, vom, [mask]).UnmatchedRender, e => dots.Contains(e));
    }

    [Fact]
    public void Color_error_is_the_mean_of_capped_delta_e_over_twenty()
    {
        // 10 of 100 pixels white → blue: ΔE00 far above the cap of 20, so each counts 1.
        PixelMatrix source = Uniform(10, 10, White);
        PixelMatrix render = new MatrixBuilder(10, 10, White).Fill(0, 0, 10, 1, Blue).Build();
        Assert.Equal(0.1, ErrorModel.ColorError(source, render, 1.0), 12);

        // 10 pixels white → light grey: each counts min(ΔE00, 20) / 20.
        double deltaE = DeltaE.Ciede2000(ColourOf(White), ColourOf(Grey));
        PixelMatrix grey = new MatrixBuilder(10, 10, White).Fill(0, 0, 10, 1, Grey).Build();
        Assert.Equal(10 * Math.Min(deltaE, VomMatcher.ColorCap) / VomMatcher.ColorCap / 100, ErrorModel.ColorError(source, grey, 1.0), 12);
    }

    [Fact]
    public void Color_differences_under_the_antialiasing_floor_count_zero_and_at_it_count()
    {
        PixelMatrix source = Uniform(10, 10, White);
        PixelMatrix render = new MatrixBuilder(10, 10, White).Fill(0, 0, 10, 10, Grey).Build();
        double deltaE = DeltaE.Ciede2000(ColourOf(White), ColourOf(Grey));

        Assert.Equal(0, ErrorModel.ColorError(source, render, deltaE + 0.01));
        Assert.Equal(Math.Min(deltaE, VomMatcher.ColorCap) / VomMatcher.ColorCap, ErrorModel.ColorError(source, render, deltaE), 12);
    }

    [Fact]
    public void A_pixel_present_in_only_one_matrix_counts_one()
    {
        // 10×10 against 10×12 of the same colour: the 20 extra pixels of 120 are wholly wrong.
        Assert.Equal(20.0 / 120, ErrorModel.ColorError(Uniform(10, 10, White), Uniform(10, 12, White), 1.0), 12);
    }

    // ---- PositionError, SizeError (from the matched pairs) ---------------------------------------------------------------------

    private static PixelMatrix Two(int dx = 0, int dw = 0) => Page((40, 40, 120, 60, Blue, null), (220 + dx, 120, 120 + dw, 60, Blue, null));

    [Fact]
    public void Position_error_is_the_area_weighted_mean_centroid_offset_over_the_source_diagonal_capped_at_one()
    {
        ValidationEvaluation e = Evaluate(Two(), Two(dx: 9));
        double weight = 0, sum = 0;
        foreach (VomPair p in e.Matching.Pairs)
        {
            double sx = p.Source.Bounds.X + (p.Source.Bounds.Width / 2.0), sy = p.Source.Bounds.Y + (p.Source.Bounds.Height / 2.0);
            double rx = p.Render.Bounds.X + (p.Render.Bounds.Width / 2.0), ry = p.Render.Bounds.Y + (p.Render.Bounds.Height / 2.0);
            double diagonal = Math.Sqrt((p.Source.Bounds.Width * (double)p.Source.Bounds.Width) + (p.Source.Bounds.Height * (double)p.Source.Bounds.Height));
            weight += p.Source.Bounds.Area;
            sum += p.Source.Bounds.Area * Math.Min(1, Math.Sqrt(((rx - sx) * (rx - sx)) + ((ry - sy) * (ry - sy))) / diagonal);
        }

        Assert.True(e.Measurement.Components.Position > 0);
        Assert.Equal(sum / weight, e.Measurement.Components.Position, 9);
    }

    [Fact]
    public void Size_error_is_the_area_weighted_mean_relative_width_and_height_change_capped_at_one()
    {
        ValidationEvaluation e = Evaluate(Two(), Two(dw: 30));
        double weight = 0, sum = 0;
        foreach (VomPair p in e.Matching.Pairs)
        {
            double dw = Math.Abs(p.Render.Bounds.Width - p.Source.Bounds.Width) / (double)p.Source.Bounds.Width;
            double dh = Math.Abs(p.Render.Bounds.Height - p.Source.Bounds.Height) / (double)p.Source.Bounds.Height;
            weight += p.Source.Bounds.Area;
            sum += p.Source.Bounds.Area * Math.Min(1, (dw + dh) / 2);
        }

        Assert.True(e.Measurement.Components.Size > 0);
        Assert.Equal(sum / weight, e.Measurement.Components.Size, 9);
    }

    // ---- MissingRegionError -----------------------------------------------------------------------------------------------------

    [Fact]
    public void Missing_region_error_is_the_unmatched_meaningful_source_area_over_the_meaningful_source_area()
    {
        PixelMatrix source = Two(), render = Page((40, 40, 120, 60, Blue, null));
        Uxc.Vom.Vom vom = VomOf(source);
        double minArea = UxcConfig.Default.Segmentation.MinRegionArea;
        VomElement[] meaningful = [.. VomMatcher.Comparable(vom).Where(x => x.Bounds.Area >= minArea)];

        ValidationEvaluation e = new ValidationEngine(UxcConfig.Default).Evaluate(source, vom, render);
        double missing = e.Matching.UnmatchedSource.Where(x => x.Bounds.Area >= minArea).Sum(x => (double)x.Bounds.Area);

        Assert.True(missing > 0);
        Assert.Equal(missing / meaningful.Sum(x => (double)x.Bounds.Area), e.Measurement.Components.MissingRegion, 9);
        Assert.Equal(e.Matching.UnmatchedSource.Count(x => x.Bounds.Area >= minArea), e.Measurement.HardGateFailures.Count);
    }

    // An unmatched source region whose pixels the render draws (the render's segmentation joined it to a neighbour through a
    // corner a level or two off) is not missing; dropped content changes more than 2 % of its perimeter in pixels.
    [Fact]
    public void A_region_the_render_draws_although_unmatched_is_not_missing()
    {
        Core.Geometry.Box row = new(40, 40, 300, 50);
        PixelMatrix source = Page((40, 40, 300, 50, Blue, null));

        Rgba nearlyBlue = new((byte)(Blue.R + 2), Blue.G, Blue.B, 255);   // a corner pixel a couple of levels off, as AA differs
        PixelMatrix corners = new MatrixBuilder(400, 240, White).Fill(40, 40, 300, 50, Blue)
            .Fill(40, 40, 1, 1, nearlyBlue).Fill(339, 40, 1, 1, nearlyBlue).Fill(40, 89, 1, 1, nearlyBlue).Fill(339, 89, 1, 1, nearlyBlue).Build();
        Assert.True(ErrorModel.Reproduced(source, source, row, 1.0));
        Assert.True(ErrorModel.Reproduced(source, corners, row, 1.0));

        Assert.False(ErrorModel.Reproduced(source, Page(), row, 1.0), "a dropped box changes every pixel");
        PixelMatrix bordered = Page((40, 40, 300, 50, White, Grey));
        Assert.False(ErrorModel.Reproduced(bordered, Page(), row, 1.0), "a dropped faint box changes its whole border");
        Assert.False(ErrorModel.Reproduced(source, source, new Core.Geometry.Box(390, 230, 20, 20), 1.0), "a box off the render is not drawn");
    }

    // ---- BoundaryError, TextError, UnexpectedRegionError (T148) ---------------------------------------------------------------

    [Fact]
    [Trait("Story", "US11")]
    public void Boundary_error_is_the_rate_of_matched_elements_whose_border_differs()
    {
        // Two bordered boxes; the render recolours one border (same geometry, so both stay matched).
        PixelMatrix source = Page((40, 40, 120, 60, White, Grey), (220, 120, 120, 60, White, Grey));
        PixelMatrix render = Page((40, 40, 120, 60, White, Grey), (220, 120, 120, 60, White, Red));

        ValidationEvaluation same = Evaluate(source, source), changed = Evaluate(source, render);

        Assert.Equal(0, same.Measurement.Components.Boundary);
        Assert.Equal(1.0 / changed.Matching.Pairs.Count, changed.Measurement.Components.Boundary, 9);
    }

    [Fact]
    [Trait("Story", "US11")]
    public void Text_error_is_one_minus_the_mean_glyph_mask_iou_of_matched_text()
    {
        PixelMatrix source = new ImageIngestor().Ingest(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic", "mockup.png")).Matrix;
        Uxc.Vom.Vom vom = VomOf(source);
        VomElement line = vom.Elements.Where(x => x.PrimitiveType == Primitives.Shapes.PrimitiveType.TextRegion).OrderByDescending(x => x.Bounds.Area).First();

        // The same text two pixels lower inside its own box: still matched, its glyph mask overlaps only partly.
        Rgba[] pixels = new Rgba[source.Width * source.Height];
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                bool inside = line.Bounds.Contains(x, y);
                pixels[(y * source.Width) + x] = inside && y >= line.Bounds.Y + 2 ? source[x, y - 2] : inside ? source[x, line.Bounds.Y] : source[x, y];
            }
        }

        PixelMatrix render = new(source.Width, source.Height, pixels, source.SourceDigest, "uxc-tests/text-shift");
        ValidationEngine engine = new(UxcConfig.Default);

        Assert.Equal(0, engine.Evaluate(source, vom, source).Measurement.Components.Text);
        Assert.InRange(engine.Evaluate(source, vom, render).Measurement.Components.Text, 1e-6, 1);
    }

    [Fact]
    [Trait("Story", "US11")]
    public void Unexpected_region_error_is_the_unmatched_render_area_over_the_page_area()
    {
        PixelMatrix source = Page((40, 40, 120, 60, Blue, null));
        PixelMatrix render = Page((40, 40, 120, 60, Blue, null), (220, 120, 100, 50, Red, null));

        ValidationEvaluation e = Evaluate(source, render);
        double unmatched = e.Matching.UnmatchedRender.Sum(x => (double)x.Bounds.Area);

        Assert.True(unmatched > 0);
        Assert.Equal(unmatched / (400.0 * 240), e.Measurement.Components.UnexpectedRegion, 9);
        Assert.Equal(0, Evaluate(source, source).Measurement.Components.UnexpectedRegion);
    }

    [Fact]
    [Trait("Story", "US11")]
    public void Every_component_is_weighted_by_its_configured_default()
    {
        ErrorComponents w = Evaluate(Two(), Two()).Measurement.Weights;
        ErrorWeights d = UxcConfig.Default.Validation.Weights;

        Assert.Equal((d.Color, d.Position, d.Size, d.Boundary, d.Text, d.MissingRegion, d.UnexpectedRegion),
            (w.Color, w.Position, w.Size, w.Boundary, w.Text, w.MissingRegion, w.UnexpectedRegion));
        Assert.Equal((0.30, 0.15, 0.15, 0.10, 0.10, 0.15, 0.05), (d.Color, d.Position, d.Size, d.Boundary, d.Text, d.MissingRegion, d.UnexpectedRegion));
    }

    // ---- Weight normalisation ---------------------------------------------------------------------------------------------------

    private static double Weighted(ErrorMeasurement m)
    {
        ErrorComponents c = m.Components, w = m.Weights;
        double total = w.Color + w.Position + w.Size + w.Boundary + w.Text + w.MissingRegion + w.UnexpectedRegion;
        return ((w.Color * c.Color) + (w.Position * c.Position) + (w.Size * c.Size) + (w.Boundary * c.Boundary) + (w.Text * c.Text)
            + (w.MissingRegion * c.MissingRegion) + (w.UnexpectedRegion * c.UnexpectedRegion)) / total;
    }

    [Fact]
    public void The_error_is_the_weighted_mean_of_the_components_it_reports()
    {
        ErrorMeasurement m = Evaluate(Two(), Two(dx: 9, dw: 30)).Measurement;

        Assert.True(m.Error > 0);
        Assert.Equal(Weighted(m), m.Error, 12);
        Assert.Equal(1 - m.Error, m.VisualSimilarity, 12);
    }

    [Fact]
    public void Scaling_every_weight_leaves_the_error_unchanged()
    {
        ErrorWeights d = UxcConfig.Default.Validation.Weights;
        UxcConfig doubled = UxcConfig.Default with
        {
            Validation = UxcConfig.Default.Validation with
            {
                Weights = new ErrorWeights(d.Color * 2, d.Position * 2, d.Size * 2, d.Boundary * 2, d.Text * 2, d.MissingRegion * 2, d.UnexpectedRegion * 2),
            },
        };

        Assert.Equal(Evaluate(Two(), Two(dx: 9, dw: 30)).Measurement.Error, Evaluate(Two(), Two(dx: 9, dw: 30), doubled).Measurement.Error, 12);
    }

    [Fact]
    public void All_zero_weights_fall_back_to_equal_weights_on_the_measured_components()
    {
        UxcConfig zero = UxcConfig.Default with { Validation = UxcConfig.Default.Validation with { Weights = new ErrorWeights(0, 0, 0, 0, 0, 0, 0) } };
        ErrorMeasurement m = Evaluate(Two(), Two(dx: 9, dw: 30), zero).Measurement;
        double[] weights = [.. new[] { m.Weights.Color, m.Weights.Position, m.Weights.Size, m.Weights.Boundary, m.Weights.Text, m.Weights.MissingRegion, m.Weights.UnexpectedRegion }.Where(w => w > 0)];

        Assert.NotEmpty(weights);
        Assert.All(weights, w => Assert.Equal(weights[0], w, 12));
        Assert.Equal(Weighted(m), m.Error, 12);
    }

    // ---- Threshold comparison ----------------------------------------------------------------------------------------------------

    private static ErrorMeasurement WithSimilarity(double similarity, int hardGateFailures = 0) => new(
        ErrorComponents.Zero, new ErrorComponents(1, 0, 0, 0, 0, 0, 0), 1 - similarity,
        [.. Enumerable.Range(1, hardGateFailures).Select(i => new HardGateFailure(new Core.Ids.ElementId(Core.Ids.IdStage.Vom, i), Primitives.Shapes.PrimitiveType.Rectangle, new Core.Geometry.Box(0, 0, 10, 10)))],
        []);

    [Theory]
    [InlineData(0.99, 0.99, true)]
    [InlineData(0.98995, 0.99, true)]    // the reported score (four decimals) is what is compared: 0.9900
    [InlineData(0.98994, 0.99, false)]   // 0.9899
    [InlineData(0.9949, 0.995, false)]   // the selectable stricter thresholds (FR-171)
    [InlineData(0.9995, 0.999, true)]
    [InlineData(1, 0.999, true)]
    public void Acceptance_compares_the_reported_score_with_the_threshold(double similarity, double threshold, bool accepted)
    {
        Assert.Equal(accepted, ValidationEngine.IsAccepted(WithSimilarity(similarity), threshold));
    }

    [Fact]
    public void A_hard_gate_failure_rejects_whatever_the_score()
    {
        Assert.False(ValidationEngine.IsAccepted(WithSimilarity(1, hardGateFailures: 1), 0));
    }

    [Fact]
    public void The_report_uses_the_configured_threshold_and_agrees_with_the_acceptance_rule()
    {
        UxcConfig strict = UxcConfig.Default with { Validation = UxcConfig.Default.Validation with { Threshold = 0.995 } };
        ValidationReport report = new ValidationEngine(strict).Report(WithSimilarity(0.993), "artifacts/source.pxr", "artifacts/render/page-at-source-width.pxr");

        Assert.Equal(0.995, report.Threshold);
        Assert.Equal(0.993, report.VisualSimilarity);
        Assert.False(report.Passed);
    }

    // ---- Disclaimer ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Every_report_says_the_score_is_not_a_claim_of_perceptual_equivalence()
    {
        ValidationEngine engine = new(UxcConfig.Default);

        Assert.Equal("Visual similarity is a measured score, not a claim of perceptual equivalence.", ValidationReport.DisclaimerText);
        Assert.Equal(ValidationReport.DisclaimerText, engine.Report(WithSimilarity(0.995), "artifacts/source.pxr", "artifacts/render/page-at-source-width.pxr").Disclaimer);
        Assert.Equal(ValidationReport.DisclaimerText, engine.NotValidated("artifacts/source.pxr").Disclaimer);
    }
}
