using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Uxc.Rendering.Cdp;

/// <summary>
/// A read-only HTTP server on the loopback interface that serves one folder to the pinned browser (tasks.md T096).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why.</b> Generated pages link their vendored Bootstrap with a SHA-384 <c>integrity</c> attribute
/// (contracts/generated-output.md §1). Chrome checks subresource integrity only on CORS-capable fetches, which
/// <c>file://</c> pages never make, so a page opened as a file renders without Bootstrap at all. Served from one
/// <c>http://127.0.0.1</c> origin, the page and its vendored files are same-origin and the integrity check passes.
/// </para>
/// <para>
/// <b>Scope.</b> It listens on <c>127.0.0.1</c> only, on a port the system picks, answers <c>GET</c> (and <c>HEAD</c>)
/// for files under <see cref="Root"/> and nothing else: no directory listings, no paths outside the root, no writes.
/// Every response closes its connection. It lives as long as the browser that uses it.
/// </para>
/// </remarks>
public sealed class LoopbackSite : IAsyncDisposable
{
    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".htm"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".json"] = "application/json",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".svg"] = "image/svg+xml",
        [".ico"] = "image/x-icon",
        [".woff"] = "font/woff",
        [".woff2"] = "font/woff2",
        [".ttf"] = "font/ttf",
        [".otf"] = "font/otf",
    };

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task _accepting;
    private string _root;

    private LoopbackSite(string root)
    {
        _root = root;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _accepting = Task.Run(AcceptLoopAsync);
    }

    /// <summary>The port the server listens on.</summary>
    public int Port { get; }

    /// <summary>The folder served, a full path.</summary>
    public string Root => Volatile.Read(ref _root);

    /// <summary>Starts serving <paramref name="root"/>.</summary>
    public static LoopbackSite Start(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        return new LoopbackSite(Path.GetFullPath(root));
    }

    /// <summary>Serves <paramref name="root"/> from now on (the next page may live in another folder).</summary>
    public void Serve(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Volatile.Write(ref _root, Path.GetFullPath(root));
    }

    /// <summary>The URL of <paramref name="file"/>, which must lie under <see cref="Root"/>.</summary>
    /// <exception cref="ArgumentException">The file is outside the served folder.</exception>
    public Uri UrlOf(string file)
    {
        string full = Path.GetFullPath(file);
        string relative = Path.GetRelativePath(Root, full);
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
        {
            throw new ArgumentException($"'{full}' is outside the served folder '{Root}'.", nameof(file));
        }

        string path = string.Join('/', relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Select(Uri.EscapeDataString));
        return new Uri($"http://127.0.0.1:{Port}/{path}");
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _shutdown.CancelAsync().ConfigureAwait(false);
        _listener.Stop();
        try
        {
            await _accepting.ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // Stopping the listener ends the accept loop.
        }

        _shutdown.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_shutdown.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_shutdown.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }

            _ = Task.Run(() => HandleAsync(client));
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                NetworkStream stream = client.GetStream();
                string? requestLine = await ReadRequestLineAsync(stream).ConfigureAwait(false);
                string[] parts = requestLine?.Split(' ') ?? [];
                if (parts.Length < 2 || parts[0] is not ("GET" or "HEAD"))
                {
                    await RespondAsync(stream, 405, "Method Not Allowed", "text/plain", [], head: false).ConfigureAwait(false);
                    return;
                }

                string? file = Resolve(parts[1]);
                if (file is null || !File.Exists(file))
                {
                    await RespondAsync(stream, 404, "Not Found", "text/plain", [], head: parts[0] == "HEAD").ConfigureAwait(false);
                    return;
                }

                string type = ContentTypes.GetValueOrDefault(Path.GetExtension(file), "application/octet-stream");
                byte[] body = await File.ReadAllBytesAsync(file, _shutdown.Token).ConfigureAwait(false);
                await RespondAsync(stream, 200, "OK", type, body, head: parts[0] == "HEAD").ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // The browser went away mid-request; nothing to answer.
            }
        }
    }

    // The request target mapped onto the served folder; null when it escapes it or is malformed.
    private string? Resolve(string target)
    {
        string path = target.Split('?', '#')[0];
        if (!path.StartsWith('/'))
        {
            return null;
        }

        string root = Root;
        string relative = Uri.UnescapeDataString(path.TrimStart('/'));
        if (relative.Length == 0 || relative.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        string full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        string prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ? full : null;
    }

    // Reads the request head up to its blank line and returns the request line.
    private async Task<string?> ReadRequestLineAsync(NetworkStream stream)
    {
        byte[] buffer = new byte[8192];
        int length = 0;
        while (length < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(length), _shutdown.Token).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            length += read;
            if (Encoding.ASCII.GetString(buffer, 0, length).Contains("\r\n\r\n", StringComparison.Ordinal))
            {
                break;
            }
        }

        string head = Encoding.ASCII.GetString(buffer, 0, length);
        int end = head.IndexOf("\r\n", StringComparison.Ordinal);
        return end > 0 ? head[..end] : null;
    }

    private async Task RespondAsync(NetworkStream stream, int status, string reason, string type, byte[] body, bool head)
    {
        string headers = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(headers), _shutdown.Token).ConfigureAwait(false);
        if (!head)
        {
            await stream.WriteAsync(body, _shutdown.Token).ConfigureAwait(false);
        }

        await stream.FlushAsync(_shutdown.Token).ConfigureAwait(false);
    }
}
