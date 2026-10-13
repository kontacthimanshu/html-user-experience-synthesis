using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Ledger;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Segmentation;
using Uxc.Testing.Builders;

namespace Uxc.Primitives.Tests.Boundaries;

// BoundaryAnalyzer portion of tasks.md T034 (written first, for T030).
public sealed class BoundaryAnalyzerTests
{
    private static readonly Rgba White = MatrixBuilder.White;
    private static readonly Rgba Orange = MatrixBuilder.Hex("#FF6500");
    private static readonly Rgba Button = MatrixBuilder.Hex("#FF8400");

    private static (RegionMap Map, IReadOnlyList<BoundaryAnalysis> Analyses) Analyze(PixelMatrix m, double segmentTolerance = 2.0)
    {
        RegionLedger ledger = new();
        SegmentationConfig config = new() { DeltaE00Tolerance = segmentTolerance };
        SegmentationResult segments = new ToleranceSegmenter(segmentTolerance).Segment(m, ledger);
        RegionMap map = new AntiAliasResolver(config).Resolve(m, segments, ledger);
        return (map, new BoundaryAnalyzer(new SegmentationConfig()).Analyze(m, map));
    }

    private static BoundaryAnalysis At(RegionMap map, IReadOnlyList<BoundaryAnalysis> analyses, int x, int y) =>
        analyses.Single(a => a.RegionId == map.RegionAt(x, y).Id);

    [Fact]
    public void A_white_on_white_input_has_an_explicit_border_ring_and_a_fill_matching_its_parent()
    {
        // The projectmock input: 3 px orange on top, left and bottom, 2 px on the right; white inside and out.
        PixelMatrix m = new MatrixBuilder(60, 30, White)
            .Fill(5, 5, 50, 3, Orange).Fill(5, 22, 50, 3, Orange).Fill(5, 5, 3, 20, Orange).Fill(53, 5, 2, 20, Orange)
            .Build();

        (RegionMap map, IReadOnlyList<BoundaryAnalysis> analyses) = Analyze(m);
        BoundaryAnalysis interior = At(map, analyses, 20, 15);

        Assert.NotNull(interior.Border);
        Assert.Equal(new Color(255, 101, 0), interior.Border.Color);
        Assert.Equal(new Sides(3, 2, 3, 3), interior.Border.Widths);
        Assert.Equal("solid", interior.Border.Style);
        Assert.Equal(map.RegionAt(5, 5).Id, interior.Border.RingId);
        Assert.Equal(map.RegionAt(0, 0).Id, interior.ParentId);
        Assert.True(interior.FillMatchesParent);
        Assert.True(interior.Edges.Explicit);
        Assert.Equal([EdgeKind.Border], interior.Edges.Kinds);

        BoundaryAnalysis ring = At(map, analyses, 5, 5);
        Assert.Equal(interior.RegionId, ring.BorderOf);
    }

    [Fact]
    public void A_filled_button_has_a_contrast_edge_and_no_border()
    {
        PixelMatrix m = new MatrixBuilder(60, 30, White).Fill(10, 8, 40, 14, Button).Build();

        (RegionMap map, IReadOnlyList<BoundaryAnalysis> analyses) = Analyze(m);
        BoundaryAnalysis button = At(map, analyses, 30, 15);

        Assert.Null(button.Border);
        Assert.Equal(map.RegionAt(0, 0).Id, button.ParentId);
        Assert.False(button.FillMatchesParent);
        Assert.True(button.ParentContrast > 2.0);
        Assert.True(button.Edges.Explicit);
        Assert.Equal([EdgeKind.Contrast], button.Edges.Kinds);
    }

    [Fact]
    public void A_thick_frame_is_a_parent_not_a_border()
    {
        // 6 px of orange around a white box: too thick for a border ring (1–3 px).
        PixelMatrix m = new MatrixBuilder(60, 40, White).Fill(5, 5, 50, 30, Orange).Fill(11, 11, 38, 18, White).Build();

        (RegionMap map, IReadOnlyList<BoundaryAnalysis> analyses) = Analyze(m);
        BoundaryAnalysis inner = At(map, analyses, 30, 20);

        Assert.Null(inner.Border);
        Assert.Equal(map.RegionAt(5, 5).Id, inner.ParentId);
        Assert.Equal([EdgeKind.Contrast], inner.Edges.Kinds);
    }

    [Fact]
    public void A_fill_within_tolerance_of_its_parent_and_without_a_border_has_no_explicit_boundary()
    {
        // Segmented exactly (tolerance 0) so the faint box survives as its own region, as a latent white-on-white
        // control would; the analyser uses the configured tolerance (2.0): ΔE00(#FCFCFC, #FFFFFF) ≈ 0.9.
        PixelMatrix m = new MatrixBuilder(40, 20, White).Fill(10, 5, 20, 10, MatrixBuilder.Hex("#FCFCFC")).Build();

        (RegionMap map, IReadOnlyList<BoundaryAnalysis> analyses) = Analyze(m, segmentTolerance: 0);
        BoundaryAnalysis box = At(map, analyses, 20, 10);

        Assert.Null(box.Border);
        Assert.True(box.FillMatchesParent);
        Assert.False(box.Edges.Explicit);
        Assert.Empty(box.Edges.Kinds);
    }

