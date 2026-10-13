using System.Diagnostics;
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

// The synthetic golden desktop-mixed (tasks.md T057; spec US1 Independent Test): its files agree with one another, the
// photograph is a reproducible, genuinely photographic asset, and every measured box agrees with the committed
// mockup.png. expected.json is review.status "draft": provisional.
[Collection(PinnedBrowserCollection.Name)]
public sealed class DesktopMixedGoldenTests
{
    private static readonly string Dir = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "desktop-mixed");

    private static readonly Lazy<PixelMatrix> Mockup = new(() => new ImageSharpDecoder().Decode(Path.Combine(Dir, "mockup.png")));

    private static readonly Lazy<JsonDocument> Raw = new(() => JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, "expected.json"))));

    private static readonly Rgba White = Hex("ffffff"), Page = Hex("f8f9fa");

    private static GoldenExpectation Expectation() => GoldenExpectation.Load(Dir);

    private static ExpectedControl Control(string id) => Expectation().Controls.Single(c => c.Id == id);

    private static Box Extra(string id, string field) => JsonSerializer.Deserialize<Box>(Control(id).Extra[field].GetRawText());

    [Fact]
    public void The_golden_covers_the_us1_independent_test_mix()
    {
        GoldenExpectation e = Expectation();
        ILookup<string, ExpectedControl> byType = e.Controls.ToLookup(c => c.Type);

        // "text fields, labels, buttons, panels, icons, and images" (spec US1 Independent Test).
        Assert.Equal(3, byType["TextInput"].Count());
        Assert.Equal(3, byType["Label"].Count());
        Assert.Equal(3, byType["Button"].Count());
        Assert.Equal(2, e.Containers.Count(c => c.Type == "Panel"));
        Assert.Equal(2, byType["Icon"].Count());
        Assert.Single(byType["Image"]);
        Assert.True(e.IsProvisional);
        Assert.Equal(13, e.Controls.Count(c => c.IsAssertedAt(UserStory.Parse("US1"))));
        Assert.All(e.Controls.Where(c => c.Type is "Icon" or "Image"), c => Assert.Equal("US9", c.AssertFrom));   // preserved until US9
    }

    [Fact]
    public void The_fixture_viewport_mockup_size_and_recorded_digests_agree()
    {
        JsonElement source = Raw.Value.RootElement.GetProperty("source");

        Assert.Equal(new Viewport(1440, 900), GoldenRenderCommand.ReadViewport("fixture.html", File.ReadAllText(Path.Combine(Dir, "fixture.html"))));
        Assert.Equal((1440, 900), (Mockup.Value.Width, Mockup.Value.Height));
        Assert.Equal(source.GetProperty("mockupSha256").GetString(), Digest.OfFile(Path.Combine(Dir, "mockup.png")));
        Assert.Equal(source.GetProperty("assets").GetProperty("assets/photo.png").GetString(), Digest.OfFile(Path.Combine(Dir, "assets", "photo.png")));
    }

    [Fact]
    public void The_photograph_is_genuinely_photographic_and_drawn_pixel_exact()
    {
        PixelMatrix photo = new ImageSharpDecoder().Decode(Path.Combine(Dir, "assets", "photo.png"));
        Box box = Control("photo").Box;

        HashSet<Rgba> colours = [];
        for (int y = 0; y < photo.Height; y++)
        {
            for (int x = 0; x < photo.Width; x++)
            {
                colours.Add(photo[x, y]);
            }
        }

        Assert.True(colours.Count > 5000, $"only {colours.Count} colours: not photographic");
        Assert.Equal((box.Width, box.Height), (photo.Width, photo.Height));

        // Drawn at its natural size: identical pixels away from the 4 px rounded corners.
        for (int y = 4; y < photo.Height - 4; y++)
        {
            for (int x = 4; x < photo.Width - 4; x++)
            {
                Assert.True(photo[x, y] == Mockup.Value[box.X + x, box.Y + y], $"photo ({x}, {y}) is {photo[x, y]} in the asset but {Mockup.Value[box.X + x, box.Y + y]} in the mock-up");
            }
        }
    }

    [Fact]
    public void The_photo_generator_reproduces_the_committed_asset()
    {
        string script = Path.Combine(Dir, "assets", "make-photo.py");
        string copy = Path.Combine(Path.GetTempPath(), "uxc-photo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(copy);
        try
        {
            File.Copy(script, Path.Combine(copy, "make-photo.py"));
            using Process? python = TryStart("python", Path.Combine(copy, "make-photo.py")) ?? TryStart("python3", Path.Combine(copy, "make-photo.py"));
            if (python is null)
            {
                return;   // no Python here: the recorded digest test above still guards the asset
            }

            python.WaitForExit(60_000);
            Assert.Equal(0, python.ExitCode);
            Assert.Equal(File.ReadAllBytes(Path.Combine(Dir, "assets", "photo.png")), File.ReadAllBytes(Path.Combine(copy, "photo.png")));
        }
        finally
        {
            Directory.Delete(copy, recursive: true);
        }
    }

    private static Process? TryStart(string exe, string script)
    {
        try
        {
            return Process.Start(new ProcessStartInfo(exe, $"\"{script}\"") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    [Theory]
    [InlineData("profile-title")]
    [InlineData("label-first")]
    [InlineData("label-last")]
    [InlineData("label-email")]
    [InlineData("cover-title")]
    [InlineData("caption")]
    [InlineData("camera")]
    public void Text_and_icon_boxes_are_the_exact_ink_bounds_on_the_panels(string id)
    {
        AssertTightInk(Mockup.Value, Control(id).Box, White, id);
    }

    [Theory]
    [InlineData("brand")]
    [InlineData("bell")]
    public void Top_bar_boxes_are_the_exact_ink_bounds_on_the_bar(string id)
    {
        AssertTightInk(Mockup.Value, Control(id).Box, White, id);
    }

    [Theory]
    [InlineData("first", "valueBox", "ffffff")]
    [InlineData("last", "valueBox", "ffffff")]
    [InlineData("email", "valueBox", "ffffff")]
    [InlineData("cancel", "textBox", "ffffff")]
    [InlineData("save", "textBox", "0d6efd")]
    [InlineData("replace", "textBox", "ffffff")]
    public void Values_and_captions_are_the_exact_ink_bounds_inside_their_control(string id, string field, string background)
    {
        AssertTightInk(Mockup.Value, Extra(id, field), Hex(background), $"{id}.{field}");
    }

    [Theory]
    [InlineData("first", "ced4da")]
    [InlineData("last", "ced4da")]
    [InlineData("email", "ced4da")]
    [InlineData("cancel", "6c757d")]
    [InlineData("replace", "6c757d")]
    [InlineData("save", "0d6efd")]
    public void Control_boxes_sit_on_their_drawn_edge(string id, string edge)
    {
        AssertEdges(Mockup.Value, Control(id).Box, Hex(edge), White, id);
    }

    [Theory]
    [InlineData("profile")]
    [InlineData("cover")]
    public void Panel_boxes_are_their_border_boxes_on_the_page(string id)
    {
        AssertEdges(Mockup.Value, Expectation().Containers.Single(c => c.Id == id).Box!.Value, Hex("dee2e6"), Page, id);
    }

    [Fact]
    public async Task A_fresh_render_on_the_recording_platform_reproduces_the_committed_mockup()
    {
        if (RenderSnapshot.CurrentPlatform != Raw.Value.RootElement.GetProperty("source").GetProperty("renderedOn").GetString())
        {
            return;   // mockup.png is committed once and never regenerated per platform
        }

        await using PageRenderer renderer = await PageRenderer.LaunchAsync();
        PageRender render = await renderer.RenderAsync(Path.Combine(Dir, "fixture.html"), new Viewport(1440, 900));

        Assert.Equal(File.ReadAllBytes(Path.Combine(Dir, "mockup.png")), render.Png);
    }
}
