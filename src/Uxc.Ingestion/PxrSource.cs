using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json.Serialization;
using Cssimg.Core.Pixels;
using Cssimg.Pxr;
using Uxc.Core.Errors;
using Uxc.Core.Run;

namespace Uxc.Ingestion;

/// <summary>A CSS viewport size in CSS pixels.</summary>
public readonly record struct Viewport(double Width, double Height);

/// <summary>The supplied mock-up (data-model §2, <c>UXMockup</c>).</summary>
public sealed record UxMockup
{
    /// <summary>The first 16 hex digits of the SHA-256 of the file bytes.</summary>
    public required string Id { get; init; }

    /// <summary>The format detected from the bytes.</summary>
    public required MockupFormat SourceFormat { get; init; }

    /// <summary>Width in device pixels.</summary>
    public required int Width { get; init; }

    /// <summary>Height in device pixels.</summary>
    public required int Height { get; init; }

    /// <summary>Device scale factor (<c>--scale</c>, default 1; research R-004).</summary>
    public required double ScaleFactor { get; init; }

    /// <summary><c>width/scale × height/scale</c>: the CSS viewport the fidelity render uses.</summary>
    public required Viewport SourceViewport { get; init; }

    /// <summary>The path as given.</summary>
    public required string SourcePath { get; init; }

    /// <summary>The full SHA-256 of the file bytes.</summary>
    public required string Digest { get; init; }
}

/// <summary>The PXR converter that produced or read the source PXR (FR-008).</summary>
/// <param name="Repo">The cssimg repository URL.</param>
/// <param name="Commit">The cssimg submodule commit compiled into this build.</param>
/// <param name="DecoderVersion">The decoder that decided the canonical pixels (image decoder, adapter or PXR decoder).</param>
public sealed record PxrConverter(string Repo, string Commit, string DecoderVersion);

/// <summary>
/// The source PXR (data-model §3, <c>PXRDocument</c>; named to avoid confusion with cssimg's parsed
/// <see cref="PxrDocument"/>). The <c>.pxr</c> file is the artefact; the matrix is never serialised.
/// </summary>
public sealed record PxrDocumentInfo
{
    /// <summary>The SHA-256 digest of the PXR bytes.</summary>
    public required string Id { get; init; }

    /// <summary>The raster mock-up it was encoded from, or <see langword="null"/> when PXR was the input (FR-005).</summary>
    public required string? MockupId { get; init; }

    /// <summary>The PXR grammar version, <c>PXR1</c>.</summary>
    public required string PxrVersion { get; init; }

    /// <summary><see cref="PxrPixelFormat.Rgba"/> iff any pixel has alpha below 255.</summary>
    public required PxrPixelFormat PixelFormat { get; init; }

    /// <summary>Width in pixels.</summary>
    public required int Width { get; init; }

    /// <summary>Height in pixels.</summary>
    public required int Height { get; init; }

    /// <summary>The converter identity.</summary>
    public required PxrConverter Converter { get; init; }

    /// <summary>The canonical matrix, in memory only: the authoritative visual source for every later stage (FR-002).</summary>
    [JsonIgnore]
    public required PixelMatrix Matrix { get; init; }
}

/// <summary>The ingest stage's result.</summary>
/// <param name="Mockup">The input description.</param>
/// <param name="Pxr">The source PXR and its matrix.</param>
/// <param name="PxrPath">Where <c>source.pxr</c> was written.</param>
/// <param name="Notes">Things to report to the user (ignored frames, scale-suffix hints).</param>
public sealed record IngestionResult(UxMockup Mockup, PxrDocumentInfo Pxr, string PxrPath, IReadOnlyList<string> Notes);

/// <summary>
/// The ingest stage: turns the input into <c>artifacts/source.pxr</c> plus the <see cref="UxMockup"/> and
/// <see cref="PxrDocumentInfo"/> records (research R-001, R-003, R-004; FR-002, FR-005, FR-008).
/// </summary>
/// <remarks>
/// <para>
/// A raster input is decoded by <see cref="ImageIngestor"/>, encoded with <see cref="PxrEncoder"/> in the
/// readable profile (the cssimg CLI default, so the bytes equal <c>cssimg pxr encode</c>), using RGBA iff
/// any alpha is below 255. The bytes are decoded again and compared with <see cref="PxrRoundTripVerifier"/>
/// before anything is written.
/// </para>
/// <para>
/// A PXR input, recognised by its content, is decoded with <see cref="PxrDecoder"/> and copied verbatim:
/// it is never re-encoded, so the artefact is the document the user supplied (FR-005).
/// </para>
/// </remarks>
public sealed class PxrSource
{
    /// <summary>The artefact's file name inside the artifacts directory (contracts/cli.md §9).</summary>
    public const string FileName = "source.pxr";

