using System.Diagnostics;
using System.Text.Json;
using Cssimg.Core.Pixels;
using Cssimg.Pxr;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Content;
using Uxc.Primitives.Segmentation;
using Uxc.Testing;

namespace Uxc.Primitives.Tests.Content;

// Curated-mock-up tests for T032 (constitution § Task Prerequisite: Curated Mock-ups). Text and icon boxes come
// from tests/golden/curated/projectmock/expected.json (review.status "draft", so these passes are provisional).
public sealed class ProjectmockContentTests
{
    private const int Slack = 3;

    private static readonly Lazy<PixelMatrix> Mock = new(() =>
        PxrDecoder.Decode(File.ReadAllBytes(Path.Combine(TestPaths.Curated("projectmock"), "source.pxr"))));

    private static readonly Lazy<(RegionMap Map, ContentClassification Content, TimeSpan Elapsed)> Classified = new(() =>
    {
        RegionLedger ledger = new();
        SegmentationConfig config = new();
        RegionMap map = new AntiAliasResolver(config).Resolve(Mock.Value, new ToleranceSegmenter(2.0).Segment(Mock.Value, ledger), ledger);
        IReadOnlyList<BoundaryAnalysis> boundaries = new BoundaryAnalyzer(config).Analyze(Mock.Value, map);
        Stopwatch watch = Stopwatch.StartNew();
        ContentClassification content = new ContentClassifier(config).Classify(Mock.Value, map, boundaries);
        return (map, content, watch.Elapsed);
    });

    // Every text box in expected.json: control text (labels, heading, help), input values and list-box options.
    public static TheoryData<string, int, int, int, int> TextBoxes()
    {
        TheoryData<string, int, int, int, int> data = [];
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.Curated("projectmock"), "expected.json")));
        foreach (JsonElement c in doc.RootElement.GetProperty("controls").EnumerateArray())
        {
            string id = c.GetProperty("id").GetString()!;
            if (c.GetProperty("type").GetString() is "Heading" or "Label" or "Paragraph")
            {
                Add(data, id, c.GetProperty("box"));
            }

            if (c.TryGetProperty("valueBox", out JsonElement value))
            {
                Add(data, id + ".value", value);
            }

            if (c.TryGetProperty("optionBoxes", out JsonElement options))
            {
                foreach (JsonElement option in options.EnumerateArray())
                {
                    Add(data, id + "." + option.GetProperty("text").GetString(), option.GetProperty("box"));
                }
            }
        }

        return data;

        static void Add(TheoryData<string, int, int, int, int> data, string name, JsonElement b) =>
            data.Add(name, b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32());
    }

    [Theory]
    [MemberData(nameof(TextBoxes))]
    public void Each_text_box_is_one_text_line_with_its_measured_bounds(string name, int x, int y, int width, int height)
    {
        Box expected = new(x, y, width, height);
        ContentClassification content = Classified.Value.Content;

        TextLine? line = content.Lines.FirstOrDefault(l => Near(l.Bounds, expected));

        Assert.True(line is not null,
            $"{name} {expected}: no text line within ±{Slack} px. Lines overlapping it: " +
            string.Join("; ", content.Lines.Where(l => l.Bounds.Intersect(expected) is not null).Select(l => $"{l.Bounds} blobs={l.Blobs.Count}")));
    }

    [Fact]
    public void The_select_chevron_is_an_icon()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.Curated("projectmock"), "expected.json")));
        JsonElement b = doc.RootElement.GetProperty("controls").EnumerateArray()
            .Single(c => c.GetProperty("id").GetString() == "regions").GetProperty("chevronBox");
        Box chevron = new(b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32());
        ContentClassification content = Classified.Value.Content;

        Assert.Contains(content.Blobs, b => b.Kind == ContentKind.Icon && Near(b.Features.Bounds, chevron));
    }

    [Fact]
    public void Heading_fringe_pixels_are_part_of_the_heading_line_not_icons()
    {
        Box heading = new(11, 10, 157, 24);
        (RegionMap map, ContentClassification content, _) = Classified.Value;

        RegionContent[] inside = [.. content.Regions.Where(r =>
            map.Regions.Single(m => m.Id == r.RegionId).Bounds is Box b && b.Intersect(heading) == b && b.Width * b.Height < 400)];

        Assert.NotEmpty(inside);
        Assert.All(inside, r => Assert.Equal(ContentKind.Text, r.Kind));
        Assert.Contains(inside, r => r.Role == ContentRole.Fringe);
    }

    [Fact]
    public void The_flat_mock_has_no_images()
    {
        Assert.Empty(Classified.Value.Content.Blobs.Where(b => b.Kind == ContentKind.Image).Select(b => b.Features.Bounds));
    }

    [Fact]
    public void Classifying_the_mock_is_fast()
    {
        Assert.True(Classified.Value.Elapsed < TimeSpan.FromSeconds(5), $"content classification took {Classified.Value.Elapsed}");
    }

    private static bool Near(Box a, Box b) =>
        Math.Abs(a.X - b.X) <= Slack && Math.Abs(a.Y - b.Y) <= Slack && Math.Abs(a.Right - b.Right) <= Slack && Math.Abs(a.Bottom - b.Bottom) <= Slack;
}
