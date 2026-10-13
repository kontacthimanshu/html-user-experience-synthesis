using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Ledger;
using Uxc.Primitives.Segmentation;
using Uxc.Testing.Builders;

namespace Uxc.Primitives.Tests.Segmentation;

// ToleranceSegmenter portion of tasks.md T034 (written first, for T028).
public sealed class ToleranceSegmenterTests
{
    private static readonly Rgba White = MatrixBuilder.White;
    private static readonly Rgba Orange = MatrixBuilder.Hex("#FF6500");
    private static readonly Rgba Navy = MatrixBuilder.Hex("#1B1B34");

    private static SegmentationResult Segment(PixelMatrix m, double tolerance = 2.0) =>
        new ToleranceSegmenter(tolerance).Segment(m, new RegionLedger());

    [Fact]
    public void A_uniform_image_is_one_component()
    {
        SegmentationResult r = Segment(new MatrixBuilder(5, 3, White).Build());

        Component c = Assert.Single(r.Components);
        Assert.Equal(new ElementId(IdStage.Px, 0), c.Id);
        Assert.Equal(new Box(0, 0, 5, 3), c.Bounds);
        Assert.Equal(15, c.PixelCount);
        Assert.Equal(new Color(255, 255, 255), c.MeanColor);
    }

    [Fact]
    public void A_bordered_box_on_a_page_gives_page_ring_and_interior()
    {
        PixelMatrix m = new MatrixBuilder(10, 8, White).Border(2, 2, 6, 4, Orange).Build();

        SegmentationResult r = Segment(m);

        Assert.Equal(3, r.Components.Count);
        Assert.Equal(new Box(0, 0, 10, 8), r.Components[0].Bounds);      // page: outside the ring only
        Assert.Equal(80 - 24, r.Components[0].PixelCount);
        Assert.Equal(new Box(2, 2, 6, 4), r.Components[1].Bounds);      // ring
        Assert.Equal(16, r.Components[1].PixelCount);
        Assert.Equal(new Box(3, 3, 4, 2), r.Components[2].Bounds);      // interior: same colour as the page, not connected
        Assert.Equal(r.Components[0].MeanColor, r.Components[2].MeanColor);
    }

    [Fact]
    public void Connectivity_is_4_way_so_diagonal_neighbours_stay_separate()
    {
        PixelMatrix m = new MatrixBuilder(2, 2, White).Pixel(0, 0, Navy).Pixel(1, 1, Navy).Build();

        SegmentationResult r = Segment(m);

        Assert.Equal(4, r.Components.Count);
        Assert.All(r.Components, c => Assert.Equal(1, c.PixelCount));
    }

    [Theory]
    [InlineData(2.0, 1)]   // ΔE00(#C8C8C8, #C9C9C9) ≈ 0.3: merged
    [InlineData(0.0, 2)]   // tolerance 0: exact colours only
    public void Neighbours_within_the_tolerance_merge(double tolerance, int expected)
    {
        PixelMatrix m = new MatrixBuilder(4, 1, MatrixBuilder.Hex("#C8C8C8")).Fill(2, 0, 2, 1, MatrixBuilder.Hex("#C9C9C9")).Build();

        Assert.Equal(expected, Segment(m, tolerance).Components.Count);
    }

    [Fact]
    public void Distinct_colours_do_not_merge()
    {
        PixelMatrix m = new MatrixBuilder(4, 1, White).Fill(2, 0, 2, 1, Orange).Build();

        Assert.Equal(2, Segment(m).Components.Count);
    }

    [Fact]
    public void Merging_chains_through_neighbours_so_a_smooth_gradient_stays_one_component()
    {
        // Each step is ≈0.3 ΔE00, the ends ≈10 apart: one gradient region for BoundaryAnalyzer (T030), not 30 strips.
        PixelMatrix m = new MatrixBuilder(30, 2, White).Paint((x, _) => new Rgba((byte)(200 + x), (byte)(200 + x), (byte)(200 + x), 255)).Build();

        Component c = Assert.Single(Segment(m).Components);
        Assert.Equal(new Color(215, 215, 215), c.MeanColor);   // mean of 200..229 is 214.5, rounded half up
    }

