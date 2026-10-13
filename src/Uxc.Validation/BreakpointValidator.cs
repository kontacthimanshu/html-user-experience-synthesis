using System.Globalization;
using System.Text.Json;
using Uxc.Core.Configuration;
using Uxc.Rendering;

namespace Uxc.Validation;

/// <summary>An element as the breakpoint probe measured it: its name (<c>#id</c> or its <c>uxc-</c> class) and its box in CSS px.</summary>
/// <param name="Name">The element.</param>
/// <param name="X">Left edge, CSS px, page coordinates.</param>
/// <param name="Y">Top edge.</param>
/// <param name="Width">Width.</param>
/// <param name="Height">Height.</param>
public sealed record ProbedBox(string Name, double X, double Y, double Width, double Height)
{
    /// <summary>The area two boxes share, in CSS px².</summary>
    public double Overlap(ProbedBox other)
    {
        ArgumentNullException.ThrowIfNull(other);
        double w = Math.Min(X + Width, other.X + other.Width) - Math.Max(X, other.X);
        double h = Math.Min(Y + Height, other.Y + other.Height) - Math.Max(Y, other.Y);
        return w > 0 && h > 0 ? w * h : 0;
    }

    /// <summary>Whether this box lies wholly inside <paramref name="other"/>.</summary>
    public bool Inside(ProbedBox other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return X >= other.X && Y >= other.Y && X + Width <= other.X + other.Width && Y + Height <= other.Y + other.Height;
    }
}

/// <summary>One breakpoint's regression check (no fidelity score: no source exists there; research R-013).</summary>
/// <param name="Name">The breakpoint (<c>xs</c>, <c>sm</c>, … <c>xxl</c>).</param>
/// <param name="Width">The viewport width rendered, in CSS px.</param>
/// <param name="Height">The viewport height rendered, in CSS px.</param>
/// <param name="ScrollWidth">The document's scroll width at that viewport.</param>
/// <param name="Overflow">True when the page scrolls horizontally (<c>scrollWidth &gt; viewport</c>).</param>
/// <param name="OverlappingControls">Pairs of interactive controls that overlap (neither inside the other).</param>
/// <param name="ClippedText">Elements whose text does not fit their box.</param>
/// <param name="RenderPng">The render, relative to the output directory.</param>
/// <param name="Regressions">Every regression found, in that order, as the report states them.</param>
public sealed record BreakpointCheck(
    string Name,
    int Width,
    int Height,
    double ScrollWidth,
    bool Overflow,
    IReadOnlyList<string> OverlappingControls,
    IReadOnlyList<string> ClippedText,
    string RenderPng,
    IReadOnlyList<string> Regressions);

/// <summary>
/// Breakpoint validation (tasks.md T151; FR-163; research R-013): renders the generated page at each requested breakpoint's
/// width and reports layout regressions — horizontal overflow, overlapping interactive controls and text that does not fit its
/// box. Behaviour below the source breakpoint is synthesised, so there is no source to compare with and no fidelity score.
/// </summary>
public static class BreakpointValidator
{
    /// <summary>The viewport width of <c>xs</c> (below Bootstrap's <c>sm</c>), a common phone width.</summary>
    public const int ExtraSmallWidth = 375;

    /// <summary>The area, in CSS px², above which two controls overlap (sub-pixel touching edges do not count).</summary>
    public const double OverlapArea = 1;

    /// <summary>The slack, in CSS px, under which text still fits its box (rounding of scroll and client sizes).</summary>
    public const double ClipSlack = 1;

    // Measures the document in the browser: its scroll width, every visible interactive control's box, and every element with
    // its own text whose content overflows its box.
    private const string Probe = """
        (() => {
          const named = e => { const c = [...e.classList].find(k => /^uxc-[a-z]+-\d+$/.test(k)); return e.id ? '#' + e.id : c ? '.' + c : e.tagName.toLowerCase(); };
          const visible = e => { const r = e.getBoundingClientRect(); const s = getComputedStyle(e); return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none'; };
          const box = e => { const r = e.getBoundingClientRect(); return { name: named(e), x: r.x + scrollX, y: r.y + scrollY, width: r.width, height: r.height }; };
          const controls = [...document.querySelectorAll('input,select,textarea,button,a[href],[role=button],[role=tab],[role=checkbox],[role=radio],[role=switch]')]
            .filter(visible).map(box);
          const clipped = [...document.body.querySelectorAll('*')]
            .filter(e => e.clientWidth > 0 && [...e.childNodes].some(n => n.nodeType === 3 && n.textContent.trim().length > 0))
            .filter(e => e.scrollWidth > e.clientWidth + 1 || e.scrollHeight > e.clientHeight + 1)
            .map(e => ({ name: named(e), scrollWidth: e.scrollWidth, clientWidth: e.clientWidth, scrollHeight: e.scrollHeight, clientHeight: e.clientHeight }));
          return { scrollWidth: document.documentElement.scrollWidth, viewportWidth: document.documentElement.clientWidth, controls, clipped };
        })()
        """;

