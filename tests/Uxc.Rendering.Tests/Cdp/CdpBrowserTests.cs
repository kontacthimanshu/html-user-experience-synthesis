using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json;
using Uxc.Core.Errors;
using Uxc.Rendering.Cdp;

namespace Uxc.Rendering.Tests.Cdp;

/// <summary>One pinned browser shared by the tests in a class (launching per test would dominate the run time).</summary>
public sealed class BrowserFixture : IAsyncLifetime
{
    private CdpBrowser? _browser;

    public CdpBrowser Browser => _browser ?? throw new InvalidOperationException("The browser was not launched.");

    public string Directory { get; } = Path.Combine(Path.GetTempPath(), "uxc-cdp-tests-" + Guid.NewGuid().ToString("N"));

    public async Task InitializeAsync()
    {
        System.IO.Directory.CreateDirectory(Directory);

        // A missing browser fails loudly with the provisioning hint; it never passes silently (research R-010).
        _browser = await CdpBrowser.LaunchAsync();
    }

    public async Task DisposeAsync()
    {
        if (_browser is not null)
        {
            await _browser.DisposeAsync();
        }

        System.IO.Directory.Delete(Directory, recursive: true);
    }

    public string Write(string name, string content)
    {
        string path = Path.Combine(Directory, name);
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }
}

// CdpBrowser (tasks.md T050; research R-008), against the real pinned Chrome for Testing build.
public sealed class CdpBrowserTests(BrowserFixture fixture) : IClassFixture<BrowserFixture>
{
    private CdpBrowser Browser => fixture.Browser;

    private const string Block = """
        <!doctype html><html><head><style>
          html, body { margin: 0; background: #ffffff; }
          #block { width: 100px; height: 50px; background: #336699; }
        </style></head><body><div id="block"></div></body></html>
        """;

