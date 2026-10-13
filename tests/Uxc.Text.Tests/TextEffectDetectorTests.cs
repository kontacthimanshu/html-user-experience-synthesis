using System.Collections;
using System.Reflection;
using Cssimg.Core.Pixels;
using Uxc.Core.Geometry;
using Uxc.Testing.Builders;
using Uxc.Text.Lines;

namespace Uxc.Text.Tests;

// TextEffectDetector (tasks.md T185, implemented by T188; FR-214, data-model §8 TextEffectSet) on MatrixBuilder-rendered glyph
// strips at 1× and 2×: underline, line-through, overline, shadow, stroke, gradient fill, rotation ±45°, vertical-rl and
// uppercase, each positive (the effect drawn) and negative (the same strip plain, and for each effect the nearest look-alike).
//
// The detector is reached by name, so these tests compile before it exists: `Uxc.Text.Effects.TextEffectDetector` with a
// `Detect(PixelMatrix matrix, Box region)` method (instance or static) returning the region's effect set, whose properties are
// those of data-model §8: Uppercase, Decoration { Underline, LineThrough, Overline }, Shadows (a list), Stroke, GradientFill,
// Rotation { Degrees }, WritingMode { Mode }, each effect present (non-null) only when detected and carrying a Confidence in
// [0, 1]. (Uxc.Text sits below Uxc.Semantic, so T188 decides where that result type lives; the names are the contract.)
//
// Written first: fails until T188 adds the detector. Story=US15; run the rest with --filter "Story!=US15".
[Trait("Story", "US15")]
public sealed class TextEffectDetectorTests
{
    private static readonly Rgba Ink = MatrixBuilder.Hex("#212529"), Grey = MatrixBuilder.Hex("#A6A6A6"), White = MatrixBuilder.White;

    // ---- Glyphs: block letters as rectangles in CSS px (cap height 12, x-height 8, stroke 2), on a baseline ---------------

    private readonly record struct Rect(double X, double Y, double W, double H);

    // The rectangles of one glyph with its left edge at x and baseline at b; the advance is returned through `advance`.
    private static IEnumerable<Rect> Glyph(char g, double x, double b, out double advance)
    {
        List<Rect> r = [];
        void Ring(double h, double w)
        {
            r.Add(new(x, b - h, w, 2));
            r.Add(new(x, b - 2, w, 2));
            r.Add(new(x, b - h, 2, h));
            r.Add(new(x + w - 2, b - h, 2, h));
        }

        switch (g)
        {
            case 'l': r.Add(new(x, b - 12, 2, 12)); advance = 5; break;
            case 'o': Ring(8, 7); advance = 10; break;
            case 'n': r.Add(new(x, b - 8, 2, 8)); r.Add(new(x, b - 8, 7, 2)); r.Add(new(x + 5, b - 8, 2, 8)); advance = 10; break;
            case 'L': r.Add(new(x, b - 12, 2, 12)); r.Add(new(x, b - 2, 8, 2)); advance = 11; break;
            case 'E': r.Add(new(x, b - 12, 2, 12)); r.Add(new(x, b - 12, 8, 2)); r.Add(new(x, b - 7, 6, 2)); r.Add(new(x, b - 2, 8, 2)); advance = 11; break;
            case 'H': r.Add(new(x, b - 12, 2, 12)); r.Add(new(x + 6, b - 12, 2, 12)); r.Add(new(x, b - 7, 8, 2)); advance = 11; break;
            case 'O': Ring(12, 9); advance = 12; break;
            case 'T': r.Add(new(x, b - 12, 10, 2)); r.Add(new(x + 4, b - 12, 2, 12)); advance = 13; break;
            default: advance = 6; break;
        }

        return r;
    }

    private static List<Rect> Strip(string text, double x, double baseline)
    {
        List<Rect> all = [];
        foreach (char g in text)
        {
            all.AddRange(Glyph(g, x, baseline, out double advance));
            x += advance;
        }

        return all;
    }

    private const string Lower = "nol lon nol", Upper = "HOTEL LOT";

    // A canvas of 240×120 CSS px with the strip's baseline at (40, 64); returns the matrix and the region around the text.
    private sealed record Drawn(PixelMatrix Matrix, Box Region);

