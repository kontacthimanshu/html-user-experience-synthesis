using System.Globalization;

namespace Uxc.Core.Geometry;

/// <summary>
/// Sub-pixel refinement of a <see cref="Box"/>: offsets to its position and size in source pixels,
/// quantised to 1/64 px (data-model §1).
/// </summary>
/// <remarks>
/// Quantisation happens on construction, so two values that differ only below 1/64 px compare equal
/// and serialise identically. That keeps artefacts byte-identical across runs (FR-185) without
/// carrying floating-point noise into the output.
/// </remarks>
public readonly record struct SubPixel
{
    /// <summary>The quantum every component is rounded to: 1/64 px.</summary>
    public const double Quantum = 1.0 / 64.0;

    /// <summary>No sub-pixel refinement.</summary>
    public static SubPixel Zero => default;

    /// <summary>Creates a refinement, rounding each component to the nearest 1/64 px (ties to even).</summary>
    public SubPixel(double dx, double dy, double dw, double dh)
    {
        Dx = Quantise(dx);
        Dy = Quantise(dy);
        Dw = Quantise(dw);
        Dh = Quantise(dh);
    }

    /// <summary>Horizontal position offset, in source pixels.</summary>
    public double Dx { get; }

    /// <summary>Vertical position offset, in source pixels.</summary>
    public double Dy { get; }

    /// <summary>Width offset, in source pixels.</summary>
    public double Dw { get; }

    /// <summary>Height offset, in source pixels.</summary>
    public double Dh { get; }

    /// <summary>True when every component is zero.</summary>
    public bool IsZero => Dx == 0 && Dy == 0 && Dw == 0 && Dh == 0;

    /// <summary>Rounds <paramref name="value"/> to the nearest multiple of <see cref="Quantum"/>.</summary>
    public static double Quantise(double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "Sub-pixel offsets must be finite.");
        }

        // Multiplying and dividing by a power of two is exact, so the only rounding is the intended one.
        // "+ 0.0" turns a negative zero into a positive zero, so equal values also format identically.
        return (Math.Round(value * 64.0, MidpointRounding.ToEven) / 64.0) + 0.0;
    }

    /// <inheritdoc />
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Format(Dx, signed: true)}, {Format(Dy)}, {Format(Dw)}, {Format(Dh)}");

    private static string Format(double value, bool signed = false) =>
        signed && value > 0
            ? "+" + value.ToString("R", CultureInfo.InvariantCulture)
            : value.ToString("R", CultureInfo.InvariantCulture);
}

/// <summary>
/// An axis-aligned rectangle in source pixels (origin top-left, x right, y down), with optional
/// sub-pixel refinement. It is the absolute geometry every stage preserves (FR-087, FR-089).
/// </summary>
/// <remarks>
/// <para>
/// Only <see cref="X"/>, <see cref="Y"/>, <see cref="Width"/>, <see cref="Height"/> and
/// <see cref="SubPixel"/> are stored. The inclusive edges <see cref="MinX"/>, <see cref="MaxX"/>,
/// <see cref="MinY"/> and <see cref="MaxY"/> are derived (data-model §1), as are the exclusive
/// <see cref="Right"/> and <see cref="Bottom"/> used for arithmetic.
/// </para>
/// <para>
/// <see cref="Intersect"/>, <see cref="Union"/>, <see cref="IoU"/> and <see cref="Contains(Box)"/>
/// operate on whole pixels. Their results carry no sub-pixel refinement, because sub-pixel detail of
/// two different boxes cannot be combined meaningfully.
/// </para>
/// </remarks>
[System.Text.Json.Serialization.JsonConverter(typeof(Uxc.Core.Serialization.BoxJsonConverter))]
public readonly record struct Box
{
    /// <summary>Creates a box. Width and height must be at least 1, and its edges must fit in <see cref="int"/>.</summary>
    public Box(int x, int y, int width, int height, SubPixel subPixel = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);

        if ((long)x + width > int.MaxValue || (long)y + height > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(width),
                string.Create(CultureInfo.InvariantCulture, $"Box({x}, {y}, {width}x{height}) has an edge beyond {int.MaxValue}."));
        }

        X = x;
        Y = y;
        Width = width;
        Height = height;
        SubPixel = subPixel;
    }

    /// <summary>Left edge (inclusive).</summary>
    public int X { get; }

    /// <summary>Top edge (inclusive).</summary>
    public int Y { get; }

    /// <summary>Width in pixels, at least 1.</summary>
    public int Width { get; }

    /// <summary>Height in pixels, at least 1.</summary>
    public int Height { get; }

    /// <summary>Sub-pixel refinement, quantised to 1/64 px.</summary>
    public SubPixel SubPixel { get; }

    /// <summary>Leftmost pixel column (inclusive); equal to <see cref="X"/>.</summary>
    public int MinX => X;

    /// <summary>Rightmost pixel column (inclusive): <c>X + Width - 1</c>.</summary>
    public int MaxX => X + Width - 1;

    /// <summary>Topmost pixel row (inclusive); equal to <see cref="Y"/>.</summary>
    public int MinY => Y;

    /// <summary>Bottommost pixel row (inclusive): <c>Y + Height - 1</c>.</summary>
    public int MaxY => Y + Height - 1;

    /// <summary>Exclusive right edge: <c>X + Width</c>.</summary>
    public int Right => X + Width;

    /// <summary>Exclusive bottom edge: <c>Y + Height</c>.</summary>
    public int Bottom => Y + Height;

    /// <summary>Number of pixels covered, as <see cref="long"/> so large boxes cannot overflow.</summary>
    public long Area => (long)Width * Height;

    /// <summary>True when pixel (<paramref name="x"/>, <paramref name="y"/>) lies inside the box.</summary>
    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;

    /// <summary>True when <paramref name="other"/> lies entirely inside this box (a box contains itself).</summary>
    public bool Contains(Box other) =>
        other.X >= X && other.Y >= Y && other.Right <= Right && other.Bottom <= Bottom;

    /// <summary>The overlapping region, or <see langword="null"/> when the boxes do not overlap (touching edges do not overlap).</summary>
    public Box? Intersect(Box other)
    {
        int left = Math.Max(X, other.X);
        int top = Math.Max(Y, other.Y);
        int right = Math.Min(Right, other.Right);
        int bottom = Math.Min(Bottom, other.Bottom);
        return right > left && bottom > top ? new Box(left, top, right - left, bottom - top) : null;
    }

    /// <summary>The smallest box containing both boxes.</summary>
    public Box Union(Box other)
    {
        int left = Math.Min(X, other.X);
        int top = Math.Min(Y, other.Y);
        return new Box(left, top, Math.Max(Right, other.Right) - left, Math.Max(Bottom, other.Bottom) - top);
    }

    /// <summary>
    /// Intersection over union: overlap area divided by the area of the set union
    /// (<c>|A| + |B| - |A∩B|</c>, not the bounding box). It is 0 for disjoint boxes and 1 for identical ones.
    /// </summary>
    public double IoU(Box other)
    {
        Box? overlap = Intersect(other);
        if (overlap is not Box o)
        {
            return 0.0;
        }

        long intersection = o.Area;
        return (double)intersection / (Area + other.Area - intersection);
    }

    /// <inheritdoc />
    public override string ToString() =>
        SubPixel.IsZero
            ? string.Create(CultureInfo.InvariantCulture, $"Box({X}, {Y}, {Width}x{Height})")
            : string.Create(CultureInfo.InvariantCulture, $"Box({X}, {Y}, {Width}x{Height}; {SubPixel})");
}
