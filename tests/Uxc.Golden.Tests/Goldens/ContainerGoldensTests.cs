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

// The US4 synthetic goldens (tasks.md T107): form-card, data-table, navigation-screen and modal-dialog. Their files agree
// with one another, every text box (and every value or caption box inside a control) is exact ink, the drawn containers
// and controls have the edges recorded, and each golden shows what its US4 scenario needs: a card holding a heading and a
// form of repeated groups with a button group; a striped table with a header row and aligned columns; a navbar, sidebar and
// tabs beside a large empty rectangle; a modal over a semitransparent backdrop. expected.json is review.status "draft":
// provisional.
[Collection(PinnedBrowserCollection.Name)]
public sealed class ContainerGoldensTests
{
    private static readonly string Synthetic = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic");

    private static readonly string[] Names = ["form-card", "data-table", "navigation-screen", "modal-dialog"];

    private static readonly ConcurrentDictionary<string, PixelMatrix> Mockups = new(StringComparer.Ordinal);

    private static readonly string[] TextTypes = ["Heading", "Label", "Paragraph", "Link"];

    public static TheoryData<string> Goldens => [.. Names];

    // Every text item, and every value/caption box inside a control: (golden, id, field) with field "box" for bare text.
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

    private static ExpectedContainer Container(string name, string id) => Expectation(name).Containers.Single(c => c.Id == id);

    private static Box Field(ExpectedControl c, string field) =>
        field == "box" ? c.Box : JsonSerializer.Deserialize<Box>(c.Extra[field].GetRawText());