    private static Drawn Draw(int s, string text, Action<MatrixBuilder, List<Rect>>? under = null, Func<List<Rect>, Func<double, double, bool>>? shape = null,
        Rgba? ink = null, Action<MatrixBuilder, List<Rect>>? over = null, double rotate = 0)
    {
        MatrixBuilder b = new(240 * s, 120 * s, White);
        List<Rect> rects = Strip(text, 40, 64);
        under?.Invoke(b, rects);
        Func<double, double, bool> glyphs = shape?.Invoke(rects) ?? ((x, y) => InGlyphs(rects, x, y));
        (double cx, double cy) = ((rects.Min(r => r.X) + rects.Max(r => r.X + r.W)) / 2, 58.0);   // the strip's centre
        double rad = -rotate * Math.PI / 180, cos = Math.Cos(rad), sin = Math.Sin(rad);
        bool Inside(double px, double py)
        {
            // Device px → CSS px, then undo the rotation about the strip's centre.
            double x = (px / s) - cx, y = (py / s) - cy;
            return glyphs((x * cos) - (y * sin) + cx, (x * sin) + (y * cos) + cy);
        }

        double width = rects.Max(r => r.X + r.W) - 40;
        (double, double, double, double) area = rotate == 0 ? (36 * s, 46 * s, (width + 8) * s, 26 * s) : (0, 0, 240 * s, 120 * s);
        b.FillShape(Inside, ink ?? Ink, area);
        over?.Invoke(b, rects);
        Box region = rotate == 0
            ? new Box((int)(36 * s), (int)(46 * s), (int)((width + 8) * s), (int)(26 * s))
            : new Box(0, 0, 240 * s, 120 * s);
        return new Drawn(b.Build(), region);
    }

    private static bool InGlyphs(List<Rect> rects, double x, double y, double dx = 0, double dy = 0) =>
        rects.Any(r => x - dx >= r.X && x - dx < r.X + r.W && y - dy >= r.Y && y - dy < r.Y + r.H);

    // ---- The detector, by name ---------------------------------------------------------------------------------------------

    private static object Detect(Drawn d)
    {
        Type? type = typeof(TextLineDetector).Assembly.GetType("Uxc.Text.Effects.TextEffectDetector");
        Assert.True(type is not null, "Uxc.Text.Effects.TextEffectDetector does not exist yet (tasks.md T188)");
        MethodInfo? detect = type!.GetMethod("Detect", [typeof(PixelMatrix), typeof(Box)]);
        Assert.True(detect is not null, "TextEffectDetector has no Detect(PixelMatrix, Box) (tasks.md T188)");
        object? instance = detect!.IsStatic ? null : Activator.CreateInstance(type);
        return detect.Invoke(instance, [d.Matrix, d.Region]) ?? throw new Xunit.Sdk.XunitException("Detect returned null");
    }

    private static object? Get(object? o, string name) => o?.GetType().GetProperty(name)?.GetValue(o);

    private static bool Has(object set, string effect)
    {
        object? e = Get(set, effect);
        if (e is null)
        {
            return false;
        }

        if (e is IEnumerable list and not string)
        {
            object[] items = [.. list.Cast<object>()];
            Assert.All(items, ConfidenceInRange);
            return items.Length > 0;
        }

        ConfidenceInRange(e);
        return true;
    }

