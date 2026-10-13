using Uxc.Core.Colors;

namespace Uxc.Core.Tests.Colors;

// Color portion of tasks.md T024 (written first, for T016).
public sealed class DeltaETests
{
    // G. Sharma, W. Wu, E. N. Dalal, "The CIEDE2000 color-difference formula: Implementation notes,
    // supplementary test data, and mathematical observations", Color Research & Application 30(1), 2005.
    // All 34 pairs (L1, a1, b1, L2, a2, b2, expected dE00). Pairs 7-16 exercise the hue-angle and
    // neutral-axis edge cases that naive implementations get wrong.
    public static TheoryData<int, double, double, double, double, double, double, double> SharmaPairs => new()
    {
        { 1, 50.0000, 2.6772, -79.7751, 50.0000, 0.0000, -82.7485, 2.0425 },
        { 2, 50.0000, 3.1571, -77.2803, 50.0000, 0.0000, -82.7485, 2.8615 },
        { 3, 50.0000, 2.8361, -74.0200, 50.0000, 0.0000, -82.7485, 3.4412 },
        { 4, 50.0000, -1.3802, -84.2814, 50.0000, 0.0000, -82.7485, 1.0000 },
        { 5, 50.0000, -1.1848, -84.8006, 50.0000, 0.0000, -82.7485, 1.0000 },
        { 6, 50.0000, -0.9009, -85.5211, 50.0000, 0.0000, -82.7485, 1.0000 },
        { 7, 50.0000, 0.0000, 0.0000, 50.0000, -1.0000, 2.0000, 2.3669 },
        { 8, 50.0000, -1.0000, 2.0000, 50.0000, 0.0000, 0.0000, 2.3669 },
        { 9, 50.0000, 2.4900, -0.0010, 50.0000, -2.4900, 0.0009, 7.1792 },
        { 10, 50.0000, 2.4900, -0.0010, 50.0000, -2.4900, 0.0010, 7.1792 },
        { 11, 50.0000, 2.4900, -0.0010, 50.0000, -2.4900, 0.0011, 7.2195 },
        { 12, 50.0000, 2.4900, -0.0010, 50.0000, -2.4900, 0.0012, 7.2195 },
        { 13, 50.0000, -0.0010, 2.4900, 50.0000, 0.0009, -2.4900, 4.8045 },
        { 14, 50.0000, -0.0010, 2.4900, 50.0000, 0.0010, -2.4900, 4.8045 },
        { 15, 50.0000, -0.0010, 2.4900, 50.0000, 0.0011, -2.4900, 4.7461 },
        { 16, 50.0000, 2.5000, 0.0000, 50.0000, 0.0000, -2.5000, 4.3065 },
        { 17, 50.0000, 2.5000, 0.0000, 73.0000, 25.0000, -18.0000, 27.1492 },
        { 18, 50.0000, 2.5000, 0.0000, 61.0000, -5.0000, 29.0000, 22.8977 },
        { 19, 50.0000, 2.5000, 0.0000, 56.0000, -27.0000, -3.0000, 31.9030 },
        { 20, 50.0000, 2.5000, 0.0000, 58.0000, 24.0000, 15.0000, 19.4535 },
        { 21, 50.0000, 2.5000, 0.0000, 50.0000, 3.1736, 0.5854, 1.0000 },
        { 22, 50.0000, 2.5000, 0.0000, 50.0000, 3.2972, 0.0000, 1.0000 },
        { 23, 50.0000, 2.5000, 0.0000, 50.0000, 1.8634, 0.5757, 1.0000 },
        { 24, 50.0000, 2.5000, 0.0000, 50.0000, 3.2592, 0.3350, 1.0000 },
        { 25, 60.2574, -34.0099, 36.2677, 60.4626, -34.1751, 39.4387, 1.2644 },
        { 26, 63.0109, -31.0961, -5.8663, 62.8187, -29.7946, -4.0864, 1.2630 },
        { 27, 61.2901, 3.7196, -5.3901, 61.4292, 2.2480, -4.9620, 1.8731 },
        { 28, 35.0831, -44.1164, 3.7933, 35.0232, -40.0716, 1.5901, 1.8645 },
        { 29, 22.7233, 20.0904, -46.6940, 23.0331, 14.9730, -42.5619, 2.0373 },
        { 30, 36.4612, 47.8580, 18.3852, 36.2715, 50.5065, 21.2231, 1.4146 },
        { 31, 90.8027, -2.0831, 1.4410, 91.1528, -1.6435, 0.0447, 1.4441 },
        { 32, 90.9257, -0.5406, -0.9208, 88.6381, -0.8985, -0.7239, 1.5381 },
        { 33, 6.7747, -0.2908, -2.4247, 5.8714, -0.0985, -2.2286, 0.6377 },
        { 34, 2.0776, 0.0795, -1.1350, 0.9033, -0.0636, -0.5514, 0.9082 },
    };

    [Theory]
    [MemberData(nameof(SharmaPairs))]
    public void Ciede2000_matches_the_Sharma_2005_reference_data(
        int pair, double l1, double a1, double b1, double l2, double a2, double b2, double expected)
    {
        double actual = DeltaE.Ciede2000(new Lab(l1, a1, b1), new Lab(l2, a2, b2));

        Assert.True(Math.Abs(actual - expected) < 5e-5, $"pair {pair}: expected {expected}, got {actual:F6}");
    }

    [Theory]
    [MemberData(nameof(SharmaPairs))]
    public void Ciede2000_is_symmetric(
        int pair, double l1, double a1, double b1, double l2, double a2, double b2, double expected)
    {
        _ = pair;
        _ = expected;
        Lab x = new(l1, a1, b1);
        Lab y = new(l2, a2, b2);

        Assert.Equal(DeltaE.Ciede2000(x, y), DeltaE.Ciede2000(y, x), 12);
    }

    [Fact]
    public void Identical_colours_have_zero_difference()
    {
        Assert.Equal(0.0, DeltaE.Ciede2000(Color.Parse("#FF6500"), Color.Parse("#FF6500")));
    }

    [Fact]
    public void Colour_overload_uses_the_srgb_to_lab_conversion()
    {
        Color white = Color.Parse("#FFFFFF");
        Color nearWhite = Color.Parse("#FCFCFC");   // a palette colour of the curated projectmock

        double d = DeltaE.Ciede2000(white, nearWhite);

        Assert.Equal(DeltaE.Ciede2000(white.ToLab(), nearWhite.ToLab()), d, 12);
        Assert.InRange(d, 0.5, 2.0);   // visible only on close inspection: below the default 2.0 segmentation tolerance
    }

    [Fact]
    public void Label_orange_and_border_orange_of_projectmock_are_distinguishable()
    {
        // #FF4800 (labels) vs #FF6500 (control borders): segmentation must not merge them at the default
        // tolerance of 2.0 (research R-005).
        Assert.True(DeltaE.Ciede2000(Color.Parse("#FF4800"), Color.Parse("#FF6500")) > 2.0);
    }
}
