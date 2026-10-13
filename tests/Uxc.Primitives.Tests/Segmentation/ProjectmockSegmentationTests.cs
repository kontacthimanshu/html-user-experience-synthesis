using System.Diagnostics;
using System.Text.Json;
using Cssimg.Core.Pixels;
using Cssimg.Pxr;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Primitives.Segmentation;
using Uxc.Testing;

namespace Uxc.Primitives.Tests.Segmentation;

// Curated-mock-up tests for T028 and T029 (constitution § Task Prerequisite: Curated Mock-ups). Ground truth is
// tests/golden/curated/projectmock/expected.json; while its review.status is "draft" these passes are provisional.
public sealed class ProjectmockSegmentationTests
{
    private static readonly Lazy<PixelMatrix> Mock = new(() =>
        PxrDecoder.Decode(File.ReadAllBytes(Path.Combine(TestPaths.Curated("projectmock"), "source.pxr"))));

    private static readonly Lazy<SegmentationResult> Segmented = new(() =>
        new ToleranceSegmenter(2.0).Segment(Mock.Value, new RegionLedger()));

    // The controls drawn with an explicit outline (orange border or filled button), from expected.json.
    public static TheoryData<string> OutlinedControls() => [.. OutlinedControlIds()];

    private static IEnumerable<string> OutlinedControlIds() =>
        ExpectedControls().Where(c => c.Type is "TextInput" or "TextArea" or "ListBox" or "Select" or "Button").Select(c => c.Id);

    // Segmentation is 4-connected (T028), so an anti-aliased rounded outline whose stroke steps only diagonally
    // splits into pieces: the list box's ring breaks at (540,514)/(541,515). Joining those pieces is T029's job;
    // here the outline-coloured components inside the box must together span the measured box.
    [Theory]
    [MemberData(nameof(OutlinedControls))]
    public void The_outline_coloured_components_of_each_control_span_its_measured_box(string controlId)
    {
        Box expected = ExpectedControls().Single(c => c.Id == controlId).Box;
        SegmentationResult r = Segmented.Value;

        // The outline colour is whatever covers the middle of the box's left edge.
        Color outline = r.ComponentAt(expected.X, expected.Y + (expected.Height / 2)).MeanColor;
        Box grown = new(expected.X - 1, expected.Y - 1, expected.Width + 2, expected.Height + 2);
        Component[] pieces = [.. r.Components.Where(c =>
            c.Bounds.Intersect(grown) == c.Bounds && DeltaE.Ciede2000(c.MeanColor, outline) <= 2.0)];

        Assert.NotEmpty(pieces);
        Box span = pieces.Skip(1).Aggregate(pieces[0].Bounds, (acc, c) => acc.Union(c.Bounds));
        Assert.True(
            Math.Abs(span.X - expected.X) <= 1 && Math.Abs(span.Y - expected.Y) <= 1 &&
            Math.Abs(span.Right - expected.Right) <= 1 && Math.Abs(span.Bottom - expected.Bottom) <= 1,
            $"{controlId}: outline pieces span {span}, measured {expected}; pieces: {string.Join("; ", pieces.Take(6))}");
    }

    // T029: after anti-alias resolution every outlined control is one region with its measured box.
    [Theory]
    [MemberData(nameof(OutlinedControls))]
    public void After_anti_alias_resolution_each_outlined_control_is_one_region_with_its_measured_box(string controlId)
    {
        Box expected = ExpectedControls().Single(c => c.Id == controlId).Box;
        RegionMap map = Resolved.Value.Map;

        Region outline = map.RegionAt(expected.X, expected.Y + (expected.Height / 2));
        Assert.True(
            Math.Abs(outline.Bounds.X - expected.X) <= 1 && Math.Abs(outline.Bounds.Y - expected.Y) <= 1 &&
            Math.Abs(outline.Bounds.Right - expected.Right) <= 1 && Math.Abs(outline.Bounds.Bottom - expected.Bottom) <= 1,
            $"{controlId}: outline region {outline}, measured {expected}");
    }

