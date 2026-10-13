using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Ledger;
using Uxc.Primitives.Segmentation;
using Uxc.Testing.Builders;

namespace Uxc.Primitives.Tests.Segmentation;

// AntiAliasResolver portion of tasks.md T034 (written first, for T029).
public sealed class AntiAliasResolverTests
{
    private static readonly Rgba White = MatrixBuilder.White;
    private static readonly Rgba Orange = MatrixBuilder.Hex("#FF6500");
    private static readonly Rgba Navy = MatrixBuilder.Hex("#1B1B34");
    private static readonly Rgba Interior = MatrixBuilder.Hex("#FCFCFC");

    private static (RegionMap Map, RegionLedger Ledger, SegmentationResult Segments) Resolve(PixelMatrix m)
    {
        RegionLedger ledger = new();
        SegmentationResult segments = new ToleranceSegmenter(2.0).Segment(m, ledger);
        RegionMap map = new AntiAliasResolver(new SegmentationConfig()).Resolve(m, segments, ledger);
        return (map, ledger, segments);
    }

    // Blend fg over bg with coverage t, as a rasteriser does.
    private static Rgba Blend(Rgba fg, Rgba bg, double t) => new(
        (byte)Math.Round((t * fg.R) + ((1 - t) * bg.R)),
        (byte)Math.Round((t * fg.G) + ((1 - t) * bg.G)),
        (byte)Math.Round((t * fg.B) + ((1 - t) * bg.B)),
        255);

