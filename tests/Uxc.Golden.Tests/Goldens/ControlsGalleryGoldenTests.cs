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

// The synthetic golden controls-gallery (tasks.md T080; spec US2): it covers every control and state the task names, its
// files agree with one another at 1x and 2x, and every measured box agrees with the committed mockup.png.
// expected.json is review.status "draft": provisional.
[Collection(PinnedBrowserCollection.Name)]
public sealed class ControlsGalleryGoldenTests
{
    private static readonly string Dir = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "controls-gallery");

    private static readonly Lazy<PixelMatrix> Mockup = new(() => new ImageSharpDecoder().Decode(Path.Combine(Dir, "mockup.png")));

    private static readonly Lazy<PixelMatrix> Mockup2x = new(() => new ImageSharpDecoder().Decode(Path.Combine(Dir, "mockup@2x.png")));

    private static readonly Lazy<JsonDocument> Raw = new(() => JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, "expected.json"))));

    private static readonly Rgba White = Hex("ffffff"), Page = Hex("f8f9fa");

    private static GoldenExpectation Expectation() => GoldenExpectation.Load(Dir);

    private static ExpectedControl Control(string id) => Expectation().Controls.Single(c => c.Id == id);

    private static Box Extra(string id, string field) => JsonSerializer.Deserialize<Box>(Control(id).Extra[field].GetRawText());

    private static string? State(string id, string key) =>
        Control(id).State is JsonElement s && s.TryGetProperty(key, out JsonElement v) ? v.ToString() : null;

    [Fact]
    public void The_golden_covers_every_control_and_state_the_task_names()
    {
        GoldenExpectation e = Expectation();
        ILookup<string, ExpectedControl> byType = e.Controls.ToLookup(c => c.Type);

        foreach (string type in new[] { "TextInput", "PasswordInput", "SearchInput", "NumericInput", "TextArea", "Select", "Slider", "ProgressBar", "Badge", "Link" })
        {
            Assert.True(byType[type].Any(), $"no {type}");
        }

        Assert.Equal(["danger", "icon-only", "link-style", "outlined", "primary", "secondary"],
            byType["Button"].Select(b => b.Extra["variant"].GetString()!).Order(StringComparer.Ordinal));
        Assert.Equal([1, 2], byType["ListBox"].Select(l => l.State!.Value.GetProperty("selected").GetArrayLength()).Order());
        Assert.Equal("True", State("colours", "multiple"));
        Assert.Equal(("True", "False", "True"), (State("check-email", "checked"), State("check-sms", "checked"), State("check-all", "indeterminate")));
        Assert.Equal(("True", "False"), (State("toggle-wifi", "on"), State("toggle-bluetooth", "on")));
        Assert.Equal("Germany", State("country", "selectedValue"));

        // A selected and an unselected radio in each group; one group vertical, one horizontal.
        foreach (IGrouping<string, ExpectedControl> group in byType["RadioButton"].GroupBy(r => r.Extra["group"].GetString()!))
        {
            Assert.Equal(["False", "True"], group.Select(r => r.State!.Value.GetProperty("selected").ToString()).Order(StringComparer.Ordinal));
        }

        Box monthly = Control("radio-monthly").Box, yearly = Control("radio-yearly").Box, light = Control("radio-light").Box, dark = Control("radio-dark").Box;
        Assert.True(monthly.X == yearly.X && yearly.Y > monthly.Y, "billing group is vertical");
        Assert.True(light.Y == dark.Y && dark.X > light.X, "theme group is horizontal");

        ExpectedControl decor = Control("decor");
        Assert.Equal(("Unknown", "decorative"), (decor.Type, decor.Extra["role"].GetString()));
        Assert.True(e.IsProvisional);
        Assert.All(e.Controls.Where(c => c.Type is not ("Heading" or "Label" or "TextInput")), c => Assert.Equal("US2", c.AssertFrom));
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

    // Flat fills sit at twice the coordinates in the 2x mock-up: the same page, every box x2.
    [Theory]
    [InlineData("decor")]
    [InlineData("primary")]
    [InlineData("danger")]
    [InlineData("upload")]
    [InlineData("toggle-wifi")]
    public void The_2x_mockup_is_the_same_page_at_twice_the_scale(string id)
    {
        Box b = Control(id).Box;
        foreach ((int x, int y) in new[] { (b.X + 3, b.Y + (b.Height / 2)), (b.X + (b.Width / 2), b.Y + 2) })
        {
            Assert.True(Mockup.Value[x, y] == Mockup2x.Value[2 * x, 2 * y] && Mockup.Value[x, y] == Mockup2x.Value[(2 * x) + 1, (2 * y) + 1],
                $"{id}: ({x}, {y}) is {Mockup.Value[x, y]} at 1x but {Mockup2x.Value[2 * x, 2 * y]} at 2x");
        }
    }

    public static TheoryData<string> InkControls() =>
    [
        "inputs-title", "buttons-title", "lists-title", "choices-title",
        "label-name", "label-password", "label-search", "label-quantity", "label-notes", "label-size", "label-colours", "label-country", "label-volume", "label-upload",
        "link-button", "docs", "decor", "badge", "volume", "upload",
        "check-email", "check-sms", "check-all", "radio-monthly", "radio-yearly", "radio-light", "radio-dark", "toggle-wifi", "toggle-bluetooth",
    ];

    [Theory]
    [MemberData(nameof(InkControls))]
    public void Text_and_small_control_boxes_are_the_exact_ink_bounds_on_their_panel(string id)
    {
        AssertTightInk(Mockup.Value, Control(id).Box, White, id);
    }

    [Theory]
    [InlineData("name", "valueBox", "ffffff")]
    [InlineData("password", "valueBox", "ffffff")]
    [InlineData("search", "valueBox", "ffffff")]
    [InlineData("search", "iconBox", "ffffff")]
    [InlineData("quantity", "valueBox", "ffffff")]
    [InlineData("quantity", "spinnerBox", "ffffff")]
    [InlineData("notes", "valueBox", "ffffff")]
    [InlineData("country", "valueBox", "ffffff")]
    [InlineData("country", "chevronBox", "ffffff")]
    [InlineData("primary", "textBox", "0d6efd")]
    [InlineData("secondary", "textBox", "6c757d")]
    [InlineData("danger", "textBox", "dc3545")]
    [InlineData("outlined", "textBox", "ffffff")]
    [InlineData("icon-only", "iconBox", "ffffff")]
    [InlineData("badge", "textBox", "0d6efd")]
    [InlineData("check-email", "labelBox", "ffffff")]
    [InlineData("check-sms", "labelBox", "ffffff")]
    [InlineData("check-all", "labelBox", "ffffff")]
    [InlineData("radio-monthly", "labelBox", "ffffff")]
    [InlineData("radio-yearly", "labelBox", "ffffff")]
    [InlineData("radio-light", "labelBox", "ffffff")]
    [InlineData("radio-dark", "labelBox", "ffffff")]
    [InlineData("toggle-wifi", "labelBox", "ffffff")]
    [InlineData("toggle-bluetooth", "labelBox", "ffffff")]
    public void Values_captions_and_glyphs_are_the_exact_ink_bounds_inside_their_control(string id, string field, string background)
    {
        AssertTightInk(Mockup.Value, Extra(id, field), Hex(background), $"{id}.{field}");
    }

    // Each list row's text is tight ink on its row: white, or the selection blue for the selected rows.
    [Theory]
    [InlineData("size")]
    [InlineData("colours")]
    public void List_rows_are_the_exact_ink_bounds_on_their_row_fill(string id)
    {
        JsonElement state = Control(id).State!.Value;
        HashSet<string> selected = [.. state.GetProperty("selected").EnumerateArray().Select(s => s.GetString()!)];
        JsonElement[] rows = [.. Control(id).Extra["rowBoxes"].EnumerateArray()];
        Assert.Equal(4, rows.Length);
        foreach (JsonElement row in rows)
        {
            string text = row.GetProperty("text").GetString()!;
            AssertTightInk(Mockup.Value, JsonSerializer.Deserialize<Box>(row.GetProperty("box").GetRawText()), selected.Contains(text) ? Hex("0d6efd") : White, $"{id}/{text}");
        }
    }

    [Theory]
    [InlineData("name", "ced4da")]
    [InlineData("password", "ced4da")]
    [InlineData("search", "ced4da")]
    [InlineData("quantity", "ced4da")]
    [InlineData("notes", "ced4da")]
    [InlineData("country", "ced4da")]
    [InlineData("size", "ced4da")]
    [InlineData("colours", "ced4da")]
    [InlineData("primary", "0d6efd")]
    [InlineData("secondary", "6c757d")]
    [InlineData("danger", "dc3545")]
    [InlineData("outlined", "0d6efd")]
    [InlineData("icon-only", "ced4da")]
    public void Control_boxes_sit_on_their_drawn_edge(string id, string edge)
    {
        AssertEdges(Mockup.Value, Control(id).Box, Hex(edge), White, id);
    }

    [Theory]
    [InlineData("inputs")]
    [InlineData("buttons")]
    [InlineData("choices")]
    public void Panel_boxes_are_their_border_boxes_on_the_page(string id)
    {
        AssertEdges(Mockup.Value, Expectation().Containers.Single(c => c.Id == id).Box!.Value, Hex("dee2e6"), Page, id);
    }

    [Fact]
    public void The_textarea_grip_is_drawn_in_its_bottom_right_corner()
    {
        Box notes = Control("notes").Box, grip = Extra("notes", "resizeBox");

        Assert.True(notes.Contains(grip));
        Assert.Equal((notes.Right - 1, notes.Bottom - 1), (grip.Right, grip.Bottom));   // flush with the inside of the 1 px border
        int ink = 0;
        for (int y = grip.Y; y < grip.Bottom; y++)
        {
            for (int x = grip.X; x < grip.Right; x++)
            {
                ink += Mockup.Value[x, y] != White ? 1 : 0;
            }
        }

        Assert.True(ink >= 6, $"only {ink} grip pixels");
    }

    [Fact]
    public void The_slider_box_is_the_union_of_its_track_and_thumb()
    {
        Assert.Equal(Control("volume").Box, Extra("volume", "trackBox").Union(Extra("volume", "thumbBox")));
        Assert.Equal(Mockup.Value[Extra("upload", "fillBox").X + 50, Extra("upload", "fillBox").Y + 6], Hex("0d6efd"));
    }

    [Theory]
    [InlineData("mockup.png", 1)]
    [InlineData("mockup@2x.png", 2)]
    public async Task A_fresh_render_on_the_recording_platform_reproduces_the_committed_mockup(string file, double scale)
    {
        if (RenderSnapshot.CurrentPlatform != Raw.Value.RootElement.GetProperty("source").GetProperty("renderedOn").GetString())
        {
            return;   // the mock-ups are committed once and never regenerated per platform
        }

        await using PageRenderer renderer = await PageRenderer.LaunchAsync();
        PageRender render = await renderer.RenderAsync(Path.Combine(Dir, "fixture.html"), new Viewport(1280, 800), scale);

        Assert.Equal(File.ReadAllBytes(Path.Combine(Dir, file)), render.Png);
    }
}
