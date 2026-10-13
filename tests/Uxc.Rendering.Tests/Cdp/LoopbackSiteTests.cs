using System.Net;
using Uxc.Rendering.Cdp;

namespace Uxc.Rendering.Tests.Cdp;

/// <summary>
/// <see cref="LoopbackSite"/> (tasks.md T096): serves one folder read-only on 127.0.0.1, and nothing outside it.
/// </summary>
public sealed class LoopbackSiteTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-loopback-" + Guid.NewGuid().ToString("N"));
    private readonly string _outside;

    public LoopbackSiteTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "site", "styles"));
        File.WriteAllText(Path.Combine(_root, "site", "index.html"), "<!doctype html><title>t</title>");
        File.WriteAllText(Path.Combine(_root, "site", "styles", "a b.css"), "body{}");
        _outside = Path.Combine(_root, "secret.txt");
        File.WriteAllText(_outside, "not served");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Files_under_the_root_are_served_with_their_type()
    {
        await using LoopbackSite site = LoopbackSite.Start(Path.Combine(_root, "site"));
        using HttpClient http = new();

        Uri page = site.UrlOf(Path.Combine(_root, "site", "index.html"));
        HttpResponseMessage html = await http.GetAsync(page);
        HttpResponseMessage css = await http.GetAsync(site.UrlOf(Path.Combine(_root, "site", "styles", "a b.css")));

        Assert.Equal("127.0.0.1", page.Host);
        Assert.Equal(HttpStatusCode.OK, html.StatusCode);
        Assert.Equal("text/html", html.Content.Headers.ContentType?.MediaType);
        Assert.Equal("text/css", css.Content.Headers.ContentType?.MediaType);
        Assert.Equal("body{}", await css.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/../secret.txt")]
    [InlineData("/%2e%2e/secret.txt")]
    [InlineData("/styles/../../secret.txt")]
    [InlineData("/missing.html")]
    [InlineData("/")]
    public async Task Nothing_outside_the_root_or_missing_is_served(string path)
    {
        await using LoopbackSite site = LoopbackSite.Start(Path.Combine(_root, "site"));
        using System.Net.Sockets.TcpClient client = new();
        await client.ConnectAsync(IPAddress.Loopback, site.Port);
        using NetworkStreamReader io = new(client.GetStream());

        string status = await io.RequestAsync(path);

        Assert.StartsWith("HTTP/1.1 404", status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_reads_are_answered()
    {
        await using LoopbackSite site = LoopbackSite.Start(Path.Combine(_root, "site"));
        using HttpClient http = new();

        HttpResponseMessage post = await http.PostAsync(site.UrlOf(Path.Combine(_root, "site", "index.html")), new StringContent("x"));

        Assert.Equal(HttpStatusCode.MethodNotAllowed, post.StatusCode);
    }

    [Fact]
    public async Task A_file_outside_the_root_has_no_url()
    {
        await using LoopbackSite site = LoopbackSite.Start(Path.Combine(_root, "site"));

        Assert.Throws<ArgumentException>(() => site.UrlOf(_outside));
    }

    // Raw requests: HttpClient normalises "..", so traversal attempts are written by hand.
    private sealed class NetworkStreamReader(System.Net.Sockets.NetworkStream stream) : IDisposable
    {
        public async Task<string> RequestAsync(string path)
        {
            byte[] request = System.Text.Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(request);
            using StreamReader reader = new(stream);
            return await reader.ReadLineAsync() ?? string.Empty;
        }

        public void Dispose() => stream.Dispose();
    }
}
