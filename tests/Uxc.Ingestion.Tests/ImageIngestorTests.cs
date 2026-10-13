using Cssimg.Core.Pixels;
using Cssimg.Decoding;
using Uxc.Core.Errors;
using Uxc.Core.Run;
using Uxc.Testing;

namespace Uxc.Ingestion.Tests;

// ImageIngestor portion of tasks.md T027 (written first, for T025). Fixtures: fixtures/README.md.
public sealed class ImageIngestorTests
{
    private const string AdapterVersion = "uxc-ingestion/0.1.0+imagesharp-3.1.12";

    // The 4x3 pattern the fixtures were generated from, row-major (fixtures/README.md).
    private static readonly Rgba[] Opaque =
    [
        new(255, 0, 0, 255), new(0, 255, 0, 255), new(0, 0, 255, 255), new(255, 255, 255, 255),
        new(0, 0, 0, 255), new(128, 128, 128, 255), new(240, 120, 32, 255), new(32, 64, 96, 255),
        new(255, 255, 0, 255), new(0, 255, 255, 255), new(255, 0, 255, 255), new(200, 200, 200, 255),
    ];

    private static readonly Rgba[] WithAlpha = MakeAlpha();

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    private static Rgba[] MakeAlpha()
    {
        Rgba[] pixels = (Rgba[])Opaque.Clone();
        pixels[3] = new Rgba(255, 255, 255, 0);
        pixels[7] = new Rgba(32, 64, 96, 128);
        return pixels;
    }

    private static Rgba[] Pixels(PixelMatrix m)
    {
        List<Rgba> all = [];
        foreach (ReadOnlySpan<Rgba> row in m.Rows)
        {
            all.AddRange(row.ToArray());
        }

        return [.. all];
    }

