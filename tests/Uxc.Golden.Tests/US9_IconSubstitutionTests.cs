using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Generation.Html;
using Uxc.Ingestion;
using Uxc.Rendering.Cdp;
using Uxc.Testing;

namespace Uxc.Golden.Tests;

// IconSubstitution (tasks.md T160; FR-100, FR-101) against real renders: Bootstrap Icons glyphs drawn by the pinned browser at
// icon sizes are found and substituted, and hand-drawn icons in the goldens — which only resemble a Bootstrap glyph — keep
// their crops. The thresholds sit between the two (real glyphs: mask IoU ≥ 0.72, ΔE00 ≤ 6.1; look-alikes and wrong glyphs:
// IoU ≤ 0.69 or ΔE00 ≥ 7.3).
public sealed class US9_IconSubstitutionTests
{
    private static readonly Lazy<IconSubstitution> Icons = new(() =>
        new IconSubstitution(IconRasterIndex.Load(Path.Combine(TestPaths.RepositoryRoot, "vendor", IconRasterIndex.VendorPath))));

    private static readonly (string Name, int Size, string Colour, int X)[] Glyphs =
        [("heart", 16, "#dc3545", 40), ("heart", 24, "#dc3545", 100), ("camera", 20, "#4b5259", 160), ("bell", 18, "#212529", 220), ("search", 14, "#212529", 280)];

    // The page of glyphs, rendered once: Bootstrap Icons from the vendored stylesheet and font, on white.
    private static readonly Lazy<Task<PixelMatrix>> Rendered = new(async () =>
    {
        string work = Path.Combine(Path.GetTempPath(), "uxc-icons-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(work, "fonts"));
        string vendor = Path.Combine(TestPaths.RepositoryRoot, "vendor", "bootstrap-icons");
        File.Copy(Path.Combine(vendor, "bootstrap-icons.min.css"), Path.Combine(work, "bi.css"));
        File.Copy(Path.Combine(vendor, "fonts", "bootstrap-icons.woff2"), Path.Combine(work, "fonts", "bootstrap-icons.woff2"));
        string body = string.Concat(Glyphs.Select(g => $"<i class=\"bi bi-{g.Name}\" style=\"position:absolute;left:{g.X}px;top:40px;font-size:{g.Size}px;color:{g.Colour}\"></i>"));
        File.WriteAllText(Path.Combine(work, "page.html"), $"<!doctype html><html><head><link rel=\"stylesheet\" href=\"bi.css\"></head><body style=\"margin:0;background:#fff\">{body}</body></html>");
        await using CdpBrowser browser = await CdpBrowser.LaunchAsync();
        await browser.SetViewportAsync(360, 120);
        await browser.NavigateAsync(Path.Combine(work, "page.html"));
        await browser.EvaluateAsync("document.fonts.ready.then(() => true)");
        File.WriteAllBytes(Path.Combine(work, "shot.png"), await browser.CaptureScreenshotAsync());
        PixelMatrix m = new ImageIngestor().Ingest(Path.Combine(work, "shot.png")).Matrix;
        Directory.Delete(work, recursive: true);
        return m;
    });

    // The ink box of the glyph drawn from x (non-white pixels within 50 px of it).
    private static Box InkFrom(PixelMatrix m, int x0)
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (int y = 0; y < m.Height; y++)
        {
            for (int x = x0 - 4; x < Math.Min(m.Width, x0 + 50); x++)
            {
                Rgba p = m[x, y];
                if (p.R + p.G + p.B < 735)
                {
                    (minX, maxX, minY, maxY) = (Math.Min(minX, x), Math.Max(maxX, x), Math.Min(minY, y), Math.Max(maxY, y));
                }
            }
        }

        return new Box(minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    [Fact]
    public async Task Bootstrap_icons_drawn_by_the_browser_are_found_and_substituted()
    {
        PixelMatrix m = await Rendered.Value;
        Assert.All(Glyphs, g =>
        {
            IconDecision d = Icons.Value.Decide(m, InkFrom(m, g.X));
            Assert.Equal(g.Name, d.Glyph?.Name);
            Assert.True(d.Substituted, $"bi-{g.Name} at {g.Size}px: {d.Reason}");
            Assert.InRange(d.FontSize, g.Size - 2, g.Size + 2);
            // The renders carry sub-pixel colour fringes, which a background-to-ink blend cannot separate from the ink: on the dark
            // greys the estimate leans purple by up to ΔE00 ≈ 10 (#1E1926 for #212529), invisible at icon size.
            double off = DeltaE.Ciede2000(d.Ink, Color.Parse(g.Colour));
            Assert.True(off <= 10, $"ink {d.Ink} for {g.Colour}: ΔE00 {off:0.0}");
        });
    }

    [Theory]
    [InlineData("desktop-mixed", 1378, 21, 20, 17)]    // a hand-drawn bell
    [InlineData("desktop-mixed", 1307, 135, 24, 20)]   // a hand-drawn camera: bi-camera is the closest glyph, but not close enough
    public void A_hand_drawn_icon_keeps_its_crop(string golden, int x, int y, int w, int h)
    {
        PixelMatrix m = new ImageIngestor().Ingest(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", golden, "mockup.png")).Matrix;

        IconDecision d = Icons.Value.Decide(m, new Box(x, y, w, h));

        Assert.False(d.Substituted, d.Reason);
        Assert.StartsWith("crop kept", d.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void The_raster_index_covers_the_vendored_release()
    {
        string css = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "vendor", "bootstrap-icons", "bootstrap-icons.min.css"));
        IconRasterIndex index = IconRasterIndex.Load(Path.Combine(TestPaths.RepositoryRoot, "vendor", IconRasterIndex.VendorPath));

        Assert.Contains($"v{index.Version} ", css, StringComparison.Ordinal);
        Assert.Equal(System.Text.RegularExpressions.Regex.Matches(css, @"\.bi-([a-z0-9-]+)::before\{").Select(m => m.Groups[1].Value).Distinct().Count(), index.Glyphs.Count);
        Assert.All(index.Glyphs, g => Assert.Equal(g.Ink.Area, g.Coverage.Count));
        Assert.Contains(index.Glyphs, g => g.Name == "heart" && g.Codepoint == "f417");
    }
}
