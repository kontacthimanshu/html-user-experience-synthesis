using System.Text.Json;
using Cssimg.Pxr;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Testing;

namespace Uxc.Vom.Tests;

// Curated-mock-up tests for T035 (constitution § Task Prerequisite: Curated Mock-ups). expected.json is
// review.status "draft", so these passes are provisional.
public sealed class ProjectmockVomTests
{
    private const int Slack = 3;

    private static readonly Lazy<Vom> Built = new(() =>
    {
        var m = PxrDecoder.Decode(File.ReadAllBytes(Path.Combine(TestPaths.Curated("projectmock"), "source.pxr")));
        return new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(m, new RegionLedger()), 1);
    });

    private static JsonElement[] Controls()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.Curated("projectmock"), "expected.json")));
        return [.. doc.RootElement.GetProperty("controls").EnumerateArray().Select(c => c.Clone())];
    }

    private static Box BoxOf(JsonElement b) => new(b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32());

    private static bool Near(Box a, Box b, int slack) =>
        Math.Abs(a.X - b.X) <= slack && Math.Abs(a.Y - b.Y) <= slack && Math.Abs(a.Right - b.Right) <= slack && Math.Abs(a.Bottom - b.Bottom) <= slack;

    private static VomElement Find(PrimitiveType type, Box box, int slack) =>
        Built.Value.Elements.Single(e => e.PrimitiveType == type && Near(e.Bounds, box, slack));

    [Fact]
    public void Every_control_box_and_label_is_a_child_of_the_page()
    {
        Vom vom = Built.Value;
        foreach (JsonElement c in Controls())
        {
            string type = c.GetProperty("type").GetString()!;
            Box box = BoxOf(c.GetProperty("box"));
            VomElement e = type is "Heading" or "Label" or "Paragraph"
                ? Find(PrimitiveType.TextRegion, box, Slack)
                : Find(PrimitiveType.RoundedRectangle, box, 1);
            Assert.True(e.ParentId == vom.Root.Id, $"{c.GetProperty("id").GetString()}: parent {e.ParentId}, expected the page {vom.Root.Id}");
        }
    }

    [Fact]
    public void Input_values_select_value_and_chevron_sit_inside_their_control()
    {
        foreach (JsonElement c in Controls())
        {
            Box box = BoxOf(c.GetProperty("box"));
            foreach (string part in new[] { "valueBox", "chevronBox" })
            {
                if (!c.TryGetProperty(part, out JsonElement b))
                {
                    continue;
                }

                VomElement control = Find(PrimitiveType.RoundedRectangle, box, 1);
                PrimitiveType type = part == "chevronBox" ? PrimitiveType.IconRegion : PrimitiveType.TextRegion;
                VomElement inner = Find(type, BoxOf(b), Slack);
                Assert.True(inner.ParentId == control.Id, $"{c.GetProperty("id").GetString()}.{part}: parent {inner.ParentId}, expected {control.Id}");
                Assert.Contains(inner.Id, control.ForegroundRegions);
            }
        }
    }

    [Fact]
    public void List_box_options_are_inside_the_list_box()
    {
        JsonElement listBox = Controls().Single(c => c.GetProperty("id").GetString() == "environments");
        VomElement control = Find(PrimitiveType.RoundedRectangle, BoxOf(listBox.GetProperty("box")), 1);

        foreach (JsonElement option in listBox.GetProperty("optionBoxes").EnumerateArray())
        {
            VomElement text = Find(PrimitiveType.TextRegion, BoxOf(option.GetProperty("box")), Slack);
            Assert.True(Built.Value.IsDescendantOf(text.Id, control.Id), $"{option.GetProperty("text").GetString()} is not inside the list box");
        }
    }

    [Fact]
    public void The_tree_is_consistent()
    {
        Vom vom = Built.Value;

        Assert.Single(vom.Elements, e => e.ParentId is null);
        Assert.All(vom.Elements.Where(e => e.ParentId is not null), e =>
        {
            VomElement parent = vom[e.ParentId!.Value];
            Assert.Contains(e.Id, parent.ChildIds);
            Assert.True(parent.Bounds.Contains(e.Bounds) || e.Overlaps.Count > 0, $"{e.Id} {e.Bounds} outside {parent.Id} {parent.Bounds}");
        });
        Assert.Equal(Enumerable.Range(0, vom.Elements.Count), vom.Elements.Select(e => e.ZOrder).Order());
    }
}
