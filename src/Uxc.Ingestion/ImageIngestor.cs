using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Cssimg.Core.Pixels;
using Cssimg.Decoding;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Bmp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Tiff;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using Uxc.Core.Errors;
using Uxc.Core.Run;

namespace Uxc.Ingestion;

/// <summary>The mock-up formats uxc accepts (FR-001; data-model §2). Anything else is refused with exit 2.</summary>
public enum MockupFormat
{
    /// <summary>PNG, decoded by cssimg.</summary>
    Png,

    /// <summary>JPEG, decoded by cssimg.</summary>
    Jpeg,

    /// <summary>WEBP, decoded by the ingestion adapter.</summary>
    Webp,

    /// <summary>BMP, decoded by the ingestion adapter.</summary>
    Bmp,

    /// <summary>GIF (first frame only, reported), decoded by the ingestion adapter.</summary>
    Gif,

    /// <summary>TIFF (first page only, reported), decoded by the ingestion adapter.</summary>
    Tiff,

    /// <summary>A PXR document supplied directly (FR-005; handled by <c>PxrSource</c>, not by <see cref="ImageIngestor"/>).</summary>
    Pxr,
}

/// <summary>A decoded raster mock-up.</summary>
/// <param name="Matrix">The canonical matrix: <see cref="PixelMatrix.SourceDigest"/> is the digest of the file bytes.</param>
/// <param name="Format">The format detected from the bytes.</param>
/// <param name="SourceLabel">The path or label as given.</param>
/// <param name="FrameCount">Frames (or pages) in the file; only the first is used.</param>
/// <param name="Notes">Things the user should know, for example that later frames were ignored.</param>
/// <param name="ScaleHint">A scale read from an <c>@2x</c>-style file-name suffix; reported, never applied (research R-004).</param>
public sealed record IngestedImage(
    PixelMatrix Matrix,
    MockupFormat Format,
    string SourceLabel,
    int FrameCount,
    IReadOnlyList<string> Notes,
    double? ScaleHint);

/// <summary>
/// Turns a raster mock-up into the canonical <see cref="PixelMatrix"/> (research R-003, R-004).
/// </summary>
/// <remarks>
/// <para>
/// The format is detected from magic bytes, never from the file name. PNG and JPEG are delegated
/// unchanged to <see cref="ImageSharpDecoder"/>, so their matrices are bit-identical to
/// <c>cssimg pxr encode</c>. WEBP, BMP, GIF and TIFF are decoded here with the same pinned ImageSharp,
/// configured with only those modules, and recorded with the adapter's own <c>decoderVersion</c>.
/// </para>
/// <para>
/// The dimension limit is checked against the header before any pixel buffer is allocated, so an
/// oversize or decompression-bomb input costs a header read, not gigabytes.
/// </para>
/// </remarks>
public sealed partial class ImageIngestor
{
    /// <summary>The <c>decoderVersion</c> recorded on matrices the adapter decodes, e.g. <c>uxc-ingestion/0.1.0+imagesharp-3.1.12</c>.</summary>
    public static readonly string AdapterDecoderVersion = string.Create(CultureInfo.InvariantCulture,
        $"uxc-ingestion/{InformationalVersion(typeof(ImageIngestor).Assembly)}+imagesharp-{InformationalVersion(typeof(Image).Assembly)}");

    /// <summary>The accepted formats, as named in refusals.</summary>
    public const string SupportedFormats = "a PNG, JPEG, WEBP, BMP, GIF or TIFF image, or a PXR document (.pxr)";

    // Header identification for every accepted raster format (to enforce the size limit uniformly).
    // Identification reads metadata only, so it may walk every frame to count them; MaxFrames stays unbounded.
    private static readonly DecoderOptions IdentifyOptions = Options(maxFrames: uint.MaxValue,
        new PngConfigurationModule(), new JpegConfigurationModule(), new WebpConfigurationModule(),
        new BmpConfigurationModule(), new GifConfigurationModule(), new TiffConfigurationModule());

    // Pixel decoding for the adapter formats only; PNG/JPEG never decode here (R-003).
    private static readonly DecoderOptions AdapterOptions = Options(maxFrames: 1,
        new WebpConfigurationModule(), new BmpConfigurationModule(), new GifConfigurationModule(), new TiffConfigurationModule());

