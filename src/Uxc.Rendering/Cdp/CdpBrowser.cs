using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cssimg.Verification.Browser;
using Uxc.Core.Errors;

namespace Uxc.Rendering.Cdp;

/// <summary>The pinned browser is missing, would not start, or stopped answering (exit 5).</summary>
public sealed class BrowserUnavailableException : UxcRefusal
{
    /// <summary>Creates the refusal.</summary>
    public BrowserUnavailableException(string found, string instead, Exception? inner = null)
        : base(ExitCode.EnvironmentUnavailable, found, $"the pinned Chrome for Testing build {PinnedChrome.PinnedVersion}, launched and driven over the DevTools Protocol", instead, context: null, inner)
    {
    }
}

/// <summary>The browser answered a DevTools command with an error, or a page script threw (exit 6: a defect, not the environment).</summary>
public sealed class CdpCommandException : UxcException
{
    /// <summary>Creates the exception.</summary>
    public CdpCommandException(string method, string detail)
        : base($"DevTools command {method} failed: {detail}")
    {
        Method = method;
    }

    /// <summary>The DevTools method that failed.</summary>
    public string Method { get; }

    /// <inheritdoc />
    public override ExitCode ExitCode => ExitCode.InternalError;
}

/// <summary>A key event for <see cref="CdpBrowser.DispatchKeyEventAsync"/> (DevTools <c>Input.dispatchKeyEvent</c>).</summary>
/// <param name="Type"><c>keyDown</c>, <c>keyUp</c>, <c>rawKeyDown</c> or <c>char</c>.</param>
/// <param name="Key">The DOM key value, for example <c>Tab</c> or <c>a</c>.</param>
/// <param name="Code">The DOM code value, for example <c>Tab</c> or <c>KeyA</c>.</param>
/// <param name="WindowsVirtualKeyCode">The virtual key code (9 for Tab, 13 for Enter).</param>
/// <param name="Text">The text the key produces, if any.</param>
/// <param name="Modifiers">Alt = 1, Ctrl = 2, Meta = 4, Shift = 8.</param>
public sealed record KeyEvent(string Type, string Key, string Code, int WindowsVirtualKeyCode, string? Text = null, int Modifiers = 0);

/// <summary>
/// The owned DevTools-Protocol client over the pinned Chrome for Testing build (research R-008; tasks.md T050). It
/// launches one headless browser with a throwaway profile, attaches to one page, and offers exactly what rendering and
/// the browser checks need: viewport emulation, navigation to a local page (served over loopback) that waits for the load event and
/// <c>document.fonts.ready</c>, PNG screenshots, JSON-valued script evaluation and key events.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why owned.</b> cssimg's <c>CdpClient</c> is internal and only sets document content; generated output links
/// vendored assets relatively, so it must be navigated to by URL: its folder is served on <c>http://127.0.0.1</c> so that
/// the vendored files are same-origin and pass their integrity checks (T096). One browser pin serves both projects (FR-185).
/// </para>
/// <para>
/// <b>Rendering flags</b> (<see cref="RenderingFlags"/>) decide how pixels are drawn and are recorded with the run;
/// <b>connection flags</b> only make the browser drivable and quiet, and change no pixel.
/// </para>
/// <para>
/// <b>Messages.</b> A background loop reads every message: replies complete the pending command with their id, and
/// events complete any waiter registered for them. Commands are serialised, so a reply is never attributed to the wrong
/// request. Every command times out after <see cref="CommandTimeout"/>.
/// </para>
/// </remarks>
public sealed class CdpBrowser : IAsyncDisposable
{
    /// <summary>The flags that decide rasterization (research R-008).</summary>
    public static IReadOnlyList<string> RenderingFlags { get; } =
    [
        "--headless=new",
        "--disable-gpu",
        "--font-render-hinting=none",
        "--force-color-profile=srgb",
        "--hide-scrollbars",
    ];

