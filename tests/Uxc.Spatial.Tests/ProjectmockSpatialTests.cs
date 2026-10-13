using System.Text.Json;
using Cssimg.Pxr;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Testing;
using Uxc.Vom;

namespace Uxc.Spatial.Tests;

// Curated-mock-up tests for T036 (constitution § Task Prerequisite: Curated Mock-ups). expected.json is
// review.status "draft", so these passes are provisional.
public sealed class ProjectmockSpatialTests
{
    private static readonly Lazy<(Uxc.Vom.Vom Vom, SpatialGraph Graph)> Built = new(() =>
    {
        var m = PxrDecoder.Decode(File.ReadAllBytes(Path.Combine(TestPaths.Curated("projectmock"), "source.pxr")));
        Uxc.Vom.Vom vom = new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(m, new RegionLedger()), 1);
        return (vom, new SpatialGraphBuilder().Build(vom));
    });

    private static readonly Lazy<Dictionary<string, (string Type, Box Box, string? LabelFor)>> Controls = new(() =>
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.Curated("projectmock"), "expected.json")));
        return doc.RootElement.GetProperty("controls").EnumerateArray().ToDictionary(
            c => c.GetProperty("id").GetString()!,
            c =>
            {
                JsonElement b = c.GetProperty("box");
                return (c.GetProperty("type").GetString()!,
                    new Box(b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32()),
                    c.TryGetProperty("labelFor", out JsonElement f) ? f.GetString() : null);
            });
    });

    private static VomElement Element(string id)
    {
        (string type, Box box, _) = Controls.Value[id];
        bool text = type is "Heading" or "Label" or "Paragraph";
        int slack = text ? 3 : 1;
        return Built.Value.Vom.Elements.Single(e =>
            e.PrimitiveType == (text ? PrimitiveType.TextRegion : PrimitiveType.RoundedRectangle)
            && Math.Abs(e.Bounds.X - box.X) <= slack && Math.Abs(e.Bounds.Y - box.Y) <= slack
            && Math.Abs(e.Bounds.Right - box.Right) <= slack && Math.Abs(e.Bounds.Bottom - box.Bottom) <= slack);
    }

    public static TheoryData<string, string> LabelPairs()
    {
        TheoryData<string, string> data = [];
        foreach ((string id, (string _, Box _, string? labelFor)) in Controls.Value.Where(c => c.Value.LabelFor is not null))
        {
            data.Add(id, labelFor!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(LabelPairs))]
    public void Each_label_is_above_its_control_and_left_aligned_with_it(string label, string control)
    {
        SpatialGraph graph = Built.Value.Graph;
        VomElement l = Element(label), c = Element(control);

        Assert.True(graph.Find(l.Id, RelationKind.Above, c.Id) is not null, $"{label} is not above {control}");
        Assert.True(graph.Find(l.Id, RelationKind.AlignedLeftWith, c.Id) is not null, $"{label} is not left-aligned with {control}");
    }

    [Fact]
    public void The_full_width_inputs_share_a_width_and_repeat()
    {
        SpatialGraph graph = Built.Value.Graph;
        VomElement name = Element("name"), currency = Element("currency"), group = Element("resource-group"), purpose = Element("purpose");

        Assert.NotNull(graph.Find(name.Id, RelationKind.RepeatedWith, currency.Id));
        Assert.NotNull(graph.Find(currency.Id, RelationKind.RepeatedWith, group.Id));
        Assert.NotNull(graph.Find(name.Id, RelationKind.SameWidthAs, purpose.Id));
        Assert.Null(graph.Find(name.Id, RelationKind.RepeatedWith, purpose.Id));   // the textarea is taller
    }

    [Fact]
    public void The_list_box_and_select_sit_side_by_side_top_aligned()
    {
        SpatialGraph graph = Built.Value.Graph;
        VomElement environments = Element("environments"), regions = Element("regions");

        Assert.NotNull(graph.Find(environments.Id, RelationKind.LeftOf, regions.Id));
        Assert.NotNull(graph.Find(environments.Id, RelationKind.AlignedTopWith, regions.Id));
    }

    [Fact]
    public void The_button_is_right_aligned_below_the_last_input()
    {
        SpatialGraph graph = Built.Value.Graph;
        VomElement group = Element("resource-group"), create = Element("create");

        Assert.NotNull(graph.Find(group.Id, RelationKind.Above, create.Id));
        Assert.NotNull(graph.Find(create.Id, RelationKind.AlignedRightWith, group.Id));
    }
}