    private static void ConfidenceInRange(object effect)
    {
        double c = Convert.ToDouble(Get(effect, "Confidence"), System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(c, 0, 1);
    }

    private static bool Decoration(object set, string line) => Get(set, "Decoration") is { } d && Get(d, line) is true;

    // ---- Effects ---------------------------------------------------------------------------------------------------------

    private static Action<MatrixBuilder, List<Rect>> Line(int s, Func<List<Rect>, double> y) => (b, rects) =>
    {
        double x0 = rects.Min(r => r.X), x1 = rects.Max(r => r.X + r.W);
        b.Fill((int)(x0 * s), (int)(y(rects) * s), (int)((x1 - x0) * s), Math.Max(1, s), Ink);
    };

    public static TheoryData<int> Scales() => [1, 2];

    [Theory]
    [MemberData(nameof(Scales))]
    public void A_plain_strip_has_no_effects(int s)
    {
        object set = Detect(Draw(s, Lower));
        foreach (string effect in (string[])["Uppercase", "Shadows", "Stroke", "GradientFill", "Rotation", "WritingMode"])
        {
            Assert.False(Has(set, effect), $"{s}×: {effect} reported on plain lower-case text");
        }

        Assert.False(Decoration(set, "Underline") || Decoration(set, "LineThrough") || Decoration(set, "Overline"), $"{s}×: a decoration on plain text");
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void An_underline_is_found_and_only_where_drawn(int s)
    {
        object underlined = Detect(Draw(s, Lower, over: Line(s, _ => 66)));
        Assert.True(Decoration(underlined, "Underline"), $"{s}×: underline missed");
        Assert.False(Decoration(underlined, "LineThrough") || Decoration(underlined, "Overline"), $"{s}×: an underline read as another line");
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void A_line_through_is_found_and_not_confused_with_an_underline(int s)
    {
        object struck = Detect(Draw(s, Lower, over: Line(s, _ => 60)));
        Assert.True(Decoration(struck, "LineThrough"), $"{s}×: line-through missed");
        Assert.False(Decoration(struck, "Underline"), $"{s}×: a line-through read as an underline");
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void An_overline_is_found_above_capitals(int s)
    {
        object over = Detect(Draw(s, Upper, over: Line(s, _ => 49)));
        Assert.True(Decoration(over, "Overline"), $"{s}×: overline missed");
        Assert.False(Decoration(Detect(Draw(s, Upper)), "Overline"), $"{s}×: the capitals' own top strokes read as an overline");
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void A_shadow_is_found_and_offset_grey_text_alone_is_not_one(int s)
    {
        // The same glyphs in grey, 2 px right and down, under the ink glyphs.
        void Shadow(MatrixBuilder b, List<Rect> rects) =>
            b.FillShape((px, py) => InGlyphs(rects, px / s, py / s, 2, 2), Grey, (36 * s, 46 * s, 200 * s, 30 * s));

        object shadowed = Detect(Draw(s, Lower, under: Shadow));
        Assert.True(Has(shadowed, "Shadows"), $"{s}×: shadow missed");
        Assert.False(Has(Detect(Draw(s, Lower, ink: Grey)), "Shadows"), $"{s}×: grey text alone read as a shadow");
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Outlined_glyphs_have_a_stroke_and_solid_ones_do_not(int s)
    {
        // Hollow capitals: each stroke widened to 4 px and its 2 px core left white, so only a 1 px outline is inked.
        Func<double, double, bool> Hollow(List<Rect> rects) => (x, y) =>
            rects.Any(r => x >= r.X - 1 && x < r.X + r.W + 1 && y >= r.Y - 1 && y < r.Y + r.H + 1)
            && !rects.Any(r => x >= r.X && x < r.X + r.W && y >= r.Y && y < r.Y + r.H);

        Assert.True(Has(Detect(Draw(s, Upper, shape: Hollow)), "Stroke"), $"{s}×: outlined text missed");
        Assert.False(Has(Detect(Draw(s, Upper)), "Stroke"), $"{s}×: solid capitals read as outlined");
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void A_gradient_fill_is_found_and_a_solid_colour_is_not(int s)
    {
        Rgba from = MatrixBuilder.Hex("#6F42C1"), to = MatrixBuilder.Hex("#D63384");
        void Gradient(MatrixBuilder b, List<Rect> rects)
        {
            double x0 = rects.Min(r => r.X), x1 = rects.Max(r => r.X + r.W);
            for (double x = x0; x < x1; x += 1)
            {
                double t = (x - x0) / (x1 - x0), sx = x;
                Rgba c = new((byte)(from.R + (t * (to.R - from.R))), (byte)(from.G + (t * (to.G - from.G))), (byte)(from.B + (t * (to.B - from.B))), 255);
                b.FillShape((px, py) => px / s >= sx && px / s < sx + 1 && InGlyphs(rects, px / s, py / s), c, (sx * s, 46 * s, s, 26 * s));
            }
        }

        object set = Detect(Draw(s, Upper, shape: _ => (_, _) => false, over: Gradient));
        Assert.True(Has(set, "GradientFill"), $"{s}×: gradient fill missed");
        Assert.False(Has(Detect(Draw(s, Upper, ink: from)), "GradientFill"), $"{s}×: solid purple read as a gradient");
    }

    [Theory]
    [InlineData(1, 45)]
    [InlineData(1, -45)]
    [InlineData(2, 45)]
    [InlineData(2, -45)]
    public void Rotated_text_reports_its_angle(int s, double degrees)
    {
        object set = Detect(Draw(s, Lower, rotate: degrees));
        Assert.True(Has(set, "Rotation"), $"{s}× {degrees}°: rotation missed");
        double found = Convert.ToDouble(Get(Get(set, "Rotation"), "Degrees"), System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(found, degrees - 5, degrees + 5);
        Assert.False(Has(set, "WritingMode"), $"{s}× {degrees}°: a 45° rotation read as vertical writing");
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Vertical_rl_text_reports_its_writing_mode_not_a_rotation(int s)
    {
        object set = Detect(Draw(s, Lower, rotate: 90));
        Assert.True(Has(set, "WritingMode"), $"{s}×: vertical writing missed");
        Assert.Equal("VerticalRl", Get(Get(set, "WritingMode"), "Mode")?.ToString());
        Assert.False(Has(set, "Rotation"), $"{s}×: vertical writing reported as a rotation as well");
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Capitals_are_uppercase_and_mixed_heights_are_not(int s)
    {
        Assert.True(Has(Detect(Draw(s, Upper)), "Uppercase"), $"{s}×: capitals missed");
        Assert.False(Has(Detect(Draw(s, Lower)), "Uppercase"), $"{s}×: lower-case text read as capitals");
    }
}
