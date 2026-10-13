using System.Collections.Concurrent;
using System.Text.Json;
using Cssimg.Core.Pixels;
using Cssimg.Decoding;
using Uxc.Cli.Commands;
using Uxc.Core.Geometry;
using Uxc.Core.Run;
using Uxc.Golden.Tests.Harness;
using Uxc.Rendering;
using Uxc.Testing;
using static Uxc.Golden.Tests.Goldens.GoldenPixels;

namespace Uxc.Golden.Tests.Goldens;

// The US5 synthetic goldens (tasks.md T117): layout-mix and overlay-heavy. Their files agree with one another, every text
// box (and every value or caption box inside a control) is exact ink, and each golden shows what its US5 scenarios need:
// vertical form groups, a horizontal section of two equal columns, a 3 x 2 grid of equal cards with equal gutters and a
// badge straddling a card; a page in flow with five layered elements over their anchors. Layout kinds are named as the
// harness names actual layouts (<LayoutKind>Layout). expected.json is review.status "draft": provisional.
[Collection(PinnedBrowserCollection.Name)]
public sealed class LayoutGoldensTests
{
    private static readonly string Synthetic = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic");

    private static readonly string[] Names = ["layout-mix", "overlay-heavy"];

    private static readonly string[] Kinds = ["HorizontalLayout", "VerticalLayout", "GridLayout", "FlowLayout", "AbsoluteOverlayLayout", "NestedLayout"];

    private static readonly ConcurrentDictionary<string, PixelMatrix> Mockups = new(StringComparer.Ordinal);

    private static readonly string[] TextTypes = ["Heading", "Label", "Paragraph", "Link"];

    public static TheoryData<string> Goldens => [.. Names];

    public static TheoryData<string, string, string> InkBoxes()
    {
        TheoryData<string, string, string> data = [];
        foreach (string name in Names)
        {
            foreach (ExpectedControl c in Expectation(name).Controls)
            {
                if (c.Extra.ContainsKey("valueBox") || c.Extra.ContainsKey("textBox"))
                {
                    data.Add(name, c.Id!, c.Extra.ContainsKey("valueBox") ? "valueBox" : "textBox");
                }
                else if (TextTypes.Contains(c.Type))
                {
                    data.Add(name, c.Id!, "box");
                }
            }
        }

        return data;
    }

    private static string Dir(string name) => Path.Combine(Synthetic, name);

    private static PixelMatrix Mockup(string name) => Mockups.GetOrAdd(name, n => new ImageSharpDecoder().Decode(Path.Combine(Dir(n), "mockup.png")));

    private static GoldenExpectation Expectation(string name) => GoldenExpectation.Load(Dir(name));

    private static ExpectedControl Control(string name, string id) => Expectation(name).Controls.Single(c => c.Id == id);

    private static Box BoxOf(string name, string id) => Expectation(name).BoxOf(id)!.Value;

    private static Box Field(ExpectedControl c, string field) =>
        field == "box" ? c.Box : JsonSerializer.Deserialize<Box>(c.Extra[field].GetRawText());

    private static Rgba Centre(PixelMatrix m, Box b) => m[b.X + (b.Width / 2), b.Y + (b.Height / 2)];

