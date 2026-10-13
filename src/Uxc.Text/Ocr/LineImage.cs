using System.Globalization;
using System.Text;
using Uxc.Text.Lines;

namespace Uxc.Text.Ocr;

/// <summary>
/// The image a recognizer reads for one text line: 8-bit grey, dark ink on white, row-major.
/// </summary>
/// <remarks>
/// <para>
/// It is drawn from the line's <see cref="InkMask"/>, not from the source colours: grey = 255 − coverage. Light text on a
/// dark button, coloured text and sub-pixel fringes all become the same clean dark-on-white line, and pixels of other
/// elements inside the bounds are left out.
/// </para>
/// <para>
/// The mask is padded by half an x-height of white on every side (at least 4 px), as recognizers expect a margin, and
/// upscaled by an integer factor towards a <see cref="TargetXHeight"/> px x-height (1× to 4×), because their
/// binarisation loses the strokes of 7–10 px letters. (On the goldens, 24 px reads every line that 16–40 px read, and
/// also the bold 28 px login heading, which 16–20 px read as "Sign In".) Upscaling is bilinear in fixed-point integer arithmetic, so the
/// image is identical on every platform.
/// </para>
/// </remarks>
public sealed class LineImage
{
    /// <summary>The x-height, in image pixels, the upscale factor aims for.</summary>
    public const int TargetXHeight = 24;

    /// <summary>The largest upscale factor.</summary>
    public const int MaxUpscale = 4;

    private readonly byte[] _pixels;

    /// <summary>Wraps <paramref name="pixels"/> (copied), <paramref name="width"/> × <paramref name="height"/> grey levels.</summary>
    /// <param name="width">Width in pixels.</param>
    /// <param name="height">Height in pixels.</param>
    /// <param name="pixels">The grey levels, row-major.</param>
    /// <param name="scale">The upscale factor from source pixels to image pixels.</param>
    /// <param name="originX">The source x of the image's left edge.</param>
    /// <param name="originY">The source y of the image's top edge.</param>
    public LineImage(int width, int height, ReadOnlySpan<byte> pixels, int scale = 1, int originX = 0, int originY = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (pixels.Length != width * height)
        {
            throw new ArgumentException($"{pixels.Length} pixels for a {width}×{height} image.", nameof(pixels));
        }

        Width = width;
        Height = height;
        Scale = scale;
        OriginX = originX;
        OriginY = originY;
        _pixels = pixels.ToArray();
    }

    /// <summary>The upscale factor: image pixels per source pixel.</summary>
    public int Scale { get; }

    /// <summary>The source x of the image's left edge.</summary>
    public int OriginX { get; }

    /// <summary>The source y of the image's top edge.</summary>
    public int OriginY { get; }

    /// <summary>The source x of image x <paramref name="x"/>.</summary>
    public double ToSourceX(double x) => OriginX + (x / Scale);

    /// <summary>Width in pixels.</summary>
    public int Width { get; }

    /// <summary>Height in pixels.</summary>
    public int Height { get; }

    /// <summary>The grey levels, row-major (0 black ink, 255 white).</summary>
    public ReadOnlySpan<byte> Pixels => _pixels;

