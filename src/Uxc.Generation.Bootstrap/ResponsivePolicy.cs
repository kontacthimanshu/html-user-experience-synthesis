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
/// <b>Home breakpoint.</b> The source viewport's breakpoint: the widest configured breakpoint not wider than the source.
/// <c>uxc.css</c> holds the exact source widths; at and above the home breakpoint they apply unchanged. Below it, a single
/// <c>@media (max-width: home − 0.02px)</c> block releases them for what responsive structure reflows: each row of columns
/// (a horizontal layout, a grid row on twelve columns) shrinks to its container (<c>width: auto; max-width: 100%</c>), and
/// each child of such a row fills its column (<c>width: 100%; margin-left: 0</c>). The block holds nothing else, and is
/// written only when there is something to release (synthesised overrides only; source-breakpoint rules are never altered).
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
    public string ColumnClass(string span, int? stackBelowPx)
    {
        string name = stackBelowPx is int px && Breakpoints.FirstOrDefault(b => b.Width == px).Name is string own ? own : StackBelow;
        return $"col-12 col-{name}-{span}";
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
    /// The synthesised overrides below the home breakpoint of a <paramref name="sourceWidth"/>-px source, for the rows and
    /// column children of <paramref name="model"/> that <paramref name="elements"/> generated; null when there are none.
    /// </summary>
    public CssMediaBlock? Overrides(SemanticUiModel model, IReadOnlyList<StyleTarget> elements, double sourceWidth)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(elements);
        if (HomeBreakpoint(sourceWidth) is not (string, int) home)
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
                rules.Add(new CssRule("." + r.ClassName, [new("width", "auto"), new("max-width", "100%")], row.Id.ToString()));
            }

            foreach (ElementId child in row.ChildIds)
            {
                if (classOf.TryGetValue(child, out StyleTarget? t))
                {
                    rules.Add(new CssRule("." + t.ClassName, [new("width", "100%"), new("max-width", "100%"), new("margin-left", "0")], child.ToString()));
                }
            }
        }

        string query = string.Create(CultureInfo.InvariantCulture, $"(max-width: {home.Width - 0.02:0.##}px)");
        return rules.Count == 0 ? null : new CssMediaBlock(query, rules);
    }
}
