using Cssimg.Core.Pixels;
using Uxc.Rendering.Tests.Cdp;

namespace Uxc.Rendering.Tests;

// Integration test for PageRenderer (tasks.md T052): the committed fixture Fixtures/block-336699.html draws one
// 100×50 CSS px #336699 block at (20, 10) on white. At DSF 1 and DSF 2 the render has exact pixel dimensions and
// exact colours, and rendering twice, even in two separately launched browsers, gives identical bytes.
public sealed class PageRendererTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    private static readonly string Fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "block-336699.html");

    private static readonly Viewport Viewport = new(160, 80);

    private static readonly Rgba Blue = new(0x33, 0x66, 0x99, 255);

    private static readonly Rgba White = new(255, 255, 255, 255);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task The_block_has_exact_device_pixel_dimensions_and_colour(int dsf)
    {
        PageRender r = await new PageRenderer(fixture.Browser).RenderAsync(Fixture, Viewport, dsf);
        PixelMatrix m = r.Matrix;

        Assert.Equal((160 * dsf, 80 * dsf), (m.Width, m.Height));

        // Every pixel is either exactly the block colour or exactly white: no anti-aliased edge on whole-pixel geometry.
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1, blue = 0;
        for (int y = 0; y < m.Height; y++)
        {
            for (int x = 0; x < m.Width; x++)
            {
                Rgba p = m[x, y];
                if (p == Blue)
                {
                    blue++;
                    (minX, minY, maxX, maxY) = (Math.Min(minX, x), Math.Min(minY, y), Math.Max(maxX, x), Math.Max(maxY, y));
                }
                else
                {
                    Assert.True(p == White, $"pixel ({x}, {y}) is {p}, neither #336699 nor white");
                }
            }
        }

        Assert.Equal((20 * dsf, 10 * dsf, (120 * dsf) - 1, (60 * dsf) - 1), (minX, minY, maxX, maxY));
        Assert.Equal(100 * 50 * dsf * dsf, blue);   // a solid rectangle: 100×50 CSS px = (100·dsf)×(50·dsf) device px
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Rendering_twice_gives_byte_identical_png_and_pxr(int dsf)
    {
        PageRenderer renderer = new(fixture.Browser);

        PageRender first = await renderer.RenderAsync(Fixture, Viewport, dsf);
        PageRender second = await renderer.RenderAsync(Fixture, Viewport, dsf);

        Assert.Equal(first.Png, second.Png);
        Assert.Equal(first.PxrText, second.PxrText);
        Assert.Equal(first.Render, second.Render);
    }

    [Fact]
    public async Task Two_separately_launched_browsers_render_identical_bytes()
    {
        PageRender a, b;
        await using (PageRenderer one = await PageRenderer.LaunchAsync())
        {
            a = await one.RenderAsync(Fixture, Viewport, 2);
        }

        await using (PageRenderer two = await PageRenderer.LaunchAsync())
        {
            b = await two.RenderAsync(Fixture, Viewport, 2);
        }

        Assert.Equal(a.Png, b.Png);
        Assert.Equal(a.PxrText, b.PxrText);
    }

    [Fact]
    public void The_fixture_is_the_committed_file()
    {
        string committed = Path.Combine(Uxc.Testing.TestPaths.RepositoryRoot, "tests", "Uxc.Rendering.Tests", "Fixtures", "block-336699.html");

        Assert.Equal(File.ReadAllBytes(committed), File.ReadAllBytes(Fixture));
        Assert.Contains("#336699", File.ReadAllText(Fixture), StringComparison.Ordinal);
    }
}
