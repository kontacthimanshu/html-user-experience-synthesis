using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using Uxc.Testing;

namespace Uxc.Golden.Tests.Goldens;

/// <summary>
/// The committed re-encodings of the login-basic mock-up used by the input-format acceptance test (tasks.md T060):
/// <c>formats/mockup.jpg</c> (JPEG, quality 92), <c>formats/mockup.jpeg</c> (JPEG, quality 80, so the two JPEG variants
/// differ) and <c>formats/mockup.webp</c> (lossless WEBP). They are made with the same pinned ImageSharp the ingestor
/// decodes with, from the committed <c>mockup.png</c>; <see cref="Encode"/> reproduces them byte for byte.
/// </summary>
internal static class FormatFixtures
{
    /// <summary>The login-basic golden.</summary>
    public static string Golden { get; } = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic");

    /// <summary>Where the re-encodings live.</summary>
    public static string Directory { get; } = Path.Combine(Golden, "formats");

    /// <summary>The fixtures: file name and encoder.</summary>
    public static IReadOnlyList<(string File, IImageEncoder Encoder)> All { get; } =
    [
        ("mockup.jpg", new JpegEncoder { Quality = 92 }),
        ("mockup.jpeg", new JpegEncoder { Quality = 80 }),
        ("mockup.webp", new WebpEncoder { FileFormat = WebpFileFormatType.Lossless }),
    ];

    /// <summary>Encodes the committed <c>mockup.png</c> as <paramref name="file"/>'s format.</summary>
    public static byte[] Encode(string file)
    {
        IImageEncoder encoder = All.Single(f => f.File == file).Encoder;
        using Image<Rgb24> image = Image.Load<Rgb24>(Path.Combine(Golden, "mockup.png"));
        using MemoryStream bytes = new();
        image.Save(bytes, encoder);
        return bytes.ToArray();
    }
}
