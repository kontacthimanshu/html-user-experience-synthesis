using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Uxc.Cli.CommandLine;
using Uxc.Cli.Output;
using Uxc.Core.Errors;
using Uxc.Core.Run;
using Uxc.Rendering;

namespace Uxc.Cli.Commands;

/// <summary>
/// <c>uxc golden render &lt;fixture.html&gt; --out &lt;png&gt; [--scale &lt;n&gt;]</c> (contracts/cli.md §7; tasks.md T054): renders a
/// synthetic golden fixture with the pinned browser and writes the screenshot PNG, which becomes the golden's committed
/// <c>mockup.png</c>. The viewport comes from the fixture itself, <c>&lt;meta name="uxc-viewport" content="WxH"&gt;</c>, so a
/// fixture always renders at the size it was authored for.
/// </summary>
public sealed partial class GoldenRenderCommand : ICommandHandler
{
    /// <summary>The largest viewport side accepted, in CSS px.</summary>
    public const int MaxViewportSide = 8192;

    private readonly Func<CancellationToken, Task<PageRenderer>> _launch;

    /// <summary>Creates the command, launching the pinned browser through <paramref name="launch"/> (default <see cref="PageRenderer.LaunchAsync"/>).</summary>
    public GoldenRenderCommand(Func<CancellationToken, Task<PageRenderer>>? launch = null) => _launch = launch ?? PageRenderer.LaunchAsync;

    /// <inheritdoc />
    public async Task<CommandResult> ExecuteAsync(ParsedCommand command, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(command);
        string fixture = Path.GetFullPath(command.Argument("fixture.html")!);
        string output = Path.GetFullPath(command.Value("out")!);
        double scale = command.Double("scale")!.Value;

        if (!string.Equals(Path.GetExtension(output), ".png", StringComparison.OrdinalIgnoreCase))
        {
            throw new UxcRefusal(ExitCode.InvalidRequest, $"--out '{output}'", "a .png file path", "name the output, for example mockup.png");
        }

        if (!File.Exists(fixture))
        {
            throw new UxcRefusal(ExitCode.InputRefused, $"no fixture at '{fixture}'", "an existing fixture.html", "check the path; synthetic goldens live in tests/golden/synthetic/<name>/fixture.html");
        }

        Viewport viewport = ReadViewport(fixture, await File.ReadAllTextAsync(fixture, cancellation).ConfigureAwait(false));
        bool replaced = File.Exists(output);

        PageRender render;
        await using (PageRenderer renderer = await _launch(cancellation).ConfigureAwait(false))
        {
            render = await renderer.RenderAsync(fixture, viewport, scale, cancellation: cancellation).ConfigureAwait(false);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        await File.WriteAllBytesAsync(output, render.Png, cancellation).ConfigureAwait(false);

        string digest = Digest.Of(render.Png);
        string dsf = scale.ToString("0.###", CultureInfo.InvariantCulture);
        return new CommandResult
        {
            Lines =
            [
                $"Rendered {fixture}",
                string.Create(CultureInfo.InvariantCulture, $"  viewport {viewport.Width}×{viewport.Height} CSS px at scale {dsf} → {render.Matrix.Width}×{render.Matrix.Height} px"),
                $"  browser  Chrome for Testing {render.Render.ChromeVersion} (environment {render.Render.EnvironmentDigest})",
                $"Wrote {output} ({digest})",
            ],
            Data = new JsonObject
            {
                ["fixture"] = fixture,
                ["out"] = output,
                ["viewport"] = new JsonObject { ["width"] = viewport.Width, ["height"] = viewport.Height },
                ["scale"] = scale,
                ["pixelWidth"] = render.Matrix.Width,
                ["pixelHeight"] = render.Matrix.Height,
                ["chromeVersion"] = render.Render.ChromeVersion,
                ["environmentDigest"] = render.Render.EnvironmentDigest,
                ["sha256"] = digest,
                ["replaced"] = replaced,
            },
            Warnings = replaced
                ? [$"replaced the existing {Path.GetFileName(output)}; a committed mockup.png is re-rendered only deliberately, so review the image diff"]
                : [],
        };
    }

    /// <summary>
    /// Reads the fixture's viewport from <c>&lt;meta name="uxc-viewport" content="WxH"&gt;</c> (attributes in either order,
    /// single or double quotes).
    /// </summary>
    /// <exception cref="UxcRefusal">No such meta, more than one, or a malformed or out-of-range size (exit 4).</exception>
    public static Viewport ReadViewport(string fixture, string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        const string Example = "add <meta name=\"uxc-viewport\" content=\"1280x800\"> to the fixture's <head>";
        Match[] metas = [.. Meta().Matches(html).Where(m => Name().IsMatch(m.Value))];
        if (metas.Length == 0)
        {
            throw new UxcRefusal(ExitCode.InvalidRequest, $"no uxc-viewport meta in '{fixture}'", "<meta name=\"uxc-viewport\" content=\"WxH\"> giving the viewport in CSS px", Example);
        }

        if (metas.Length > 1)
        {
            throw new UxcRefusal(ExitCode.InvalidRequest, $"{metas.Length} uxc-viewport metas in '{fixture}'", "exactly one", "keep one uxc-viewport meta");
        }

        Match content = Content().Match(metas[0].Value);
        Match size = content.Success ? Size().Match(content.Groups["value"].Value) : Match.Empty;
        if (!size.Success
            || !int.TryParse(size.Groups["w"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int w)
            || !int.TryParse(size.Groups["h"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int h)
            || w is < 1 or > MaxViewportSide || h is < 1 or > MaxViewportSide)
        {
            string found = content.Success ? $"uxc-viewport content \"{content.Groups["value"].Value}\"" : "a uxc-viewport meta without content";
            throw new UxcRefusal(ExitCode.InvalidRequest, $"{found} in '{fixture}'",
                string.Create(CultureInfo.InvariantCulture, $"content=\"WxH\" with whole CSS px from 1 to {MaxViewportSide}"), Example);
        }

        return new Viewport(w, h);
    }

    [GeneratedRegex(@"<meta\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Meta();

    [GeneratedRegex(@"\bname\s*=\s*([""'])uxc-viewport\1", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Name();

    [GeneratedRegex(@"\bcontent\s*=\s*([""'])(?<value>[^""']*)\1", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Content();

    [GeneratedRegex(@"^\s*(?<w>[0-9]+)\s*[xX]\s*(?<h>[0-9]+)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Size();
}