    [Theory]
    [MemberData(nameof(Goldens))]
    public void The_golden_is_complete_and_its_expectation_loads(string name)
    {
        foreach (string file in new[] { "fixture.html", "mockup.png", "expected.json" })
        {
            Assert.True(File.Exists(Path.Combine(Dir(name), file)), $"{name}/{file}");
        }

        GoldenExpectation e = Expectation(name);   // Load validated it: unique ids, children that resolve
        Assert.True(e.IsProvisional);
        Assert.Contains(e.Containers, c => c.Type == "Page");
        Assert.Contains(e.Containers, c => c.IsAssertedAt(UserStory.Parse("US4")) && !c.IsAssertedAt(UserStory.Parse("US3")));   // US4's own containers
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

    // ---- form-card -------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_form_card_is_a_bordered_card_holding_a_heading_and_a_form_of_three_groups_and_a_button_group()
    {
        const string name = "form-card";
        PixelMatrix m = Mockup(name);
        AssertEdges(m, Container(name, "card").Box!.Value, Hex("dee2e6"), Hex("f3f4f6"), "card");
        Assert.Equal(["title", "form"], Container(name, "card").Children);
        Assert.Equal(["group-name", "group-email", "group-phone", "actions"], Container(name, "form").Children);

        // Three repeated groups: a label 6 px above its input, every input the same size, 80 px apart.
        Box[] inputs = [.. new[] { "name", "email", "phone" }.Select(id => Control(name, id).Box)];
        Assert.All(inputs, b => AssertEdges(m, b, Hex("ced4da"), Hex("ffffff"), "input"));
        Assert.Single(inputs.Select(b => (b.X, b.Width, b.Height)).Distinct());
        Assert.Equal([80, 80], inputs.Zip(inputs.Skip(1), (a, b) => b.Y - a.Y));
        foreach (string id in new[] { "name", "email", "phone" })
        {
            Assert.Equal(["label-" + id, id], Container(name, "group-" + id).Children);
            Assert.InRange(Control(name, id).Box.Y - Control(name, "label-" + id).Box.Bottom, 4, 12);
        }

        // The button group: right-aligned with the inputs, side by side.
        Box cancel = Control(name, "cancel").Box, save = Control(name, "save").Box;
        Assert.Equal(inputs[0].Right, save.Right);
        Assert.Equal((cancel.Y, cancel.Height), (save.Y, save.Height));
        AssertEdges(m, save, Hex("0d6efd"), Hex("ffffff"), "save");
        AssertEdges(m, cancel, Hex("6c757d"), Hex("ffffff"), "cancel");
    }

    // ---- data-table ------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_table_has_a_header_row_five_striped_rows_and_aligned_columns()
    {
        const string name = "data-table";
        PixelMatrix m = Mockup(name);
        ExpectedContainer table = Container(name, "table");
        Assert.Equal(["header-row", "row-1", "row-2", "row-3", "row-4", "row-5"], table.Children);

        // Striping: odd body rows #f8f9fa, even ones white; rules #dee2e6 under every row.
        string[] keys = ["order", "customer", "date", "status", "amount"];
        for (int r = 1; r <= 5; r++)
        {
            Box row = Control(name, $"r{r}-customer").Box;
            Rgba fill = m[table.Box!.Value.X + 4, row.Y];
            Assert.Equal(r % 2 == 1 ? Hex("f8f9fa") : Hex("ffffff"), fill);
            Assert.Equal(keys.Select(k => $"r{r}-{k}"), Container(name, $"row-{r}").Children);
        }

        Assert.Equal(Hex("dee2e6"), m[100, 155]);   // the header's 2 px rule (rows at 112 + 44)
        Assert.Equal(Hex("dee2e6"), m[100, 196]);   // the first body row's rule

        // Columns: left-aligned cells share their left edge row to row (±1 px of glyph bearing); amounts share a right edge.
        foreach (string k in keys[..4])
        {
            int[] lefts = [.. Enumerable.Range(1, 5).Select(r => Control(name, $"r{r}-{k}").Box.X)];
            Assert.True(lefts.Max() - lefts.Min() <= 1, $"{k}: {string.Join(", ", lefts)}");
        }

        int[] rights = [.. Enumerable.Range(1, 5).Select(r => Control(name, $"r{r}-amount").Box.Right).Append(Control(name, "h-amount").Box.Right)];
        Assert.True(rights.Max() - rights.Min() <= 1, string.Join(", ", rights));
    }

    // ---- navigation-screen -----------------------------------------------------------------------------------------------

    [Fact]
    public void The_navigation_screen_has_a_navbar_a_sidebar_tabs_and_a_large_empty_rectangle()
    {
        const string name = "navigation-screen";
        PixelMatrix m = Mockup(name);
        Box navbar = Container(name, "navbar").Box!.Value, sidebar = Container(name, "sidebar").Box!.Value;

        Assert.Equal(Hex("212529"), m[navbar.X + 4, navbar.Y + 4]);
        Assert.Equal(Hex("ffffff"), m[640, navbar.Bottom]);   // the main area below it
        Assert.Equal((0, 1280), (navbar.X, navbar.Width));
        Assert.Equal((navbar.Bottom, 800), (sidebar.Y, sidebar.Bottom));
        Assert.Equal(Hex("dee2e6"), m[sidebar.Right - 1, 400]);   // the sidebar's right rule

        // Active states: the first sidebar item highlighted, the first tab blue and underlined.
        Box overview = Control(name, "side-overview").Box, general = Control(name, "tab-general").Box, access = Control(name, "tab-access").Box;
        Assert.Equal(Hex("e7f1ff"), m[overview.X + 8, overview.Y + 18]);
        Assert.Equal(Hex("f8f9fa"), m[overview.X + 8, Control(name, "side-members").Box.Y + 18]);
        Assert.Equal(Hex("0d6efd"), m[general.X + 4, general.Bottom - 1]);
        Assert.NotEqual(Hex("0d6efd"), m[access.X + 4, access.Bottom - 1]);
        Assert.Equal(Container(name, "tabs").Children, ["tab-general", "tab-access", "tab-integrations"]);

        // The large empty rectangle holds nothing: one colour inside its rounded corners.
        Box empty = Control(name, "empty").Box;
        Assert.Equal("Unknown", Control(name, "empty").Type);
        for (int y = empty.Y + 8; y < empty.Bottom - 8; y += 4)
        {
            for (int x = empty.X + 8; x < empty.Right - 8; x += 4)
            {
                Assert.True(m[x, y] == Hex("f1f3f5"), $"empty: ({x}, {y}) is {m[x, y]}");
            }
        }
    }

    // ---- modal-dialog ----------------------------------------------------------------------------------------------------

    [Fact]
    public void The_modal_sits_over_a_semitransparent_backdrop_that_lets_the_page_show_through()
    {
        const string name = "modal-dialog";
        PixelMatrix m = Mockup(name);
        ExpectedControl backdrop = Control(name, "backdrop");
        ExpectedContainer modal = Container(name, "modal");

        // z-order: page 0 < backdrop 1 < modal 2.
        Assert.Equal((0, 1, 2), (Container(name, "page").Extra["zOrder"].GetInt32(), backdrop.Extra["zOrder"].GetInt32(), modal.Extra["zOrder"].GetInt32()));

        // Half lightness: the white page shows as #7f7f7f behind the backdrop; the blue Compose button as a darkened blue.
        Assert.Equal(Hex("7f7f7f"), m[640, 700]);
        Box compose = Control(name, "compose").Box;
        Rgba dimmed = m[compose.X + 4, compose.Y + 19];
        Assert.Equal((0x0d / 2, 0x6e / 2, 0xfd / 2), ((int)dimmed.R, (int)dimmed.G, (int)dimmed.B), new Within(1));

        // The modal is white over it, and overlaps the third message row (the page continues beneath it).
        Box box = modal.Box!.Value;
        Assert.Equal(Hex("ffffff"), m[box.X + 8, box.Y + 120]);
        Assert.True(box.Y < Container(name, "message-3").Box!.Value.Bottom, "the modal overlaps the last message row");
        Assert.Equal(["modal-title", "modal-body", "modal-actions"], modal.Children);
        AssertEdges(m, Control(name, "delete").Box, Hex("dc3545"), Hex("ffffff"), "delete");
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

    // Component-wise equality within a tolerance, for the dimmed colours.
    private sealed class Within(int tolerance) : IEqualityComparer<(int, int, int)>
    {
        public bool Equals((int, int, int) a, (int, int, int) b) =>
            Math.Abs(a.Item1 - b.Item1) <= tolerance && Math.Abs(a.Item2 - b.Item2) <= tolerance && Math.Abs(a.Item3 - b.Item3) <= tolerance;

        public int GetHashCode((int, int, int) obj) => 0;
    }
}
