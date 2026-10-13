using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Primitives.Content;
using Uxc.Primitives.Segmentation;
using Uxc.Primitives.Shapes;
using Uxc.Testing.Builders;

namespace Uxc.Primitives.Tests.Content;

// MediaClassifier (tasks.md T159; FR-098, FR-099): photographic areas are found by texture and grain, so a gradient or a soft
// shadow is not a photograph; a photograph that segmentation shatters becomes one image region; and every kind of the
// decision list is reached from its measures.
public sealed class MediaClassifierTests
{
    private static readonly Box Photo = new(40, 40, 160, 96), Gradient = new(240, 40, 160, 96);

    // A smooth tone with deterministic grain (±6 per channel): what a photograph's pixels look like up close.
    private static Rgba PhotoPixel(int x, int y)
    {
        uint h = (uint)((x * 73856093) ^ (y * 19349663));
        h ^= h >> 13;
        h *= 0x5bd1e995;
        h ^= h >> 15;
        int Noise(int shift) => (int)((h >> shift) % 13) - 6;
        return new Rgba((byte)Math.Clamp(90 + x / 2 + Noise(0), 0, 255), (byte)Math.Clamp(120 + y + Noise(8), 0, 255), (byte)Math.Clamp(160 - x / 4 + Noise(16), 0, 255));
    }

    // A linear two-colour gradient: soft steps everywhere, monotone in every channel.
    private static Rgba GradientPixel(int x, int y)
    {
        double t = (x - Gradient.X + (y - Gradient.Y)) / (double)(Gradient.Width + Gradient.Height);
        return new Rgba((byte)(124 + (95 * t)), (byte)(58 - (19 * t)), (byte)(237 - (118 * t)));
    }

    private static PixelMatrix Page() => new MatrixBuilder(440, 176, MatrixBuilder.White)
        .Paint((x, y) => Photo.Contains(x, y) ? PhotoPixel(x, y) : Gradient.Contains(x, y) ? GradientPixel(x, y) : MatrixBuilder.White)
        .Build();

    [Fact]
    public void A_photograph_is_one_area_and_a_gradient_none()
    {
        IReadOnlyList<PhotographicArea> areas = new MediaClassifier().PhotographicAreas(Page());

        PhotographicArea area = Assert.Single(areas);
        Assert.True(area.Bounds.Contains(new Box(Photo.X + MediaClassifier.Tile, Photo.Y + MediaClassifier.Tile, Photo.Width - (2 * MediaClassifier.Tile), Photo.Height - (2 * MediaClassifier.Tile))), $"{area.Bounds}");
        Assert.Null(area.Bounds.Intersect(Gradient));
    }

    [Fact]
    public void The_detector_makes_a_shattered_photograph_one_image_region_and_classifies_it()
    {
        PrimitiveDetection d = new PrimitiveDetector(new SegmentationConfig()).Detect(Page(), new RegionLedger());

        VisualPrimitive image = Assert.Single(d.Primitives, p => Photo.Contains(p.Bounds));   // nothing else inside it
        Assert.Equal(PrimitiveType.ImageRegion, image.PrimitiveType);
        Assert.Equal(Photo, image.Bounds);
        Assert.Equal(MediaKind.PhotographicImage, image.Media?.Kind);
        Assert.True(image.SourceRegions.Count > 1, "the photograph's regions are all its sources");

        Assert.DoesNotContain(d.Primitives, p => p.Bounds.Intersect(Gradient) is not null && p.Media?.Kind == MediaKind.PhotographicImage);
        Assert.All(d.Primitives.Where(p => p.PrimitiveType is not (PrimitiveType.IconRegion or PrimitiveType.ImageRegion)), p => Assert.Null(p.Media));
    }