    [Theory]
    [MemberData(nameof(Goldens))]
    public void The_golden_is_complete_and_its_layouts_are_us5_kinds(string name)
    {
        foreach (string file in new[] { "fixture.html", "mockup.png", "expected.json" })
        {
            Assert.True(File.Exists(Path.Combine(Dir(name), file)), $"{name}/{file}");
        }

        GoldenExpectation e = Expectation(name);   // Load validated it: unique ids, children and layout containers that resolve
        Assert.True(e.IsProvisional);
        Assert.Contains(e.Containers, c => c.Type == "Page");
        Assert.All(e.Layouts, l => Assert.Contains(l.Kind, Kinds));
        Assert.All(e.Layouts, l => Assert.True(l.IsAssertedAt(UserStory.Parse("US5")) && !l.IsAssertedAt(UserStory.Parse("US4")), $"{l.Id ?? l.Container} is asserted from US5"));
        Assert.All(e.Layouts, l => Assert.NotNull(e.BoxOf(l)));
        Assert.Contains(e.Layouts, l => l.Kind == "AbsoluteOverlayLayout");
        Assert.Equal("VerticalLayout", e.Layouts.Single(l => l.Container == "page").Kind);   // the page stays in flow (scenario 5)
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public void The_fixture_viewport_mockup_size_and_recorded_digest_agree(string name)
    {
        using JsonDocument raw = JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir(name), "expected.json")));
        Assert.Equal(new Viewport(1280, 800), GoldenRenderCommand.ReadViewport("fixture.html", File.ReadAllText(Path.Combine(Dir(name), "fixture.html"))));
        Assert.Equal((1280, 800), (Mockup(name).Width, Mockup(name).Height));
        Assert.Equal(raw.RootElement.GetProperty("source").GetProperty("mockupSha256").GetString(), Digest.OfFile(Path.Combine(Dir(name), "mockup.png")));
    }

    [Theory]
    [MemberData(nameof(InkBoxes))]
    public void Text_boxes_are_the_exact_ink_bounds(string name, string id, string field)
    {
        Box box = Field(Control(name, id), field);
        PixelMatrix m = Mockup(name);
        AssertTightInk(m, box, m[box.X - 1, box.Y - 1], $"{name} {id}.{field}");
    }

    // ---- layout-mix ------------------------------------------------------------------------------------------------------

    [Fact]
    public void Layout_mix_has_two_equal_columns_of_vertical_forms()
    {
        const string name = "layout-mix";
        PixelMatrix m = Mockup(name);
        Box profile = BoxOf(name, "profile"), billing = BoxOf(name, "billing");

        // Scenario 1: comparable Y and height, equal widths, one gutter.
        Assert.Equal((profile.Y, profile.Width, profile.Height), (billing.Y, billing.Width, billing.Height));
        Assert.Equal(24, billing.X - profile.Right);
        AssertEdges(m, profile, Hex("dee2e6"), Hex("f3f4f6"), "profile");
        AssertEdges(m, billing, Hex("dee2e6"), Hex("f3f4f6"), "billing");
        Assert.Equal("col-12 col-md-6", Expectation(name).Layouts.Single(l => l.Container == "columns").Extra["responsive"].GetString());

        // Scenario 2: each form's groups share their left edge, 80 px apart, inputs the same size.
        foreach ((string a, string b) in new[] { ("name", "email"), ("plan", "card") })
        {
            Box first = Control(name, a).Box, second = Control(name, b).Box;
            Assert.Equal((first.X, first.Width, first.Height), (second.X, second.Width, second.Height));
            Assert.Equal(80, second.Y - first.Y);
            AssertEdges(m, first, Hex("ced4da"), Hex("ffffff"), a);
        }
    }

    [Fact]
    public void Layout_mix_has_a_three_by_two_grid_of_equal_cards_with_equal_gutters()
    {
        const string name = "layout-mix";
        PixelMatrix m = Mockup(name);
        Box[] cards = [.. Enumerable.Range(1, 6).Select(i => BoxOf(name, $"card-{i}"))];

        // Scenario 3: repeated widths and heights on shared row and column edges, the gutters recorded as the tracks.
        Assert.Single(cards.Select(c => (c.Width, c.Height)).Distinct());
        Assert.Equal(3, cards.Select(c => c.X).Distinct().Count());
        Assert.Equal(2, cards.Select(c => c.Y).Distinct().Count());
        Assert.Equal([24, 24], new[] { cards[1].X - cards[0].Right, cards[2].X - cards[1].Right });
        Assert.Equal(24, cards[3].Y - cards[0].Bottom);
        JsonElement tracks = Expectation(name).Layouts.Single(l => l.Container == "card-grid").Extra["tracks"];
        Assert.Equal(cards[..3].Select(c => c.Width), tracks.GetProperty("columns").EnumerateArray().Select(x => x.GetInt32()));
        Assert.Equal(new[] { cards[0].Height, cards[3].Height }, tracks.GetProperty("rows").EnumerateArray().Select(x => x.GetInt32()));
        Assert.All(cards.Skip(1), c => AssertEdges(m, c, Hex("dee2e6"), Hex("f3f4f6"), "card"));
    }

    [Fact]
    public void Layout_mix_badge_straddles_the_first_cards_corner_on_top()
    {
        const string name = "layout-mix";
        PixelMatrix m = Mockup(name);
        Box badge = Control(name, "badge-new").Box, card = BoxOf(name, "card-1");

        // Scenario 5: it overlaps the card and the page around it, and is painted over the card's border.
        Assert.True(badge.Intersect(card) is not null && !card.Contains(badge), $"{badge} straddles {card}");
        Assert.True(badge.Y < card.Y && badge.Right > card.Right);
        Assert.Equal(Hex("dc3545"), m[badge.X + 4, card.Y]);
        Assert.Equal("card-1", Expectation(name).Layouts.Single(l => l.Id == "badge-overlay").Extra["anchor"].GetString());
    }

    // ---- overlay-heavy ---------------------------------------------------------------------------------------------------

    public static TheoryData<string, string, string> Overlays => new()
    {
        { "bell-count", "bell", "dc3545" },
        { "avatar-status", "avatar", "198754" },
        { "ribbon", "hero", "ffc107" },
        { "tooltip", "activity", "212529" },
        { "fab", "item-4", "0d6efd" },
    };

    [Theory]
    [MemberData(nameof(Overlays))]
    public void Each_overlay_lies_over_its_anchor_and_is_painted_on_top(string id, string anchor, string fill)
    {
        const string name = "overlay-heavy";
        PixelMatrix m = Mockup(name);
        Box box = Control(name, id).Box;
        ExpectedLayout layout = Expectation(name).Layouts.Single(l => l.Id == id + "-overlay");

        Assert.Equal(anchor, layout.Extra["anchor"].GetString());
        Assert.Equal([id], layout.Children);
        Assert.True(box.Intersect(BoxOf(name, anchor)) is not null, $"{id} {box} does not overlap {anchor}");
        Assert.Equal(Hex(fill), m[box.X + (box.Width / 2), box.Y + 3]);   // its own colour where it overlaps: on top
        Assert.Equal(1, Control(name, id).Extra["zOrder"].GetInt32());
    }

    [Fact]
    public void Overlay_heavy_keeps_the_page_in_flow_beneath_the_overlays()
    {
        const string name = "overlay-heavy";
        PixelMatrix m = Mockup(name);
        ExpectedLayout page = Expectation(name).Layouts.Single(l => l.Container == "page");
        Box[] flow = [.. page.Children.Select(c => BoxOf(name, c))];

        // The flow children stack without overlapping, and the page is no absolute layout.
        Assert.Equal(["header", "hero", "activity"], page.Children);
        Assert.False(page.Extra["absolute"].GetBoolean());
        Assert.All(flow.Zip(flow.Skip(1)), p => Assert.True(p.First.Bottom <= p.Second.Y, $"{p.First} overlaps {p.Second}"));

        // The content beneath shows around each overlay: the hero's fill right of the ribbon, the list rule left of the tooltip.
        Box ribbon = Control(name, "ribbon").Box, tooltip = Control(name, "tooltip").Box;
        Assert.Equal(Hex("343a40"), m[ribbon.Right + 4, ribbon.Y + 12]);
        Assert.Equal(Hex("dee2e6"), m[tooltip.X - 8, BoxOf(name, "item-1").Bottom - 1]);
        Assert.Equal(Hex("6c757d"), Centre(m, new Box(1152, 24, 16, 16)));   // the bell's icon
    }

    // ---- reproducibility -------------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task A_fresh_render_on_the_recording_platform_reproduces_the_committed_mockup(string name)
    {
        using JsonDocument raw = JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir(name), "expected.json")));
        if (RenderSnapshot.CurrentPlatform != raw.RootElement.GetProperty("source").GetProperty("renderedOn").GetString())
        {
            return;   // mockup.png is committed once and never regenerated per platform
        }

        await using PageRenderer renderer = await PageRenderer.LaunchAsync();
        PageRender render = await renderer.RenderAsync(Path.Combine(Dir(name), "fixture.html"), new Viewport(1280, 800));

        Assert.Equal(File.ReadAllBytes(Path.Combine(Dir(name), "mockup.png")), render.Png);
    }
}