    [Theory]
    [MemberData(nameof(OutlinedControls))]
    public void Anti_alias_resolution_never_joins_a_control_interior_to_the_page(string controlId)
    {
        Box expected = ExpectedControls().Single(c => c.Id == controlId).Box;
        RegionMap map = Resolved.Value.Map;

        // Six pixels in from the left border, at mid-height: inside the outline.
        Assert.NotSame(map.RegionAt(0, 0), map.RegionAt(expected.X + 6, expected.Y + (expected.Height / 2)));
    }

    [Fact]
    public void Every_absorbed_component_has_one_merge_entry_and_every_region_none_yet()
    {
        (RegionMap map, RegionLedger ledger) = Resolved.Value;
        HashSet<Uxc.Core.Ids.ElementId> survivors = [.. map.Regions.Select(r => r.Id)];

        Assert.Equal(Segmented.Value.Components.Count - survivors.Count, ledger.Entries.Count);
        Assert.All(ledger.Entries, e => Assert.Contains(e.TargetId!.Value, survivors));
        Assert.Equal(Mock.Value.PixelCount, map.Regions.Sum(r => (long)r.PixelCount));
    }

    [Fact]
    public void Anti_alias_resolution_of_the_real_mock_is_deterministic_and_fast()
    {
        Stopwatch watch = Stopwatch.StartNew();
        (RegionMap again, RegionLedger ledger) = ResolveMock();
        watch.Stop();

        Assert.Equal(Resolved.Value.Map.Regions.Select(r => (r.Id, r.Bounds, r.PixelCount)), again.Regions.Select(r => (r.Id, r.Bounds, r.PixelCount)));
        Assert.Equal(Resolved.Value.Ledger.Entries, ledger.Entries);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"segmentation and resolution took {watch.Elapsed}");
    }

    private static readonly Lazy<(RegionMap Map, RegionLedger Ledger)> Resolved = new(ResolveMock);

    private static (RegionMap Map, RegionLedger Ledger) ResolveMock()
    {
        RegionLedger ledger = new();
        SegmentationResult segments = new ToleranceSegmenter(2.0).Segment(Mock.Value, ledger);
        return (new AntiAliasResolver(new Uxc.Core.Configuration.SegmentationConfig()).Resolve(Mock.Value, segments, ledger), ledger);
    }

    [Fact]
    public void The_page_background_is_one_large_white_component_starting_at_the_origin()
    {
        Component page = Segmented.Value.Components[0];

        Assert.Equal(new Box(0, 0, 1099, 913), page.Bounds);
        Assert.True(page.MeanColor.R >= 250 && page.MeanColor.G >= 250 && page.MeanColor.B >= 250, page.MeanColor.ToString());
    }

    [Fact]
    public void Every_pixel_belongs_to_exactly_one_component_and_ids_are_dense()
    {
        SegmentationResult r = Segmented.Value;

        Assert.Equal(Mock.Value.PixelCount, r.Components.Sum(c => (long)c.PixelCount));
        Assert.Equal(Enumerable.Range(0, r.Components.Count), r.Components.Select(c => c.Id.Ordinal));
    }

    [Fact]
    public void Segmenting_the_real_mock_is_deterministic_and_fast()
    {
        Stopwatch watch = Stopwatch.StartNew();
        SegmentationResult again = new ToleranceSegmenter(2.0).Segment(Mock.Value, new RegionLedger());
        watch.Stop();

        Assert.Equal(Segmented.Value.Components.Select(c => (c.Id, c.Bounds, c.PixelCount)), again.Components.Select(c => (c.Id, c.Bounds, c.PixelCount)));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"segmentation took {watch.Elapsed}");
    }

    private static IEnumerable<(string Id, string Type, Box Box)> ExpectedControls()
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