    [Fact]
    public void Grain_tells_a_photograph_from_a_gradient_with_as_many_colours()
    {
        PixelMatrix page = Page();
        MediaFeatures Of(Box b) => MediaClassifier.Measure(page, [Area(b)], 12, inTextRow: false, enclosure: null);
        MediaFeatures photo = Of(Photo), gradient = Of(Gradient);

        Assert.True(photo.Grain >= MediaClassifier.PhotoGrain, $"photo grain {photo.Grain}");
        Assert.True(gradient.Grain < 0.05, $"gradient grain {gradient.Grain}");
        Assert.True(gradient.Texture >= MediaClassifier.PhotoTexture, $"gradient texture {gradient.Texture}");
        Assert.Equal(MediaKind.PhotographicImage, MediaClassifier.Classify(photo).Kind);
        Assert.NotEqual(MediaKind.PhotographicImage, MediaClassifier.Classify(gradient).Kind);
    }

    public static TheoryData<string, MediaKind> Kinds => new()
    {
        { "photograph", MediaKind.PhotographicImage },
        { "glyph", MediaKind.Glyph },
        { "checkbox mark", MediaKind.ControlIndicator },
        { "select chevron", MediaKind.ControlIndicator },
        { "icon", MediaKind.Icon },
        { "icon on a card", MediaKind.Icon },
        { "icon at a field's start", MediaKind.Icon },
        { "rule", MediaKind.Decorative },
        { "flat shape", MediaKind.Decorative },
        { "logo", MediaKind.Logo },
        { "illustration", MediaKind.Illustration },
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Every_kind_is_reached_from_its_measures(string what, MediaKind kind)
    {
        // Text is 12 px high; sizes below are in text heights.
        MediaFeatures f = what switch
        {
            "photograph" => new(new Box(0, 0, 320, 200), 90, 0.6, 0.5, 0.03, 26, false, null),
            "glyph" => new(new Box(100, 2, 8, 8), 6, 0.05, 0.02, 0.6, 0.7, true, null),
            "checkbox mark" => new(new Box(3, 3, 10, 10), 4, 0.05, 0.02, 0.7, 0.8, false, new Box(0, 0, 16, 16)),
            "select chevron" => new(new Box(220, 14, 12, 8), 4, 0.05, 0.02, 0.7, 1, false, new Box(0, 0, 240, 36)),
            "icon" => new(new Box(0, 0, 24, 24), 10, 0.05, 0.05, 0.6, 2, false, null),
            "icon on a card" => new(new Box(300, 20, 24, 24), 10, 0.05, 0.05, 0.6, 2, false, new Box(0, 0, 400, 560)),
            "icon at a field's start" => new(new Box(8, 10, 16, 16), 10, 0.05, 0.05, 0.6, 1.3, false, new Box(0, 0, 240, 36)),
            "rule" => new(new Box(0, 0, 200, 2), 2, 0, 0, 0.5, 16.7, false, null),
            "flat shape" => new(new Box(0, 0, 60, 54), 6, 0.3, 0.01, 0.02, 5, false, null),
            "logo" => new(new Box(0, 0, 90, 48), 6, 0.05, 0.02, 0.3, 7.5, false, null),
            "illustration" => new(new Box(0, 0, 240, 180), 40, 0.15, 0.05, 0.2, 20, false, null),
            _ => throw new ArgumentOutOfRangeException(nameof(what)),
        };

        MediaClassification c = MediaClassifier.Classify(f);

        Assert.Equal(kind, c.Kind);
        Assert.Contains("colours", c.Reason, StringComparison.Ordinal);
        Assert.Same(f, c.Features);
    }

    // The single region covering box b (a test stand-in: one run per row).
    private static Region Area(Box b) => new RegionMapStub(b).Region;

    private sealed class RegionMapStub
    {
        public RegionMapStub(Box b)
        {
            MatrixBuilder blank = new(b.Right, b.Bottom, MatrixBuilder.White);
            blank.Fill(b.X, b.Y, b.Width, b.Height, MatrixBuilder.Hex("#000000"));
            PixelMatrix m = blank.Build();
            RegionLedger ledger = new();
            SegmentationConfig config = new();
            RegionMap map = new AntiAliasResolver(config).Resolve(m, new ToleranceSegmenter(config.DeltaE00Tolerance).Segment(m, ledger), ledger);
            Region = map.Regions.Single(r => r.Bounds == b);
        }

        public Region Region { get; }
    }
}
