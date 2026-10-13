using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Ledger;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Shapes;
using Uxc.Testing.Builders;

namespace Uxc.Primitives.Tests;

// PrimitiveDetector portion of tasks.md T034 (written first, for T033), including the determinism case.
public sealed class PrimitiveDetectorTests
{
    private static readonly Rgba White = MatrixBuilder.White;
    private static readonly Rgba Orange = MatrixBuilder.Hex("#FF6500");
    private static readonly Rgba Ink = MatrixBuilder.Hex("#1B1B34");

    // A bordered input containing a two-glyph word, an icon-like V and a small circle on a white page.
    private static PixelMatrix Sample()
    {
        MatrixBuilder b = new(200, 80, White);
        b.RoundedOutline(10, 10, 120, 40, 8, 3, Orange);
        b.Fill(25, 22, 2, 14, Ink).Fill(30, 26, 7, 2, Ink).Fill(30, 26, 2, 10, Ink).Fill(35, 26, 2, 10, Ink);   // "ln"
        b.FillShape((x, y) => Math.Abs(y - 25 - (Math.Abs(x - 160) * 0.8)) <= 1.2 && Math.Abs(x - 160) <= 6, Ink);  // a V
        b.Ellipse(150, 50, 16, 16, Orange);
        return b.Build();
    }

    private static (PrimitiveDetection Detection, RegionLedger Ledger) Detect(PixelMatrix m)
    {
        RegionLedger ledger = new();
        return (new PrimitiveDetector(new SegmentationConfig()).Detect(m, ledger), ledger);
    }

    [Fact]
    public void The_pipeline_accounts_for_every_source_region()
    {
        (PrimitiveDetection detection, RegionLedger ledger) = Detect(Sample());

        ledger.AssertComplete("primitives");   // also called by the detector; repeated here as the contract
        HashSet<ElementId> sourced = [.. detection.Primitives.SelectMany(p => p.SourceRegions)];
        Assert.All(ledger.Regions, px => Assert.True(sourced.Contains(px) || ledger.CurrentDisposition(px) == Disposition.Merged, px.ToString()));
        Assert.Equal(sourced.Count, detection.Primitives.Sum(p => p.SourceRegions.Count));   // no region in two primitives
    }

    [Fact]
    public void A_bordered_box_is_one_primitive_with_its_border_and_fill()
    {
        (PrimitiveDetection detection, _) = Detect(Sample());

        VisualPrimitive input = detection.Primitives.Single(p => p.Border is not null);

        Assert.Equal(PrimitiveType.RoundedRectangle, input.PrimitiveType);
        Assert.Equal(new Box(10, 10, 120, 40), input.Bounds);
        Assert.Equal(new Uxc.Core.Colors.Color(255, 255, 255), input.Fill);
        Assert.Equal(new Sides(3, 3, 3, 3), input.Border!.Widths);
        Assert.All(input.Radius.All, r => Assert.InRange(r, 7, 9));
        Assert.Equal(2, input.SourceRegions.Count);   // the interior and its ring
    }

    [Fact]
    public void Text_icons_and_shapes_become_typed_primitives()
    {
        (PrimitiveDetection detection, _) = Detect(Sample());

        VisualPrimitive text = Assert.Single(detection.Primitives, p => p.PrimitiveType == PrimitiveType.TextRegion);
        Assert.Equal(new Box(25, 22, 12, 14), text.Bounds);
        Assert.NotNull(text.Text);
        Assert.Equal(36, text.Text.Baseline);

        Assert.Single(detection.Primitives, p => p.PrimitiveType == PrimitiveType.IconRegion);
        Assert.Single(detection.Primitives, p => p.PrimitiveType == PrimitiveType.Circle);   // a clean circle stays a circle
    }

    [Fact]
    public void Ids_are_dense_vom_ids_in_top_left_area_order_and_the_page_comes_first()
    {
        (PrimitiveDetection detection, _) = Detect(Sample());

        Assert.Equal(Enumerable.Range(0, detection.Primitives.Count).Select(i => new ElementId(IdStage.Vom, i)), detection.Primitives.Select(p => p.Id));
        Assert.Equal(new Box(0, 0, 200, 80), detection.Primitives[0].Bounds);
        Assert.Equal(
            detection.Primitives.OrderBy(p => p.Bounds.Y).ThenBy(p => p.Bounds.X).ThenBy(p => p.Bounds.Area).Select(p => p.Id),
            detection.Primitives.Select(p => p.Id));
    }

