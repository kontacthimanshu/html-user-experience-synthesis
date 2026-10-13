using System.Globalization;
using Uxc.Core.Geometry;
using Uxc.Core.Serialization;
using Uxc.Generation.Css;

namespace Uxc.Core.Tests;

// Geometric precision end to end (tasks.md T126; US6, FR-087–FR-089, SC-010): sub-pixel values survive serialise →
// deserialise → generate at 1/64 px, values off the grid are rounded once (to the nearest 1/64, ties to even) and then stay
// put, and coordinate normalisation (source px ÷ scale factor, research R-004) maps back to the source coordinate within half
// a CSS quantum, exactly on the scaled grid.
public sealed class PrecisionTests
{
    // A CSS length back to a number: what a browser reads.
    private static double Parse(string css) => css == "0" ? 0 : double.Parse(css[..^2], CultureInfo.InvariantCulture);

    private static Box RoundTrip(Box box) => CanonicalJson.Deserialize<Box>(CanonicalJson.Serialize(box));

    public static TheoryData<int> Sixty_fourths => [.. Enumerable.Range(0, 64)];

    [Theory]
    [MemberData(nameof(Sixty_fourths))]
    public void Every_sixty_fourth_of_a_pixel_survives_serialise_deserialise_and_generate(int k)
    {
        double f = k / 64.0;
        Box box = new(37, 412, 360, 38, new SubPixel(f, -f, f / 2 * 2, -(f / 2) * 2));

        Box back = RoundTrip(box);
        Assert.Equal(box, back);
        Assert.Equal(CanonicalJson.Serialize(box), CanonicalJson.Serialize(back));   // stable bytes
        Assert.Equal(37 + f, Parse(Css.Px(back.X + back.SubPixel.Dx)));
        Assert.Equal(412 - f, Parse(Css.Px(back.Y + back.SubPixel.Dy)));
        Assert.Equal(360 + f, Parse(Css.Px(back.Width + back.SubPixel.Dw)));
        Assert.Equal(38 - f, Parse(Css.Px(back.Height + back.SubPixel.Dh)));
    }

    [Theory]
    [InlineData(0.3, 0.296875)]          // 19.2/64 → 19/64
    [InlineData(-0.7, -0.703125)]        // -44.8/64 → -45/64
    [InlineData(0.0078125, 0)]           // a tie (0.5/64) goes to even: 0
    [InlineData(0.0234375, 0.03125)]     // a tie (1.5/64) goes to even: 2/64
    [InlineData(1e-12, 0)]
    public void Off_grid_values_are_rounded_once_and_then_survive_unchanged(double offset, double quantised)
    {
        Box box = new(10, 20, 30, 40, new SubPixel(offset, 0, 0, 0));

        Assert.Equal(quantised, box.SubPixel.Dx);
        Assert.Equal(quantised, RoundTrip(RoundTrip(box)).SubPixel.Dx);
        Assert.Equal(Css.Px(10 + quantised), Css.Px(10 + offset));   // generation quantises the same way
        Assert.Equal(10 + quantised, Parse(Css.Px(RoundTrip(box).X + RoundTrip(box).SubPixel.Dx)));
    }

    [Fact]
    public void Negative_zero_and_tiny_values_format_identically_to_zero()
    {
        Assert.Equal("0", Css.Px(-0.0));
        Assert.Equal("0", Css.Px(1e-9));
        Assert.Equal(CanonicalJson.Serialize(new Box(1, 2, 3, 4, new SubPixel(-0.0, 0, 0, 0))), CanonicalJson.Serialize(new Box(1, 2, 3, 4)));
    }

    public static TheoryData<double> Scales => [1, 1.25, 1.5, 2, 3];

    [Theory]
    [MemberData(nameof(Scales))]
    public void Normalising_to_css_maps_back_to_the_source_coordinate_within_half_a_css_quantum(double factor)
    {
        SourceScale scale = new(factor);
        for (int i = 0; i <= 4096; i++)
        {
            double source = i * 0.37;   // off every grid, positive, up to ~1500 source px
            double css = scale.ToCss(source);
            Assert.Equal(css, SubPixel.Quantise(css));   // on the CSS grid
            Assert.True(Math.Abs(scale.ToSource(css) - source) <= scale.Tolerance + 1e-12, $"{source} → {css} → {scale.ToSource(css)} at {factor}x");
            Assert.Equal(css, Parse(Css.Px(css)));   // and generated as is
        }
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Source_coordinates_on_the_scaled_grid_map_back_exactly(double factor)
    {
        SourceScale scale = new(factor);
        for (int i = -640; i <= 4096; i++)
        {
            double source = i * factor / 64;   // every CSS sixty-fourth, in source px
            Assert.Equal(source, scale.ToSource(scale.ToCss(source)));
        }
    }

    [Fact]
    public void A_2x_mock_up_normalises_whole_device_pixels_to_half_css_pixels_and_its_viewport_halves()
    {
        SourceScale two = new(2);
        Box field = new(161, 305, 721, 77, new SubPixel(0.25, 0, -0.5, 0));

        Assert.Equal((80.625, 152.5, 360.25, 38.5), two.ToCss(field));
        Assert.Equal((640, 400), (two.ToCss(1280), two.ToCss(800)));   // the source viewport (research R-004)
        Assert.Equal((field.X + 0.25, field.Width - 0.5), (two.ToSource(two.ToCss(field).X), two.ToSource(two.ToCss(field).Width)));
        Assert.Equal(SourceScale.One.ToCss(field), (161.25, 305, 720.5, 77));   // 1×: the identity
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void A_scale_factor_must_be_finite_and_positive(double factor) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new SourceScale(factor));
}
