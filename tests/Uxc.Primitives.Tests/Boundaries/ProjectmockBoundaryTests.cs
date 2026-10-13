using System.Diagnostics;
using System.Text.Json;
using Cssimg.Core.Pixels;
using Cssimg.Pxr;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Segmentation;
using Uxc.Testing;

namespace Uxc.Primitives.Tests.Boundaries;

// Curated-mock-up tests for T030 (constitution § Task Prerequisite: Curated Mock-ups). Boxes come from
// tests/golden/curated/projectmock/expected.json (review.status "draft", so these passes are provisional). The
// border widths were measured from mockup.png: 3 px orange on top, left and bottom; 2 px on the right for the
// full-width controls and 3 px for the list box.
public sealed class ProjectmockBoundaryTests
{
    private static readonly Lazy<PixelMatrix> Mock = new(() =>
        PxrDecoder.Decode(File.ReadAllBytes(Path.Combine(TestPaths.Curated("projectmock"), "source.pxr"))));

    private static readonly Lazy<(RegionMap Map, IReadOnlyList<BoundaryAnalysis> Analyses, TimeSpan Elapsed)> Analysed = new(() =>
    {
        RegionLedger ledger = new();
        SegmentationConfig config = new();
        RegionMap map = new AntiAliasResolver(config).Resolve(Mock.Value, new ToleranceSegmenter(2.0).Segment(Mock.Value, ledger), ledger);
        Stopwatch watch = Stopwatch.StartNew();
        IReadOnlyList<BoundaryAnalysis> analyses = new BoundaryAnalyzer(config).Analyze(Mock.Value, map);
        return (map, analyses, watch.Elapsed);
    });

    public static TheoryData<string> BorderedControls() =>
        [.. Controls().Where(c => c.Type is "TextInput" or "TextArea" or "ListBox" or "Select").Select(c => c.Id)];

    [Theory]
    [MemberData(nameof(BorderedControls))]
    public void Each_bordered_control_is_a_white_on_white_fill_inside_an_orange_ring(string controlId)
    {
        Box box = Controls().Single(c => c.Id == controlId).Box;
        (RegionMap map, IReadOnlyList<BoundaryAnalysis> analyses, _) = Analysed.Value;

        BoundaryAnalysis interior = Of(map, analyses, box.X + 6, box.Y + (box.Height / 2));

        Assert.True(interior.Border is not null, $"{controlId}: no border found ({interior})");
        Assert.True(DeltaE.Ciede2000(interior.Border.Color, Color.Parse("#FF6500")) <= 2.0, interior.Border.Color.ToString());
        // Measured: the full-width controls' right border is 2 px (cut at x = 1095); the list box's is a full 3 px.
        double right = controlId == "environments" ? 3 : 2;
        Assert.Equal(new Sides(3, right, 3, 3), interior.Border.Widths);
        Assert.Equal(map.RegionAt(box.X, box.Y + (box.Height / 2)).Id, interior.Border.RingId);
        Assert.Equal(map.RegionAt(0, 0).Id, interior.ParentId);
        Assert.True(interior.FillMatchesParent);   // white inside, white outside: only the border separates them
        Assert.True(interior.Edges.Explicit);
        Assert.Empty(interior.Shadows);
        Assert.Null(interior.Gradient);
    }

    [Fact]
    public void The_button_is_a_flat_contrast_fill_without_border_or_shadow()
    {
        Box box = Controls().Single(c => c.Id == "create").Box;
        (RegionMap map, IReadOnlyList<BoundaryAnalysis> analyses, _) = Analysed.Value;

        BoundaryAnalysis button = Of(map, analyses, box.X + 6, box.Y + (box.Height / 2));

        Assert.Null(button.Border);
        Assert.Equal(map.RegionAt(0, 0).Id, button.ParentId);
        Assert.Equal([EdgeKind.Contrast], button.Edges.Kinds);
        Assert.Empty(button.Shadows);
        Assert.Null(button.Gradient);
    }

    [Fact]
    public void The_mock_has_no_shadows_or_gradients_anywhere()
    {
        // The mock is flat: anything reported here would be a false positive.
        IReadOnlyList<BoundaryAnalysis> analyses = Analysed.Value.Analyses;

        RegionMap map = Analysed.Value.Map;
        string Describe(BoundaryAnalysis a) => $"{map.Regions.Single(r => r.Id == a.RegionId)} shadow={string.Join(",", a.Shadows)} gradient={a.Gradient?.Kind} {a.Gradient?.Angle} {string.Join(",", a.Gradient?.Stops ?? [])}";
        Assert.True(!analyses.Any(a => a.Shadows.Count > 0 || a.Gradient is not null),
            string.Join(Environment.NewLine, analyses.Where(a => a.Shadows.Count > 0 || a.Gradient is not null).Take(12).Select(Describe))
            + Environment.NewLine + "total: " + analyses.Count(a => a.Shadows.Count > 0) + " shadows, " + analyses.Count(a => a.Gradient is not null) + " gradients");
    }

    [Fact]
    public void Analysing_every_region_of_the_mock_is_fast()
    {
        Assert.True(Analysed.Value.Elapsed < TimeSpan.FromSeconds(5), $"boundary analysis took {Analysed.Value.Elapsed}");
    }

    private static BoundaryAnalysis Of(RegionMap map, IReadOnlyList<BoundaryAnalysis> analyses, int x, int y) =>
        analyses.Single(a => a.RegionId == map.RegionAt(x, y).Id);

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
