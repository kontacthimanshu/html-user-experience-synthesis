namespace Uxc.Core.Geometry;

/// <summary>
/// Coordinate normalisation between the mock-up's source pixels and CSS pixels (research R-004: the source viewport is the
/// pixel size divided by the device scale factor; FR-162). CSS values are kept on the 1/64 px grid (<see cref="SubPixel.Quantum"/>),
/// so normalising and mapping back lands within half a CSS quantum of the source coordinate (<see cref="Tolerance"/>), and
/// exactly on it for source coordinates on the scaled grid.
/// </summary>
public readonly record struct SourceScale
{
    /// <summary>The identity: a 1× mock-up, whose source pixels are CSS pixels.</summary>
    public static SourceScale One { get; } = new(1);

    /// <summary>Creates the normalisation for device scale factor <paramref name="factor"/>.</summary>
    public SourceScale(double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(factor), factor, "A scale factor must be a finite number > 0.");
        }

        Factor = factor;
    }

    /// <summary>The device scale factor: source pixels per CSS pixel.</summary>
    public double Factor { get; }

    /// <summary>The largest distance, in source pixels, between a coordinate and its mapping back from CSS: half a CSS quantum.</summary>
    public double Tolerance => Factor * SubPixel.Quantum / 2;

    /// <summary>The CSS pixel value of source coordinate <paramref name="sourcePx"/>, on the 1/64 px grid.</summary>
    public double ToCss(double sourcePx) => SubPixel.Quantise(sourcePx / Factor);

    /// <summary>The source coordinate of CSS pixel value <paramref name="cssPx"/>.</summary>
    public double ToSource(double cssPx) => cssPx * Factor;

    /// <summary>The CSS box of source box <paramref name="box"/>, its sub-pixel refinement included: (x, y, width, height).</summary>
    public (double X, double Y, double Width, double Height) ToCss(Box box) =>
        (ToCss(box.X + box.SubPixel.Dx), ToCss(box.Y + box.SubPixel.Dy), ToCss(box.Width + box.SubPixel.Dw), ToCss(box.Height + box.SubPixel.Dh));
}