    /// <summary>The viewport width of breakpoint <paramref name="name"/> under <paramref name="breakpoints"/>.</summary>
    /// <exception cref="ArgumentException">Not a breakpoint name.</exception>
    public static int WidthOf(string name, Breakpoints breakpoints)
    {
        ArgumentNullException.ThrowIfNull(breakpoints);
        return name switch
        {
            "xs" => ExtraSmallWidth,
            "sm" => breakpoints.Sm,
            "md" => breakpoints.Md,
            "lg" => breakpoints.Lg,
            "xl" => breakpoints.Xl,
            "xxl" => breakpoints.Xxl,
            _ => throw new ArgumentException($"'{name}' is not a breakpoint (xs, sm, md, lg, xl, xxl).", nameof(name)),
        };
    }

    /// <summary>
    /// Renders <paramref name="htmlPath"/> at breakpoint <paramref name="name"/> (<paramref name="width"/> × <paramref name="height"/>
    /// CSS px) and checks it; the render is returned for the run's artefacts (<c>render/&lt;breakpoint&gt;.png</c>).
    /// </summary>
    public static async Task<(BreakpointCheck Check, PageRender Render)> ValidateAsync(
        PageRenderer renderer, string htmlPath, string name, int width, int height, double deviceScaleFactor = 1, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        (PageRender render, JsonElement probe) = await renderer.RenderAndProbeAsync(htmlPath, new Viewport(width, height), deviceScaleFactor, name, Probe, cancellation).ConfigureAwait(false);
        return (Assess(name, width, height, probe), render);
    }

    /// <summary>The regressions in a probe's measurements (<paramref name="probe"/>, as the probe script returns them).</summary>
    public static BreakpointCheck Assess(string name, int width, int height, JsonElement probe)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        double scrollWidth = probe.GetProperty("scrollWidth").GetDouble();
        double viewport = probe.TryGetProperty("viewportWidth", out JsonElement v) ? v.GetDouble() : width;

        ProbedBox[] controls = [.. probe.GetProperty("controls").EnumerateArray().Select(c => new ProbedBox(
            c.GetProperty("name").GetString()!, c.GetProperty("x").GetDouble(), c.GetProperty("y").GetDouble(), c.GetProperty("width").GetDouble(), c.GetProperty("height").GetDouble()))];
        List<string> overlapping = [];
        for (int i = 0; i < controls.Length; i++)
        {
            for (int j = i + 1; j < controls.Length; j++)
            {
                ProbedBox a = controls[i], b = controls[j];
                if (a.Overlap(b) > OverlapArea && !a.Inside(b) && !b.Inside(a))
                {
                    overlapping.Add(string.Create(CultureInfo.InvariantCulture, $"{a.Name} and {b.Name} ({a.Overlap(b):0.#} px²)"));
                }
            }
        }

        string[] clipped = [.. probe.GetProperty("clipped").EnumerateArray()
            .Where(c => c.GetProperty("scrollWidth").GetDouble() > c.GetProperty("clientWidth").GetDouble() + ClipSlack
                || c.GetProperty("scrollHeight").GetDouble() > c.GetProperty("clientHeight").GetDouble() + ClipSlack)
            .Select(c => string.Create(CultureInfo.InvariantCulture,
                $"{c.GetProperty("name").GetString()} (content {c.GetProperty("scrollWidth").GetDouble()}×{c.GetProperty("scrollHeight").GetDouble()} in {c.GetProperty("clientWidth").GetDouble()}×{c.GetProperty("clientHeight").GetDouble()})"))];

        bool overflow = scrollWidth > viewport;
        string[] regressions =
        [
            .. overflow ? [string.Create(CultureInfo.InvariantCulture, $"horizontal overflow: scroll width {scrollWidth} px > viewport {viewport} px")] : Array.Empty<string>(),
            .. overlapping.Select(o => "overlapping controls: " + o),
            .. clipped.Select(c => "clipped text: " + c),
        ];
        return new BreakpointCheck(name, width, height, scrollWidth, overflow, overlapping, clipped, $"artifacts/render/{name}.png", regressions);
    }
}
