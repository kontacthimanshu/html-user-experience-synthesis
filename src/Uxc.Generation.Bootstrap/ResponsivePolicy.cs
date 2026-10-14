using System.Globalization;
using Uxc.Core.Configuration;
using Uxc.Core.Ids;
using Uxc.Generation.Css;
using Uxc.Semantic.Model;

namespace Uxc.Generation.Bootstrap;

/// <summary>
/// The responsive policy (tasks.md T134; research R-013; FR-143–FR-145): which Bootstrap breakpoint horizontal groups stack
/// below, the 12-column spans of their children, and the overrides that apply below the source's home breakpoint.
/// </summary>
/// <remarks>
/// <para>
/// <b>Columns.</b> N children of equal width (within 5 %) take <c>col-12 col-{bp}-{12/N}</c> each when 12 divides by N;
/// otherwise each takes the nearest span to its share of the width, at least 1, at most 12 in total (the widest give way
/// first); more than 12 children take <c>col-{bp}-auto</c>. <c>{bp}</c> is <see cref="ResponsiveConfig.StackBelow"/> (default
/// md): below it every column is <c>col-12</c>, so the children stack.
/// </para>
/// <para>
/// <b>Stacking.</b> <c>uxc.css</c> holds the exact source widths, and they apply unchanged down to the stacking breakpoint
/// (<see cref="ResponsiveConfig.StackBelow"/>): a window narrower than the source scrolls, as the source page would. Below
/// it, a single <c>@media (max-width: stacking breakpoint − 0.02px)</c> block stacks each row of columns (a horizontal
/// layout, a grid row on twelve columns): the row shrinks to its container and wraps (<c>width: auto; max-width: 100%;
/// flex-wrap: wrap</c>), each column takes the whole width (<c>.row &gt; * { flex: 0 0 auto; width: 100% }</c>), and each
/// child fills its column (<c>width: 100%; margin-left: 0</c>). The block holds nothing else, and is written only for a
/// source at least as wide as that breakpoint with something to stack (synthesised overrides only; source-breakpoint
/// rules are never altered). Releasing the rows already below the source's own (home) breakpoint reflowed a desktop page
/// at a laptop's width inside containers that keep their source widths, and its rows ran together.
/// </para>
/// </remarks>
public sealed class ResponsivePolicy
{
    private readonly ResponsiveConfig _config;

    /// <summary>The policy of <paramref name="config"/>.</summary>
    public ResponsivePolicy(ResponsiveConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _config = config;
    }

    /// <summary>The policy with the default configuration (stack below md, Bootstrap 5.3 breakpoints).</summary>
    public static ResponsivePolicy Default { get; } = new(new ResponsiveConfig());

    /// <summary>The breakpoint infix below which columns stack: <c>sm</c>, <c>md</c>, <c>lg</c>, <c>xl</c> or <c>xxl</c>.</summary>
    public string StackBelow => _config.StackBelow;

    /// <summary>The configured breakpoints, narrowest first, as (infix, min-width in CSS px).</summary>
    public IReadOnlyList<(string Name, int Width)> Breakpoints =>
    [
        ("sm", _config.Breakpoints.Sm), ("md", _config.Breakpoints.Md), ("lg", _config.Breakpoints.Lg), ("xl", _config.Breakpoints.Xl), ("xxl", _config.Breakpoints.Xxl),
    ];

    /// <summary>The class of a column of <paramref name="span"/> (or <c>auto</c>) twelfths: full width below the stack breakpoint.</summary>
    public string ColumnClass(string span) => $"col-12 col-{StackBelow}-{span}";

    /// <summary>
    /// The class of a column of <paramref name="span"/> twelfths stacking below <paramref name="stackBelowPx"/> (a layout node's own
    /// hint, e.g. set by a reviewer's responsive override, T197): the breakpoint of that width, else the configured one.
    /// </summary>
    public string ColumnClass(string span, int? stackBelowPx) => $"col-12 col-{StackName(stackBelowPx)}-{span}";

    // The breakpoint infix a row's columns stack below: its node's own (a reviewer override, T197), else the configured one.
    private string StackName(int? stackBelowPx) =>
        stackBelowPx is int px && Breakpoints.FirstOrDefault(b => b.Width == px).Name is string own ? own : StackBelow;

    /// <summary>
    /// The spans of a horizontal row's columns, one per child: the node's own (a reviewer's responsive override, T197), else
    /// <see cref="Spans"/> of the children's source widths.
    /// </summary>
    public IReadOnlyList<string> RowSpans(SemanticContainer container, LayoutNode layout)
    {
        ArgumentNullException.ThrowIfNull(container);
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.ResponsiveHints.Spans is { Count: > 0 } own && own.Count == container.ChildIds.Count)
        {
            return [.. own.Select(s => s.Span.ToString(CultureInfo.InvariantCulture))];
        }

