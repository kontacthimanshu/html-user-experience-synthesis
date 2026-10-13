using System.Text.Json;
using Cssimg.Core.Pixels;
using Cssimg.Pxr;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Ledger;
using Uxc.Primitives;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Shapes;
using Uxc.Testing;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Spatial.Tests;

// RelationalGeometry portion of tasks.md T038 (written first, for T037): Gap, Padding, Margin, AlignedWith (FR-088).
public sealed class RelationalGeometryTests
{
    private static readonly Rgba White = MatrixBuilder.White;
    private static readonly Rgba Orange = MatrixBuilder.Hex("#FF6500");
    private static readonly Rgba Grey = MatrixBuilder.Hex("#CECECE");

    private static (Uxc.Vom.Vom Vom, RelationalGeometry Geometry) Build(PixelMatrix m)
    {
        Uxc.Vom.Vom vom = new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(m, new RegionLedger()), 1);
        return (vom, new RelationalGeometryBuilder().Build(vom, new SpatialGraphBuilder().Build(vom)));
    }

    private static VomElement At(Uxc.Vom.Vom vom, int x, int y) =>
        vom.Elements.Where(e => e.Bounds.Contains(x, y)).OrderBy(e => e.Bounds.Area).ThenBy(e => e.Id).First();

    // A 2 px bordered card (x 20..279, y 20..219) holding three grey bars stacked with 10 px gaps.
    private static PixelMatrix Card()
    {
        MatrixBuilder b = new(320, 260, White);
        b.Fill(20, 20, 260, 200, White).Border(20, 20, 260, 200, Orange, 2);
        foreach (int y in new[] { 40, 100, 160 })
        {
            b.Fill(40, y, 200, 50, Grey);
        }

        return b.Build();
    }

    [Fact]
    public void Padding_is_the_inset_from_the_content_box_to_the_children()
    {
        (Uxc.Vom.Vom vom, RelationalGeometry geometry) = Build(Card());
        VomElement card = vom.Elements.Single(e => e.Border is not null);

        // Content box: x 22..277, y 22..217. Children: x 40..239, y 40..209.
        Assert.Equal(new Sides(18, 38, 8, 18), geometry[card.Id].Padding);
    }

    [Fact]
    public void Gap_is_the_spacing_between_stacked_children()
    {
        (Uxc.Vom.Vom vom, RelationalGeometry geometry) = Build(Card());
        VomElement card = vom.Elements.Single(e => e.Border is not null);

        Assert.Equal(10, geometry[card.Id].Gap!.Row);
        Assert.Null(geometry[card.Id].Gap!.Column);
    }

    [Fact]
    public void Margins_reach_to_the_nearest_sibling_or_the_parent_content_edge()
    {
        (Uxc.Vom.Vom vom, RelationalGeometry geometry) = Build(Card());
        VomElement middle = At(vom, 50, 120), first = At(vom, 50, 50);

        Assert.Equal(new Sides(10, 38, 10, 18), geometry[middle.Id].Margin);
        Assert.Equal(18, geometry[first.Id].Margin.Top);   // to the card's content top (22 → 40)
    }

    [Fact]
    public void Alignment_groups_are_transitive_across_siblings()
    {
        (Uxc.Vom.Vom vom, RelationalGeometry geometry) = Build(Card());
        ElementId[] bars = [.. new[] { 50, 120, 180 }.Select(y => At(vom, 50, y).Id).Order()];

        Assert.Equal(bars, geometry[bars[0]].AlignedWith[AlignmentEdge.Left]);
        Assert.Equal(bars, geometry[bars[2]].AlignedWith[AlignmentEdge.Right]);
        Assert.False(geometry[bars[0]].AlignedWith.ContainsKey(AlignmentEdge.Top));
    }

    [Fact]
    public void A_childless_element_has_no_padding_or_gap_and_the_root_has_zero_margins()
    {
        (Uxc.Vom.Vom vom, RelationalGeometry geometry) = Build(Card());

        Assert.Null(geometry[At(vom, 50, 50).Id].Padding);
        Assert.Null(geometry[At(vom, 50, 50).Id].Gap);
        Assert.Equal(new Sides(0, 0, 0, 0), geometry[vom.Root.Id].Margin);
    }

    // Curated mock-up (projectmock; expected.json is "draft", so these passes are provisional).
    private static readonly Lazy<(Uxc.Vom.Vom Vom, RelationalGeometry Geometry)> Mock = new(() =>
        Build(PxrDecoder.Decode(File.ReadAllBytes(Path.Combine(TestPaths.Curated("projectmock"), "source.pxr")))));

    private static VomElement MockElement(string id)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.Curated("projectmock"), "expected.json")));
        JsonElement c = doc.RootElement.GetProperty("controls").EnumerateArray().Single(c => c.GetProperty("id").GetString() == id);
        JsonElement b = c.GetProperty("box");
        Box box = new(b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32());
        bool text = c.GetProperty("type").GetString() is "Heading" or "Label" or "Paragraph";
        int slack = text ? 3 : 1;
        return Mock.Value.Vom.Elements.Single(e =>
            e.PrimitiveType == (text ? PrimitiveType.TextRegion : PrimitiveType.RoundedRectangle)
            && Math.Abs(e.Bounds.X - box.X) <= slack && Math.Abs(e.Bounds.Y - box.Y) <= slack
            && Math.Abs(e.Bounds.Right - box.Right) <= slack && Math.Abs(e.Bounds.Bottom - box.Bottom) <= slack);
    }

    [Fact]
    public void Projectmock_value_text_is_inset_the_same_in_both_filled_inputs()
    {
        RelationalGeometry geometry = Mock.Value.Geometry;
        Sides currency = geometry[MockElement("currency").Id].Padding!.Value;
        Sides group = geometry[MockElement("resource-group").Id].Padding!.Value;

        // Measured: value text starts at x = 30, the content box at x = 13 (10 + 3 px border).
        Assert.InRange(currency.Left, 16, 18);
        Assert.InRange(Math.Abs(currency.Left - group.Left), 0, 1);
    }

    [Fact]
    public void Projectmock_labels_sit_a_fixed_margin_above_their_inputs()
    {
        RelationalGeometry geometry = Mock.Value.Geometry;

        double nameLabel = geometry[MockElement("label-name").Id].Margin.Bottom;
        double currencyLabel = geometry[MockElement("label-currency").Id].Margin.Bottom;
        Assert.InRange(nameLabel, 9, 16);
        Assert.InRange(Math.Abs(nameLabel - currencyLabel), 0, 6);
    }

    [Fact]
    public void Projectmock_left_column_is_one_alignment_group()
    {
        RelationalGeometry geometry = Mock.Value.Geometry;
        IReadOnlyList<ElementId> group = geometry[MockElement("name").Id].AlignedWith[AlignmentEdge.Left];

        foreach (string id in new[] { "heading", "label-name", "label-purpose", "purpose", "label-currency", "currency", "label-environments", "environments", "resource-group" })
        {
            Assert.Contains(MockElement(id).Id, group);
        }

        Assert.DoesNotContain(MockElement("regions").Id, group);
    }
}
