using System.Diagnostics.CodeAnalysis;
using System.Globalization;

// The namespace is Uxc.Core.Colors (plural) rather than Uxc.Core.Color: a namespace and a type that
// share the name "Color" make "Color" ambiguous in any file that imports Uxc.Core.
namespace Uxc.Core.Colors;

/// <summary>
/// An sRGB colour with 8-bit red, green, blue and alpha channels, as stored in PXR and emitted in CSS.
/// The original value is always kept (FR-152).
/// </summary>
/// <param name="R">Red channel.</param>
/// <param name="G">Green channel.</param>
/// <param name="B">Blue channel.</param>
/// <param name="A">Alpha channel; 255 (opaque) unless given.</param>
[System.Text.Json.Serialization.JsonConverter(typeof(Uxc.Core.Serialization.ColorJsonConverter))]
public readonly record struct Color(byte R, byte G, byte B, byte A = 255)
{
    /// <summary>True when the colour is fully opaque.</summary>
    public bool IsOpaque => A == 255;

    /// <summary>
    /// Parses <c>#RRGGBB</c> or <c>#RRGGBBAA</c> (hex digits in either case). Anything else, including
    /// surrounding whitespace or a missing <c>#</c>, is refused with a <see cref="FormatException"/>.
    /// </summary>
    public static Color Parse(string text) =>
        TryParse(text, out Color color)
            ? color
            : throw new FormatException(
                $"'{text}' is not a colour. Expected '#RRGGBB' or '#RRGGBBAA' with hexadecimal digits, for example '#FF6500'.");

    /// <summary>Parses <c>#RRGGBB</c> or <c>#RRGGBBAA</c>; returns <see langword="false"/> for anything else.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out Color color)
    {
        color = default;
        if (text is null || text.Length is not (7 or 9) || text[0] != '#')
        {
            return false;
        }

        if (!TryHexByte(text, 1, out byte r) || !TryHexByte(text, 3, out byte g) || !TryHexByte(text, 5, out byte b))
        {
            return false;
        }

        byte a = 255;
        if (text.Length == 9 && !TryHexByte(text, 7, out a))
        {
            return false;
        }

        color = new Color(r, g, b, a);
        return true;
    }

    /// <summary>
    /// Formats as upper-case <c>#RRGGBB</c>, or <c>#RRGGBBAA</c> when not opaque
    /// (contracts/run-artifacts.md §1).
    /// </summary>
    public string ToHex() =>
        IsOpaque
            ? string.Create(CultureInfo.InvariantCulture, $"#{R:X2}{G:X2}{B:X2}")
            : string.Create(CultureInfo.InvariantCulture, $"#{R:X2}{G:X2}{B:X2}{A:X2}");

    /// <summary>
    /// Converts the RGB channels to CIELAB (D65 reference white), treating them as sRGB (IEC 61966-2-1).
    /// Alpha is ignored: compositing over a background is the caller's responsibility.
    /// </summary>
    public Lab ToLab() => Lab.FromSrgb(R, G, B);

    /// <inheritdoc />
    public override string ToString() => ToHex();

    private static bool TryHexByte(string text, int index, out byte value) =>
        byte.TryParse(text.AsSpan(index, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
}

/// <summary>A colour in CIELAB space (D65 reference white): lightness <see cref="L"/> 0–100 and opponent axes <see cref="A"/>, <see cref="B"/>.</summary>
/// <param name="L">Lightness, 0 (black) to 100 (white).</param>
/// <param name="A">Green (negative) to red (positive).</param>
/// <param name="B">Blue (negative) to yellow (positive).</param>
public readonly record struct Lab(double L, double A, double B)
{
    // sRGB (IEC 61966-2-1) to CIE XYZ, D65. Each row sums to the matching D65 reference-white
    // component, so neutral greys map to a = b = 0.
    private const double Xn = 0.95047;
    private const double Yn = 1.0;
    private const double Zn = 1.08883;

    // CIE constants as exact rationals: epsilon = 216/24389, kappa = 24389/27.
    private const double Epsilon = 216.0 / 24389.0;
    private const double Kappa = 24389.0 / 27.0;

    // Linearised sRGB for every 8-bit channel value. Segmentation compares colours for every pixel,
    // so the transfer function is evaluated 256 times once rather than per pixel.
    private static readonly double[] Linear = BuildLinearTable();

    /// <summary>Converts 8-bit sRGB channels to CIELAB.</summary>
    public static Lab FromSrgb(byte r, byte g, byte b)
    {
        double rl = Linear[r];
        double gl = Linear[g];
        double bl = Linear[b];

        double x = (0.4124564 * rl) + (0.3575761 * gl) + (0.1804375 * bl);
        double y = (0.2126729 * rl) + (0.7151522 * gl) + (0.0721750 * bl);
        double z = (0.0193339 * rl) + (0.1191920 * gl) + (0.9503041 * bl);

        double fx = F(x / Xn);
        double fy = F(y / Yn);
        double fz = F(z / Zn);

        return new Lab((116.0 * fy) - 16.0, 500.0 * (fx - fy), 200.0 * (fy - fz));
    }

    private static double F(double t) => t > Epsilon ? Math.Cbrt(t) : ((Kappa * t) + 16.0) / 116.0;

    private static double[] BuildLinearTable()
    {
        double[] table = new double[256];
        for (int i = 0; i < 256; i++)
        {
            double c = i / 255.0;
            table[i] = c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return table;
    }
}