        Dictionary<ElementId, double> widths = layout.SourceGeometry.ToDictionary(g => g.Id, g => (double)g.Box.Width);
        return Spans([.. container.ChildIds.Select(id => widths.GetValueOrDefault(id, 0))]);
    }

    /// <summary>The spans of children of <paramref name="widths"/> on one row (see the remarks).</summary>
    public IReadOnlyList<string> Spans(IReadOnlyList<double> widths)
    {
        ArgumentNullException.ThrowIfNull(widths);
        int n = widths.Count;
        if (n == 0)
        {
            return [];
        }

        if (n > 12)
        {
            return [.. Enumerable.Repeat("auto", n)];
        }

        double total = widths.Sum();
        bool equal = total <= 0 || widths.All(x => Math.Abs(x - widths[0]) <= 0.05 * Math.Max(widths[0], 1));
        int[] spans = equal && 12 % n == 0
            ? [.. Enumerable.Repeat(12 / n, n)]
            : [.. widths.Select(x => Math.Max(1, (int)Math.Round(12 * (total <= 0 ? 1.0 / n : x / total), MidpointRounding.AwayFromZero)))];
        while (spans.Sum() > 12)
        {
            int widest = Array.IndexOf(spans, spans.Max());
            spans[widest]--;
        }

        return [.. spans.Select(s => s.ToString(CultureInfo.InvariantCulture))];
    }

    /// <summary>
    /// The home breakpoint of a <paramref name="sourceWidth"/>-px source: the widest breakpoint not wider than it, or null
    /// when the source is narrower than every breakpoint (nothing reflows below it).
    /// </summary>
    public (string Name, int Width)? HomeBreakpoint(double sourceWidth) =>
        Breakpoints.Where(b => b.Width <= sourceWidth).Select(b => ((string, int)?)b).LastOrDefault();

    /// <summary>
    /// The synthesised overrides below the stacking breakpoint (<see cref="ResponsiveConfig.StackBelow"/>) of a
    /// <paramref name="sourceWidth"/>-px source, for the rows and column children of <paramref name="model"/> that
    /// <paramref name="elements"/> generated; null when there are none or the source is narrower than that breakpoint.
    /// </summary>
    public CssMediaBlock? Overrides(SemanticUiModel model, IReadOnlyList<StyleTarget> elements, double sourceWidth)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(elements);
        // Below the stacking breakpoint only: between it and the source's own width the page keeps its exact layout (wider
        // than the window, it scrolls, as the source would). Reflowing there released rows inside containers that keep their
        // source widths, and a desktop page's rows ran together at a laptop's width. A source narrower than the stacking
        // breakpoint has nothing to stack.
        (string Name, int Width) stack = Breakpoints.FirstOrDefault(b => b.Name == StackBelow);
        if (stack.Name is null || HomeBreakpoint(sourceWidth) is null || sourceWidth < stack.Width)
        {
            return null;
        }

        Dictionary<ElementId, StyleTarget> classOf = elements.GroupBy(e => e.SemanticId).ToDictionary(g => g.Key, g => g.First());
        Dictionary<ElementId, LayoutNode> nodes = model.Layout.ToDictionary(n => n.Id);
        Dictionary<ElementId, LayoutNode> layoutOf = model.Layout.Where(n => n.Kind != LayoutKind.AbsoluteOverlay).GroupBy(n => n.ContainerId).ToDictionary(g => g.Key, g => g.First());
        bool TwelveColumnRow(SemanticContainer c) => c.Type == ContainerType.Row && c.VomId is null && c.LayoutNodeId is ElementId id
            && nodes.TryGetValue(id, out LayoutNode? n) && n.Kind == LayoutKind.Grid && n.Realisation?.Kind == LayoutRealisationKind.TwelveColumns;

        List<CssRule> rules = [];
        foreach (SemanticContainer row in model.Containers.Where(c => c.ChildIds.Count > 0
            && (layoutOf.GetValueOrDefault(c.Id)?.Kind == LayoutKind.Horizontal || TwelveColumnRow(c))))
        {
            if (classOf.TryGetValue(row.Id, out StyleTarget? r))
            {
                // The row wraps, and each of its columns takes the whole width: they stack. Written here rather than left to
                // Bootstrap's col-12, which the row's "> *" rule overrides at every width (and which a page opened from file://
                // does not load).
                rules.Add(new CssRule("." + r.ClassName, [new("width", "auto"), new("max-width", "100%"), new("flex-wrap", "wrap")], row.Id.ToString()));
                rules.Add(new CssRule("." + r.ClassName + " > *", [new("flex", "0 0 auto"), new("width", "100%")], row.Id.ToString()));
            }

            foreach (ElementId child in row.ChildIds)
            {
                if (classOf.TryGetValue(child, out StyleTarget? t))
                {
                    rules.Add(new CssRule("." + t.ClassName, [new("width", "100%"), new("max-width", "100%"), new("margin-left", "0")], child.ToString()));
                }
            }
        }

        string query = string.Create(CultureInfo.InvariantCulture, $"(max-width: {stack.Width - 0.02:0.##}px)");
        return rules.Count == 0 ? null : new CssMediaBlock(query, rules);
    }
}
