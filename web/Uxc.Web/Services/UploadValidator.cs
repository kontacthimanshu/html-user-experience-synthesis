using System.Buffers.Binary;
using System.Globalization;
using Microsoft.Extensions.Options;

namespace Uxc.Web.Services;

/// <summary>An accepted image: its real type (from its bytes) and its size.</summary>
/// <param name="Extension">The stored extension: <c>.png</c> or <c>.jpg</c>.</param>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
public sealed record ImageCheck(string Extension, int Width, int Height);

/// <summary>The outcome of checking an upload: the image, or why it was refused.</summary>
/// <param name="Image">The accepted image, when accepted.</param>
/// <param name="Error">Why it was refused, in words for the customer.</param>
public sealed record UploadCheck(ImageCheck? Image, string? Error)
{
    /// <summary>True when the upload was accepted.</summary>
    public bool Accepted => Image is not null;
}

/// <summary>
/// Checks an upload before anything is stored: exactly one PNG or JPEG, judged by its bytes rather than its name or the
/// browser's content type, within the size and pixel limits (large images take minutes and gigabytes to convert).
/// </summary>
public sealed class UploadValidator(IOptions<ConversionOptions> options)
{
    private static readonly string[] Extensions = [".png", ".jpg", ".jpeg"];
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Checks <paramref name="content"/> (read from the start; the stream is left at the start when seekable).</summary>
    public UploadCheck Check(string? fileName, long length, Stream content)
    {
        ArgumentNullException.ThrowIfNull(content);
        ConversionOptions o = options.Value;
        if (length <= 0)
        {
            return Refuse("The file is empty.");
        }

        if (length > o.MaxUploadBytes)
        {
            return Refuse($"The file is larger than {o.MaxUploadBytes / (1024 * 1024)} MB.");
        }

        string extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        if (!Extensions.Contains(extension))
        {
            return Refuse("Only PNG and JPEG (.png, .jpg, .jpeg) files are accepted.");
        }

        byte[] head = new byte[256 * 1024];   // room for EXIF/ICC segments (up to 64 KB each) before a JPEG's frame header
        int read = ReadUpTo(content, head);
        if (content.CanSeek)
        {
            content.Position = 0;
        }

        ReadOnlySpan<byte> bytes = head.AsSpan(0, read);
        ImageCheck? image = TryPng(bytes) ?? TryJpeg(bytes);
        if (image is null)
        {
            return Refuse("The file is not a valid PNG or JPEG image.");
        }

        if (image.Extension == ".png" && extension != ".png" || image.Extension == ".jpg" && extension == ".png")
        {
            return Refuse("The file's contents do not match its extension.");
        }

        if (image.Width <= 0 || image.Height <= 0)
        {
            return Refuse("The image has no size.");
        }

        if (image.Width > o.MaxWidth || image.Height > o.MaxHeight || (long)image.Width * image.Height > o.MaxPixels)
        {
            return Refuse(string.Create(CultureInfo.InvariantCulture,
                $"The image is {image.Width} × {image.Height} px; the largest accepted is {o.MaxWidth} × {o.MaxHeight} px and {o.MaxPixels / 1_000_000.0:0.#} megapixels."));
        }

        return new UploadCheck(image, null);
    }

    /// <summary>A PNG's size from its IHDR chunk.</summary>
    internal static ImageCheck? TryPng(ReadOnlySpan<byte> b)
    {
        if (b.Length < 24 || !b[..8].SequenceEqual(PngSignature) || !b.Slice(12, 4).SequenceEqual("IHDR"u8))
        {
            return null;
        }

        uint w = BinaryPrimitives.ReadUInt32BigEndian(b.Slice(16, 4));
        uint h = BinaryPrimitives.ReadUInt32BigEndian(b.Slice(20, 4));
        return w > int.MaxValue || h > int.MaxValue ? null : new ImageCheck(".png", (int)w, (int)h);
    }

    /// <summary>A JPEG's size from its first start-of-frame marker.</summary>
    internal static ImageCheck? TryJpeg(ReadOnlySpan<byte> b)
    {
        if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8 || b[2] != 0xFF)
        {
            return null;
        }

        int i = 2;
        while (i + 4 <= b.Length)
        {
            if (b[i] != 0xFF)
            {
                return null;
            }

            byte marker = b[i + 1];
            if (marker == 0xFF)   // fill byte
            {
                i++;
                continue;
            }

            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7))   // markers without a length
            {
                i += 2;
                continue;
            }

            if (marker is 0xD9 or 0xDA)   // end of image, or start of scan before any frame header
            {
                return null;
            }

            int segment = BinaryPrimitives.ReadUInt16BigEndian(b.Slice(i + 2, 2));
            if (segment < 2)
            {
                return null;
            }

            bool startOfFrame = marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC;
            if (startOfFrame)
            {
                if (i + 9 > b.Length)
                {
                    return null;
                }

                int h = BinaryPrimitives.ReadUInt16BigEndian(b.Slice(i + 5, 2));
                int w = BinaryPrimitives.ReadUInt16BigEndian(b.Slice(i + 7, 2));
                return new ImageCheck(".jpg", w, h);
            }

            i += 2 + segment;
        }

        return null;   // no frame header within the bytes read (for example a huge EXIF block): refused
    }

    private static int ReadUpTo(Stream s, byte[] buffer)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int n = s.Read(buffer, total, buffer.Length - total);
            if (n == 0)
            {
                break;
            }

            total += n;
        }

        return total;
    }

    private static UploadCheck Refuse(string error) => new(null, error);
}
