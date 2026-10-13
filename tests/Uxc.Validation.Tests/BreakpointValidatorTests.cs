using System.Text.Json;
using Uxc.Core.Configuration;

namespace Uxc.Validation.Tests;

// BreakpointValidator (tasks.md T151; FR-163; research R-013): at each extra breakpoint the generated page is rendered and
// checked for horizontal overflow, overlapping interactive controls and clipped text — regressions only, no fidelity score.
// Assess is checked on hand-written probe measurements; the probe itself through the pinned browser on small pages.
public sealed class BreakpointValidatorTests(RendererFixture fixture) : IClassFixture<RendererFixture>
{
    private static JsonElement Probe(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private const string Clean = """{ "scrollWidth": 576, "viewportWidth": 576, "controls": [], "clipped": [] }""";

    [Fact]
    public void A_page_that_fits_has_no_regressions()
    {
        BreakpointCheck c = BreakpointValidator.Assess("sm", 576, 800, Probe(Clean));

        Assert.False(c.Overflow);
        Assert.Empty(c.Regressions);
        Assert.Equal("artifacts/render/sm.png", c.RenderPng);
    }

    [Fact]
    public void A_scroll_width_beyond_the_viewport_is_overflow()
    {
        BreakpointCheck c = BreakpointValidator.Assess("sm", 576, 800, Probe("""{ "scrollWidth": 900, "viewportWidth": 576, "controls": [], "clipped": [] }"""));

        Assert.True(c.Overflow);
        Assert.Equal("horizontal overflow: scroll width 900 px > viewport 576 px", Assert.Single(c.Regressions));
    }

    [Fact]
    public void Overlapping_controls_are_reported_but_touching_or_nested_ones_are_not()
    {
        BreakpointCheck c = BreakpointValidator.Assess("md", 768, 800, Probe("""
            { "scrollWidth": 768, "viewportWidth": 768, "clipped": [], "controls": [
              { "name": "#a", "x": 0, "y": 0, "width": 100, "height": 40 },
              { "name": "#b", "x": 90, "y": 10, "width": 100, "height": 40 },
              { "name": "#c", "x": 190, "y": 10, "width": 50, "height": 40 },
              { "name": "#d", "x": 300, "y": 0, "width": 100, "height": 100 },
              { "name": "#e", "x": 310, "y": 10, "width": 20, "height": 20 }
            ] }
            """));

        // a/b share 10×30 px; b/c only touch; e lies inside d.
        Assert.Equal(["#a and #b (300 px²)"], c.OverlappingControls);
    }

    [Fact]
    public void Text_that_does_not_fit_its_box_beyond_the_slack_is_clipped()
    {
        BreakpointCheck c = BreakpointValidator.Assess("xs", 375, 800, Probe("""
            { "scrollWidth": 375, "viewportWidth": 375, "controls": [], "clipped": [
              { "name": ".uxc-label-3", "scrollWidth": 180, "clientWidth": 120, "scrollHeight": 20, "clientHeight": 20 },
              { "name": ".uxc-label-4", "scrollWidth": 121, "clientWidth": 120, "scrollHeight": 20, "clientHeight": 20 }
            ] }
            """));

        Assert.Equal([".uxc-label-3 (content 180×20 in 120×20)"], c.ClippedText);
        Assert.Single(c.Regressions);
    }

    [Theory]
    [InlineData("xs", 375)]
    [InlineData("sm", 576)]
    [InlineData("md", 768)]
    [InlineData("lg", 992)]
    [InlineData("xl", 1200)]
    [InlineData("xxl", 1400)]
    public void Breakpoint_widths_come_from_the_configuration(string name, int width)
    {
        Assert.Equal(width, BreakpointValidator.WidthOf(name, new Breakpoints()));
        Assert.Throws<ArgumentException>(() => BreakpointValidator.WidthOf("huge", new Breakpoints()));
    }

    // ---- Through the pinned browser ----------------------------------------------------------------------------------------

    private string Page(string name, string body)
    {
        string path = Path.Combine(fixture.Directory, name + ".html");
        File.WriteAllText(path, $"<!doctype html><html><head><meta charset=\"utf-8\"><style>body{{margin:0;font:16px Arial}} * {{box-sizing:border-box}}</style></head><body>{body}</body></html>");
        return path;
    }

    [Fact]
    public async Task A_fixed_width_page_overflows_a_narrow_breakpoint()
    {
        string page = Page("wide", "<div style=\"width:900px;height:50px;background:#336699\"></div>");

        (BreakpointCheck check, Rendering.PageRender render) = await BreakpointValidator.ValidateAsync(fixture.Renderer, page, "sm", 576, 400);

        Assert.True(check.Overflow, $"scroll width {check.ScrollWidth}");
        Assert.Equal(900, check.ScrollWidth);
        Assert.Equal((576, 400), (render.Matrix.Width, render.Matrix.Height));
        Assert.Equal("sm", render.Render.Breakpoint);
    }

    [Fact]
    public async Task Overlapping_buttons_and_clipped_text_are_found_in_the_dom()
    {
        string page = Page("broken",
            "<button id=\"one\" style=\"position:absolute;left:10px;top:10px;width:120px;height:40px\">One</button>" +
            "<button id=\"two\" style=\"position:absolute;left:100px;top:20px;width:120px;height:40px\">Two</button>" +
            "<p id=\"cut\" style=\"position:absolute;left:10px;top:100px;width:60px;margin:0;white-space:nowrap;overflow:hidden\">A label far too long for its box</p>");

        (BreakpointCheck check, _) = await BreakpointValidator.ValidateAsync(fixture.Renderer, page, "md", 768, 400);

        Assert.False(check.Overflow);
        Assert.Contains(check.OverlappingControls, o => o.StartsWith("#one and #two", StringComparison.Ordinal));
        Assert.Contains(check.ClippedText, t => t.StartsWith("#cut", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_responsive_page_has_no_regressions()
    {
        string page = Page("fluid", "<div style=\"max-width:100%;padding:8px\"><button id=\"ok\" style=\"width:100%\">OK</button><p>Short text</p></div>");

        (BreakpointCheck check, _) = await BreakpointValidator.ValidateAsync(fixture.Renderer, page, "xs", 375, 400);

        Assert.Empty(check.Regressions);
    }
}
