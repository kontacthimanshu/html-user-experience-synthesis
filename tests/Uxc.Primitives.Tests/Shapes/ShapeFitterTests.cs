using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Ledger;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Segmentation;
using Uxc.Primitives.Shapes;
using Uxc.Testing.Builders;

namespace Uxc.Primitives.Tests.Shapes;

// ShapeFitter portion of tasks.md T034 (written first, for T031). Shapes are drawn anti-aliased (8×8 supersampling);
// assertions use tolerance ranges, never exact sub-pixel values.
public sealed class ShapeFitterTests
{
    private static readonly Rgba White = MatrixBuilder.White;
    private static readonly Rgba Orange = MatrixBuilder.Hex("#FF6500");
    private static readonly Rgba Navy = MatrixBuilder.Hex("#1B1B34");

    private static (RegionMap Map, IReadOnlyList<ShapeFit> Fits) Fit(PixelMatrix m, double scale = 1)
    {
        RegionLedger ledger = new();
        SegmentationConfig config = new();
        RegionMap map = new AntiAliasResolver(config).Resolve(m, new ToleranceSegmenter(config.DeltaE00Tolerance).Segment(m, ledger), ledger);
        IReadOnlyList<BoundaryAnalysis> boundaries = new BoundaryAnalyzer(config).Analyze(m, map);
        return (map, new ShapeFitter(scale).Fit(m, map, boundaries));
    }

    private static ShapeFit At(RegionMap map, IReadOnlyList<ShapeFit> fits, int x, int y) => fits.Single(f => f.RegionId == map.RegionAt(x, y).Id);

    [Fact]
    public void A_sharp_rectangle_is_a_rectangle_with_zero_radii()
    {
        (RegionMap map, IReadOnlyList<ShapeFit> fits) = Fit(new MatrixBuilder(60, 40, White).Fill(10, 10, 40, 20, Navy).Build());

        ShapeFit fit = At(map, fits, 30, 20);

        Assert.Equal(PrimitiveType.Rectangle, fit.Type);
        Assert.Equal(new Corners(0, 0, 0, 0), fit.Radii);
        Assert.False(fit.Hollow);
    }

    [Theory]
    [InlineData(6.0)]
    [InlineData(8.0)]
    [InlineData(12.0)]
    public void An_anti_aliased_rounded_rectangle_has_its_radius_on_every_corner(double radius)
    {
        (RegionMap map, IReadOnlyList<ShapeFit> fits) = Fit(new MatrixBuilder(80, 50, White).RoundedRect(10, 10, 60, 30, radius, Orange).Build());

        ShapeFit fit = At(map, fits, 40, 25);

        Assert.Equal(PrimitiveType.RoundedRectangle, fit.Type);
        Assert.All(fit.Radii!.Value.All, r => Assert.InRange(r, radius - 0.75, radius + 0.75));
    }

    [Theory]
    [InlineData(1.0, 0.5, 1.5)]
    [InlineData(2.0, 1.25, 2.75)]
    public void Small_radii_of_one_and_two_pixels_are_preserved(double radius, double low, double high)
    {
        (RegionMap map, IReadOnlyList<ShapeFit> fits) = Fit(new MatrixBuilder(60, 40, White).RoundedRect(10, 10, 40, 20, radius, Navy).Build());

        ShapeFit fit = At(map, fits, 30, 20);

        Assert.Equal(PrimitiveType.RoundedRectangle, fit.Type);
        Assert.All(fit.Radii!.Value.All, r => Assert.InRange(r, low, high));
    }

    [Fact]
    public void A_pill_is_a_rounded_rectangle_with_half_height_radii()
    {
        (RegionMap map, IReadOnlyList<ShapeFit> fits) = Fit(new MatrixBuilder(100, 40, White).RoundedRect(10, 10, 80, 20, 10, Orange).Build());

        ShapeFit fit = At(map, fits, 50, 20);

        Assert.Equal(PrimitiveType.RoundedRectangle, fit.Type);
        Assert.All(fit.Radii!.Value.All, r => Assert.InRange(r, 9, 11));
    }

    [Fact]
    public void A_circle_and_an_ellipse_are_fitted_by_radial_variance()
    {
        PixelMatrix m = new MatrixBuilder(100, 50, White).Ellipse(10, 10, 24, 24, Navy).Ellipse(50, 10, 40, 20, Orange).Build();

        (RegionMap map, IReadOnlyList<ShapeFit> fits) = Fit(m);

        Assert.Equal(PrimitiveType.Circle, At(map, fits, 22, 22).Type);
        Assert.Equal(PrimitiveType.Ellipse, At(map, fits, 70, 20).Type);
    }

