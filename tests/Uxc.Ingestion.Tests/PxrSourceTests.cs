using System.Text;
using Cssimg.Core.Pixels;
using Cssimg.Decoding;
using Cssimg.Pxr;
using Uxc.Core.Errors;
using Uxc.Core.Run;
using Uxc.Testing;

namespace Uxc.Ingestion.Tests;

// PxrSource portion of tasks.md T027 (written first, for T026).
public sealed class PxrSourceTests : IDisposable
{
    private readonly string _run = Path.Combine(Path.GetTempPath(), "uxc-pxrsource-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_run))
        {
            Directory.Delete(_run, recursive: true);
        }
    }

    private string Artifacts => Path.Combine(_run, "artifacts");

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    private static string Projectmock(string file) => Path.Combine(TestPaths.Curated("projectmock"), file);

    [Fact]
    public void The_curated_mock_encodes_to_the_same_bytes_as_cssimg_pxr_encode()
    {
        IngestionResult result = new PxrSource().Ingest(Projectmock("mockup.png"), Artifacts);

        Assert.Equal(Path.Combine(Artifacts, "source.pxr"), result.PxrPath);
        Assert.Equal(File.ReadAllBytes(Projectmock("source.pxr")), File.ReadAllBytes(result.PxrPath));   // readable profile, RGB
    }

    [Fact]
    public void Raster_input_produces_linked_mockup_and_pxr_records()
    {
        IngestionResult result = new PxrSource().Ingest(Projectmock("mockup.png"), Artifacts);
        string fileDigest = Digest.OfFile(Projectmock("mockup.png"));

        UxMockup mockup = result.Mockup;
        Assert.Equal(MockupFormat.Png, mockup.SourceFormat);
        Assert.Equal((1099, 913), (mockup.Width, mockup.Height));
        Assert.Equal(fileDigest, mockup.Digest);
        Assert.Equal(fileDigest["sha256:".Length..][..16], mockup.Id);
        Assert.Equal(Projectmock("mockup.png"), mockup.SourcePath);

        PxrDocumentInfo pxr = result.Pxr;
        Assert.Equal(Digest.OfFile(result.PxrPath), pxr.Id);
        Assert.Equal(mockup.Id, pxr.MockupId);
        Assert.Equal("PXR1", pxr.PxrVersion);
        Assert.Equal(PxrPixelFormat.Rgb, pxr.PixelFormat);
        Assert.Equal((1099, 913), (pxr.Width, pxr.Height));
        Assert.Equal(new ImageSharpDecoder().Version, pxr.Converter.DecoderVersion);
        Assert.Same(result.Pxr.Matrix, pxr.Matrix);
    }

    [Fact]
    public void The_converter_names_the_cssimg_submodule_commit_embedded_at_build_time()
    {
        PxrConverter converter = new PxrSource().Ingest(Fixture("pattern-4x3.bmp"), Artifacts).Pxr.Converter;

        Assert.Matches("^[0-9a-f]{40}$", converter.Commit);
        Assert.Equal(PxrSource.CssimgCommit, converter.Commit);
        Assert.Equal("https://github.com/kontacthimanshu/css-approximation-of-an-image.git", converter.Repo);
    }

    [Theory]
    [InlineData("pattern-4x3.png", PxrPixelFormat.Rgba)]    // has alpha 0 and 128
    [InlineData("pattern-4x3.webp", PxrPixelFormat.Rgba)]
    [InlineData("pattern-4x3.bmp", PxrPixelFormat.Rgb)]
    [InlineData("pattern-4x3.tiff", PxrPixelFormat.Rgb)]
    public void Rgba_is_used_iff_any_pixel_is_not_opaque(string fixture, PxrPixelFormat expected)
    {
        IngestionResult result = new PxrSource().Ingest(Fixture(fixture), Artifacts);

        Assert.Equal(expected, result.Pxr.PixelFormat);
        Assert.True(PxrRoundTripVerifier.Compare(result.Pxr.Matrix, PxrDecoder.Decode(File.ReadAllBytes(result.PxrPath))).IsLossless);
    }

    [Fact]
    public void Pxr_input_is_decoded_and_copied_verbatim_without_re_encoding()
    {
        // A deliberately non-canonical but valid document: the compact profile, which uxc would never write.
        PixelMatrix png = new ImageSharpDecoder().Decode(Fixture("pattern-4x3.png"));
        string compact = PxrEncoder.Encode(png, PxrPixelFormat.Rgba, PxrProfile.Compact);
        string input = Path.Combine(_run, "given.pxr");
        Directory.CreateDirectory(_run);
        File.WriteAllBytes(input, Encoding.UTF8.GetBytes(compact));

        IngestionResult result = new PxrSource().Ingest(input, Artifacts);

        Assert.Equal(File.ReadAllBytes(input), File.ReadAllBytes(result.PxrPath));   // FR-005: no re-encoding
        Assert.Equal(MockupFormat.Pxr, result.Mockup.SourceFormat);
        Assert.Null(result.Pxr.MockupId);                                             // no raster mock-up behind it
        Assert.Equal(Digest.OfFile(input), result.Pxr.Id);
        Assert.Equal(PxrPixelFormat.Rgba, result.Pxr.PixelFormat);
        Assert.True(PxrRoundTripVerifier.Compare(png, result.Pxr.Matrix).IsLossless);
    }