    [Fact]
    public void An_edge_pixel_between_two_colours_joins_the_closer_one_and_is_recorded()
    {
        // Orange block on white with one blended pixel at its right edge (mostly orange).
        PixelMatrix m = new MatrixBuilder(8, 4, White).Fill(1, 1, 3, 2, Orange).Pixel(4, 1, Blend(Orange, White, 0.75)).Build();

        (RegionMap map, RegionLedger ledger, SegmentationResult segments) = Resolve(m);

        Assert.Equal(2, map.Regions.Count);   // page and block
        Region block = map.RegionAt(1, 1);
        Assert.Same(block, map.RegionAt(4, 1));
        Assert.True(map.IsEdgePixel(4, 1));
        Assert.False(map.IsEdgePixel(1, 1));
        Assert.Equal(new Box(1, 1, 4, 2), block.Bounds);
        Assert.Equal(new Uxc.Core.Colors.Color(255, 101, 0), block.MeanColor);   // core pixels only
        Assert.Equal(1, block.EdgePixelCount);

        LedgerEntry entry = Assert.Single(ledger.Entries);
        Assert.Equal(Disposition.Merged, entry.Disposition);
        Assert.Equal(segments.ComponentAt(4, 1).Id, entry.RegionId);
        Assert.Equal(block.Id, entry.TargetId);
        Assert.Contains("anti-aliased", entry.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void A_light_edge_pixel_joins_the_background()
    {
        PixelMatrix m = new MatrixBuilder(8, 4, White).Fill(1, 1, 3, 2, Orange).Pixel(4, 1, Blend(Orange, White, 0.2)).Build();

        (RegionMap map, _, _) = Resolve(m);

        Assert.Same(map.RegionAt(0, 0), map.RegionAt(4, 1));
        Assert.True(map.IsEdgePixel(4, 1));
    }

    [Fact]
    public void A_ramp_of_several_edge_pixels_resolves_pixel_by_pixel()
    {
        // white | 0.2 | 0.5 | 0.8 | orange: the middle pixel only touches other edge pixels at first.
        PixelMatrix m = new MatrixBuilder(9, 1, White)
            .Pixel(2, 0, Blend(Orange, White, 0.2)).Pixel(3, 0, Blend(Orange, White, 0.5)).Pixel(4, 0, Blend(Orange, White, 0.8))
            .Fill(5, 0, 4, 1, Orange)
            .Build();

        (RegionMap map, RegionLedger ledger, _) = Resolve(m);

        Assert.Equal(2, map.Regions.Count);
        Assert.Same(map.RegionAt(0, 0), map.RegionAt(2, 0));
        Assert.Same(map.RegionAt(8, 0), map.RegionAt(4, 0));
        Assert.All([2, 3, 4], x => Assert.True(map.IsEdgePixel(x, 0)));
        Assert.Equal(3, ledger.Entries.Count);
    }

    [Fact]
    public void Small_regions_that_are_not_blends_stay_as_they_are()
    {
        // A 1 px navy dot (an "i" dot or a bullet) and a 1 px grey rule on white: no pair of neighbours explains them.
        PixelMatrix m = new MatrixBuilder(12, 5, White).Pixel(2, 2, Navy).Fill(5, 2, 6, 1, MatrixBuilder.Hex("#CECECE")).Build();

        (RegionMap map, RegionLedger ledger, _) = Resolve(m);

        Assert.Equal(3, map.Regions.Count);
        Assert.False(map.IsEdgePixel(2, 2));
        Assert.Empty(ledger.Entries);
    }

    [Fact]
    public void A_large_region_is_never_treated_as_an_edge()
    {
        // A 3×3 mid-orange block between orange and white is a real colour, not anti-aliasing.
        PixelMatrix m = new MatrixBuilder(10, 5, White).Fill(0, 0, 3, 5, Orange).Fill(3, 1, 3, 3, Blend(Orange, White, 0.5)).Build();

        (RegionMap map, _, _) = Resolve(m);

        Assert.Equal(3, map.Regions.Count);
    }

    [Fact]
    public void A_rounded_anti_aliased_ring_becomes_one_region_without_joining_inside_and_outside()
    {
        // The projectmock list-box corner pattern: a 2 px stroke that steps diagonally, blended edge pixels
        // outside, and a near-white interior that touches the page only diagonally across the stroke.
        // A closed ring with both right corners rounded, as on the mock's list box: the right edge then touches
        // the rest of the stroke only diagonally, at (10,3)/(11,4) and (11,9)/(10,10).
        MatrixBuilder b = new MatrixBuilder(16, 14, White);
        b.Fill(2, 2, 8, 2, Orange).Pixel(10, 3, Orange);                  // top edge, rows 2-3, x 2..9, plus the corner step
        b.Fill(2, 10, 8, 2, Orange).Pixel(10, 10, Orange);                // bottom edge, rows 10-11, x 2..9, plus the corner step
        b.Fill(2, 2, 2, 10, Orange);                                      // left edge, x 2-3, rows 2..11
        b.Fill(11, 5, 2, 4, Orange).Pixel(11, 4, Orange).Pixel(11, 9, Orange);   // right edge, x 11-12, rows 4..9
        b.Pixel(10, 2, Blend(Orange, White, 0.3)).Pixel(11, 3, Blend(Orange, White, 0.3)).Pixel(12, 4, Blend(Orange, White, 0.3));
        b.Pixel(10, 11, Blend(Orange, White, 0.3)).Pixel(11, 10, Blend(Orange, White, 0.3)).Pixel(12, 9, Blend(Orange, White, 0.3));
        b.Fill(4, 4, 7, 6, Interior);                                     // interior x 4..10, rows 4..9
        PixelMatrix m = b.Build();

        (RegionMap map, RegionLedger ledger, _) = Resolve(m);

        string regions = string.Join(Environment.NewLine, map.Regions.Cast<object>().Concat(ledger.Entries));
        Region ring = map.RegionAt(2, 2);
        Assert.True(ReferenceEquals(ring, map.RegionAt(12, 6)), regions);          // right edge joined to the rest across the diagonals
        Assert.False(ReferenceEquals(map.RegionAt(0, 0), map.RegionAt(5, 6)), regions);   // page and interior stay apart
        Assert.Contains(ledger.Entries, e => e.Reason!.Contains("diagonal", StringComparison.Ordinal) || e.Reason!.Contains("stroke", StringComparison.Ordinal));
    }

    [Fact]
    public void Same_colour_blocks_touching_only_at_a_corner_without_edge_pixels_stay_separate()
    {
        PixelMatrix m = new MatrixBuilder(8, 8, White).Fill(1, 1, 3, 3, Navy).Fill(4, 4, 3, 3, Navy).Build();

        (RegionMap map, _, _) = Resolve(m);

        Assert.NotSame(map.RegionAt(1, 1), map.RegionAt(4, 4));
    }

    [Fact]
    public void Regions_keep_the_lowest_member_id_and_list_their_members()
    {
        PixelMatrix m = new MatrixBuilder(8, 4, White).Fill(1, 1, 3, 2, Orange).Pixel(4, 1, Blend(Orange, White, 0.75)).Build();

        (RegionMap map, _, SegmentationResult segments) = Resolve(m);

        Region block = map.RegionAt(1, 1);
        Assert.Equal(segments.ComponentAt(1, 1).Id, block.Id);
        Assert.Equal([segments.ComponentAt(1, 1).Id, segments.ComponentAt(4, 1).Id], block.Members);
        Assert.Equal(map.Regions.OrderBy(r => r.Id).Select(r => r.Id), map.Regions.Select(r => r.Id));
        Assert.Equal(m.PixelCount, map.Regions.Sum(r => (long)r.PixelCount));
    }

    [Fact]
    public void Every_absorbed_component_has_exactly_one_merge_entry_and_survivors_none()
    {
        PixelMatrix m = new MatrixBuilder(9, 1, White)
            .Pixel(2, 0, Blend(Orange, White, 0.2)).Pixel(3, 0, Blend(Orange, White, 0.5)).Pixel(4, 0, Blend(Orange, White, 0.8))
            .Fill(5, 0, 4, 1, Orange)
            .Build();

        (RegionMap map, RegionLedger ledger, SegmentationResult segments) = Resolve(m);

        HashSet<ElementId> survivors = [.. map.Regions.Select(r => r.Id)];
        foreach (Component c in segments.Components)
        {
            Assert.Equal(survivors.Contains(c.Id) ? null : Disposition.Merged, ledger.CurrentDisposition(c.Id));
        }
    }

    [Fact]
    public void Resolution_is_deterministic()
    {
        PixelMatrix m = new MatrixBuilder(30, 20, White)
            .Paint((x, y) => (x * 7 + y * 3) % 11 == 0 ? Blend(Orange, White, 0.5) : (x / 5 + y / 5) % 2 == 0 ? Orange : White)
            .Build();

        (RegionMap a, RegionLedger la, _) = Resolve(m);
        (RegionMap b, RegionLedger lb, _) = Resolve(m);

        Assert.Equal(a.Regions.Select(r => (r.Id, r.Bounds, r.PixelCount)), b.Regions.Select(r => (r.Id, r.Bounds, r.PixelCount)));
        Assert.Equal(la.Entries, lb.Entries);
    }

    [Theory]
    [InlineData(1, Palette.BootstrapLike)]
    [InlineData(2, Palette.BootstrapLike)]
    [InlineData(1, Palette.Custom)]
    [InlineData(2, Palette.Custom)]
    public void A_faint_one_pixel_pill_outline_is_one_ring_around_its_interior(int scale, Palette palette)
    {
        // At 1x a 1 px #DEE2E6 pill on white has no solid pixel on its curved ends: they are a diagonal chain of blends.
        // Only joining candidates diagonally lets that chain reach the straight runs that anchor its colour; before, the
        // ring broke into two lines and ~25 specks, and the field was invisible to the grammar (found by the T061 matrix).
        MatrixStyle style = new(scale, Bordered: true, RadiusStyle.Pill, palette, FillEqualsParent: true);
        PixelMatrix m = MatrixBuilder.For(style, 360, 120).Box(style, 24, 40, 300, 36).Build();

        (RegionMap map, RegionLedger _, SegmentationResult _) = Resolve(m);
        PrimitiveDetection d = new PrimitiveDetector(new SegmentationConfig()).Detect(m, new RegionLedger());

        Assert.Equal(3, map.Regions.Count);   // page, ring, interior
        VisualPrimitive field = Assert.Single(d.Primitives, p => p.Bounds == new Box(24 * scale, 40 * scale, 300 * scale, 36 * scale));
        Assert.Equal(Uxc.Primitives.Shapes.PrimitiveType.RoundedRectangle, field.PrimitiveType);
        Assert.NotNull(field.Border);
        Rgba b = style.BorderColor;
        Assert.True(Uxc.Core.Colors.DeltaE.Ciede2000(field.Border!.Color, new Uxc.Core.Colors.Color(b.R, b.G, b.B)) <= 1.0,
            $"border {field.Border.Color} is more than 1 ΔE00 from the drawn colour");
    }
}
