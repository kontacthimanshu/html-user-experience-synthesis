using Uxc.Core.Geometry;

namespace Uxc.Core.Tests.Geometry;

// Box portion of tasks.md T024 (written first, for T015).
public sealed class BoxTests
{
    [Fact]
    public void Derived_edges_are_inclusive_and_never_stored_separately()
    {
        Box box = new(10, 20, 30, 40);

        Assert.Equal(10, box.MinX);
        Assert.Equal(39, box.MaxX);   // x + width - 1 (data-model §1)
        Assert.Equal(20, box.MinY);
        Assert.Equal(59, box.MaxY);
        Assert.Equal(40, box.Right);  // exclusive
        Assert.Equal(60, box.Bottom); // exclusive
        Assert.Equal(1200L, box.Area);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(-5, 3)]
    public void Width_and_height_must_be_at_least_one(int width, int height)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Box(0, 0, width, height));
    }

    [Fact]
    public void Edges_that_overflow_int_are_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Box(int.MaxValue, 0, 2, 1));
    }

    [Fact]
    public void Area_does_not_overflow_for_large_boxes()
    {
        Assert.Equal(4096L * 4096L * 64L, new Box(0, 0, 4096 * 8, 4096 * 8).Area);
    }

    [Fact]
    public void Sub_pixel_values_are_quantised_to_one_sixty_fourth()
    {
        SubPixel s = new(0.1, -0.26, 0.5, 1.0 / 128);

        Assert.Equal(6.0 / 64, s.Dx);    // 6.4/64  -> 6/64
        Assert.Equal(-17.0 / 64, s.Dy);  // -16.64/64 -> -17/64
        Assert.Equal(0.5, s.Dw);
        Assert.Equal(0.0, s.Dh);         // 0.5/64 rounds to even (0)
        Assert.Equal(new SubPixel(0.1000001, -0.26, 0.5, 0), s); // differences below 1/64 px are not observable
    }

    [Fact]
    public void Contains_point_uses_inclusive_bounds()
    {
        Box box = new(10, 10, 5, 5);

        Assert.True(box.Contains(10, 10));
        Assert.True(box.Contains(14, 14));
        Assert.False(box.Contains(15, 14));
        Assert.False(box.Contains(9, 10));
    }

    [Fact]
    public void Contains_box_requires_full_enclosure()
    {
        Box outer = new(0, 0, 100, 100);

        Assert.True(outer.Contains(new Box(10, 10, 20, 20)));
        Assert.True(outer.Contains(outer));
        Assert.False(outer.Contains(new Box(90, 90, 20, 20)));
    }

    [Fact]
    public void Intersect_returns_the_overlap_or_null()
    {
        Box a = new(0, 0, 10, 10);

        Assert.Equal(new Box(5, 5, 5, 5), a.Intersect(new Box(5, 5, 10, 10)));
        Assert.Null(a.Intersect(new Box(10, 0, 5, 5)));   // touching edges do not overlap
        Assert.Null(a.Intersect(new Box(20, 20, 5, 5)));
    }

    [Fact]
    public void Union_is_the_bounding_box()
    {
        Assert.Equal(new Box(0, 0, 25, 30), new Box(0, 0, 10, 10).Union(new Box(20, 20, 5, 10)));
    }

    [Fact]
    public void Integer_operations_drop_sub_pixel_detail()
    {
        Box a = new(0, 0, 10, 10, new SubPixel(0.5, 0, 0, 0));
        Box b = new(5, 5, 10, 10);

        Assert.Equal(SubPixel.Zero, a.Intersect(b)!.Value.SubPixel);
        Assert.Equal(SubPixel.Zero, a.Union(b).SubPixel);
    }

    [Fact]
    public void IoU_uses_the_set_union_not_the_bounding_box()
    {
        Box a = new(0, 0, 10, 10);
        Box b = new(5, 0, 10, 10);   // overlap 5x10 = 50; union = 100 + 100 - 50 = 150

        Assert.Equal(50.0 / 150.0, a.IoU(b), 12);
        Assert.Equal(1.0, a.IoU(a));
        Assert.Equal(0.0, a.IoU(new Box(50, 50, 1, 1)));
        Assert.Equal(a.IoU(b), b.IoU(a));
    }

    [Fact]
    public void IoU_threshold_used_by_the_golden_matcher_behaves_as_expected()
    {
        // tasks.md T047 matches golden boxes at IoU >= 0.7; a 2 px shift of a 65 px tall input stays well above it.
        Box expected = new(10, 88, 1085, 65);
        Box shifted = new(12, 90, 1085, 65);

        Assert.True(expected.IoU(shifted) >= 0.7);
    }

    [Fact]
    public void Equality_and_formatting_are_culture_invariant()
    {
        Assert.Equal(new Box(1, 2, 3, 4), new Box(1, 2, 3, 4));
        Assert.Equal("Box(1, 2, 3x4)", new Box(1, 2, 3, 4).ToString());
        Assert.Equal("Box(1, 2, 3x4; +0.5, 0, 0, -0.25)", new Box(1, 2, 3, 4, new SubPixel(0.5, 0, 0, -0.25)).ToString());
    }
}