    [Fact]
    public void An_outer_ramp_below_and_beside_a_box_is_a_drop_shadow()
    {
        // A white card on a white page with a soft shadow offset 2 px down: 6 px ramp below, 2 px above.
        MatrixBuilder b = new MatrixBuilder(80, 60, White);
        for (int k = 6; k >= 1; k--)
        {
            byte v = (byte)(255 - (k <= 6 ? (7 - k) * 6 : 0));   // darkest next to the card
            int below = k, above = Math.Max(0, k - 4), side = Math.Max(0, k - 2);
            b.Fill(20 - side, 15 - above, 40 + (2 * side), 25 + above + below, new Rgba(v, v, v, 255));
        }

        b.Fill(20, 15, 40, 25, Orange);   // the card itself (orange, so it is its own region)
        PixelMatrix m = b.Build();

        (RegionMap map, IReadOnlyList<BoundaryAnalysis> analyses) = Analyze(m);
        BoundaryAnalysis card = At(map, analyses, 40, 25);

        ShadowInfo shadow = Assert.Single(card.Shadows);
        Assert.InRange(shadow.Dy, 1.5, 2.5);
        Assert.InRange(shadow.Dx, -0.5, 0.5);
        Assert.InRange(shadow.Blur, 3, 6);
        Assert.Equal(0, shadow.Color.R);
        Assert.InRange(shadow.Color.A, 10, 120);
        Assert.Contains(EdgeKind.Shadow, card.Edges.Kinds);
    }

    // A square card as Blink draws `border: 1px solid #dee2e6; box-shadow: 0 4px <blur>px rgba(0,0,0,<alpha>)` on a #f3f4f6
    // page: the shadow is the border box offset 4 px down, blurred by a Gaussian of σ = 0.52·blur (as Skia paints a square
    // box's), composited in 8 bits: an 8-bit coverage mask m, the alpha A = round(255·alpha) scaled by it rounding down, and
    // each channel rounded down, ⌊v·(255 − ⌊A·m/255⌋)/255⌋.
    private static PixelMatrix ShadowedCard(int x0, int y0, int w, int h, double blur, double dy, double alpha)
    {
        double sigma = 0.52 * blur;
        int a = (int)Math.Round(alpha * 255);
        static double Phi(double z)
        {
            double x = Math.Abs(z) / Math.Sqrt(2), t = 1 / (1 + (0.3275911 * x));
            double erf = 1 - (((((((((1.061405429 * t) - 1.453152027) * t) + 1.421413741) * t) - 0.284496736) * t) + 0.254829592) * t * Math.Exp(-x * x));
            return z >= 0 ? 0.5 * (1 + erf) : 0.5 * (1 - erf);
        }

        Rgba page = MatrixBuilder.Hex("#F3F4F6"), border = MatrixBuilder.Hex("#DEE2E6");
        return new MatrixBuilder(200, 160, page).Paint((x, y) =>
        {
            if (x >= x0 && x < x0 + w && y >= y0 && y < y0 + h)
            {
                return x == x0 || x == x0 + w - 1 || y == y0 || y == y0 + h - 1 ? border : White;
            }

            double cover = (Phi((x + 0.5 - x0) / sigma) - Phi((x + 0.5 - (x0 + w)) / sigma))
                * (Phi((y + 0.5 - (y0 + dy)) / sigma) - Phi((y + 0.5 - (y0 + h + dy)) / sigma));
            int shade = a * (int)Math.Round(255 * cover, MidpointRounding.AwayFromZero) / 255;
            static byte Channel(byte v, int shade) => (byte)(v * (255 - shade) / 255);
            return new Rgba(Channel(page.R, shade), Channel(page.G, shade), Channel(page.B, shade), 255);
        }).Build();
    }

    [Fact]
    public void A_drop_shadow_is_fitted_to_its_css_offset_blur_and_alpha()
    {
        PixelMatrix m = ShadowedCard(40, 30, 120, 80, blur: 12, dy: 4, alpha: 0.08);
        (RegionMap map, IReadOnlyList<BoundaryAnalysis> analyses) = Analyze(m, new SegmentationConfig().DeltaE00Tolerance);
        BoundaryAnalysis card = At(map, analyses, 100, 70);

        ShadowInfo shadow = Assert.Single(card.Shadows);
        Assert.InRange(shadow.Dx, -0.5, 0.5);
        Assert.InRange(shadow.Dy, 3.5, 4.5);
        Assert.InRange(shadow.Blur, 11.5, 12.5);
        Assert.Equal(20, shadow.Color.A);   // 0.08 as Skia composites it: round(0.08 × 255)
    }