    private readonly ImageSharpDecoder _cssimg = new();

    /// <summary>Creates an ingestor that refuses images wider or taller than <paramref name="maxDimension"/> (<c>limits.maxDimension</c>).</summary>
    public ImageIngestor(int maxDimension = 4096)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDimension, 1);
        MaxDimension = maxDimension;
    }

    /// <summary>The largest accepted width or height in pixels.</summary>
    public int MaxDimension { get; }

    /// <summary>Reads and decodes the image at <paramref name="path"/>.</summary>
    /// <exception cref="UxcRefusal">Exit 2: missing, unreadable, unsupported, malformed or oversize input.</exception>
    public IngestedImage Ingest(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (Directory.Exists(path))
        {
            throw Refuse($"'{path}' is a directory", "an image file", "pass the mock-up file itself");
        }

        if (!File.Exists(path))
        {
            throw Refuse($"'{path}' does not exist", "an existing mock-up file", "check the path");
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw Refuse($"'{path}' could not be read: {e.Message}", "a readable mock-up file", "check the file's permissions");
        }

        return Ingest(bytes, path);
    }

    /// <summary>Decodes image bytes; <paramref name="sourceLabel"/> names them in the matrix and in errors.</summary>
    /// <exception cref="UxcRefusal">Exit 2: empty, unsupported, malformed or oversize input.</exception>
    public IngestedImage Ingest(ReadOnlySpan<byte> bytes, string sourceLabel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceLabel);
        if (bytes.IsEmpty)
        {
            throw Refuse($"'{sourceLabel}' is empty", SupportedFormats, "export the mock-up again");
        }

        MockupFormat format = DetectFormat(bytes)
            ?? throw Refuse($"'{sourceLabel}' is not a recognised image format", SupportedFormats,
                "export the mock-up as PNG (lossless) and try again");

        ImageInfo info = Identify(bytes, sourceLabel, format);
        if (info.Width > MaxDimension || info.Height > MaxDimension)
        {
            throw Refuse(string.Create(CultureInfo.InvariantCulture, $"'{sourceLabel}' is {info.Width}×{info.Height} px"),
                string.Create(CultureInfo.InvariantCulture, $"a width and height of at most {MaxDimension} px"),
                "scale the mock-up down, or raise limits.maxDimension in the configuration");
        }

        int frames = Math.Max(1, info.FrameMetadataCollection.Count);
        List<string> notes = [];
        if (frames > 1)
        {
            notes.Add(string.Create(CultureInfo.InvariantCulture,
                $"'{sourceLabel}' has {frames} {(format == MockupFormat.Tiff ? "pages" : "frames")}; only the first was used."));
        }

        PixelMatrix matrix = format is MockupFormat.Png or MockupFormat.Jpeg
            ? DecodeWithCssimg(bytes, sourceLabel)
            : DecodeWithAdapter(bytes, sourceLabel);

        return new IngestedImage(matrix, format, sourceLabel, frames, notes, ScaleHint(sourceLabel));
    }

    /// <summary>The format named by the leading bytes, or <see langword="null"/> when they match no accepted raster format.</summary>
    public static MockupFormat? DetectFormat(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return MockupFormat.Png;
        }

        if (header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return MockupFormat.Jpeg;
        }

        if (header.Length >= 12 && header.StartsWith("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8))
        {
            return MockupFormat.Webp;
        }

        if (header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8))
        {
            return MockupFormat.Gif;
        }

        if (header.StartsWith((ReadOnlySpan<byte>)[(byte)'I', (byte)'I', 42, 0]) || header.StartsWith((ReadOnlySpan<byte>)[(byte)'M', (byte)'M', 0, 42]))
        {
            return MockupFormat.Tiff;
        }

        if (header.StartsWith("BM"u8))
        {
            return MockupFormat.Bmp;
        }

        return null;
    }

    /// <summary>
    /// The scale in an <c>@2x</c>/<c>@1.5x</c> suffix directly before the extension, or <see langword="null"/>.
    /// A hint for the report only; the scale actually used is <c>--scale</c> (research R-004).
    /// </summary>
    public static double? ScaleHint(string sourceLabel)
    {
        ArgumentNullException.ThrowIfNull(sourceLabel);
        Match m = ScaleSuffix().Match(Path.GetFileNameWithoutExtension(sourceLabel));
        return m.Success && double.TryParse(m.Groups[1].ValueSpan, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double scale) && scale > 0
            ? scale
            : null;
    }

    private static ImageInfo Identify(ReadOnlySpan<byte> bytes, string sourceLabel, MockupFormat format)
    {
        try
        {
            return Image.Identify(IdentifyOptions, bytes);
        }
        catch (Exception e) when (IsInputFault(e))
        {
            throw Refuse($"'{sourceLabel}' looks like {format} but its header could not be read: {e.Message}",
                $"a well-formed {format} file", "export the mock-up again; the file may be truncated or corrupt");
        }
    }

    private PixelMatrix DecodeWithCssimg(ReadOnlySpan<byte> bytes, string sourceLabel)
    {
        try
        {
            return _cssimg.Decode(bytes, sourceLabel);
        }
        catch (ImageDecodingException e)
        {
            throw Refuse(e.Message.TrimEnd('.'), "a well-formed PNG or JPEG file", "export the mock-up again; the file may be truncated or corrupt");
        }
    }

    private static PixelMatrix DecodeWithAdapter(ReadOnlySpan<byte> bytes, string sourceLabel)
    {
        Image<Rgba32> image;
        try
        {
            image = Image.Load<Rgba32>(AdapterOptions, bytes);
        }
        catch (Exception e) when (IsInputFault(e))
        {
            throw Refuse($"'{sourceLabel}' could not be decoded: {e.Message}", "a well-formed image file",
                "export the mock-up again, preferably as PNG");
        }

        using (image)
        {
            // Straight (non-premultiplied) RGBA, copied out of ImageSharp's possibly non-contiguous buffer,
            // exactly as Cssimg.Decoding does for PNG/JPEG. MaxFrames = 1, so the root frame is frame 0.
            Rgba32[] decoded = new Rgba32[checked(image.Width * image.Height)];
            image.Frames.RootFrame.CopyPixelDataTo(decoded);
            Rgba[] pixels = new Rgba[decoded.Length];
            for (int i = 0; i < decoded.Length; i++)
            {
                Rgba32 p = decoded[i];
                pixels[i] = new Rgba(p.R, p.G, p.B, p.A);
            }

            return new PixelMatrix(image.Width, image.Height, pixels, Digest.Of(bytes), AdapterDecoderVersion);
        }
    }

    private static DecoderOptions Options(uint maxFrames, params IImageFormatConfigurationModule[] modules)
    {
        // A private configuration, never Configuration.Default (process-wide mutable state), pinned to one
        // thread so decoding cannot depend on the machine (mirrors Cssimg.Decoding.ImageSharpDecoder).
        Configuration configuration = new(modules) { MaxDegreeOfParallelism = 1 };
        return new DecoderOptions { Configuration = configuration, MaxFrames = maxFrames };
    }

    // The bytes are the only input to these calls, so any library failure is a fault in the input (exit 2), not a
    // uxc defect (exit 6). ImageSharp's decoders do not all throw ImageFormatException: a truncated TIFF, for
    // example, surfaces as InvalidOperationException. Cssimg.Decoding draws the same line. Only conditions that say
    // nothing about the input (out of memory, a stack overflow guard) are left to propagate.
    private static bool IsInputFault(Exception e) => e is not (OutOfMemoryException or InsufficientExecutionStackException);

    private static UxcRefusal Refuse(string found, string required, string instead) =>
        new(ExitCode.InputRefused, found, required, instead);

    private static string InformationalVersion(Assembly assembly)
    {
        string? version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(version))
        {
            return assembly.GetName().Version?.ToString() ?? "unknown";
        }

        int plus = version.IndexOf('+', StringComparison.Ordinal);
        return plus >= 0 ? version[..plus] : version;
    }

    [GeneratedRegex(@"@(\d+(?:\.\d+)?)x$", RegexOptions.CultureInvariant)]
    private static partial Regex ScaleSuffix();
}
