using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Testing.Builders;
using Uxc.Text.Effects;

namespace Uxc.Text.Tests;

// The values TextEffectDetector reports with each effect (tasks.md T188; data-model §8), beyond whether it is found
// (TextEffectDetectorTests, T185): the shadow's offset and colour, the decoration's thickness, the gradient's direction and
// stops, the stroke's colour; and its edge cases: a region without ink, a region outside the matrix, determinism. Device px.
[Trait("Story", "US15")]
public sealed class TextEffectDetectorValueTests
{
    private static readonly Rgba Ink = MatrixBuilder.Hex("#212529"), Grey = MatrixBuilder.Hex("#A6A6A6");

    // "HOTEL"-like block capitals: five 8×12 glyphs (two stems and a bar each) from x = 20, baseline 40, at scale s.
    private static readonly (int X, int Y, int W, int H)[] Caps =
        [.. Enumerable.Range(0, 5).SelectMany(i => new[] { (20 + (i * 12), 28, 2, 12), (26 + (i * 12), 28, 2, 12), (20 + (i * 12), 33, 8, 2) })];

    private static PixelMatrix Draw(int s, Action<MatrixBuilder>? under = null, Action<MatrixBuilder>? over = null, Rgba? ink = null)
    {
        MatrixBuilder b = new(120 * s, 60 * s, MatrixBuilder.White);
        under?.Invoke(b);
        foreach ((int x, int y, int w, int h) in Caps)
        {
            b.Fill(x * s, y * s, w * s, h * s, ink ?? Ink);
        }

        over?.Invoke(b);
        return b.Build();
    }

    private static Box Region(int s) => new(14 * s, 20 * s, 76 * s, 30 * s);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_shadow_reports_its_offset_and_colour(int s)
    {
        PixelMatrix m = Draw(s, under: b =>
        {
            foreach ((int x, int y, int w, int h) in Caps)
            {
                b.Fill((x + 2) * s, (y + 1) * s, w * s, h * s, Grey);
            }
        });

        TextShadowEffect shadow = Assert.Single(TextEffectDetector.Detect(m, Region(s)).Shadows);
        Assert.Equal((2.0 * s, 1.0 * s), (shadow.Dx, shadow.Dy));
        Assert.Equal(new Color(0xA6, 0xA6, 0xA6), shadow.Color);
        Assert.True(shadow.CssReproducible);   // until TextEffectVerifier (T189) renders it
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void An_underline_reports_its_thickness(int s)
    {
        PixelMatrix m = Draw(s, over: b => b.Fill(20 * s, 42 * s, 58 * s, 2 * s, Ink));
        DecorationEffect d = TextEffectDetector.Detect(m, Region(s)).Decoration!;
        Assert.True(d.Underline);
        Assert.Equal(2.0 * s, d.Thickness);
    }

    [Fact]
    public void A_gradient_reports_its_direction_and_end_colours()
    {
        Rgba from = MatrixBuilder.Hex("#0D6EFD"), to = MatrixBuilder.Hex("#198754");
        PixelMatrix m = Draw(1, over: b =>
        {
            // Recolour each glyph column along the gradient, left to right.
            foreach ((int x, int y, int w, int h) in Caps)
            {
                for (int cx = x; cx < x + w; cx++)
                {
                    double t = (cx - 20) / 57.0;
                    b.Fill(cx, y, 1, h, new Rgba((byte)(from.R + (t * (to.R - from.R))), (byte)(from.G + (t * (to.G - from.G))), (byte)(from.B + (t * (to.B - from.B))), 255));
                }
            }
        });

        GradientFillEffect g = TextEffectDetector.Detect(m, Region(1)).GradientFill!;
        Assert.Equal(90, g.Angle);
        Assert.Equal(2, g.Stops.Count);
        Assert.True(ColourNear(g.Stops[0].Color, from, 30) && ColourNear(g.Stops[1].Color, to, 30), $"{g.Stops[0]} → {g.Stops[1]}");
    }

    [Fact]
    public void A_coloured_ring_around_filled_glyphs_is_a_stroke_of_that_colour()
    {
        Rgba ring = MatrixBuilder.Hex("#DC3545");
        PixelMatrix m = Draw(2, under: b =>
        {
            foreach ((int x, int y, int w, int h) in Caps)
            {
                b.Fill((x * 2) - 2, (y * 2) - 2, (w * 2) + 4, (h * 2) + 4, ring);
            }
        }, ink: MatrixBuilder.Hex("#FFC107"));

        StrokeEffect stroke = TextEffectDetector.Detect(m, Region(2)).Stroke!;
        Assert.Equal(new Color(0xDC, 0x35, 0x45), stroke.Color);
    }

    [Fact]
    public void A_region_without_ink_or_outside_the_matrix_has_no_effects()
    {
        PixelMatrix blank = new MatrixBuilder(60, 40, MatrixBuilder.White).Build();
        Assert.Same(TextEffectSet.None, TextEffectDetector.Detect(blank, new Box(0, 0, 60, 40)));
        Assert.Same(TextEffectSet.None, TextEffectDetector.Detect(blank, new Box(100, 100, 20, 20)));
        Assert.Same(TextEffectSet.None, TextEffectDetector.Detect(Draw(1), new Box(0, 0, 2, 2)));
    }

    [Fact]
    public void Detection_is_deterministic()
    {
        PixelMatrix m = Draw(2, over: b => b.Fill(40, 64, 116, 4, Ink));
        Assert.Equal(TextEffectDetector.Detect(m, Region(2)).All(), TextEffectDetector.Detect(m, Region(2)).All());
    }

    private static bool ColourNear(Color c, Rgba expected, int tolerance) =>
        Math.Abs(c.R - expected.R) <= tolerance && Math.Abs(c.G - expected.G) <= tolerance && Math.Abs(c.B - expected.B) <= tolerance;
}