    // Make the browser drivable and quiet; none changes a pixel.
    private static readonly string[] ConnectionFlags =
    [
        "--remote-debugging-port=0",
        "--no-first-run",
        "--no-default-browser-check",
        "--disable-extensions",
        "--disable-background-networking",
        "--disable-component-update",
        "--disable-sync",
        "--metrics-recording-only",
        "--mute-audio",
    ];

    /// <summary>How long one command, navigation or launch may take.</summary>
    public static TimeSpan CommandTimeout { get; } = TimeSpan.FromSeconds(30);

    private const string FetchHint = "provision it with external/cssimg/tools/fetch-chrome.ps1, or set CSSIMG_CHROME to the executable";

    private static int _profileOrdinal;

    private readonly Process _process;
    private readonly string _profile;
    private readonly ClientWebSocket _socket;
    private readonly SemaphoreSlim _commands = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _replies = new();
    private readonly ConcurrentDictionary<int, (string Method, TaskCompletionSource<JsonElement> Waiter)> _eventWaiters = new();
    private readonly CancellationTokenSource _shutdown = new();
    private Task _reader = Task.CompletedTask;
    private string? _sessionId;
    private int _nextId;
    private int _nextWaiter;
    private bool _disposed;
    private LoopbackSite? _site;

    private CdpBrowser(Process process, string profile, ClientWebSocket socket, string executablePath)
    {
        _process = process;
        _profile = profile;
        _socket = socket;
        ExecutablePath = executablePath;
    }

    /// <summary>The browser executable in use.</summary>
    public string ExecutablePath { get; }

    /// <summary>The pinned Chrome version.</summary>
    public static string PinnedVersion => PinnedChrome.PinnedVersion;

    /// <summary>The browser process id (for tests that check disposal ended it).</summary>
    public int ProcessId => _process.Id;

