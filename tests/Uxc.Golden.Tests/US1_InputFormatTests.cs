using System.Collections.Concurrent;
using Cssimg.Core.Pixels;
using Uxc.Cli;
using Uxc.Golden.Tests.Goldens;
using Uxc.Ingestion;
using Uxc.Semantic.Serialization;

namespace Uxc.Golden.Tests;

// US1 input formats (tasks.md T060; spec US1 acceptance scenario 1): the login golden re-encoded as JPG, JPEG and WEBP
// (committed under tests/golden/synthetic/login-basic/formats/) each compiles; the lossless WEBP gives the same VOM element
// count as the PNG, and the lossy JPEGs stay within ±10 %.
//
// The fixture checks pass today. The compile checks are written first (tasks.md conventions) and carry Story=US1: they
// fail until T078 implements `uxc generate`.
public sealed class US1_InputFormatTests
{
    private static readonly string Png = Path.Combine(FormatFixtures.Golden, "mockup.png");

    public static TheoryData<string> Formats() => [.. FormatFixtures.All.Select(f => f.File)];

    private static readonly Lazy<PixelMatrix> PngPixels = new(() => new ImageIngestor().Ingest(Png).Matrix);

    // ---- The fixtures --------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Formats))]
    public void Each_fixture_is_the_committed_re_encoding_of_the_mockup(string file)
    {
        Assert.Equal(File.ReadAllBytes(Path.Combine(FormatFixtures.Directory, file)), FormatFixtures.Encode(file));
    }

    [Theory]
    [InlineData("mockup.jpg", MockupFormat.Jpeg)]
    [InlineData("mockup.jpeg", MockupFormat.Jpeg)]
    [InlineData("mockup.webp", MockupFormat.Webp)]
    public void Each_fixture_ingests_as_its_format_at_the_mockup_size(string file, MockupFormat format)
    {
        IngestedImage image = new ImageIngestor().Ingest(Path.Combine(FormatFixtures.Directory, file));

        Assert.Equal(format, image.Format);
        Assert.Equal((PngPixels.Value.Width, PngPixels.Value.Height), (image.Matrix.Width, image.Matrix.Height));
    }

    [Fact]
    public void The_lossless_webp_decodes_to_exactly_the_png_pixels()
    {
        PixelMatrix webp = new ImageIngestor().Ingest(Path.Combine(FormatFixtures.Directory, "mockup.webp")).Matrix;

        for (int y = 0; y < webp.Height; y++)
        {
            Assert.True(webp.GetRow(y).SequenceEqual(PngPixels.Value.GetRow(y)), $"row {y} differs");
        }
    }

    [Theory]
    [InlineData("mockup.jpg", 1.5)]
    [InlineData("mockup.jpeg", 2.5)]
    public void The_jpegs_are_close_to_the_png_but_genuinely_lossy(string file, double maxMeanError)
    {
        PixelMatrix jpeg = new ImageIngestor().Ingest(Path.Combine(FormatFixtures.Directory, file)).Matrix, png = PngPixels.Value;
        long total = 0, differing = 0;
        for (int y = 0; y < png.Height; y++)
        {
            for (int x = 0; x < png.Width; x++)
            {
                Rgba a = jpeg[x, y], b = png[x, y];
                int error = Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
                total += error;
                differing += error > 0 ? 1 : 0;
            }
        }

        double mean = total / (3.0 * png.PixelCount);
        Assert.True(mean <= maxMeanError, $"{file}: mean channel error {mean:0.###}");
        Assert.True(differing > 0, $"{file} is not lossy");
    }

    // ---- Compiling each format (written first: fails until T078) -----------------------------------------------------

    private static readonly ConcurrentDictionary<string, Lazy<Task<(int Exit, string Err, string Out)>>> Compiled = new(StringComparer.Ordinal);

    private static readonly Lazy<string> RunRoot = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "uxc-us1-formats");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        return root;
    });

    private static Task<(int Exit, string Err, string Out)> Compile(string input) => Compiled.GetOrAdd(input, i => new(async () =>
    {
        string output = Path.Combine(RunRoot.Value, Path.GetFileName(i).Replace('.', '-'));
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", i, "--out", output], stdout, stderr);
        return (exit, stderr.ToString(), output);
    })).Value;

    private static async Task<int> VomElements(string input)
    {
        (int exit, string err, string output) = await Compile(input);
        Assert.True(exit is 0 or 1, $"{Path.GetFileName(input)}: exit {exit}; {err.Trim()}");
        return ArtifactSerializer.ReadFile(Artifacts.Vom, Path.Combine(output, "artifacts")).Payload.Elements.Count;
    }

    [Theory]
    [Trait("Story", "US1")]
    [MemberData(nameof(Formats))]
    public async Task Each_format_compiles(string file)
    {
        (int exit, string err, string output) = await Compile(Path.Combine(FormatFixtures.Directory, file));

        Assert.True(exit is 0 or 1, $"{file}: exit {exit}; {err.Trim()}");
        Assert.True(File.Exists(Path.Combine(output, "index.html")));
    }

    [Fact]
    [Trait("Story", "US1")]
    public async Task The_lossless_webp_gives_the_same_vom_element_count_as_the_png()
    {
        Assert.Equal(await VomElements(Png), await VomElements(Path.Combine(FormatFixtures.Directory, "mockup.webp")));
    }

    [Theory]
    [Trait("Story", "US1")]
    [InlineData("mockup.jpg")]
    [InlineData("mockup.jpeg")]
    public async Task The_jpegs_stay_within_ten_percent_of_the_png_vom_element_count(string file)
    {
        int png = await VomElements(Png), jpeg = await VomElements(Path.Combine(FormatFixtures.Directory, file));

        Assert.True(Math.Abs(jpeg - png) <= 0.10 * png, $"{file}: {jpeg} VOM elements vs {png} for the PNG (±10 %)");
    }
}
