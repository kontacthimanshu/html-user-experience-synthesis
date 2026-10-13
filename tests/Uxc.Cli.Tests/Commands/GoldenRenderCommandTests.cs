using System.Text.Json;
using Cssimg.Core.Pixels;
using Cssimg.Decoding;
using Uxc.Cli.Commands;
using Uxc.Core.Errors;
using Uxc.Rendering;

namespace Uxc.Cli.Tests.Commands;

// uxc golden render (tasks.md T054; contracts/cli.md §7), against the real pinned browser.
public sealed class GoldenRenderCommandTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "uxc-golden-render-" + Guid.NewGuid().ToString("N"));

    private int _launches;

    public GoldenRenderCommandTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private const string Fixture = """
        <!doctype html><html><head><meta charset="utf-8">
        <meta name="uxc-viewport" content="240x120">
        <style>html, body { margin: 0; background: #ffffff; } #b { position: absolute; left: 10px; top: 20px; width: 100px; height: 50px; background: #336699; }</style>
        </head><body><div id="b"></div></body></html>
        """;

    private string Write(string name, string content)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private async Task<(int Exit, string Out, string Err)> Run(params string[] args)
    {
        Dictionary<string, ICommandHandler> handlers = new(CliApp.DefaultHandlers, StringComparer.Ordinal)
        {
            ["golden render"] = new GoldenRenderCommand(ct => { _launches++; return PageRenderer.LaunchAsync(ct); }),
        };
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(handlers).RunAsync(args, stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    // ---- The viewport meta ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("""<meta name="uxc-viewport" content="1280x800">""", 1280, 800)]
    [InlineData("""<meta content="390x844" name="uxc-viewport">""", 390, 844)]
    [InlineData("""<META NAME='uxc-viewport' CONTENT=' 1024 X 768 '/>""", 1024, 768)]
    [InlineData("""<meta name="viewport" content="width=device-width"><meta name="uxc-viewport" content="10x20">""", 10, 20)]
    public void The_viewport_comes_from_the_uxc_viewport_meta(string head, int width, int height)
    {
        Assert.Equal(new Viewport(width, height), GoldenRenderCommand.ReadViewport("f.html", $"<html><head>{head}</head></html>"));
    }

    [Theory]
    [InlineData("<html><head></head></html>", "no uxc-viewport meta")]
    [InlineData("""<meta name="uxc-viewport" content="1280x800"><meta name="uxc-viewport" content="10x10">""", "2 uxc-viewport metas")]
    [InlineData("""<meta name="uxc-viewport" content="1280">""", "content \"1280\"")]
    [InlineData("""<meta name="uxc-viewport" content="0x800">""", "content \"0x800\"")]
    [InlineData("""<meta name="uxc-viewport" content="9000x10">""", "content \"9000x10\"")]
    [InlineData("""<meta name="uxc-viewport" content="12.5x10">""", "content \"12.5x10\"")]
    [InlineData("""<meta name="uxc-viewport">""", "without content")]
    public void A_missing_or_malformed_viewport_meta_is_an_invalid_request(string html, string found)
    {
        UxcRefusal e = Assert.ThrowsAny<UxcRefusal>(() => GoldenRenderCommand.ReadViewport("f.html", html));

        Assert.Equal(ExitCode.InvalidRequest, e.ExitCode);
        Assert.Contains(found, e.Found, StringComparison.Ordinal);
        Assert.Contains("uxc-viewport", e.Instead + e.Required, StringComparison.Ordinal);
    }

    // ---- Refusals before any browser is launched --------------------------------------------------------------

    [Fact]
    public async Task A_missing_fixture_is_refused_input()
    {
        var r = await Run("golden", "render", Path.Combine(_dir, "nope.html"), "--out", Path.Combine(_dir, "m.png"));

        Assert.Equal(2, r.Exit);
        Assert.Contains("no fixture at", r.Err, StringComparison.Ordinal);
        Assert.Equal(0, _launches);
    }

    [Theory]
    [InlineData("m.jpg", null)]
    [InlineData("m.png", "0")]
    [InlineData("m.png", "abc")]
    public async Task A_bad_output_or_scale_is_an_invalid_request(string output, string? scale)
    {
        string fixture = Write("f.html", Fixture);
        string[] args = scale is null
            ? ["golden", "render", fixture, "--out", Path.Combine(_dir, output)]
            : ["golden", "render", fixture, "--out", Path.Combine(_dir, output), "--scale", scale];

        var r = await Run(args);

        Assert.Equal(4, r.Exit);
        Assert.Equal(0, _launches);
        Assert.False(File.Exists(Path.Combine(_dir, output)));
    }

    [Fact]
    public async Task A_fixture_without_a_viewport_meta_launches_no_browser()
    {
        var r = await Run("golden", "render", Write("bare.html", "<!doctype html><title>x</title>"), "--out", Path.Combine(_dir, "m.png"));

        Assert.Equal(4, r.Exit);
        Assert.Contains("uxc-viewport", r.Err, StringComparison.Ordinal);
        Assert.Equal(0, _launches);
    }

    // ---- Rendering -------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task It_writes_the_screenshot_at_the_fixture_viewport_and_scale(int scale)
    {
        string fixture = Write("fixture.html", Fixture), output = Path.Combine(_dir, "nested", "mockup.png");

        var r = await Run("golden", "render", fixture, "--out", output, "--scale", scale.ToString(System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(0, r.Exit);
        Assert.Equal(1, _launches);
        PixelMatrix png = new ImageSharpDecoder().Decode(output);
        Assert.Equal((240 * scale, 120 * scale), (png.Width, png.Height));
        Assert.Equal(new Rgba(0x33, 0x66, 0x99, 255), png[(10 * scale) + 1, (20 * scale) + 1]);
        Assert.Equal(new Rgba(255, 255, 255, 255), png[(200 * scale) - 1, (100 * scale) - 1]);
        Assert.Contains($"{240 * scale}×{120 * scale} px", r.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Re_rendering_is_byte_identical_and_warns_that_it_replaced_the_file()
    {
        string fixture = Write("fixture.html", Fixture), output = Path.Combine(_dir, "mockup.png");

        var first = await Run("golden", "render", fixture, "--out", output);
        byte[] bytes = File.ReadAllBytes(output);
        var second = await Run("golden", "render", fixture, "--out", output, "--json");

        Assert.Equal((0, 0), (first.Exit, second.Exit));
        Assert.Equal(bytes, File.ReadAllBytes(output));
        Assert.DoesNotContain("warning", first.Err, StringComparison.Ordinal);
        Assert.Contains("uxc: warning: replaced the existing mockup.png", second.Err, StringComparison.Ordinal);

        using JsonDocument doc = JsonDocument.Parse(second.Out);
        JsonElement data = doc.RootElement.GetProperty("data");
        Assert.True(data.GetProperty("replaced").GetBoolean());
        Assert.Equal((240, 120, 240, 120), (data.GetProperty("viewport").GetProperty("width").GetInt32(), data.GetProperty("viewport").GetProperty("height").GetInt32(),
            data.GetProperty("pixelWidth").GetInt32(), data.GetProperty("pixelHeight").GetInt32()));
        Assert.Equal(Uxc.Rendering.Cdp.CdpBrowser.PinnedVersion, data.GetProperty("chromeVersion").GetString());
        Assert.Equal(Uxc.Core.Run.Digest.Of(bytes), data.GetProperty("sha256").GetString());
    }
}