    /// <summary>The image as binary PGM (P5), a lossless format every recognizer reads.</summary>
    public byte[] ToPgm()
    {
        byte[] header = Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"P5\n{Width} {Height}\n255\n"));
        return [.. header, .. _pixels];
    }

    /// <summary>The recognition image of <paramref name="line"/>.</summary>
    public static LineImage Of(TextLineGeometry line)
    {
        ArgumentNullException.ThrowIfNull(line);
        InkMask mask = line.RecognitionMask ?? line.Mask;   // the letters with any nested pieces (T213)
        int pad = Math.Max(4, (int)Math.Ceiling(line.XHeight / 2));
        int w = mask.Width + (2 * pad), h = mask.Height + (2 * pad);
        byte[] grey = new byte[w * h];
        Array.Fill(grey, (byte)255);
        bool[] rule = DecorationRows(mask);
        for (int y = 0; y < mask.Height; y++)
        {
            if (rule[y])
            {
                continue;   // an underline or line-through: left white, so the recognizer sees the letters alone (T213)
            }

            for (int x = 0; x < mask.Width; x++)
            {
                grey[((y + pad) * w) + x + pad] = (byte)(255 - mask[x, y]);
            }
        }

        int k = Math.Clamp((int)Math.Round(TargetXHeight / Math.Max(1, line.XHeight), MidpointRounding.AwayFromZero), 1, MaxUpscale);
        (int originX, int originY) = (mask.Bounds.X - pad, mask.Bounds.Y - pad);
        return k == 1 ? new LineImage(w, h, grey, 1, originX, originY) : Upscale(grey, w, h, k, originX, originY);
    }

    /// <summary>
    /// The rows of a decoration line drawn through or under the text (T213): a band at most two rows thick (and at most 15 % of the
    /// line's height) in which ink covers at least 80 % of the width, at least 1.8 times as much as the rows on either side. An
    /// underline crosses a sparse descender zone and a line-through is far fuller than the letter rows around it, whereas a
    /// dense row of small bold letters has dense neighbours. So the decoration, which a recognizer reads as noise, is removed
    /// whole and the letters are left alone.
    /// </summary>
    public static bool[] DecorationRows(InkMask mask)
    {
        ArgumentNullException.ThrowIfNull(mask);
        int[] ink = new int[mask.Height];
        bool[] full = new bool[mask.Height];
        for (int y = 0; y < mask.Height; y++)
        {
            for (int x = 0; x < mask.Width; x++)
            {
                ink[y] += mask[x, y] >= 128 ? 1 : 0;
            }

            full[y] = mask.Width >= 8 && ink[y] >= 0.8 * mask.Width;
        }

        bool[] rule = new bool[mask.Height];
        int thickest = Math.Max(2, (int)(0.15 * mask.Height));
        for (int y = 0; y < mask.Height;)
        {
            if (!full[y])
            {
                y++;
                continue;
            }

            int end = y;
            while (end + 1 < mask.Height && full[end + 1])
            {
                end++;
            }

            int neighbours = Math.Max(y > 0 ? ink[y - 1] : 0, end + 1 < mask.Height ? ink[end + 1] : 0);
            int band = Enumerable.Range(y, end - y + 1).Min(r => ink[r]);
            if (end - y + 1 <= thickest && mask.Height >= 6 && band >= 1.8 * neighbours)
            {
                for (int r = y; r <= end; r++)
                {
                    rule[r] = true;
                }
            }

            y = end + 1;
        }

        return rule;
    }

    // Bilinear upscaling by k, with pixel centres aligned: output pixel (X, Y) samples source ((2X + 1 − k) / 2k, …),
    // computed in units of 1/2k so every weight is an integer.
    private static LineImage Upscale(byte[] source, int w, int h, int k, int originX, int originY)
    {
        int ow = w * k, oh = h * k, unit = 2 * k;
        byte[] output = new byte[ow * oh];
        for (int oy = 0; oy < oh; oy++)
        {
            (int y0, int y1, int fy) = Sample(oy, k, h);
            for (int ox = 0; ox < ow; ox++)
            {
                (int x0, int x1, int fx) = Sample(ox, k, w);
                int top = (source[(y0 * w) + x0] * (unit - fx)) + (source[(y0 * w) + x1] * fx);
                int bottom = (source[(y1 * w) + x0] * (unit - fx)) + (source[(y1 * w) + x1] * fx);
                int value = (top * (unit - fy)) + (bottom * fy);
                int denominator = unit * unit;
                output[(oy * ow) + ox] = (byte)((value + (denominator / 2)) / denominator);
            }
        }

        return new LineImage(ow, oh, output, k, originX, originY);
    }

    // The two source samples around output coordinate o, and the weight of the second, in units of 1/2k.
    private static (int First, int Second, int Weight) Sample(int o, int k, int size)
    {
        int position = (2 * o) + 1 - k; // source coordinate × 2k
        if (position <= 0)
        {
            return (0, 0, 0);
        }

        int first = position / (2 * k), weight = position % (2 * k);
        return first + 1 >= size ? (size - 1, size - 1, 0) : (first, first + 1, weight);
    }
}