    // PNG width and height from the IHDR chunk.
    private static (int Width, int Height) PngSize(byte[] png)
    {
        Assert.True(png.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }), "not a PNG");
        return (BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)), BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)));
    }

    [Fact]
    public void The_pinned_build_is_located_from_the_submodule()
    {
        Assert.True(CdpBrowser.TryLocate(out string? path, out string diagnostic), diagnostic);
        Assert.True(File.Exists(path));
        Assert.Equal(path, Browser.ExecutablePath);
        Assert.False(string.IsNullOrWhiteSpace(CdpBrowser.PinnedVersion));
    }

    [Fact]
    public void The_rendering_flags_are_the_research_flags()
    {
        Assert.Equal(["--headless=new", "--disable-gpu", "--font-render-hinting=none", "--force-color-profile=srgb", "--hide-scrollbars"], CdpBrowser.RenderingFlags);
    }

    [Theory]
    [InlineData(1, 320, 200)]
    [InlineData(2, 640, 400)]
    public async Task The_viewport_and_device_scale_factor_decide_the_screenshot_size(int dsf, int width, int height)
    {
        string page = fixture.Write($"block-{dsf}.html", Block);

        await Browser.SetViewportAsync(320, 200, dsf);
        await Browser.NavigateAsync(page);
        byte[] png = await Browser.CaptureScreenshotAsync();

        Assert.Equal((width, height), PngSize(png));
        Assert.Equal(dsf, (await Browser.EvaluateAsync("window.devicePixelRatio")).GetDouble());
    }

    [Fact]
    public async Task Navigation_waits_for_load_and_fonts_and_resolves_relative_assets()
    {
        fixture.Write("assets/site.css", "body { background-color: rgb(1, 2, 3); }");
        string page = fixture.Write("with-assets.html", """
            <!doctype html><html><head><link rel="stylesheet" href="assets/site.css"></head>
            <body><p id="p">x</p><script>window.addEventListener('load', () => document.body.dataset.loaded = 'yes');</script></body></html>
            """);

        await Browser.SetViewportAsync(200, 100);
        await Browser.NavigateAsync(page);

        Assert.Equal("complete", (await Browser.EvaluateAsync("document.readyState")).GetString());
        Assert.Equal("loaded", (await Browser.EvaluateAsync("document.fonts.status")).GetString());
        Assert.Equal("yes", (await Browser.EvaluateAsync("document.body.dataset.loaded")).GetString());
        Assert.Equal("rgb(1, 2, 3)", (await Browser.EvaluateAsync("getComputedStyle(document.body).backgroundColor")).GetString());
        Assert.StartsWith("http://127.0.0.1:", (await Browser.EvaluateAsync("location.href")).GetString(), StringComparison.Ordinal);   // served, T096
    }

    [Fact]
    public async Task A_stylesheet_with_subresource_integrity_loads()
    {
        // T096: generated pages link vendored Bootstrap with a SHA-384 integrity attribute. Opened as file://, Chrome refused
        // it and every render had no Bootstrap; served over loopback, the page and the stylesheet are same-origin.
        const string Css = "body { background-color: rgb(4, 5, 6); }";
        string hash = Convert.ToBase64String(System.Security.Cryptography.SHA384.HashData(System.Text.Encoding.UTF8.GetBytes(Css)));
        fixture.Write("sri/site.css", Css);
        string page = fixture.Write("sri/page.html", $$"""
            <!doctype html><html><head><link rel="stylesheet" href="site.css" integrity="sha384-{{hash}}"></head><body>x</body></html>
            """);

        await Browser.NavigateAsync(page);

        Assert.Equal("rgb(4, 5, 6)", (await Browser.EvaluateAsync("getComputedStyle(document.body).backgroundColor")).GetString());
    }

    [Fact]
    public async Task Evaluate_returns_json_values_and_awaits_promises()
    {
        await Browser.NavigateAsync(fixture.Write("empty.html", "<!doctype html><title>e</title>"));

        Assert.Equal(42, (await Browser.EvaluateAsync("6 * 7")).GetInt32());
        JsonElement obj = await Browser.EvaluateAsync("({ a: [1, 'two'], b: { c: true } })");
        Assert.Equal("two", obj.GetProperty("a")[1].GetString());
        Assert.True(obj.GetProperty("b").GetProperty("c").GetBoolean());
        Assert.Equal("later", (await Browser.EvaluateAsync("new Promise(r => setTimeout(() => r('later'), 20))")).GetString());
        Assert.Equal(JsonValueKind.Null, (await Browser.EvaluateAsync("undefined")).ValueKind);
    }

    [Fact]
    public async Task A_throwing_script_is_a_command_failure_and_the_browser_stays_usable()
    {
        await Browser.NavigateAsync(fixture.Write("throws.html", "<!doctype html><title>t</title>"));

        CdpCommandException e = await Assert.ThrowsAsync<CdpCommandException>(() => Browser.EvaluateAsync("(() => { throw new Error('boom'); })()"));

        Assert.Equal(ExitCode.InternalError, e.ExitCode);
        Assert.Contains("boom", e.Message, StringComparison.Ordinal);
        Assert.Equal(1, (await Browser.EvaluateAsync("1")).GetInt32());
        await Assert.ThrowsAsync<CdpCommandException>(() => Browser.EvaluateAsync("Promise.reject(new Error('rejected'))"));
    }

    [Fact]
    public async Task Key_events_type_text_and_move_focus()
    {
        string page = fixture.Write("keys.html", """
            <!doctype html><html><body>
              <input id="first" autofocus><input id="second">
              <script>document.getElementById('first').focus();</script>
            </body></html>
            """);
        await Browser.SetViewportAsync(300, 100);
        await Browser.NavigateAsync(page);

        await Browser.PressKeyAsync("a", "KeyA", 65, "a");
        await Browser.PressKeyAsync("b", "KeyB", 66, "b");
        await Browser.PressKeyAsync("Tab", "Tab", 9);

        Assert.Equal("ab", (await Browser.EvaluateAsync("document.getElementById('first').value")).GetString());
        Assert.Equal("second", (await Browser.EvaluateAsync("document.activeElement.id")).GetString());
    }

    [Fact]
    public async Task Navigating_to_a_missing_file_is_refused_before_the_browser_is_asked()
    {
        await Assert.ThrowsAsync<FileNotFoundException>(() => Browser.NavigateAsync(Path.Combine(fixture.Directory, "nope.html")));
        Assert.Equal(3, (await Browser.EvaluateAsync("1 + 2")).GetInt32());
    }

    [Fact]
    public async Task Two_screenshots_of_the_same_page_are_byte_identical()
    {
        string page = fixture.Write("same.html", Block);

        await Browser.SetViewportAsync(200, 120);
        await Browser.NavigateAsync(page);
        byte[] first = await Browser.CaptureScreenshotAsync();
        await Browser.NavigateAsync(page);
        byte[] second = await Browser.CaptureScreenshotAsync();

        Assert.Equal(first, second);
    }
}

// Launch and disposal, each with its own browser.
public sealed class CdpBrowserLifetimeTests
{
    [Fact]
    public async Task A_missing_executable_is_an_environment_refusal_with_the_fetch_hint()
    {
        BrowserUnavailableException e = await Assert.ThrowsAsync<BrowserUnavailableException>(
            () => CdpBrowser.LaunchAsync(Path.Combine(Path.GetTempPath(), "no-such-chrome", "chrome.exe")));

        Assert.Equal(ExitCode.EnvironmentUnavailable, e.ExitCode);
        Assert.Contains("fetch-chrome.ps1", e.Message, StringComparison.Ordinal);
        Assert.Contains(CdpBrowser.PinnedVersion, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Disposal_ends_the_browser_it_started()
    {
        CdpBrowser browser = await CdpBrowser.LaunchAsync();
        int pid = browser.ProcessId;

        await browser.DisposeAsync();
        await browser.DisposeAsync();   // idempotent

        Assert.True(Exited(pid), $"browser process {pid} is still running");
        await Assert.ThrowsAsync<ObjectDisposedException>(() => browser.EvaluateAsync("1"));
    }

    private static bool Exited(int pid)
    {
        try
        {
            using Process p = Process.GetProcessById(pid);
            return p.HasExited;
        }
        catch (ArgumentException)
        {
            return true;   // no such process any more
        }
    }
}
