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

// The US7 synthetic goldens (tasks.md T129): responsive-two-column and custom-designed-form. Their files agree, every text
// and value box is exact ink, the two columns are drawn equal and side by side above a textarea with its resize grip, and the
// custom form's recorded styles are what the pixels show (so they are a fair target for uxc.css over Bootstrap's defaults).
// expected.json is review.status "draft": provisional.
[Collection(PinnedBrowserCollection.Name)]
public sealed class GenerationGoldensTests
{
    private static readonly string Synthetic = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic");

    private static readonly string[] Names = ["responsive-two-column", "custom-designed-form", "hostile-text"];

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, PixelMatrix> Mockups = new(StringComparer.Ordinal);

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

    private static Box Field(ExpectedControl c, string field) =>
        field == "box" ? c.Box : JsonSerializer.Deserialize<Box>(c.Extra[field].GetRawText());

    [Theory]
    [MemberData(nameof(Goldens))]
    public void The_golden_is_complete_and_its_viewport_size_and_digest_agree(string name)
    {
        foreach (string file in new[] { "fixture.html", "mockup.png", "expected.json" })
        {
            Assert.True(File.Exists(Path.Combine(Dir(name), file)), $"{name}/{file}");
        }

        using JsonDocument raw = JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir(name), "expected.json")));
        Assert.True(Expectation(name).IsProvisional);
        Assert.Equal(new Viewport(1280, 800), GoldenRenderCommand.ReadViewport("fixture.html", File.ReadAllText(Path.Combine(Dir(name), "fixture.html"))));
        Assert.Equal((1280, 800), (Mockup(name).Width, Mockup(name).Height));
        Assert.Equal(raw.RootElement.GetProperty("source").GetProperty("mockupSha256").GetString(), Digest.OfFile(Path.Combine(Dir(name), "mockup.png")));
    }

    [Theory]
    [MemberData(nameof(InkBoxes))]
    public void Text_and_value_boxes_are_the_exact_ink_bounds(string name, string id, string field)
    {
        Box box = Field(Control(name, id), field);
        PixelMatrix m = Mockup(name);
        AssertTightInk(m, box, m[box.X - 1, box.Y - 1], $"{name} {id}.{field}");
    }

    [Fact]
    public void The_two_columns_are_equal_side_by_side_fields_above_a_textarea_with_its_grip()
    {
        const string name = "responsive-two-column";
        PixelMatrix m = Mockup(name);
        Box first = Control(name, "first").Box, last = Control(name, "last").Box, message = Control(name, "message").Box;

        Assert.Equal((first.Y, first.Width, first.Height), (last.Y, last.Width, last.Height));
        Assert.Equal(24, last.X - first.Right);
        Assert.Equal((first.X, last.Right), (message.X, message.Right));   // the textarea spans both columns
        AssertEdges(m, first, Hex("ced4da"), Hex("ffffff"), "first");
        AssertEdges(m, last, Hex("ced4da"), Hex("ffffff"), "last");
        Assert.Equal("col-12 col-md-6", Expectation(name).Layouts.Single(l => l.Container == "names").Extra["responsive"].GetString());

        // The browser's resize grip: dark diagonal marks in the bottom-right corner, none in the bottom-left.
        static int Dark(PixelMatrix px, int x0, int y0) =>
            Enumerable.Range(0, 10).SelectMany(dy => Enumerable.Range(0, 10).Select(dx => px[x0 + dx, y0 + dy])).Count(p => p.R < 160);
        Assert.True(Dark(m, message.Right - 12, message.Bottom - 12) >= 3, "no resize grip");
        Assert.Equal(0, Dark(m, message.X + 2, message.Bottom - 12));
    }

    public static TheoryData<string> StyledItems => ["name", "craft", "join"];

    [Theory]
    [MemberData(nameof(StyledItems))]
    public void Each_custom_style_recorded_is_what_the_pixels_show(string id)
    {
        const string name = "custom-designed-form";
        PixelMatrix m = Mockup(name);
        ExpectedControl c = Control(name, id);
        JsonElement style = c.Extra["style"];
        Box box = c.Box;
        int radius = style.GetProperty("radius").GetInt32(), border = style.GetProperty("borderWidth").GetInt32();

        Assert.Equal(Hex(style.GetProperty("fill").GetString()![1..]), m[box.X + radius + 2, box.Y + border + 1]);   // the fill, inside the border
        if (border > 0)
        {
            Assert.Equal(Hex(style.GetProperty("border").GetString()![1..]), m[box.X + (box.Width / 2), box.Y]);   // the top border, mid-width
        }

        Assert.NotEqual(Hex(style.GetProperty("fill").GetString()![1..]), m[box.X + 1, box.Y + 1]);   // the corner is rounded off
    }

    [Fact]
    public void The_custom_form_is_unlike_bootstraps_defaults()
    {
        // Bootstrap's form-control is a 1 px #dee2e6 border, 6 px radius, white fill; .btn-primary is #0d6efd.
        const string name = "custom-designed-form";
        JsonElement field = Control(name, "name").Extra["style"], button = Control(name, "join").Extra["style"];

        Assert.NotEqual(1, field.GetProperty("borderWidth").GetInt32());
        Assert.True(field.GetProperty("radius").GetInt32() > 6);
        Assert.NotEqual("#ffffff", field.GetProperty("fill").GetString());
        Assert.NotEqual("#0d6efd", button.GetProperty("fill").GetString());
        Assert.Equal("Card", Expectation(name).Containers.Single(x => x.Id == "card").Type);
    }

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
