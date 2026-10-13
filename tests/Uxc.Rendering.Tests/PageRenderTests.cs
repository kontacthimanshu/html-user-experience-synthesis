using System.Text;
using Cssimg.Core.Pixels;
using Cssimg.Pxr;
using Uxc.Core.Run;
using Uxc.Rendering.Cdp;
using Uxc.Rendering.Tests.Cdp;

namespace Uxc.Rendering.Tests;

// PageRenderer (tasks.md T051): the screenshot decoded with the source's decoder, encoded to PXR, and described by a
// BrowserRender record (data-model §12). The exact-colour and determinism matrix is T052 (PageRendererTests).
public sealed class PageRenderTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    private const string TwoColours = """
        <!doctype html><html><head><style>
          html, body { margin: 0; background: #FFFFFF; }
          #left { position: absolute; left: 0; top: 0; width: 40px; height: 30px; background: #FF6500; }
        </style></head><body><div id="left"></div></body></html>
        """;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_render_is_decoded_to_a_matrix_of_the_viewport_at_its_scale(int dsf)
    {
        PageRenderer renderer = new(fixture.Browser);
        string page = fixture.Write($"two-{dsf}.html", TwoColours);

        PageRender r = await renderer.RenderAsync(page, new Viewport(120, 60), dsf);

        Assert.Equal((120 * dsf, 60 * dsf), (r.Matrix.Width, r.Matrix.Height));
        Assert.Equal(new Rgba(0xFF, 0x65, 0x00, 255), r.Matrix[(20 * dsf) - 1, (15 * dsf) - 1]);   // inside the block
        Assert.Equal(new Rgba(255, 255, 255, 255), r.Matrix[(80 * dsf) - 1, (45 * dsf) - 1]);     // the page
    }

    [Fact]
    public async Task The_pxr_text_decodes_back_to_the_same_matrix()
    {
        PageRender r = await new PageRenderer(fixture.Browser).RenderAsync(fixture.Write("pxr.html", TwoColours), new Viewport(64, 32));

        PixelMatrix back = PxrDecoder.Decode(Encoding.UTF8.GetBytes(r.PxrText), "render.pxr", PxrLimits.Unbounded);

        Assert.True(PxrRoundTripVerifier.Compare(r.Matrix, back).IsLossless);
        Assert.StartsWith("PXR", r.PxrText, StringComparison.Ordinal);
        Assert.Contains("\nRGB\n", r.PxrText, StringComparison.Ordinal);   // opaque screenshot: three channels
    }

    [Fact]
    public async Task The_render_record_names_the_browser_viewport_breakpoint_and_environment()
    {
        PageRender r = await new PageRenderer(fixture.Browser).RenderAsync(
            fixture.Write("record.html", TwoColours), new Viewport(390, 120), 2, breakpoint: "sm", generatedUiId: "ui-1");

        BrowserRender b = r.Render;
        Assert.Equal("render-sm-390x120@2", b.Id);
        Assert.Equal("ui-1", b.GeneratedUiId);
        Assert.Equal(CdpBrowser.PinnedVersion, b.ChromeVersion);
        Assert.Equal(new RenderViewport(390, 120, 2), b.Viewport);
        Assert.Equal("sm", b.Breakpoint);
        Assert.Equal(PageRenderer.EnvironmentDigest(2), b.EnvironmentDigest);
        Assert.True(Digest.IsValid(b.EnvironmentDigest));
        Assert.Null(b.ScreenshotPath);
        Assert.Null(b.RenderPxrPath);
    }

    [Fact]
    public void The_environment_digest_is_stable_and_follows_the_scale_factor()
    {
        Assert.Equal(PageRenderer.EnvironmentDigest(1), PageRenderer.EnvironmentDigest(1));
        Assert.NotEqual(PageRenderer.EnvironmentDigest(1), PageRenderer.EnvironmentDigest(2));
    }

    [Fact]
    public async Task Saving_writes_the_screenshot_and_pxr_and_records_their_paths()
    {
        PageRender r = await new PageRenderer(fixture.Browser).RenderAsync(fixture.Write("save.html", TwoColours), new Viewport(50, 20));
        string dir = Path.Combine(fixture.Directory, "out");

        BrowserRender saved = r.Save(dir, "render-source");

        Assert.Equal(Path.Combine(dir, "render-source.png"), saved.ScreenshotPath);
        Assert.Equal(Path.Combine(dir, "render-source.pxr"), saved.RenderPxrPath);
        Assert.Equal(r.Png, File.ReadAllBytes(saved.ScreenshotPath!));
        byte[] pxr = File.ReadAllBytes(saved.RenderPxrPath!);
        Assert.False(pxr.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()), "no BOM");
        Assert.Equal(r.PxrText, Encoding.UTF8.GetString(pxr));
        Assert.Equal(r.Render with { ScreenshotPath = saved.ScreenshotPath, RenderPxrPath = saved.RenderPxrPath }, saved);
    }

    [Fact]
    public async Task Invalid_requests_are_refused_before_rendering()
    {
        PageRenderer renderer = new(fixture.Browser);

        await Assert.ThrowsAsync<FileNotFoundException>(() => renderer.RenderAsync(Path.Combine(fixture.Directory, "missing.html"), new Viewport(10, 10)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => renderer.RenderAsync(fixture.Write("v.html", TwoColours), new Viewport(0, 10)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => renderer.RenderAsync(fixture.Write("v.html", TwoColours), new Viewport(10, 10), 0));
    }

    [Fact]
    public async Task A_renderer_given_a_browser_leaves_it_running()
    {
        PageRenderer borrowed = new(fixture.Browser);

        await borrowed.DisposeAsync();

        Assert.Equal(2, (await fixture.Browser.EvaluateAsync("1 + 1")).GetInt32());
    }

    [Fact]
    public async Task A_launched_renderer_owns_and_ends_its_browser()
    {
        PageRenderer owned = await PageRenderer.LaunchAsync();
        PageRender r = await owned.RenderAsync(fixture.Write("owned.html", TwoColours), new Viewport(20, 20));

        await owned.DisposeAsync();

        Assert.Equal((20, 20), (r.Matrix.Width, r.Matrix.Height));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => owned.RenderAsync(fixture.Write("after.html", TwoColours), new Viewport(20, 20)));
    }
}