    [Fact]
    public void Pxr_input_is_recognised_by_content_not_extension()
    {
        string input = Path.Combine(_run, "mock.txt");
        Directory.CreateDirectory(_run);
        File.Copy(Projectmock("source.pxr"), input);

        IngestionResult result = new PxrSource().Ingest(input, Artifacts);

        Assert.Equal(MockupFormat.Pxr, result.Mockup.SourceFormat);
        Assert.Equal((1099, 913), (result.Pxr.Width, result.Pxr.Height));
    }

    [Fact]
    public void Malformed_pxr_is_refused_with_exit_2()
    {
        string input = Path.Combine(_run, "broken.pxr");
        Directory.CreateDirectory(_run);
        File.WriteAllText(input, "PXR1\n2,1\nRGB\nFFFFFF\n");   // one literal for two cells

        UxcRefusal e = Assert.Throws<UxcRefusal>(() => new PxrSource().Ingest(input, Artifacts));

        Assert.Equal(ExitCode.InputRefused, e.ExitCode);
        Assert.Contains("broken.pxr", e.Found, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(Artifacts, "source.pxr")));   // nothing written for refused input
    }

    [Fact]
    public void Missing_files_and_directories_are_refused_with_exit_2_and_nothing_is_written()
    {
        Directory.CreateDirectory(_run);

        Assert.Equal(ExitCode.InputRefused, Assert.Throws<UxcRefusal>(() => new PxrSource().Ingest(Path.Combine(_run, "absent.pxr"), Artifacts)).ExitCode);
        Assert.Equal(ExitCode.InputRefused, Assert.Throws<UxcRefusal>(() => new PxrSource().Ingest(_run, Artifacts)).ExitCode);
        Assert.False(Directory.Exists(Artifacts));
    }

    [Fact]
    public void Oversize_pxr_is_refused_with_exit_2()
    {
        PixelMatrix wide = new ImageSharpDecoder().Decode(Fixture("oversize-4097x1.png"));
        string input = Path.Combine(_run, "wide.pxr");
        Directory.CreateDirectory(_run);
        File.WriteAllText(input, PxrEncoder.Encode(wide, PxrPixelFormat.Rgb, PxrProfile.Readable));

        UxcRefusal e = Assert.Throws<UxcRefusal>(() => new PxrSource().Ingest(input, Artifacts));
        Assert.Equal(ExitCode.InputRefused, e.ExitCode);

        Assert.Equal(4097, new PxrSource(maxDimension: 5000).Ingest(input, Artifacts).Pxr.Width);
    }

    [Theory]
    [InlineData(1.0, 4.0, 3.0)]
    [InlineData(2.0, 2.0, 1.5)]
    [InlineData(0.5, 8.0, 6.0)]
    public void The_source_viewport_is_the_pixel_size_divided_by_the_scale(double scale, double width, double height)
    {
        UxMockup mockup = new PxrSource().Ingest(Fixture("pattern-4x3.bmp"), Artifacts, scale).Mockup;

        Assert.Equal(scale, mockup.ScaleFactor);
        Assert.Equal(new Viewport(width, height), mockup.SourceViewport);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void A_non_positive_scale_is_an_invalid_request(double scale)
    {
        UxcRefusal e = Assert.Throws<UxcRefusal>(() => new PxrSource().Ingest(Fixture("pattern-4x3.bmp"), Artifacts, scale));

        Assert.Equal(ExitCode.InvalidRequest, e.ExitCode);
        Assert.Contains("--scale", e.Found, StringComparison.Ordinal);
    }

    [Fact]
    public void A_scale_suffix_that_disagrees_with_scale_is_reported_not_applied()
    {
        string input = Path.Combine(_run, "screen@2x.bmp");
        Directory.CreateDirectory(_run);
        File.Copy(Fixture("pattern-4x3.bmp"), input);

        IngestionResult defaulted = new PxrSource().Ingest(input, Artifacts);
        Assert.Equal(1.0, defaulted.Mockup.ScaleFactor);
        Assert.Contains(defaulted.Notes, n => n.Contains("@2x", StringComparison.Ordinal) && n.Contains("--scale 2", StringComparison.Ordinal));

        IngestionResult agreed = new PxrSource().Ingest(input, Artifacts, scaleFactor: 2);
        Assert.DoesNotContain(agreed.Notes, n => n.Contains("@2x", StringComparison.Ordinal));
    }

    [Fact]
    public void Gif_frame_notes_are_carried_through()
    {
        IngestionResult result = new PxrSource().Ingest(Fixture("animated-2frames.gif"), Artifacts);

        Assert.Contains(result.Notes, n => n.Contains("first", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Ingesting_twice_is_byte_identical()
    {
        string first = Digest.OfFile(new PxrSource().Ingest(Fixture("pattern-4x3.webp"), Artifacts).PxrPath);
        string second = Digest.OfFile(new PxrSource().Ingest(Fixture("pattern-4x3.webp"), Path.Combine(_run, "again")).PxrPath);

        Assert.Equal(first, second);
    }
}
