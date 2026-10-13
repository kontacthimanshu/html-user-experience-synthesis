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

// The synthetic golden white-minimal-form (tasks.md T097; spec US3): its files agree with one another at 1x and 2x, every
// measured text box is exact ink, the latent fields really are invisible (white inside and out: their boxes come from the
// fixture's layout, not from anything drawn), and the button is the only drawn box. expected.json is review.status
// "draft": provisional.
[Collection(PinnedBrowserCollection.Name)]
public sealed class WhiteMinimalFormGoldenTests
{
    private static readonly string Dir = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "white-minimal-form");

    private static readonly Lazy<PixelMatrix> Mockup = new(() => new ImageSharpDecoder().Decode(Path.Combine(Dir, "mockup.png")));

    private static readonly Lazy<PixelMatrix> Mockup2x = new(() => new ImageSharpDecoder().Decode(Path.Combine(Dir, "mockup@2x.png")));

    private static readonly Lazy<JsonDocument> Raw = new(() => JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, "expected.json"))));

    private static readonly Rgba White = Hex("ffffff"), Blue = Hex("0d6efd");

    private static GoldenExpectation Expectation() => GoldenExpectation.Load(Dir);

    private static ExpectedControl Control(string id) => Expectation().Controls.Single(c => c.Id == id);

    private static Box Extra(string id, string field) => JsonSerializer.Deserialize<Box>(Control(id).Extra[field].GetRawText());

    [Fact]
    public void The_golden_is_complete_and_its_expectation_loads()
    {
        foreach (string file in new[] { "fixture.html", "mockup.png", "mockup@2x.png", "expected.json" })
        {
            Assert.True(File.Exists(Path.Combine(Dir, file)), file);
        }

        GoldenExpectation e = Expectation();
        Assert.True(e.IsProvisional);
        // Load validated it: unique ids, children that resolve, boxes for every container.
        Assert.Equal(
            ["title", "label-name", "name", "label-email", "email", "label-company", "company", "search", "blank", "label-about", "about", "submit"],
            e.Controls.Select(c => c.Id));

        // The task's contents: borderless inputs and a textarea with labels above, one placeholder input with no label, and
        // one ambiguous blank region; only the heading and the button are visible enough for US1.
        Assert.Equal(4, e.Controls.Count(c => c.Type == "TextInput"));
        Assert.Single(e.Controls, c => c.Type == "TextArea");
        Assert.DoesNotContain(e.Controls, c => c.Extra.TryGetValue("labelFor", out JsonElement f) && f.GetString() == "search");
        Assert.Equal("Unknown", Control("blank").Type);
        Assert.Equal(["title", "submit"], e.Controls.Where(c => c.IsAssertedAt(UserStory.Parse("US1"))).Select(c => c.Id));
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
    [InlineData("label-name")]
    [InlineData("label-email")]
    [InlineData("label-company")]
    [InlineData("label-about")]
    public void Heading_and_label_boxes_are_the_exact_ink_bounds_on_white(string id)
    {
        AssertTightInk(Mockup.Value, Control(id).Box, White, id);
    }

    [Theory]
    [InlineData("name", "valueBox", "ffffff")]
    [InlineData("company", "valueBox", "ffffff")]
    [InlineData("search", "valueBox", "ffffff")]
    [InlineData("submit", "textBox", "0d6efd")]
    public void Values_placeholder_and_caption_are_the_exact_ink_bounds_inside_their_control(string id, string field, string background)
    {
        AssertTightInk(Mockup.Value, Extra(id, field), Hex(background), $"{id}.{field}");
    }

    [Theory]
    [InlineData("name")]
    [InlineData("email")]
    [InlineData("company")]
    [InlineData("search")]
    [InlineData("about")]
    [InlineData("blank")]
    public void Latent_fields_have_no_drawn_boundary(string id)
    {
        // White on its edges and just outside them: nothing but context tells where the field is (US3).
        AssertEdges(Mockup.Value, Control(id).Box, White, White, id);
        Assert.True(Control(id).Extra["latent"].GetBoolean(), $"{id} is recorded as latent");
    }

    [Theory]
    [InlineData("email")]
    [InlineData("about")]
    [InlineData("blank")]
    public void Empty_fields_and_the_blank_region_are_entirely_white(string id)
    {
        PixelMatrix m = Mockup.Value;
        Box b = Control(id).Box;
        for (int y = b.Y; y < b.Bottom; y++)
        {
            for (int x = b.X; x < b.Right; x++)
            {
                Assert.True(m[x, y] == White, $"{id}: ({x}, {y}) is {m[x, y]}");
            }
        }
    }

    [Fact]
    public void The_placeholder_is_muted_and_the_values_are_dark()
    {
        // The placeholder input is told from the filled ones by its colour alone (#8a9099 against #212529).
        static Rgba Darkest(PixelMatrix m, Box b)
        {
            Rgba best = White;
            for (int y = b.Y; y < b.Bottom; y++)
            {
                for (int x = b.X; x < b.Right; x++)
                {
                    best = m[x, y].R + m[x, y].G + m[x, y].B < best.R + best.G + best.B ? m[x, y] : best;
                }
            }

            return best;
        }

        Assert.Equal(Hex("8a9099"), Darkest(Mockup.Value, Extra("search", "valueBox")));
        Assert.Equal(Hex("212529"), Darkest(Mockup.Value, Extra("name", "valueBox")));
    }

    [Fact]
    public void The_button_is_the_only_drawn_box_and_the_card_is_invisible()
    {
        PixelMatrix m = Mockup.Value;
        AssertEdges(m, Control("submit").Box, Blue, White, "submit");

        // The card: white on white, so its border box shows nothing and everything drawn lies inside its column.
        Box card = Expectation().Containers.Single(c => c.Id == "card").Box!.Value;
        AssertEdges(m, card, White, White, "card");
        Box column = Expectation().Controls.Select(c => c.Box).Aggregate((a, b) => a.Union(b));
        for (int y = 0; y < m.Height; y++)
        {
            for (int x = 0; x < m.Width; x++)
            {
                Assert.True(m[x, y] == White || column.Contains(x, y), $"ink outside the form column at ({x}, {y})");
            }
        }
    }

    // The 2x mock-up is the same page at twice the scale: the button's mid-side edges and its white surround at double
    // the coordinates.
    [Fact]
    public void The_2x_mockup_is_the_same_page_at_twice_the_scale()
    {
        Box b = Control("submit").Box;
        AssertEdges(Mockup2x.Value, new Box(2 * b.X, 2 * b.Y, 2 * b.Width, 2 * b.Height), Blue, White, "submit@2x");
        Box empty = Control("about").Box;
        AssertEdges(Mockup2x.Value, new Box(2 * empty.X, 2 * empty.Y, 2 * empty.Width, 2 * empty.Height), White, White, "about@2x");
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