    [Fact]
    public void Every_primitive_records_its_source_pixels_and_explicit_boundary_kind()
    {
        (PrimitiveDetection detection, _) = Detect(Sample());

        Assert.All(detection.Primitives, p =>
        {
            Assert.Matches("^sha256:[0-9a-f]{64}$", p.PixelSetDigest);
            Assert.Equal(BoundaryKind.Explicit, p.BoundaryKind);
            Assert.NotEmpty(p.SourceRegions);
            Assert.All(p.SourceRegions, id => Assert.Equal(IdStage.Px, id.Stage));
        });
        Assert.Equal(detection.Primitives.Count, detection.Primitives.Select(p => p.PixelSetDigest).Distinct().Count());
    }

    [Fact]
    public void Detection_is_deterministic()
    {
        PixelMatrix m = Sample();

        (PrimitiveDetection a, RegionLedger la) = Detect(m);
        (PrimitiveDetection b, RegionLedger lb) = Detect(m);

        Assert.Equal(
            a.Primitives.Select(p => (p.Id, p.PrimitiveType, p.Bounds, p.PixelSetDigest, string.Join(",", p.SourceRegions))),
            b.Primitives.Select(p => (p.Id, p.PrimitiveType, p.Bounds, p.PixelSetDigest, string.Join(",", p.SourceRegions))));
        Assert.Equal(la.Entries, lb.Entries);
    }

    // A card as Blink draws `border: 1px solid #dee2e6; border-radius: r; box-shadow: 0 4px 12px rgba(0,0,0,.08)` on a #f3f4f6
    // page. Skia blurs a rounded box's shadow by three box blurs of width 11 (⌊0.94 × 12 + 0.5⌋) and composites it in 8 bits
    // (alpha 20, scaled by the 8-bit mask rounding down, each channel rounded down). The faint border chains through the
    // shadow into the page, so it is read from the pixels: the box spans it, its corners (the shadowed bottom ones too) are
    // measured on the ring, and the shadow comes back as its CSS.
    [Theory]
    [InlineData(6)]
    [InlineData(12)]
    [InlineData(20)]
    public void A_shadowed_card_with_a_faint_border_keeps_its_border_box_radius_and_shadow(double radius)
    {
        static double Box3(double x) => x switch   // three box blurs of a step: the Irwin–Hall distribution, n = 3
        {
            <= 0 => 0,
            <= 1 => x * x * x / 6,
            <= 2 => ((-2 * x * x * x) + (9 * x * x) - (9 * x) + 3) / 6,
            <= 3 => 1 - ((3 - x) * (3 - x) * (3 - x) / 6),
            _ => 1,
        };

        const int X0 = 40, Y0 = 30, W = 160, H = 110, Width = 11, Alpha = 20;
        const double Dy = 4;
        static double Across(double p, double from, double to) => Box3(((p - from) / Width) + 1.5) - Box3(((p - to) / Width) + 1.5);
        Rgba page = MatrixBuilder.Hex("#F3F4F6"), border = MatrixBuilder.Hex("#DEE2E6");
        MatrixBuilder b = new MatrixBuilder(240, 180, page).Paint((x, y) =>
        {
            double cover = Across(x + 0.5, X0, X0 + W) * Across(y + 0.5, Y0 + Dy, Y0 + H + Dy);
            int shade = Alpha * (int)Math.Round(255 * cover, MidpointRounding.AwayFromZero) / 255;
            static byte Channel(byte v, int shade) => (byte)(v * (255 - shade) / 255);
            return new Rgba(Channel(page.R, shade), Channel(page.G, shade), Channel(page.B, shade), 255);
        });
        b.RoundedRect(X0, Y0, W, H, radius, border).RoundedRect(X0 + 1, Y0 + 1, W - 2, H - 2, radius - 1, White);

        (PrimitiveDetection detection, _) = Detect(b.Build());
        VisualPrimitive card = detection.Primitives.Single(p => p.Bounds.IoU(new Box(X0, Y0, W, H)) >= 0.95);

        Assert.Equal(new Box(X0, Y0, W, H), card.Bounds);
        Assert.Equal("#DEE2E6", card.Border!.Color.ToHex());
        Assert.All(card.Radius.All, r => Assert.InRange(r, radius - 0.75, radius + 0.75));
        ShadowInfo shadow = Assert.Single(card.Shadow);
        Assert.Equal((0, 4, 12, 20), (shadow.Dx, shadow.Dy, shadow.Blur, (int)shadow.Color.A));
    }
}