    /// <summary>The cssimg commit compiled into this build (from <c>external/cssimg</c>'s git metadata).</summary>
    public static readonly string CssimgCommit = Metadata("CssimgCommit");

    /// <summary>The cssimg repository URL (from <c>.gitmodules</c>).</summary>
    public static readonly string CssimgRepository = Metadata("CssimgRepository");

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly ImageIngestor _images;
    private readonly PxrLimits _limits;

    /// <summary>Creates the stage with the <c>limits.maxDimension</c> applied to both image and PXR input.</summary>
    public PxrSource(int maxDimension = 4096)
    {
        _images = new ImageIngestor(maxDimension);
        _limits = new PxrLimits(maxDimension);
    }

    /// <summary>
    /// Ingests <paramref name="inputPath"/> and writes <c>source.pxr</c> into <paramref name="artifactsDirectory"/>.
    /// </summary>
    /// <exception cref="UxcRefusal">
    /// Exit 2 for unreadable, unsupported, malformed or oversize input; exit 4 for a scale that is not a
    /// finite number above 0. Nothing is written for refused input.
    /// </exception>
    public IngestionResult Ingest(string inputPath, string artifactsDirectory, double scaleFactor = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(artifactsDirectory);
        if (!(scaleFactor > 0) || !double.IsFinite(scaleFactor))
        {
            throw new UxcRefusal(ExitCode.InvalidRequest,
                "--scale " + scaleFactor.ToString(CultureInfo.InvariantCulture),
                "a finite device scale factor greater than 0",
                "use the scale the mock-up was exported at, for example --scale 2 for an @2x export");
        }

        byte[] bytes = ReadInput(inputPath);
        string fileDigest = Digest.Of(bytes);
        List<string> notes = [];

        MockupFormat format;
        PixelMatrix matrix;
        PxrPixelFormat pixelFormat;
        byte[] pxrBytes;
        if (LooksLikePxr(bytes))
        {
            format = MockupFormat.Pxr;
            matrix = DecodePxr(bytes, inputPath);
            pixelFormat = DeclaredFormat(bytes) ?? ChooseFormat(matrix);   // recorded as the document declares it
            pxrBytes = bytes;
        }
        else
        {
            IngestedImage image = _images.Ingest(bytes, inputPath);
            format = image.Format;
            matrix = image.Matrix;
            notes.AddRange(image.Notes);
            pixelFormat = ChooseFormat(matrix);
            pxrBytes = Encode(matrix, pixelFormat);
        }

        double? hint = ImageIngestor.ScaleHint(inputPath);
        if (hint is double h && h != scaleFactor)
        {
            notes.Add(string.Create(CultureInfo.InvariantCulture,
                $"The file name suggests an @{h}x export, but the scale used is {scaleFactor}. If the mock-up was exported at {h}x, run with --scale {h}."));
        }

        Directory.CreateDirectory(artifactsDirectory);
        string pxrPath = Path.Combine(artifactsDirectory, FileName);
        File.WriteAllBytes(pxrPath, pxrBytes);

        UxMockup mockup = new()
        {
            Id = fileDigest.Substring(Digest.Prefix.Length, 16),
            SourceFormat = format,
            Width = matrix.Width,
            Height = matrix.Height,
            ScaleFactor = scaleFactor,
            SourceViewport = new Viewport(matrix.Width / scaleFactor, matrix.Height / scaleFactor),
            SourcePath = inputPath,
            Digest = fileDigest,
        };

        PxrDocumentInfo pxr = new()
        {
            Id = Digest.Of(pxrBytes),
            MockupId = format == MockupFormat.Pxr ? null : mockup.Id,
            PxrVersion = PxrHeader.Version1,
            PixelFormat = pixelFormat,
            Width = matrix.Width,
            Height = matrix.Height,
            Converter = new PxrConverter(CssimgRepository, CssimgCommit, matrix.DecoderVersion),
            Matrix = matrix,
        };

        return new IngestionResult(mockup, pxr, pxrPath, notes);
    }