    [Theory]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0 }, MockupFormat.Png)]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, MockupFormat.Jpeg)]
    [InlineData(new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F', 1, 2, 3, 4, (byte)'W', (byte)'E', (byte)'B', (byte)'P' }, MockupFormat.Webp)]
    [InlineData(new byte[] { (byte)'B', (byte)'M', 0, 0 }, MockupFormat.Bmp)]
    [InlineData(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a' }, MockupFormat.Gif)]
    [InlineData(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'7', (byte)'a' }, MockupFormat.Gif)]
    [InlineData(new byte[] { (byte)'I', (byte)'I', 42, 0 }, MockupFormat.Tiff)]
    [InlineData(new byte[] { (byte)'M', (byte)'M', 0, 42 }, MockupFormat.Tiff)]
    public void Formats_are_detected_by_magic_bytes(byte[] header, MockupFormat expected)
    {
        Assert.Equal(expected, ImageIngestor.DetectFormat(header));
    }

    [Theory]
    [InlineData(new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F', 1, 2, 3, 4, (byte)'W', (byte)'A', (byte)'V', (byte)'E' })] // RIFF but not WEBP
    [InlineData(new byte[] { (byte)'<', (byte)'s', (byte)'v', (byte)'g' })]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E })]                                                                                // truncated signature
    [InlineData(new byte[0])]
    public void Unknown_signatures_are_not_guessed(byte[] header)
    {
        Assert.Null(ImageIngestor.DetectFormat(header));
    }

    [Fact]
    public void Png_matrix_is_identical_to_cssimg_decoder_output_for_the_curated_mock()
    {
        string path = Path.Combine(TestPaths.Curated("projectmock"), "mockup.png");

        IngestedImage ingested = new ImageIngestor().Ingest(path);
        PixelMatrix cssimg = new ImageSharpDecoder().Decode(path);

        Assert.Equal(MockupFormat.Png, ingested.Format);
        AssertIdentical(cssimg, ingested.Matrix);
    }

    [Theory]
    [InlineData("pattern-4x3.png", MockupFormat.Png)]
    [InlineData("pattern-4x3.jpg", MockupFormat.Jpeg)]
    public void Png_and_jpeg_are_delegated_to_cssimg_unchanged(string name, MockupFormat format)
    {
        IngestedImage ingested = new ImageIngestor().Ingest(Fixture(name));

        Assert.Equal(format, ingested.Format);
        AssertIdentical(new ImageSharpDecoder().Decode(Fixture(name)), ingested.Matrix);
        Assert.Equal(new ImageSharpDecoder().Version, ingested.Matrix.DecoderVersion);   // bit-identical to `cssimg pxr encode`
    }

    [Theory]
    [InlineData("pattern-4x3.webp", MockupFormat.Webp, true)]
    [InlineData("pattern-4x3.bmp", MockupFormat.Bmp, false)]
    [InlineData("pattern-4x3.tiff", MockupFormat.Tiff, false)]
    public void Webp_bmp_and_tiff_decode_exactly_through_the_adapter(string name, MockupFormat format, bool alpha)
    {
        IngestedImage ingested = new ImageIngestor().Ingest(Fixture(name));

        Assert.Equal(format, ingested.Format);
        Assert.Equal((4, 3), (ingested.Matrix.Width, ingested.Matrix.Height));
        Assert.Equal(alpha ? WithAlpha : Opaque, Pixels(ingested.Matrix));
        Assert.Equal(AdapterVersion, ingested.Matrix.DecoderVersion);
        Assert.Equal(Digest.OfFile(Fixture(name)), ingested.Matrix.SourceDigest);
        Assert.Equal(1, ingested.FrameCount);
        Assert.Empty(ingested.Notes);
    }

    [Fact]
    public void Gif_uses_the_first_frame_and_reports_it()
    {
        IngestedImage ingested = new ImageIngestor().Ingest(Fixture("animated-2frames.gif"));

        Assert.Equal(MockupFormat.Gif, ingested.Format);
        Assert.Equal(Opaque, Pixels(ingested.Matrix));   // frame 0, not the black frame 1
        Assert.Equal(2, ingested.FrameCount);
        Assert.Contains(ingested.Notes, n => n.Contains("first", StringComparison.OrdinalIgnoreCase) && n.Contains('2'));
    }

    [Fact]
    public void The_format_comes_from_the_bytes_not_the_file_name()
    {
        byte[] bytes = File.ReadAllBytes(Fixture("pattern-4x3.webp"));

        IngestedImage ingested = new ImageIngestor().Ingest(bytes, "misnamed.png");

        Assert.Equal(MockupFormat.Webp, ingested.Format);
        Assert.Equal("misnamed.png", ingested.SourceLabel);
    }

    [Fact]
    public void Oversize_images_are_refused_from_the_header()
    {
        UxcRefusal e = Assert.Throws<UxcRefusal>(() => new ImageIngestor().Ingest(Fixture("oversize-4097x1.png")));

        Assert.Equal(ExitCode.InputRefused, e.ExitCode);
        Assert.Contains("4097", e.Found, StringComparison.Ordinal);
        Assert.Contains("4096", e.Required, StringComparison.Ordinal);
        Assert.Contains("limits.maxDimension", e.Instead, StringComparison.Ordinal);
    }

    [Fact]
    public void The_limit_is_configurable()
    {
        IngestedImage ingested = new ImageIngestor(maxDimension: 5000).Ingest(Fixture("oversize-4097x1.png"));
        Assert.Equal(4097, ingested.Matrix.Width);

        Assert.Throws<UxcRefusal>(() => new ImageIngestor(maxDimension: 3).Ingest(Fixture("pattern-4x3.bmp")));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ImageIngestor(maxDimension: 0));
    }

    [Fact]
    public void Svg_is_refused_with_exit_2_naming_the_supported_formats()
    {
        UxcRefusal e = Assert.Throws<UxcRefusal>(() => new ImageIngestor().Ingest(Fixture("vector.svg")));

        Assert.Equal(ExitCode.InputRefused, e.ExitCode);
        foreach (string format in new[] { "PNG", "JPEG", "WEBP", "BMP", "GIF", "TIFF", "PXR" })
        {
            Assert.Contains(format, e.Required, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Truncated_images_are_refused_with_exit_2()
    {
        UxcRefusal e = Assert.Throws<UxcRefusal>(() => new ImageIngestor().Ingest(Fixture("truncated.png")));

        Assert.Equal(ExitCode.InputRefused, e.ExitCode);
        Assert.Contains("truncated.png", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_and_empty_inputs_are_refused_with_exit_2()
    {
        Assert.Equal(ExitCode.InputRefused, Assert.Throws<UxcRefusal>(() => new ImageIngestor().Ingest(Fixture("absent.png"))).ExitCode);
        Assert.Equal(ExitCode.InputRefused, Assert.Throws<UxcRefusal>(() => new ImageIngestor().Ingest([], "empty.png")).ExitCode);
    }

    [Fact]
    public void A_directory_is_refused_with_exit_2()
    {
        UxcRefusal e = Assert.Throws<UxcRefusal>(() => new ImageIngestor().Ingest(Path.Combine(AppContext.BaseDirectory, "fixtures")));

        Assert.Equal(ExitCode.InputRefused, e.ExitCode);
        Assert.Contains("directory", e.Found, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pattern-4x3.webp")]
    [InlineData("animated-2frames.gif")]
    [InlineData("pattern-4x3.tiff")]
    public void A_corrupt_body_behind_a_readable_header_is_refused_with_exit_2(string name)
    {
        // Keep the signature and header, then cut the pixel data short.
        byte[] bytes = File.ReadAllBytes(Fixture(name));
        byte[] cut = bytes[..Math.Max(16, bytes.Length / 3)];

        UxcRefusal e = Assert.Throws<UxcRefusal>(() => new ImageIngestor().Ingest(cut, "cut-" + name));

        Assert.Equal(ExitCode.InputRefused, e.ExitCode);
        Assert.Contains("cut-" + name, e.Found, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("screen@2x.png", 2.0)]
    [InlineData("dir/screen@3x.webp", 3.0)]
    [InlineData("screen@1.5x.png", 1.5)]
    [InlineData("screen.png", null)]
    [InlineData("screen@2x-final.png", null)]   // only a suffix directly before the extension counts
    public void Scale_suffixes_are_read_as_a_hint_only(string label, double? hint)
    {
        Assert.Equal(hint, ImageIngestor.ScaleHint(label));
    }

    private static void AssertIdentical(PixelMatrix expected, PixelMatrix actual)
    {
        Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
        Assert.Equal(expected.SourceDigest, actual.SourceDigest);
        Assert.Equal(expected.DecoderVersion, actual.DecoderVersion);
        Assert.True(Pixels(expected).AsSpan().SequenceEqual(Pixels(actual)), "pixel matrices differ");
    }
}