    /// <summary>
    /// Locates the pinned build: <see cref="PinnedChrome.TryLocate"/> first (which honours <c>CSSIMG_CHROME</c>), then the
    /// copy the cssimg submodule provisions under <c>external/cssimg/tools/chrome</c>, searched upwards from the
    /// application directory. Both are the same pin.
    /// </summary>
    public static bool TryLocate([NotNullWhen(true)] out string? executablePath, out string diagnostic)
    {
        if (PinnedChrome.TryLocate(out executablePath, out diagnostic))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PinnedChrome.PathVariable)))
        {
            return false;   // an explicit setting is never silently replaced by a search
        }

        string relative = Path.Combine("external", "cssimg", "tools", "chrome", PinnedChrome.RelativeExecutablePath);
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
            {
                executablePath = candidate;
                diagnostic = string.Empty;
                return true;
            }
        }

        diagnostic += $" Also looked for '{relative}' from '{AppContext.BaseDirectory}' upwards.";
        return false;
    }

    /// <summary>Locates the pinned browser, launches it headless and attaches to a fresh page.</summary>
    /// <exception cref="BrowserUnavailableException">The browser is missing (exit 5 with the fetch hint), would not start, or could not be driven.</exception>
    public static async Task<CdpBrowser> LaunchAsync(CancellationToken cancellation = default)
    {
        if (!TryLocate(out string? executable, out string diagnostic))
        {
            throw new BrowserUnavailableException(diagnostic, FetchHint);
        }

        return await LaunchAsync(executable, cancellation).ConfigureAwait(false);
    }

    /// <summary>Launches <paramref name="executablePath"/> headless and attaches to a fresh page.</summary>
    /// <exception cref="BrowserUnavailableException">The browser would not start or could not be driven.</exception>
    public static async Task<CdpBrowser> LaunchAsync(string executablePath, CancellationToken cancellation = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        if (!File.Exists(executablePath))
        {
            throw new BrowserUnavailableException($"no browser at '{executablePath}'", FetchHint);
        }

        string profile = Path.Combine(Path.GetTempPath(), string.Create(CultureInfo.InvariantCulture,
            $"uxc-cdp-{Environment.ProcessId}-{Interlocked.Increment(ref _profileOrdinal)}"));
        Directory.CreateDirectory(profile);
        Process process = Start(executablePath, profile);
        ClientWebSocket socket = new();
        CdpBrowser? browser = null;
        try
        {
            Uri endpoint = await EndpointAsync(process, profile, cancellation).ConfigureAwait(false);
            socket.Options.SetBuffer(receiveBufferSize: 1 << 20, sendBufferSize: 1 << 16);
            await socket.ConnectAsync(endpoint, cancellation).ConfigureAwait(false);
            browser = new CdpBrowser(process, profile, socket, executablePath);
            browser._reader = Task.Run(browser.ReadLoopAsync, CancellationToken.None);
            await browser.AttachAsync(cancellation).ConfigureAwait(false);
            return browser;
        }
        catch (Exception e) when (e is not BrowserUnavailableException and not OperationCanceledException)
        {
            await DisposeQuietly(browser, process, profile, socket).ConfigureAwait(false);
            throw new BrowserUnavailableException($"'{executablePath}' started but could not be driven over the DevTools Protocol ({e.Message})", FetchHint, e);
        }
        catch
        {
            await DisposeQuietly(browser, process, profile, socket).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Emulates a <paramref name="width"/>×<paramref name="height"/> CSS-px viewport at <paramref name="deviceScaleFactor"/>.</summary>
    public async Task SetViewportAsync(int width, int height, double deviceScaleFactor = 1, CancellationToken cancellation = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(deviceScaleFactor);
        await CommandAsync("Emulation.setDeviceMetricsOverride", new JsonObject
        {
            ["width"] = width,
            ["height"] = height,
            ["deviceScaleFactor"] = deviceScaleFactor,
            ["mobile"] = false,
            ["screenWidth"] = width,
            ["screenHeight"] = height,
        }, cancellation).ConfigureAwait(false);
    }

    /// <summary>
    /// Navigates to the local file <paramref name="path"/> and waits for the load event and <c>document.fonts.ready</c>,
    /// then for two animation frames so style and layout have settled. The file's folder is served to the browser over
    /// <c>http://127.0.0.1</c> (<see cref="LoopbackSite"/>), not opened as <c>file://</c>: Chrome checks the vendored
    /// stylesheets' subresource integrity only on CORS-capable fetches, so a file page renders without Bootstrap (T096).
    /// </summary>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="CdpCommandException">The browser refused the navigation.</exception>
    public async Task NavigateAsync(string path, CancellationToken cancellation = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string full = Path.GetFullPath(path);
        if (!File.Exists(full))
        {
            throw new FileNotFoundException($"Cannot render '{full}': the file does not exist.", full);
        }

        string folder = Path.GetDirectoryName(full)!;
        if (_site is null)
        {
            _site = LoopbackSite.Start(folder);
        }
        else
        {
            _site.Serve(folder);
        }

        Uri url = _site.UrlOf(full);
        Task<JsonElement> loaded = WaitForEventAsync("Page.loadEventFired", cancellation);
        JsonElement result = await CommandAsync("Page.navigate", new JsonObject { ["url"] = url.AbsoluteUri }, cancellation).ConfigureAwait(false);
        if (result.TryGetProperty("errorText", out JsonElement error) && error.GetString() is { Length: > 0 } text)
        {
            throw new CdpCommandException("Page.navigate", $"{text} ({url.AbsoluteUri})");
        }

        await loaded.ConfigureAwait(false);
        await EvaluateAsync(
            "document.fonts.ready.then(() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(() => r(true)))))",
            cancellation).ConfigureAwait(false);
    }

    /// <summary>Captures the viewport as PNG bytes.</summary>
    public async Task<byte[]> CaptureScreenshotAsync(CancellationToken cancellation = default)
    {
        JsonElement result = await CommandAsync("Page.captureScreenshot", new JsonObject
        {
            ["format"] = "png",
            ["captureBeyondViewport"] = false,
            ["fromSurface"] = true,
        }, cancellation).ConfigureAwait(false);
        return Convert.FromBase64String(result.GetProperty("data").GetString()!);
    }

    /// <summary>
    /// Evaluates <paramref name="expression"/> in the page, awaiting a returned promise, and returns its value as JSON
    /// (<c>undefined</c> becomes JSON <c>null</c>).
    /// </summary>
    /// <exception cref="CdpCommandException">The script threw or the value could not be returned.</exception>
    public async Task<JsonElement> EvaluateAsync(string expression, CancellationToken cancellation = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expression);
        JsonElement result = await CommandAsync("Runtime.evaluate", new JsonObject
        {
            ["expression"] = expression,
            ["returnByValue"] = true,
            ["awaitPromise"] = true,
        }, cancellation).ConfigureAwait(false);

        if (result.TryGetProperty("exceptionDetails", out JsonElement exception))
        {
            string message = exception.TryGetProperty("exception", out JsonElement ex) && ex.TryGetProperty("description", out JsonElement d)
                ? d.GetString() ?? exception.GetRawText()
                : exception.TryGetProperty("text", out JsonElement t) ? t.GetString() ?? exception.GetRawText() : exception.GetRawText();
            throw new CdpCommandException("Runtime.evaluate", message);
        }

        JsonElement remote = result.GetProperty("result");
        if (remote.TryGetProperty("value", out JsonElement value))
        {
            return value;
        }

        using JsonDocument none = JsonDocument.Parse("null");   // undefined
        return none.RootElement.Clone();
    }

    /// <summary>Dispatches one key event to the page (DevTools <c>Input.dispatchKeyEvent</c>).</summary>
    public async Task DispatchKeyEventAsync(KeyEvent key, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        JsonObject parameters = new()
        {
            ["type"] = key.Type,
            ["key"] = key.Key,
            ["code"] = key.Code,
            ["windowsVirtualKeyCode"] = key.WindowsVirtualKeyCode,
            ["nativeVirtualKeyCode"] = key.WindowsVirtualKeyCode,
            ["modifiers"] = key.Modifiers,
        };
        if (key.Text is not null)
        {
            parameters["text"] = key.Text;
            parameters["unmodifiedText"] = key.Text;
        }

        await CommandAsync("Input.dispatchKeyEvent", parameters, cancellation).ConfigureAwait(false);
    }

    /// <summary>Presses and releases a key: <c>keyDown</c> (with its text, if any) then <c>keyUp</c>.</summary>
    public async Task PressKeyAsync(string key, string code, int windowsVirtualKeyCode, string? text = null, int modifiers = 0, CancellationToken cancellation = default)
    {
        await DispatchKeyEventAsync(new KeyEvent(text is null ? "rawKeyDown" : "keyDown", key, code, windowsVirtualKeyCode, text, modifiers), cancellation).ConfigureAwait(false);
        await DispatchKeyEventAsync(new KeyEvent("keyUp", key, code, windowsVirtualKeyCode, null, modifiers), cancellation).ConfigureAwait(false);
    }

    /// <summary>Closes the connection, ends the browser process tree and deletes the throwaway profile.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _shutdown.CancelAsync().ConfigureAwait(false);
        try
        {
            await _reader.ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException or ObjectDisposedException)
        {
            // The loop ends when the connection is torn down.
        }

        if (_site is not null)
        {
            await _site.DisposeAsync().ConfigureAwait(false);
        }

        _socket.Dispose();
        _commands.Dispose();
        _shutdown.Dispose();
        Cleanup(_process, _profile);
    }

    // ---- Plumbing ----------------------------------------------------------------------------------------------

    private static Process Start(string executable, string profile)
    {
        ProcessStartInfo start = new(executable)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        foreach (string flag in RenderingFlags.Concat(ConnectionFlags))
        {
            start.ArgumentList.Add(flag);
        }

        start.ArgumentList.Add($"--user-data-dir={profile}");
        start.ArgumentList.Add("about:blank");
        try
        {
            Process process = Process.Start(start) ?? throw new BrowserUnavailableException($"'{executable}' produced no process", FetchHint);

            // Drain the browser's console output so a chatty browser can never block on a full pipe.
            process.OutputDataReceived += (_, _) => { };
            process.ErrorDataReceived += (_, _) => { };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            return process;
        }
        catch (Exception e) when (e is not BrowserUnavailableException)
        {
            throw new BrowserUnavailableException($"could not start '{executable}' ({e.Message})", FetchHint, e);
        }
    }

    // Chrome writes DevToolsActivePort (port, then browser path) into the profile once it listens on the port it chose.
    private static async Task<Uri> EndpointAsync(Process process, string profile, CancellationToken cancellation)
    {
        string portFile = Path.Combine(profile, "DevToolsActivePort");
        Stopwatch waiting = Stopwatch.StartNew();
        while (waiting.Elapsed < CommandTimeout)
        {
            if (process.HasExited)
            {
                throw new BrowserUnavailableException(string.Create(CultureInfo.InvariantCulture,
                    $"the browser exited with code {process.ExitCode} before publishing a debugging endpoint"), FetchHint);
            }

            string[] lines = [];
            try
            {
                lines = File.Exists(portFile) ? await File.ReadAllLinesAsync(portFile, cancellation).ConfigureAwait(false) : [];
            }
            catch (IOException)
            {
                // Still being written.
            }

            if (lines.Length >= 2 && int.TryParse(lines[0], NumberStyles.None, CultureInfo.InvariantCulture, out int port))
            {
                return new Uri(string.Create(CultureInfo.InvariantCulture, $"ws://127.0.0.1:{port}{lines[1]}"));
            }

            await Task.Delay(25, cancellation).ConfigureAwait(false);
        }

        throw new BrowserUnavailableException(string.Create(CultureInfo.InvariantCulture,
            $"the browser published no debugging endpoint within {CommandTimeout.TotalSeconds} s"), FetchHint);
    }

    private async Task AttachAsync(CancellationToken cancellation)
    {
        JsonElement target = await CommandAsync("Target.createTarget", new JsonObject { ["url"] = "about:blank" }, cancellation).ConfigureAwait(false);
        JsonElement attached = await CommandAsync("Target.attachToTarget", new JsonObject
        {
            ["targetId"] = target.GetProperty("targetId").GetString(),
            ["flatten"] = true,
        }, cancellation).ConfigureAwait(false);
        _sessionId = attached.GetProperty("sessionId").GetString();
        await CommandAsync("Page.enable", [], cancellation).ConfigureAwait(false);
        await CommandAsync("Runtime.enable", [], cancellation).ConfigureAwait(false);
    }

    private async Task<JsonElement> CommandAsync(string method, JsonObject parameters, CancellationToken cancellation)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _shutdown.Token);
        timeout.CancelAfter(CommandTimeout);
        await _commands.WaitAsync(timeout.Token).ConfigureAwait(false);
        int id = Interlocked.Increment(ref _nextId);
        TaskCompletionSource<JsonElement> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _replies[id] = reply;
        try
        {
            JsonObject request = new() { ["id"] = id, ["method"] = method, ["params"] = parameters };
            if (_sessionId is not null && !method.StartsWith("Target.", StringComparison.Ordinal))
            {
                request["sessionId"] = _sessionId;
            }

            await _socket.SendAsync(Encoding.UTF8.GetBytes(request.ToJsonString()), WebSocketMessageType.Text, endOfMessage: true, timeout.Token).ConfigureAwait(false);
            JsonElement message = await reply.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            if (message.TryGetProperty("error", out JsonElement error))
            {
                throw new CdpCommandException(method, error.GetRawText());
            }

            return message.GetProperty("result");
        }
        catch (OperationCanceledException e) when (!cancellation.IsCancellationRequested)
        {
            throw new BrowserUnavailableException(string.Create(CultureInfo.InvariantCulture,
                $"DevTools command {method} did not complete within {CommandTimeout.TotalSeconds} s"), FetchHint, e);
        }
        finally
        {
            _replies.TryRemove(id, out _);
            _commands.Release();
        }
    }

    // Registers before the triggering command is sent, so the event cannot be missed.
    private Task<JsonElement> WaitForEventAsync(string method, CancellationToken cancellation)
    {
        int ticket = Interlocked.Increment(ref _nextWaiter);
        TaskCompletionSource<JsonElement> waiter = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _eventWaiters[ticket] = (method, waiter);
        CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _shutdown.Token);
        timeout.CancelAfter(CommandTimeout);
        return Wait();

        async Task<JsonElement> Wait()
        {
            try
            {
                return await waiter.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException e) when (!cancellation.IsCancellationRequested)
            {
                throw new BrowserUnavailableException(string.Create(CultureInfo.InvariantCulture,
                    $"no {method} within {CommandTimeout.TotalSeconds} s"), FetchHint, e);
            }
            finally
            {
                _eventWaiters.TryRemove(ticket, out _);
                timeout.Dispose();
            }
        }
    }

    private async Task ReadLoopAsync()
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(1 << 20);
        try
        {
            while (!_shutdown.IsCancellationRequested)
            {
                using MemoryStream message = new();
                WebSocketReceiveResult received;
                do
                {
                    received = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), _shutdown.Token).ConfigureAwait(false);
                    if (received.MessageType == WebSocketMessageType.Close)
                    {
                        Fail(new BrowserUnavailableException("the browser closed the DevTools connection", FetchHint));
                        return;
                    }

                    message.Write(buffer, 0, received.Count);
                }
                while (!received.EndOfMessage);

                using JsonDocument doc = JsonDocument.Parse(message.ToArray());
                JsonElement root = doc.RootElement.Clone();
                if (root.TryGetProperty("id", out JsonElement id) && _replies.TryGetValue(id.GetInt32(), out TaskCompletionSource<JsonElement>? reply))
                {
                    reply.TrySetResult(root);
                }
                else if (root.TryGetProperty("method", out JsonElement method))
                {
                    string name = method.GetString()!;
                    foreach ((int _, (string wanted, TaskCompletionSource<JsonElement> waiter)) in _eventWaiters)
                    {
                        if (wanted == name)
                        {
                            waiter.TrySetResult(root.TryGetProperty("params", out JsonElement p) ? p : root);
                        }
                    }
                }
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException or JsonException)
        {
            if (!_shutdown.IsCancellationRequested)
            {
                Fail(new BrowserUnavailableException($"the DevTools connection failed ({e.Message})", FetchHint, e));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    // Everything outstanding fails with the same reason when the connection is gone.
    private void Fail(Exception reason)
    {
        foreach (TaskCompletionSource<JsonElement> reply in _replies.Values)
        {
            reply.TrySetException(reason);
        }

        foreach ((string _, TaskCompletionSource<JsonElement> waiter) in _eventWaiters.Values)
        {
            waiter.TrySetException(reason);
        }
    }

    private static async Task DisposeQuietly(CdpBrowser? browser, Process process, string profile, ClientWebSocket socket)
    {
        if (browser is not null)
        {
            await browser.DisposeAsync().ConfigureAwait(false);
            return;
        }

        socket.Dispose();
        Cleanup(process, profile);
    }

    private static void Cleanup(Process process, string profile)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            // Already gone.
        }

        process.Dispose();
        try
        {
            Directory.Delete(profile, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A leftover temp profile is untidy, not incorrect.
        }
    }
}