    /// <summary><see cref="PxrPixelFormat.Rgba"/> iff any pixel's alpha is below 255, otherwise <see cref="PxrPixelFormat.Rgb"/>.</summary>
    public static PxrPixelFormat ChooseFormat(PixelMatrix matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        foreach (ReadOnlySpan<Rgba> row in matrix.Rows)
        {
            foreach (Rgba pixel in row)
            {
                if (pixel.A != 255)
                {
                    return PxrPixelFormat.Rgba;
                }
            }
        }

        return PxrPixelFormat.Rgb;
    }

    private static byte[] ReadInput(string path)
    {
        if (Directory.Exists(path))
        {
            throw new UxcRefusal(ExitCode.InputRefused, $"'{path}' is a directory", "a mock-up file", "pass the mock-up file itself");
        }

        if (!File.Exists(path))
        {
            throw new UxcRefusal(ExitCode.InputRefused, $"'{path}' does not exist", "an existing mock-up file", "check the path");
        }

        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new UxcRefusal(ExitCode.InputRefused, $"'{path}' could not be read: {e.Message}", "a readable mock-up file",
                "check the file's permissions");
        }
    }

    // PXR is text whose first line is the version ("PXR1"). A UTF-8 BOM is tolerated here only so that the
    // decoder, not the image path, explains why a BOM-prefixed document is refused.
    private static bool LooksLikePxr(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith("PXR"u8) || bytes.StartsWith("﻿PXR"u8);

    private PixelMatrix DecodePxr(ReadOnlySpan<byte> bytes, string inputPath)
    {
        try
        {
            return PxrDecoder.Decode(bytes, inputPath, _limits);
        }
        catch (PxrFormatException e)
        {
            throw new UxcRefusal(ExitCode.InputRefused, $"'{inputPath}' is not a valid PXR1 document: {e.Message.TrimEnd('.')}",
                string.Create(CultureInfo.InvariantCulture, $"a well-formed PXR1 document of at most {_limits.MaxDimension} px per side (contracts/pxr-format.md in cssimg)"),
                "re-encode the image with 'cssimg pxr encode', or pass the raster mock-up instead");
        }
    }

    // The format the given document declares on its third line. Recorded as given, since the document is not re-encoded.
    private static PxrPixelFormat? DeclaredFormat(ReadOnlySpan<byte> bytes)
    {
        string text = Utf8NoBom.GetString(bytes[..Math.Min(bytes.Length, 64)]);
        string[] lines = text.Split('\n');
        return lines.Length > 2 ? lines[2].TrimEnd('\r') switch
        {
            "RGB" => PxrPixelFormat.Rgb,
            "RGBA" => PxrPixelFormat.Rgba,
            _ => null,
        } : null;
    }

    private static byte[] Encode(PixelMatrix matrix, PxrPixelFormat format)
    {
        // Readable profile: the cssimg CLI default (contracts/cli.md in cssimg), so the bytes equal `cssimg pxr encode`.
        string document = PxrEncoder.Encode(matrix, format, PxrProfile.Readable);
        byte[] bytes = Utf8NoBom.GetBytes(document);

        // Verify the exact bytes about to be written, through the strict byte path, before they become the artefact.
        PxrVerificationResult verification = PxrRoundTripVerifier.Compare(matrix, PxrDecoder.Decode(bytes, FileName, PxrLimits.Unbounded));
        if (!verification.IsLossless)
        {
            throw new InvalidOperationException(
                $"The PXR encoding of the {matrix.Width}×{matrix.Height} input did not round-trip: {verification}. This is a cssimg defect; no artefact was written.");
        }

        return bytes;
    }

    private static string Metadata(string key) =>
        typeof(PxrSource).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().SingleOrDefault(a => a.Key == key)?.Value
        ?? throw new InvalidOperationException($"Assembly metadata '{key}' is missing; it is embedded by Uxc.Ingestion.csproj at build time.");
}
