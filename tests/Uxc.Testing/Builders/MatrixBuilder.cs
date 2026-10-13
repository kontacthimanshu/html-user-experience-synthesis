using Cssimg.Core.Pixels;

namespace Uxc.Testing.Builders;

/// <summary>
/// Builds small synthetic <see cref="PixelMatrix"/> instances for unit tests. Style parameters for the rule
/// test matrix (scale, border colour, radius, palette, fill-equals-parent) are added by tasks.md T034.
/// </summary>
public sealed class MatrixBuilder
{
    private readonly Rgba[] _pixels;

    /// <summary>Creates a <paramref name="width"/>×<paramref name="height"/> canvas filled with <paramref name="background"/>.</summary>
    public MatrixBuilder(int width, int height, Rgba background)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Width = width;
        Height = height;
        _pixels = new Rgba[width * height];
        Array.Fill(_pixels, background);
    }

    /// <summary>A canvas of <paramref name="cssWidth"/>×<paramref name="cssHeight"/> CSS px at <paramref name="style"/>'s scale, filled with its page colour.</summary>
    public static MatrixBuilder For(MatrixStyle style, int cssWidth, int cssHeight)
    {
        ArgumentNullException.ThrowIfNull(style);
        return new MatrixBuilder(cssWidth * style.Scale, cssHeight * style.Scale, style.Page);
    }

    /// <summary>
    /// Draws a control box at CSS px (<paramref name="x"/>, <paramref name="y"/>, <paramref name="w"/>×<paramref name="h"/>)
    /// in <paramref name="style"/>: its fill, its radius, and (when bordered) a 1 CSS px border, all anti-aliased and scaled.
    /// </summary>
    public MatrixBuilder Box(MatrixStyle style, int x, int y, int w, int h)
    {
        ArgumentNullException.ThrowIfNull(style);
        int s = style.Scale;
        double r = style.RadiusPx(h);
        RoundedRect(x * s, y * s, w * s, h * s, r, style.Fill);
        if (style.Bordered)
        {
            RoundedOutline(x * s, y * s, w * s, h * s, r, s, style.BorderColor);
        }

        return this;
    }

    /// <summary>Opaque white.</summary>
    public static Rgba White => new(255, 255, 255, 255);

    /// <summary>Canvas width.</summary>
    public int Width { get; }

    /// <summary>Canvas height.</summary>
    public int Height { get; }

    /// <summary>An opaque colour from a <c>#RRGGBB</c> string.</summary>
    public static Rgba Hex(string hex)
    {
        Uxc.Core.Colors.Color c = Uxc.Core.Colors.Color.Parse(hex);
        return new Rgba(c.R, c.G, c.B, c.A);
    }

    /// <summary>Sets one pixel.</summary>
    public MatrixBuilder Pixel(int x, int y, Rgba color)
    {
        _pixels[(y * Width) + x] = color;
        return this;
    }

    /// <summary>Fills the rectangle [x, x+w) × [y, y+h), clipped to the canvas.</summary>
    public MatrixBuilder Fill(int x, int y, int w, int h, Rgba color)
    {
        for (int yy = Math.Max(0, y); yy < Math.Min(Height, y + h); yy++)
        {
            for (int xx = Math.Max(0, x); xx < Math.Min(Width, x + w); xx++)
            {
                _pixels[(yy * Width) + xx] = color;
            }
        }

        return this;
    }

    /// <summary>Draws a rectangle outline of <paramref name="thickness"/> px inside [x, x+w) × [y, y+h).</summary>
    public MatrixBuilder Border(int x, int y, int w, int h, Rgba color, int thickness = 1)
    {
        Fill(x, y, w, thickness, color);
        Fill(x, y + h - thickness, w, thickness, color);
        Fill(x, y, thickness, h, color);
        Fill(x + w - thickness, y, thickness, h, color);
        return this;
    }

    /// <summary>Sets each pixel from a function of its coordinates.</summary>
    public MatrixBuilder Paint(Func<int, int, Rgba> color)
    {
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                _pixels[(y * Width) + x] = color(x, y);
            }
        }

        return this;
    }

    /// <summary>
    /// Paints the set of points for which <paramref name="inside"/> holds, anti-aliased: each pixel is blended with
    /// <paramref name="color"/> by the fraction of its <paramref name="supersample"/>² sub-samples that are inside,
    /// as a rasteriser does. Coordinates are continuous (pixel (x, y) spans [x, x+1) × [y, y+1)).
    /// </summary>
    public MatrixBuilder FillShape(Func<double, double, bool> inside, Rgba color, int supersample = 8) =>
        FillShape(inside, color, (0, 0, Width, Height), supersample);

    /// <summary>
    /// As <see cref="FillShape(Func{double, double, bool}, Rgba, int)"/>, sampling only the pixels of <paramref name="bounds"/>
    /// (clipped to the canvas). The result is identical when the shape lies within the bounds; it only saves the work.
    /// </summary>
    public MatrixBuilder FillShape(Func<double, double, bool> inside, Rgba color, (double X, double Y, double W, double H) bounds, int supersample = 8)
    {
        int x0 = Math.Max(0, (int)Math.Floor(bounds.X)), y0 = Math.Max(0, (int)Math.Floor(bounds.Y));
        int x1 = Math.Min(Width, (int)Math.Ceiling(bounds.X + bounds.W)), y1 = Math.Min(Height, (int)Math.Ceiling(bounds.Y + bounds.H));
        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                int hits = 0;
                for (int sy = 0; sy < supersample; sy++)
                {
                    for (int sx = 0; sx < supersample; sx++)
                    {
                        if (inside(x + ((sx + 0.5) / supersample), y + ((sy + 0.5) / supersample)))
                        {
                            hits++;
                        }
                    }
                }

                if (hits > 0)
                {
                    double t = hits / (double)(supersample * supersample);
                    Rgba under = _pixels[(y * Width) + x];
                    _pixels[(y * Width) + x] = new Rgba(
                        (byte)Math.Round((t * color.R) + ((1 - t) * under.R)),
                        (byte)Math.Round((t * color.G) + ((1 - t) * under.G)),
                        (byte)Math.Round((t * color.B) + ((1 - t) * under.B)),
                        255);
                }
            }
        }

        return this;
    }

    /// <summary>An anti-aliased rounded rectangle [x, x+w) × [y, y+h) with corner radius <paramref name="radius"/>.</summary>
    public MatrixBuilder RoundedRect(double x, double y, double w, double h, double radius, Rgba color) =>
        FillShape((px, py) => InRoundedRect(px, py, x, y, w, h, radius), color, (x, y, w, h));

    /// <summary>An anti-aliased rounded-rectangle outline of <paramref name="thickness"/> px drawn inside the box.</summary>
    public MatrixBuilder RoundedOutline(double x, double y, double w, double h, double radius, double thickness, Rgba color) =>
        FillShape((px, py) => InRoundedRect(px, py, x, y, w, h, radius)
            && !InRoundedRect(px, py, x + thickness, y + thickness, w - (2 * thickness), h - (2 * thickness), Math.Max(0, radius - thickness)), color, (x, y, w, h));

    /// <summary>An anti-aliased ellipse inscribed in [x, x+w) × [y, y+h).</summary>
    public MatrixBuilder Ellipse(double x, double y, double w, double h, Rgba color) =>
        FillShape((px, py) => Math.Pow((px - x - (w / 2)) / (w / 2), 2) + Math.Pow((py - y - (h / 2)) / (h / 2), 2) <= 1, color, (x, y, w, h));

    /// <summary>An anti-aliased convex polygon (vertices in order).</summary>
    public MatrixBuilder Polygon(Rgba color, params (double X, double Y)[] vertices) =>
        FillShape((px, py) =>
        {
            int sign = 0;
            for (int i = 0; i < vertices.Length; i++)
            {
                (double ax, double ay) = vertices[i];
                (double bx, double by) = vertices[(i + 1) % vertices.Length];
                double cross = ((bx - ax) * (py - ay)) - ((by - ay) * (px - ax));
                int s = Math.Sign(cross);
                if (s != 0)
                {
                    if (sign != 0 && s != sign)
                    {
                        return false;
                    }

                    sign = s;
                }
            }

            return true;
        }, color, Bounds(vertices));

    private static (double X, double Y, double W, double H) Bounds((double X, double Y)[] vertices)
    {
        double minX = vertices.Min(v => v.X), minY = vertices.Min(v => v.Y);
        return (minX, minY, vertices.Max(v => v.X) - minX, vertices.Max(v => v.Y) - minY);
    }

    private static bool InRoundedRect(double px, double py, double x, double y, double w, double h, double r)
    {
        if (px < x || px >= x + w || py < y || py >= y + h)
        {
            return false;
        }

        double cx = Math.Clamp(px, x + r, x + w - r);
        double cy = Math.Clamp(py, y + r, y + h - r);
        return Math.Pow(px - cx, 2) + Math.Pow(py - cy, 2) <= r * r;
    }

    /// <summary>The matrix, labelled as synthetic.</summary>
    public PixelMatrix Build() => new(Width, Height, _pixels, "sha256:" + new string('0', 64), "uxc-testing/synthetic");
}
