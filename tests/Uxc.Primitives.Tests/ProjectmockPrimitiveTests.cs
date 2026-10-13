using System.Diagnostics;
using System.Text.Json;
using Cssimg.Core.Pixels;
using Cssimg.Pxr;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Primitives.Shapes;
using Uxc.Testing;

namespace Uxc.Primitives.Tests;

// Curated-mock-up tests for T033 (constitution § Task Prerequisite: Curated Mock-ups): the whole primitive stage on
// tests/golden/curated/projectmock. expected.json is review.status "draft", so these passes are provisional.
public sealed class ProjectmockPrimitiveTests
{
    private const int Slack = 3;

    private static readonly Lazy<PixelMatrix> Mock = new(() =>
        PxrDecoder.Decode(File.ReadAllBytes(Path.Combine(TestPaths.Curated("projectmock"), "source.pxr"))));

    private static readonly Lazy<(PrimitiveDetection Detection, RegionLedger Ledger, TimeSpan Elapsed)> Detected = new(() =>
    {
        RegionLedger ledger = new();
        Stopwatch watch = Stopwatch.StartNew();
        PrimitiveDetection detection = new PrimitiveDetector(new SegmentationConfig()).Detect(Mock.Value, ledger);
        return (detection, ledger, watch.Elapsed);
    });

    public static TheoryData<string> Boxes() =>
        [.. Controls().Where(c => c.Type is "TextInput" or "TextArea" or "ListBox" or "Select" or "Button").Select(c => c.Id)];

    public static TheoryData<string> TextControls() =>
        [.. Controls().Where(c => c.Type is "Heading" or "Label" or "Paragraph").Select(c => c.Id)];

    [Theory]
    [MemberData(nameof(Boxes))]
    public void Each_control_box_is_one_rounded_rectangle_primitive_with_its_measured_bounds(string controlId)
    {
        (string _, string type, Box box) = Controls().Single(c => c.Id == controlId);

        VisualPrimitive? p = Detected.Value.Detection.Primitives.FirstOrDefault(p =>
            p.PrimitiveType == PrimitiveType.RoundedRectangle && Near(p.Bounds, box, 1));

        Assert.True(p is not null, $"{controlId} {box}: no rounded-rectangle primitive within ±1 px");
        if (type == "Button")
        {
            Assert.Null(p.Border);
            Assert.True(DeltaE.Ciede2000(p.Fill!.Value, Color.Parse("#FF8400")) <= 2.0);
        }
        else
        {
            Assert.NotNull(p.Border);
            Assert.True(DeltaE.Ciede2000(p.Border.Color, Color.Parse("#FF6500")) <= 2.0);
            Assert.Equal(2, p.SourceRegions.Count);
        }
    }

    [Theory]
    [MemberData(nameof(TextControls))]
    public void Each_heading_label_and_paragraph_is_a_text_primitive(string controlId)
    {
        Box box = Controls().Single(c => c.Id == controlId).Box;

        Assert.Contains(Detected.Value.Detection.Primitives, p => p.PrimitiveType == PrimitiveType.TextRegion && Near(p.Bounds, box, Slack));
    }

    [Fact]
    public void The_select_chevron_is_an_icon_primitive()
    {
        Assert.Contains(Detected.Value.Detection.Primitives, p =>
            p.PrimitiveType == PrimitiveType.IconRegion && Near(p.Bounds, new Box(1074, 535, 14, 9), Slack));
    }

    [Fact]
    public void Every_source_region_of_the_mock_is_accounted_for_and_the_page_is_vom_zero()
    {
        (PrimitiveDetection detection, RegionLedger ledger, _) = Detected.Value;

        ledger.AssertComplete("primitives");
        Assert.Equal(new Box(0, 0, 1099, 913), detection.Primitives[0].Bounds);
        Assert.Equal(detection.Primitives.Count, detection.Primitives.Select(p => p.Id).Distinct().Count());
    }

    [Fact]
    public void The_primitive_stage_runs_on_the_mock_within_ten_seconds()
    {
        Assert.True(Detected.Value.Elapsed < TimeSpan.FromSeconds(10), $"primitive detection took {Detected.Value.Elapsed}");
    }

    private static bool Near(Box a, Box b, int slack) =>
        Math.Abs(a.X - b.X) <= slack && Math.Abs(a.Y - b.Y) <= slack && Math.Abs(a.Right - b.Right) <= slack && Math.Abs(a.Bottom - b.Bottom) <= slack;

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
