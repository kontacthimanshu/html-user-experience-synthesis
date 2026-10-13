using System.Diagnostics;
using System.Text.Json;
using Cssimg.Core.Pixels;
using Cssimg.Pxr;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Segmentation;
using Uxc.Primitives.Shapes;
using Uxc.Testing;

namespace Uxc.Primitives.Tests.Shapes;

// Curated-mock-up tests for T031 (constitution § Task Prerequisite: Curated Mock-ups). Boxes come from
// tests/golden/curated/projectmock/expected.json (review.status "draft", so these passes are provisional). The
// corner radius (≈ 8 px on every control) was read from mockup.png's anti-aliased corners.
public sealed class ProjectmockShapeTests
{
    private static readonly Lazy<PixelMatrix> Mock = new(() =>
        PxrDecoder.Decode(File.ReadAllBytes(Path.Combine(TestPaths.Curated("projectmock"), "source.pxr"))));

    private static readonly Lazy<(RegionMap Map, IReadOnlyList<ShapeFit> Fits, TimeSpan Elapsed)> Fitted = new(() =>
    {
        RegionLedger ledger = new();
        SegmentationConfig config = new();
        RegionMap map = new AntiAliasResolver(config).Resolve(Mock.Value, new ToleranceSegmenter(2.0).Segment(Mock.Value, ledger), ledger);
        IReadOnlyList<BoundaryAnalysis> boundaries = new BoundaryAnalyzer(config).Analyze(Mock.Value, map);
        Stopwatch watch = Stopwatch.StartNew();
        IReadOnlyList<ShapeFit> fits = new ShapeFitter().Fit(Mock.Value, map, boundaries);
        return (map, fits, watch.Elapsed);
    });

    public static TheoryData<string> BorderedControls() =>
        [.. Controls().Where(c => c.Type is "TextInput" or "TextArea" or "ListBox" or "Select").Select(c => c.Id)];

    [Theory]
    [MemberData(nameof(BorderedControls))]
    public void Each_control_outline_is_a_hollow_rounded_rectangle_with_about_8px_corners(string controlId)
    {
        Box box = Controls().Single(c => c.Id == controlId).Box;
        ShapeFit ring = Of(box.X, box.Y + (box.Height / 2));

        Assert.True(ring.Type == PrimitiveType.RoundedRectangle, $"{controlId}: {ring}");
        Assert.True(ring.Hollow);
        Assert.All(ring.Radii!.Value.All, r => Assert.InRange(r, 6, 10));
    }

    [Fact]
    public void The_button_is_a_filled_rounded_rectangle_with_about_8px_corners()
    {
        Box box = Controls().Single(c => c.Id == "create").Box;
        ShapeFit button = Of(box.X + 6, box.Y + (box.Height / 2));

        Assert.True(button.Type == PrimitiveType.RoundedRectangle, button.ToString());
        Assert.False(button.Hollow);
        Assert.All(button.Radii!.Value.All, r => Assert.InRange(r, 6, 10));
    }

    [Fact]
    public void The_page_is_a_rectangle()
    {
        Assert.Equal(PrimitiveType.Rectangle, Of(0, 0).Type);
    }

    [Fact]
    public void Fitting_every_region_of_the_mock_is_fast()
    {
        Assert.Equal(Fitted.Value.Map.Regions.Count, Fitted.Value.Fits.Count);
        Assert.True(Fitted.Value.Elapsed < TimeSpan.FromSeconds(5), $"shape fitting took {Fitted.Value.Elapsed}");
    }

    private static ShapeFit Of(int x, int y) => Fitted.Value.Fits.Single(f => f.RegionId == Fitted.Value.Map.RegionAt(x, y).Id);

    private static IEnumerable<(string Id, string Type, Box Box)> Controls()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.Curated("projectmock"), "expected.json")));
        foreach (JsonElement control in doc.RootElement.GetProperty("controls").EnumerateArray())
        {
            JsonElement b = control.GetProperty("box");
            yield return (control.GetProperty("id").GetString()!, control.GetProperty("type").GetString()!,
                new Box(b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32()));
        }
    }
}