    [Fact]
    public void Ids_follow_top_then_left_then_area()
    {
        PixelMatrix m = new MatrixBuilder(12, 6, White)
            .Fill(6, 1, 2, 2, Navy)     // y=1, x=6
            .Fill(1, 1, 3, 1, Orange)   // y=1, x=1, area 3
            .Fill(1, 4, 4, 1, Navy)     // y=4
            .Build();

        SegmentationResult r = Segment(m);

        Assert.Equal(
            [new Box(0, 0, 12, 6), new Box(1, 1, 3, 1), new Box(6, 1, 2, 2), new Box(1, 4, 4, 1)],
            r.Components.Select(c => c.Bounds));
        Assert.Equal(Enumerable.Range(0, 4).Select(i => new ElementId(IdStage.Px, i)), r.Components.Select(c => c.Id));
    }

    [Fact]
    public void Equal_top_left_corners_are_ordered_by_area()
    {
        // An L-shaped navy region and an orange block share the bounding top-left (1,1) only if nested; use two
        // separate shapes whose bounds start at the same point: a 1 px column and the cell to its right.
        PixelMatrix m = new MatrixBuilder(6, 5, White)
            .Fill(1, 1, 1, 3, Navy)     // bounds (1,1) 1×3, area 3
            .Fill(2, 1, 1, 1, Orange)   // bounds (2,1)
            .Build();

        SegmentationResult r = Segment(m);

        Assert.Equal(new Box(1, 1, 1, 3), r.Components[1].Bounds);
        Assert.Equal(new Box(2, 1, 1, 1), r.Components[2].Bounds);
    }

    [Fact]
    public void Runs_cover_exactly_the_component_pixels()
    {
        PixelMatrix m = new MatrixBuilder(10, 8, White).Border(2, 2, 6, 4, Orange).Build();

        SegmentationResult r = Segment(m);

        Assert.Equal(m.PixelCount, r.Components.Sum(c => (long)c.PixelCount));
        foreach (Component c in r.Components)
        {
            Assert.Equal(c.PixelCount, c.Runs.Sum(run => run.Length));
            Assert.Equal(c.Runs.OrderBy(run => run.Y).ThenBy(run => run.X), c.Runs);   // row-major
            foreach (PixelRun run in c.Runs)
            {
                for (int x = run.X; x < run.X + run.Length; x++)
                {
                    Assert.Same(c, r.ComponentAt(x, run.Y));
                }
            }
        }

        // The ring's middle rows are two runs (left and right edges).
        Assert.Equal([new PixelRun(3, 2, 1), new PixelRun(3, 7, 1)], r.Components[1].Runs.Where(run => run.Y == 3));
    }

    [Fact]
    public void Every_component_is_registered_in_the_ledger()
    {
        RegionLedger ledger = new();
        SegmentationResult r = new ToleranceSegmenter(2.0).Segment(new MatrixBuilder(10, 8, White).Border(2, 2, 6, 4, Orange).Build(), ledger);

        Assert.Equal(r.Components.Select(c => c.Id), ledger.Regions);
        Assert.Throws<LedgerViolationException>(() => ledger.AssertComplete("primitives"));   // registered, not yet accounted for
    }

    [Fact]
    public void Transparent_pixels_group_together_and_never_with_visible_ones()
    {
        PixelMatrix m = new MatrixBuilder(4, 1, new Rgba(0, 0, 0, 0))
            .Pixel(1, 0, new Rgba(255, 255, 255, 0))    // invisible: RGB is irrelevant
            .Pixel(3, 0, new Rgba(0, 0, 0, 255))        // visible black
            .Build();

        SegmentationResult r = Segment(m);

        Assert.Equal(2, r.Components.Count);
        Assert.Equal(new Box(0, 0, 3, 1), r.Components[0].Bounds);
    }

    [Fact]
    public void Segmentation_is_deterministic()
    {
        PixelMatrix m = new MatrixBuilder(40, 20, White)
            .Paint((x, y) => (x * 7 + y * 13) % 5 == 0 ? Orange : (x + y) % 3 == 0 ? Navy : White)
            .Build();

        SegmentationResult a = Segment(m);
        SegmentationResult b = Segment(m);

        Assert.Equal(a.Components.Select(c => (c.Id, c.Bounds, c.PixelCount, c.MeanColor)), b.Components.Select(c => (c.Id, c.Bounds, c.PixelCount, c.MeanColor)));
    }

    [Fact]
    public void Tolerance_must_be_a_non_negative_number()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ToleranceSegmenter(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ToleranceSegmenter(double.NaN));
    }
}
