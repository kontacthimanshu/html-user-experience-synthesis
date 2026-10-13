using System.Text.Json;
using Cssimg.Core.Pixels;
using Cssimg.Decoding;
using Uxc.Cli.Commands;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Run;
using Uxc.Golden.Tests.Harness;
using Uxc.Rendering;
using Uxc.Testing;
using static Uxc.Golden.Tests.Goldens.GoldenPixels;

namespace Uxc.Golden.Tests.Goldens;

// The synthetic golden low-contrast-ui (tasks.md T098; spec US3): its files agree with one another at 1x and 2x, every text
// box is exact ink, the fields' borders really are ΔE00 ≈ 1.5 from their white fill and surroundings, and the nested panels
// really are white to their edges, told apart only by the shadow outside them. expected.json is review.status "draft":
// provisional.
[Collection(PinnedBrowserCollection.Name)]
public sealed class LowContrastUiGoldenTests
{
    private static readonly string Dir = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "low-contrast-ui");

    private static readonly Lazy<PixelMatrix> Mockup = new(() => new ImageSharpDecoder().Decode(Path.Combine(Dir, "mockup.png")));

    private static readonly Lazy<PixelMatrix> Mockup2x = new(() => new ImageSharpDecoder().Decode(Path.Combine(Dir, "mockup@2x.png")));

    private static readonly Lazy<JsonDocument> Raw = new(() => JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, "expected.json"))));

    private static readonly Rgba White = Hex("ffffff"), Faint = Hex("f7f7f7"), Blue = Hex("0d6efd");

    private static GoldenExpectation Expectation() => GoldenExpectation.Load(Dir);

    private static ExpectedControl Control(string id) => Expectation().Controls.Single(c => c.Id == id);

    private static Box Panel(string id) => Expectation().Containers.Single(c => c.Id == id).Box!.Value;

    private static Box Extra(string id, string field) => JsonSerializer.Deserialize<Box>(Control(id).Extra[field].GetRawText());

    [Fact]
    public void The_golden_is_complete_and_its_expectation_loads()
    {
        foreach (string file in new[] { "fixture.html", "mockup.png", "mockup@2x.png", "expected.json" })
        {
            Assert.True(File.Exists(Path.Combine(Dir, file)), file);
        }

        GoldenExpectation e = Expectation();   // Load validated it: unique ids, children that resolve, container boxes
        Assert.True(e.IsProvisional);
        Assert.Equal(4, e.Controls.Count(c => c.Type == "TextInput"));
        Assert.Equal(["settings", "notifications"], e.Containers.Select(c => c.Id));
        Assert.Contains("notifications", e.Containers.Single(c => c.Id == "settings").Children);   // nested
        Assert.True(Panel("settings").Contains(Panel("notifications")));
        Assert.Equal(["title", "save", "notifications-title"], e.Controls.Where(c => c.IsAssertedAt(UserStory.Parse("US1"))).Select(c => c.Id));
    }

    [Fact]
    public void The_fixture_viewport_mockup_sizes_and_recorded_digests_agree()
    {
        JsonElement source = Raw.Value.RootElement.GetProperty("source");
        JsonElement twice = source.GetProperty("mockup2x");

        Assert.Equal(new Viewport(1280, 800), GoldenRenderCommand.ReadViewport("fixture.html", File.ReadAllText(Path.Combine(Dir, "fixture.html"))));
        Assert.Equal((1280, 800), (Mockup.Value.Width, Mockup.Value.Height));
        Assert.Equal((2560, 1600, 2.0), (Mockup2x.Value.Width, Mockup2x.Value.Height, twice.GetProperty("scaleFactor").GetDouble()));
        Assert.Equal(source.GetProperty("mockupSha256").GetString(), Digest.OfFile(Path.Combine(Dir, "mockup.png")));
        Assert.Equal(twice.GetProperty("sha256").GetString(), Digest.OfFile(Path.Combine(Dir, twice.GetProperty("file").GetString()!)));
    }

    [Theory]
    [InlineData("title")]
    [InlineData("label-display")]
    [InlineData("label-timezone")]
    [InlineData("notifications-title")]
    [InlineData("label-digest")]
    [InlineData("label-quiet")]
    public void Heading_and_label_boxes_are_the_exact_ink_bounds_on_white(string id)
    {
        AssertTightInk(Mockup.Value, Control(id).Box, White, id);
    }

    [Theory]
    [InlineData("display", "valueBox", "ffffff")]
    [InlineData("timezone", "valueBox", "ffffff")]
    [InlineData("digest", "valueBox", "ffffff")]
    [InlineData("quiet", "valueBox", "ffffff")]
    [InlineData("save", "textBox", "0d6efd")]
    public void Values_and_caption_are_the_exact_ink_bounds_inside_their_control(string id, string field, string background)
    {
        AssertTightInk(Mockup.Value, Extra(id, field), Hex(background), $"{id}.{field}");
    }

    [Theory]
    [InlineData("display")]
    [InlineData("timezone")]
    [InlineData("digest")]
    [InlineData("quiet")]
    public void Field_borders_are_a_faint_one_pixel_ring_on_white(string id)
    {
        Box b = Control(id).Box;
        AssertEdges(Mockup.Value, b, Faint, White, id);
        int cy = b.Y + (b.Height / 2);
        Assert.Equal(White, Mockup.Value[b.X + 1, cy]);   // white inside: the fill equals the panel's (scenario 4)
        Assert.True(Control(id).Extra["fillEqualsParent"].GetBoolean());
    }

    [Fact]
    public void The_border_is_about_one_and_a_half_delta_e_from_white()
    {
        double recorded = Raw.Value.RootElement.GetProperty("source").GetProperty("colours").GetProperty("fieldBorderDeltaE00").GetDouble();
        double measured = DeltaE.Ciede2000(new Color(0xF7, 0xF7, 0xF7), new Color(0xFF, 0xFF, 0xFF));

        Assert.InRange(measured, 1.3, 1.7);
        Assert.Equal(recorded, Math.Round(measured, 2));
    }

    [Theory]
    [InlineData("settings")]
    [InlineData("notifications")]
    public void Panels_are_white_to_their_edges_and_told_apart_only_by_their_shadow(string id)
    {
        PixelMatrix m = Mockup.Value;
        Box b = Panel(id);
        int cx = b.X + (b.Width / 2), cy = b.Y + (b.Height / 2);

        // The border box: white on its edges (no border, no fill change)...
        Assert.Equal(White, m[cx, b.Y]);
        Assert.Equal(White, m[cx, b.MaxY]);
        Assert.Equal(White, m[b.X, cy]);
        Assert.Equal(White, m[b.MaxX, cy]);

        // ...and just outside, on every side, the shadow: slightly darker than white, darker below (offset 2 px down).
        foreach (Rgba outside in new[] { m[cx, b.Y - 1], m[cx, b.Bottom], m[b.X - 1, cy], m[b.Right, cy] })
        {
            Assert.True(outside != White && outside.R >= 0xE8, $"{id}: {outside} just outside is not a soft shadow");
        }

        Assert.True(m[cx, b.Bottom].R < m[cx, b.Y - 1].R, $"{id}: the shadow is not heavier below");
    }

    [Fact]
    public void The_page_beyond_the_shadow_is_white()
    {
        PixelMatrix m = Mockup.Value;
        Assert.Equal(White, m[20, 20]);
        Assert.Equal(White, m[1270, 790]);
        Assert.Equal(White, m[640, 600]);   // inside the settings panel, below its content
    }

    [Fact]
    public void The_button_is_its_blue_fill()
    {
        AssertEdges(Mockup.Value, Control("save").Box, Blue, White, "save");
    }

    // The 2x mock-up is the same page at twice the scale: the button and a faint field ring at double the coordinates.
    [Fact]
    public void The_2x_mockup_is_the_same_page_at_twice_the_scale()
    {
        Box b = Control("save").Box, f = Control("digest").Box;
        AssertEdges(Mockup2x.Value, new Box(2 * b.X, 2 * b.Y, 2 * b.Width, 2 * b.Height), Blue, White, "save@2x");
        AssertEdges(Mockup2x.Value, new Box(2 * f.X, 2 * f.Y, 2 * f.Width, 2 * f.Height), Faint, White, "digest@2x");
    }

    [Fact]
    public async Task A_fresh_render_on_the_recording_platform_reproduces_the_committed_mockup()
    {
        string renderedOn = Raw.Value.RootElement.GetProperty("source").GetProperty("renderedOn").GetString()!;
        if (RenderSnapshot.CurrentPlatform != renderedOn)
        {
            return;   // mockup.png is committed once and never regenerated per platform; other platforms do not compare it
        }

        await using PageRenderer renderer = await PageRenderer.LaunchAsync();
        PageRender render = await renderer.RenderAsync(Path.Combine(Dir, "fixture.html"), new Viewport(1280, 800));

        Assert.Equal(File.ReadAllBytes(Path.Combine(Dir, "mockup.png")), render.Png);
    }
}
