using System.Globalization;
using System.Text;
using System.Text.Json;
using Cssimg.Core.Pixels;
using Cssimg.Decoding;
using Cssimg.Pxr;
using Uxc.Core.Run;
using Uxc.Ingestion;
using Uxc.Rendering.Cdp;

namespace Uxc.Rendering;

/// <summary>A viewport in CSS px.</summary>
/// <param name="Width">Width, at least 1.</param>
/// <param name="Height">Height, at least 1.</param>
public sealed record Viewport(int Width, int Height)
{
    /// <summary>Checks the size.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is below 1.</exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(Width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(Height, 1);
    }
}

/// <summary>The viewport of a render, with its device scale factor (data-model §12).</summary>
/// <param name="Width">CSS px width.</param>
/// <param name="Height">CSS px height.</param>
/// <param name="DeviceScaleFactor">Device pixels per CSS px.</param>
public sealed record RenderViewport(int Width, int Height, double DeviceScaleFactor);

/// <summary>
/// A browser render of generated UI (data-model §12, <c>BrowserRender</c>): what was rendered, under which pinned browser
/// and environment, at which viewport and breakpoint, and where the screenshot and its PXR were written.
/// </summary>
public sealed record BrowserRender
{
    /// <summary>The render id: <c>render-&lt;breakpoint&gt;-&lt;w&gt;x&lt;h&gt;@&lt;dsf&gt;</c>, stable for the same request.</summary>
    public required string Id { get; init; }

    /// <summary>The generated UI rendered, when known.</summary>
    public string? GeneratedUiId { get; init; }

    /// <summary>The pinned Chrome version.</summary>
    public required string ChromeVersion { get; init; }

    /// <summary>The viewport.</summary>
    public required RenderViewport Viewport { get; init; }

    /// <summary>The screenshot PNG path, once saved.</summary>
    public string? ScreenshotPath { get; init; }

    /// <summary>The render PXR path, once saved.</summary>
    public string? RenderPxrPath { get; init; }

    /// <summary>Digest of everything that decides rasterization: browser version, rendering flags and device scale factor.</summary>
    public required string EnvironmentDigest { get; init; }

    /// <summary><c>source</c> for the source viewport, otherwise the breakpoint name.</summary>
    public required string Breakpoint { get; init; }
}

/// <summary>The result of rendering one page: the screenshot, its decoded matrix, its PXR text and the render record.</summary>
/// <param name="Png">The screenshot bytes, as the browser produced them.</param>
/// <param name="Matrix">The screenshot decoded by <c>Cssimg.Decoding</c>, the same decoder as the source (FR-164).</param>
/// <param name="PxrText">The matrix encoded by <c>Cssimg.Pxr</c> in the readable profile, verified lossless.</param>
/// <param name="Render">The render record; its paths are set by <see cref="Save"/>.</param>
public sealed record PageRender(byte[] Png, PixelMatrix Matrix, string PxrText, BrowserRender Render)
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Writes <c>&lt;stem&gt;.png</c> and <c>&lt;stem&gt;.pxr</c> into <paramref name="directory"/> and returns the render
    /// record with both paths.
    /// </summary>
    public BrowserRender Save(string directory, string stem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(stem);
        Directory.CreateDirectory(directory);
        string png = Path.Combine(directory, stem + ".png"), pxr = Path.Combine(directory, stem + ".pxr");
        File.WriteAllBytes(png, Png);
        File.WriteAllBytes(pxr, Utf8NoBom.GetBytes(PxrText));
        return Render with { ScreenshotPath = png, RenderPxrPath = pxr };
    }
}

/// <summary>
/// Renders generated HTML in the pinned browser and brings the screenshot into the same representation as the source:
/// decoded by <c>Cssimg.Decoding</c> and encoded to PXR by <c>Cssimg.Pxr</c> (research R-008; FR-160–FR-165;
/// tasks.md T051). One page renders at a time per browser.
/// </summary>
public sealed class PageRenderer : IAsyncDisposable
{
    private readonly CdpBrowser _browser;
    private readonly bool _ownsBrowser;
    private readonly ImageSharpDecoder _decoder = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _disposed;

    /// <summary>Renders with <paramref name="browser"/>, which the caller keeps and disposes.</summary>
    public PageRenderer(CdpBrowser browser)
        : this(browser, ownsBrowser: false)
    {
    }

    private PageRenderer(CdpBrowser browser, bool ownsBrowser)
    {
        ArgumentNullException.ThrowIfNull(browser);
        _browser = browser;
        _ownsBrowser = ownsBrowser;
    }

    /// <summary>Launches the pinned browser and returns a renderer that owns it.</summary>
    /// <exception cref="BrowserUnavailableException">The pinned browser is missing or would not start (exit 5).</exception>
    public static async Task<PageRenderer> LaunchAsync(CancellationToken cancellation = default) =>
        new(await CdpBrowser.LaunchAsync(cancellation).ConfigureAwait(false), ownsBrowser: true);

    /// <summary>
    /// The digest of the rasterization environment: pinned Chrome version, rendering flags (sorted) and device scale
    /// factor. Two renders with equal digests were drawn under the same rules.
    /// </summary>
    public static string EnvironmentDigest(double deviceScaleFactor) => Digest.OfCanonicalJson(new RenderEnvironment(
        CdpBrowser.PinnedVersion,
        [.. CdpBrowser.RenderingFlags.Order(StringComparer.Ordinal)],
        deviceScaleFactor.ToString("R", CultureInfo.InvariantCulture)));