    [Fact]
    public void A_circle_with_a_centre_dot_is_a_hollow_circle_around_a_small_circle()
    {
        // A radio button: ring, white gap, centre dot.
        PixelMatrix m = new MatrixBuilder(40, 40, White)
            .Ellipse(8, 8, 24, 24, Navy).Ellipse(10, 10, 20, 20, White).Ellipse(15, 15, 10, 10, Navy).Build();

        (RegionMap map, IReadOnlyList<ShapeFit> fits) = Fit(m);

        ShapeFit ring = At(map, fits, 8, 20);
        Assert.Equal(PrimitiveType.Circle, ring.Type);
        Assert.True(ring.Hollow);
        Assert.Equal(PrimitiveType.Circle, At(map, fits, 20, 20).Type);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void Thin_long_regions_are_lines(int thickness, bool horizontal)
    {
        MatrixBuilder b = new(60, 60, White);
        if (horizontal)
        {
            b.Fill(5, 20, 50, thickness, Navy);
        }
        else
        {
            b.Fill(20, 5, thickness, 50, Navy);
        }

        (RegionMap map, IReadOnlyList<ShapeFit> fits) = Fit(b.Build());
        ShapeFit fit = At(map, fits, 20, 20);

        Assert.Equal(PrimitiveType.Line, fit.Type);
        Assert.Equal(horizontal ? LineOrientation.Horizontal : LineOrientation.Vertical, fit.Line!.Orientation);
        Assert.InRange(fit.Line.Thickness, thickness - 0.25, thickness + 0.25);
    }

    [Fact]
    public void Line_thickness_is_relative_to_the_page_scale()
    {
        // A 5 px rule is too thick at 1×, but is a 2.5 CSS px line on a 2× export.
        PixelMatrix m = new MatrixBuilder(120, 30, White).Fill(5, 10, 100, 5, Navy).Build();

        Assert.NotEqual(PrimitiveType.Line, Fit(m, scale: 1).Fits.Single(f => f.RegionId == Fit(m).Map.RegionAt(50, 12).Id).Type);
        (RegionMap map, IReadOnlyList<ShapeFit> fits) = Fit(m, scale: 2);
        Assert.Equal(PrimitiveType.Line, At(map, fits, 50, 12).Type);
    }

    [Fact]
    public void A_one_pixel_border_ring_is_a_hollow_rectangle()
    {
        (RegionMap map, IReadOnlyList<ShapeFit> fits) = Fit(new MatrixBuilder(60, 40, White).Border(10, 10, 40, 20, Orange).Build());

        ShapeFit ring = At(map, fits, 10, 10);

        Assert.Equal(PrimitiveType.Rectangle, ring.Type);
        Assert.True(ring.Hollow);
        Assert.Equal(PrimitiveType.Rectangle, At(map, fits, 30, 20).Type);   // the interior
    }

    [Fact]
    public void A_rounded_outline_is_a_hollow_rounded_rectangle()
    {
        (RegionMap map, IReadOnlyList<ShapeFit> fits) = Fit(new MatrixBuilder(80, 50, White).RoundedOutline(10, 10, 60, 30, 8, 3, Orange).Build());

        ShapeFit ring = At(map, fits, 11, 25);

        Assert.Equal(PrimitiveType.RoundedRectangle, ring.Type);
        Assert.True(ring.Hollow);
        Assert.All(ring.Radii!.Value.All, r => Assert.InRange(r, 7, 9));
    }

    [Fact]
    public void A_triangle_is_a_polygon_with_three_vertices()
    {
        (RegionMap map, IReadOnlyList<ShapeFit> fits) = Fit(new MatrixBuilder(60, 60, White).Polygon(Navy, (30, 8), (52, 50), (8, 50)).Build());

        ShapeFit fit = At(map, fits, 30, 40);

        Assert.Equal(PrimitiveType.Polygon, fit.Type);
        Assert.Equal(3, fit.Vertices!.Count);
    }

    [Fact]
    public void Shapes_that_fit_no_model_fall_back_to_unknown_or_composite()
    {
        // An L shape (concave) and an L shape enclosing a dot.
        PixelMatrix m = new MatrixBuilder(100, 60, White)
            .Fill(5, 5, 10, 40, Navy).Fill(5, 35, 30, 10, Navy)
            .Fill(50, 5, 30, 40, Navy).Fill(60, 5, 20, 30, White).Fill(52, 40, 2, 2, Orange)
            .Build();

        (RegionMap map, IReadOnlyList<ShapeFit> fits) = Fit(m);

        Assert.Equal(PrimitiveType.UnknownRegion, At(map, fits, 8, 10).Type);
        Assert.Equal(PrimitiveType.CompositeRegion, At(map, fits, 51, 10).Type);
    }

    [Fact]
    public void Every_region_gets_exactly_one_fit_in_region_order_deterministically()
    {
        PixelMatrix m = new MatrixBuilder(80, 50, White).RoundedRect(10, 10, 60, 30, 6, Orange).Ellipse(30, 15, 10, 10, Navy).Build();

        (RegionMap map, IReadOnlyList<ShapeFit> a) = Fit(m);
        (_, IReadOnlyList<ShapeFit> b) = Fit(m);

        Assert.Equal(map.Regions.Select(r => r.Id), a.Select(f => f.RegionId));
        Assert.Equal(a.Select(f => (f.Type, f.Radii, f.Hollow)), b.Select(f => (f.Type, f.Radii, f.Hollow)));
    }
}
