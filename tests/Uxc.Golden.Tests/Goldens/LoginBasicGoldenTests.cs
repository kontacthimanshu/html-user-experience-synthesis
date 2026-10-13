using System.Text.Json;
using Cssimg.Core.Pixels;
using Cssimg.Decoding;
using Uxc.Cli.Commands;
using Uxc.Core.Geometry;
using Uxc.Core.Run;
using Uxc.Golden.Tests.Harness;
using Uxc.Rendering;
using Uxc.Testing;

namespace Uxc.Golden.Tests.Goldens;

// The synthetic golden login-basic (tasks.md T056): its files are consistent with one another, and every measured box
// agrees with the committed mockup.png pixel for pixel. expected.json is review.status "draft": provisional.
[Collection(PinnedBrowserCollection.Name)]
public sealed class LoginBasicGoldenTests
{
    private static readonly string Dir = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic");

    private static readonly Lazy<PixelMatrix> Mockup = new(() => new ImageSharpDecoder().Decode(Path.Combine(Dir, "mockup.png")));

    private static readonly Lazy<JsonDocument> Raw = new(() => JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, "expected.json"))));

    private static readonly Rgba White = new(255, 255, 255, 255), Page = new(0xF3, 0xF4, 0xF6, 255), Blue = new(0x0D, 0x6E, 0xFD, 255);

    private static GoldenExpectation Expectation() => GoldenExpectation.Load(Dir);

    private static ExpectedControl Control(string id) => Expectation().Controls.Single(c => c.Id == id);

    private static Box Extra(string id, string field) => JsonSerializer.Deserialize<Box>(Control(id).Extra[field].GetRawText());

    [Fact]
    public void The_golden_is_complete_and_its_expectation_loads()
    {
        foreach (string file in new[] { "fixture.html", "mockup.png", "expected.json" })
        {
            Assert.True(File.Exists(Path.Combine(Dir, file)), file);
        }

        GoldenExpectation e = Expectation();
        Assert.True(e.IsProvisional);
        Assert.Equal(["logo", "heading", "label-email", "email", "label-password", "password", "submit"], e.Controls.Select(c => c.Id));
        Assert.Equal(6, e.Controls.Count(c => c.IsAssertedAt(UserStory.Parse("US1"))));   // the password type waits for US2
        Assert.Equal(new Box(471, 327, 340, 140), e.BoxOf("group-email")!.Value.Union(e.BoxOf("group-password")!.Value));
    }

    [Fact]
    public void The_fixture_viewport_mockup_size_and_recorded_digest_agree()
    {
        JsonElement source = Raw.Value.RootElement.GetProperty("source");
        Viewport viewport = GoldenRenderCommand.ReadViewport("fixture.html", File.ReadAllText(Path.Combine(Dir, "fixture.html")));

        Assert.Equal(new Viewport(1280, 800), viewport);
        Assert.Equal((1280, 800), (Mockup.Value.Width, Mockup.Value.Height));
        Assert.Equal((source.GetProperty("width").GetInt32(), source.GetProperty("height").GetInt32()), (Mockup.Value.Width, Mockup.Value.Height));
        Assert.Equal(source.GetProperty("mockupSha256").GetString(), Digest.OfFile(Path.Combine(Dir, "mockup.png")));
    }

    private static void AssertTightInk(Box box, Rgba background, string what) => GoldenPixels.AssertTightInk(Mockup.Value, box, background, what);

    [Theory]
    [InlineData("logo")]
    [InlineData("heading")]
    [InlineData("label-email")]
    [InlineData("label-password")]
    public void Text_and_logo_boxes_are_the_exact_ink_bounds_on_the_card(string id)
    {
        AssertTightInk(Control(id).Box, White, id);
    }

    [Theory]
    [InlineData("email", "valueBox", "ffffff")]
    [InlineData("password", "valueBox", "ffffff")]
    [InlineData("submit", "textBox", "0d6efd")]
    public void Values_and_captions_are_the_exact_ink_bounds_inside_their_control(string id, string field, string background)
    {
        AssertTightInk(Extra(id, field), GoldenPixels.Hex(background), $"{id}.{field}");
    }

    [Theory]
    [InlineData("email")]
    [InlineData("password")]
    public void Input_boxes_sit_on_their_drawn_border(string id)
    {
        PixelMatrix m = Mockup.Value;
        Box b = Control(id).Box;
        int cx = b.X + (b.Width / 2), cy = b.Y + (b.Height / 2);

        // The border is the outermost drawn row/column at mid-side; just outside is the white card.
        Assert.NotEqual(White, m[cx, b.Y]);
        Assert.NotEqual(White, m[cx, b.MaxY]);
        Assert.NotEqual(White, m[b.X, cy]);
        Assert.NotEqual(White, m[b.MaxX, cy]);
        Assert.Equal(White, m[cx, b.Y - 1]);
        Assert.Equal(White, m[cx, b.Bottom]);
        Assert.Equal(White, m[b.X - 1, cy]);
        Assert.Equal(White, m[b.Right, cy]);
        Assert.Equal(White, m[b.X + 1, cy]);   // a 1 px border, white inside
    }

    [Fact]
    public void The_button_box_is_exactly_its_blue_fill()
    {
        PixelMatrix m = Mockup.Value;
        Box b = Control("submit").Box;
        int cx = b.X + (b.Width / 2), cy = b.Y + (b.Height / 2);   // mid-side, clear of the anti-aliased rounded corners

        Assert.Equal(Blue, m[b.X, cy]);
        Assert.Equal(Blue, m[b.MaxX, cy]);
        Assert.Equal(Blue, m[cx, b.Y]);
        Assert.Equal(Blue, m[cx, b.MaxY]);
        Assert.Equal(White, m[b.X - 1, cy]);
        Assert.Equal(White, m[b.Right, cy]);
        Assert.Equal(White, m[cx, b.Y - 1]);
        Assert.Equal(White, m[cx, b.Bottom]);
    }

    [Fact]
    public void The_card_box_is_its_border_box_on_the_page()
    {
        PixelMatrix m = Mockup.Value;
        Box card = Expectation().Containers.Single(c => c.Id == "card").Box!.Value;
        int cx = card.X + (card.Width / 2), cy = card.Y + (card.Height / 2);

        // The 1 px border is exactly #dee2e6 on the box's outermost row and column; just outside is page or shadow (never
        // the border colour), just inside is the white fill.
        Rgba border = new(0xDE, 0xE2, 0xE6, 255);
        foreach ((int x, int y, int ox, int oy, int ix, int iy) in new[]
        {
            (cx, card.Y, cx, card.Y - 1, cx, card.Y + 1), (cx, card.MaxY, cx, card.Bottom, cx, card.MaxY - 1),
            (card.X, cy, card.X - 1, cy, card.X + 1, cy), (card.MaxX, cy, card.Right, cy, card.MaxX - 1, cy),
        })
        {
            Assert.True(m[x, y] == border, $"({x}, {y}) is {m[x, y]}, not the #dee2e6 card border");
            Assert.True(m[ox, oy] != border && m[ox, oy] != White, $"({ox}, {oy}) just outside is {m[ox, oy]}");
            Assert.Equal(White, m[ix, iy]);
        }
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