    [Fact]
    public void A_faint_border_chained_into_its_shadow_is_still_the_cards_border()
    {
        // Step by step within the segmentation tolerance, the #dee2e6 border chains through the shadow's ramp into the page,
        // so it is no ring region of its own: it is read from the pixels, the same colour on all four sides.
        PixelMatrix m = ShadowedCard(40, 30, 120, 80, blur: 12, dy: 4, alpha: 0.08);
        (RegionMap map, IReadOnlyList<BoundaryAnalysis> analyses) = Analyze(m, new SegmentationConfig().DeltaE00Tolerance);
        BoundaryAnalysis card = At(map, analyses, 100, 70);

        BorderInfo border = Assert.IsType<BorderInfo>(card.Border);
        Assert.Equal("#DEE2E6", border.Color.ToHex());
        Assert.Equal(new Sides(1, 1, 1, 1), border.Widths);
        Assert.Contains(EdgeKind.Border, card.Edges.Kinds);
    }

    [Fact]
    public void A_drop_shadow_alone_has_no_border()
    {
        // The same shadow without the border: the first pixels beyond the card differ by side (darker below), so no ring.
        PixelMatrix bordered = ShadowedCard(40, 30, 120, 80, blur: 12, dy: 4, alpha: 0.08);
        PixelMatrix m = new MatrixBuilder(200, 160, White).Paint((x, y) =>
        {
            Rgba p = bordered[x, y];
            return p == MatrixBuilder.Hex("#DEE2E6") ? White : p;
        }).Build();
        (RegionMap map, IReadOnlyList<BoundaryAnalysis> analyses) = Analyze(m, new SegmentationConfig().DeltaE00Tolerance);
        BoundaryAnalysis card = At(map, analyses, 100, 70);

        Assert.Null(card.Border);
        Assert.Single(card.Shadows);
    }

    [Fact]
    public void Anti_aliased_edges_alone_are_not_a_shadow()
    {
        PixelMatrix m = new MatrixBuilder(60, 30, White).Fill(10, 8, 40, 14, Button)
            .Fill(10, 22, 40, 1, MatrixBuilder.Hex("#FFD9B0"))   // one blended row below
            .Build();

        (RegionMap map, IReadOnlyList<BoundaryAnalysis> analyses) = Analyze(m);

        Assert.Empty(At(map, analyses, 30, 15).Shadows);
    }

    [Theory]
    [InlineData(true, 180.0)]    // top → bottom
    [InlineData(false, 90.0)]    // left → right
    public void A_smooth_inner_ramp_is_a_linear_gradient_with_angle_and_stops(bool vertical, double angle)
    {
        // #3366CC → #66CCFF across 40 px, inside a 2 px navy frame on white.
        Rgba Lerp(double t) => new((byte)Math.Round(0x33 + (t * (0x66 - 0x33))), (byte)Math.Round(0x66 + (t * (0xCC - 0x66))), (byte)Math.Round(0xCC + (t * (0xFF - 0xCC))), 255);
        PixelMatrix framed = new MatrixBuilder(60, 60, White).Paint((x, y) =>
            x is >= 10 and < 50 && y is >= 10 and < 50 ? Lerp(((vertical ? y : x) - 10 + 0.5) / 40.0)
            : x is >= 8 and < 52 && y is >= 8 and < 52 ? MatrixBuilder.Hex("#1B1B34") : White).Build();

        (RegionMap map, IReadOnlyList<BoundaryAnalysis> analyses) = Analyze(framed);
        BoundaryAnalysis fill = At(map, analyses, 30, 30);

        Assert.NotNull(fill.Gradient);
        Assert.Equal(GradientKind.Linear, fill.Gradient.Kind);
        Assert.Equal(angle, fill.Gradient.Angle);
        Assert.Equal(2, fill.Gradient.Stops.Count);
        Assert.True(DeltaE.Ciede2000(fill.Gradient.Stops[0].Color, Color.Parse("#3366CC")) <= 2.0, fill.Gradient.Stops[0].ToString());
        Assert.True(DeltaE.Ciede2000(fill.Gradient.Stops[1].Color, Color.Parse("#66CCFF")) <= 2.0, fill.Gradient.Stops[1].ToString());
        Assert.Contains(EdgeKind.Gradient, fill.Edges.Kinds);
    }

    [Fact]
    public void A_flat_fill_has_no_gradient()
    {
        PixelMatrix m = new MatrixBuilder(60, 30, White).Fill(10, 8, 40, 14, Button).Build();

        (RegionMap map, IReadOnlyList<BoundaryAnalysis> analyses) = Analyze(m);

        Assert.Null(At(map, analyses, 30, 15).Gradient);
    }

    [Fact]
    public void Every_region_is_analysed_in_region_order_and_the_page_has_no_parent()
    {
        PixelMatrix m = new MatrixBuilder(60, 30, White).Fill(10, 8, 40, 14, Button).Build();

        (RegionMap map, IReadOnlyList<BoundaryAnalysis> analyses) = Analyze(m);

        Assert.Equal(map.Regions.Select(r => r.Id), analyses.Select(a => a.RegionId));
        Assert.Null(analyses[0].ParentId);
    }
}