    /// <summary>
    /// Renders <paramref name="htmlPath"/> at <paramref name="viewport"/> CSS px and <paramref name="deviceScaleFactor"/>,
    /// waiting for load and fonts, and returns the PNG, its matrix (<c>viewport × dsf</c> device px), its PXR and the
    /// render record.
    /// </summary>
    /// <exception cref="FileNotFoundException">The HTML file does not exist.</exception>
    /// <exception cref="InvalidOperationException">The screenshot's size is not the viewport at the scale factor, or the PXR did not round-trip.</exception>
    public async Task<PageRender> RenderAsync(
        string htmlPath, Viewport viewport, double deviceScaleFactor = 1, string breakpoint = "source", string? generatedUiId = null,
        CancellationToken cancellation = default) =>
        (await RenderCoreAsync(htmlPath, viewport, deviceScaleFactor, breakpoint, generatedUiId, probe: null, cancellation).ConfigureAwait(false)).Render;

    /// <summary>
    /// Renders like <see cref="RenderAsync"/> and, in the same loaded page before the screenshot, evaluates
    /// <paramref name="probe"/> (a script measuring the DOM, T151), returning its JSON value with the render.
    /// </summary>
    public async Task<(PageRender Render, JsonElement Probe)> RenderAndProbeAsync(
        string htmlPath, Viewport viewport, double deviceScaleFactor, string breakpoint, string probe, CancellationToken cancellation = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(probe);
        (PageRender render, JsonElement? value) = await RenderCoreAsync(htmlPath, viewport, deviceScaleFactor, breakpoint, null, probe, cancellation).ConfigureAwait(false);
        return (render, value!.Value);
    }

    private async Task<(PageRender Render, JsonElement? Probe)> RenderCoreAsync(
        string htmlPath, Viewport viewport, double deviceScaleFactor, string breakpoint, string? generatedUiId, string? probe, CancellationToken cancellation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(htmlPath);
        ArgumentNullException.ThrowIfNull(viewport);
        ArgumentException.ThrowIfNullOrWhiteSpace(breakpoint);
        viewport.Validate();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(deviceScaleFactor);
        ObjectDisposedException.ThrowIf(_disposed, this);

        byte[] png;
        JsonElement? measured = null;
        await _gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            await _browser.SetViewportAsync(viewport.Width, viewport.Height, deviceScaleFactor, cancellation).ConfigureAwait(false);
            await _browser.NavigateAsync(htmlPath, cancellation).ConfigureAwait(false);
            if (probe is not null)
            {
                measured = (await _browser.EvaluateAsync(probe, cancellation).ConfigureAwait(false)).Clone();
            }

            png = await _browser.CaptureScreenshotAsync(cancellation).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        string label = Path.GetFileName(htmlPath) + ".png";
        PixelMatrix matrix = _decoder.Decode(png, label);
        int expectedWidth = (int)Math.Round(viewport.Width * deviceScaleFactor), expectedHeight = (int)Math.Round(viewport.Height * deviceScaleFactor);
        if (matrix.Width != expectedWidth || matrix.Height != expectedHeight)
        {
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                $"The screenshot of '{htmlPath}' is {matrix.Width}×{matrix.Height} device px; a {viewport.Width}×{viewport.Height} viewport at scale {deviceScaleFactor} must give {expectedWidth}×{expectedHeight}."));
        }

        string pxr = Encode(matrix);
        string dsf = deviceScaleFactor.ToString("0.###", CultureInfo.InvariantCulture);
        BrowserRender render = new()
        {
            Id = string.Create(CultureInfo.InvariantCulture, $"render-{breakpoint}-{viewport.Width}x{viewport.Height}@{dsf}"),
            GeneratedUiId = generatedUiId,
            ChromeVersion = CdpBrowser.PinnedVersion,
            Viewport = new RenderViewport(viewport.Width, viewport.Height, deviceScaleFactor),
            EnvironmentDigest = EnvironmentDigest(deviceScaleFactor),
            Breakpoint = breakpoint,
        };
        return (new PageRender(png, matrix, pxr, render), measured);
    }

    /// <summary>Disposes the browser when this renderer launched it.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gate.Dispose();
        if (_ownsBrowser)
        {
            await _browser.DisposeAsync().ConfigureAwait(false);
        }
    }

    // The same encoding as the source PXR (readable profile, RGB unless any pixel is translucent), verified through the
    // strict decoder so a render PXR can never silently differ from its screenshot.
    private static string Encode(PixelMatrix matrix)
    {
        string document = PxrEncoder.Encode(matrix, PxrSource.ChooseFormat(matrix), PxrProfile.Readable);
        PxrVerificationResult check = PxrRoundTripVerifier.Compare(matrix, PxrDecoder.Decode(Encoding.UTF8.GetBytes(document), "render.pxr", PxrLimits.Unbounded));
        return check.IsLossless
            ? document
            : throw new InvalidOperationException($"The render PXR did not round-trip: {check}. This is a cssimg defect.");
    }

    private sealed record RenderEnvironment(string Chrome, IReadOnlyList<string> RenderingFlags, string DeviceScaleFactor);
}
