using Uxc.Core.Colors;

namespace Uxc.Core.Tests.Colors;

// Color portion of tasks.md T024 (written first, for T016).
public sealed class ColorTests
{
    [Theory]
    [InlineData("#FF6500", 255, 101, 0, 255)]
    [InlineData("#ff6500", 255, 101, 0, 255)]
    [InlineData("#1B1B34", 27, 27, 52, 255)]
    [InlineData("#11223344", 17, 34, 51, 68)]
    [InlineData("#000000FF", 0, 0, 0, 255)]
    public void Parses_hex_with_and_without_alpha(string text, int r, int g, int b, int a)
    {
        Assert.Equal(new Color((byte)r, (byte)g, (byte)b, (byte)a), Color.Parse(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("FF6500")]
    [InlineData("#FF650")]
    [InlineData("#FF65000")]
    [InlineData("#GG6500")]
    [InlineData("#FF6500FF00")]
    [InlineData(" #FF6500")]
    public void Refuses_malformed_hex(string text)
    {
        Assert.False(Color.TryParse(text, out _));
        Assert.Throws<FormatException>(() => Color.Parse(text));
    }

    [Fact]
    public void Formats_upper_case_and_omits_alpha_when_opaque()
    {
        // contracts/run-artifacts.md §1: "#RRGGBB" or "#RRGGBBAA" (upper-case hex).
        Assert.Equal("#FF6500", Color.Parse("#ff6500").ToHex());
        Assert.Equal("#11223344", new Color(0x11, 0x22, 0x33, 0x44).ToHex());
        Assert.Equal("#FF6500", Color.Parse("#FF6500FF").ToHex());
        Assert.Equal("#FF6500", Color.Parse("#FF6500").ToString());
    }

    [Fact]
    public void Round_trips_every_format()
    {
        foreach (string hex in new[] { "#000000", "#FFFFFF", "#CECECE", "#12345678" })
        {
            Assert.Equal(hex, Color.Parse(hex).ToHex());
        }
    }

    [Fact]
    public void Default_alpha_is_opaque()
    {
        Assert.Equal(255, new Color(1, 2, 3).A);
        Assert.True(new Color(1, 2, 3).IsOpaque);
        Assert.False(new Color(1, 2, 3, 0).IsOpaque);
    }

    [Theory]
    // Reference values for sRGB (IEC 61966-2-1) -> CIELAB with the D65 reference white.
    [InlineData("#FFFFFF", 100.0, 0.0, 0.0)]
    [InlineData("#000000", 0.0, 0.0, 0.0)]
    [InlineData("#FF0000", 53.2408, 80.0925, 67.2032)]
    [InlineData("#00FF00", 87.7347, -86.1827, 83.1793)]
    [InlineData("#0000FF", 32.2970, 79.1875, -107.8602)]
    [InlineData("#808080", 53.5850, 0.0, 0.0)]
    public void Converts_srgb_to_cielab_d65(string hex, double l, double a, double b)
    {
        Lab lab = Color.Parse(hex).ToLab();

        Assert.Equal(l, lab.L, 3);
        Assert.Equal(a, lab.A, 3);
        Assert.Equal(b, lab.B, 3);
    }

    [Fact]
    public void Conversion_ignores_alpha()
    {
        // Lab describes the RGB channels; compositing over a background is the caller's job.
        Assert.Equal(Color.Parse("#FF6500").ToLab(), Color.Parse("#FF650080").ToLab());
    }
}
