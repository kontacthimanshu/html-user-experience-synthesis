using System.Globalization;

namespace Uxc.Layout;

/// <summary>
/// Chooses how a layout group is realised when more than one realisation is valid (tasks.md T121; research R-013;
/// contracts/generated-output.md §3), deterministically, and says why.
/// </summary>
/// <remarks>
/// <para>
/// A grid is Bootstrap columns when its columns fit the 12-column grid: with W the group's width and g its median column gap,
/// one span unit is (W + g) / 12, and each column takes span = round((width + g) / unit); the mapping fits when the spans
/// sum to 12 and every column's left edge (from the group's) is within ±<see cref="SpanTolerancePx"/> of (the spans before
/// it) × unit and its width within ±<see cref="SpanTolerancePx"/> of span × unit − g. Unequal gaps therefore do not fit
/// (Bootstrap's gutters are uniform): a grid drawn with intentionally unequal spacing becomes a CSS grid that keeps it, as
/// does any grid whose columns miss the spans. A row, a stack and a flow (wrapping rows) are flex. An overlay is positioned,
/// not laid out: the inferrer records no realisation for it.
/// </para>
/// <para>
/// The choice depends only on the group's kind, bounds and tracks: never on the order of its items, the order in which it is
/// asked, or control types.
/// </para>
/// </remarks>
public sealed class LayoutChoicePolicy
{
    /// <summary>The largest difference, in px, between a column and its 12-column span for the mapping to fit.</summary>
    public const double SpanTolerancePx = 1;

    /// <summary>The Bootstrap grid's column count.</summary>
    public const int Columns = 12;

    /// <summary>The realisation of <paramref name="group"/> and its reason.</summary>
    public LayoutChoice Choose(LayoutGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return group.Kind switch
        {
            LayoutGroupKind.Grid => Grid(group),
            LayoutGroupKind.Horizontal => new(LayoutRealisation.Flex, [], "a single row: a flex row (a one-row grid adds nothing)"),
            LayoutGroupKind.Flow => new(LayoutRealisation.Flex, [], "wrapping rows whose columns do not align: flex-wrap"),
            LayoutGroupKind.AbsoluteOverlay => new(LayoutRealisation.Flex, [], "an overlay is positioned over its anchor, not laid out"),
            _ => new(LayoutRealisation.Flex, [], "a stack: normal flow"),
        };
    }

    private static LayoutChoice Grid(LayoutGroup group)
    {
        if (group.Grid is not GridTracks tracks || tracks.Columns.Count == 0)
        {
            return new(LayoutRealisation.CssGrid, [], "a grid without measured tracks: CSS grid");
        }

        double[] gaps = [.. tracks.ColumnGaps.Order()];
        double g = gaps.Length == 0 ? 0 : gaps.Length % 2 == 1 ? gaps[gaps.Length / 2] : (gaps[(gaps.Length / 2) - 1] + gaps[gaps.Length / 2]) / 2.0;
        double unit = (group.Bounds.Width + g) / Columns;
        int[] spans = [.. tracks.Columns.Select(w => Math.Max(1, (int)Math.Round((w + g) / unit, MidpointRounding.AwayFromZero)))];
        if (spans.Sum() != Columns)
        {
            return new(LayoutRealisation.CssGrid, [], Invariant($"{tracks.Columns.Count} columns take {spans.Sum()} of 12 spans: CSS grid keeps the tracks"));
        }

        double start = 0;
        int before = 0;
        for (int i = 0; i < spans.Length; i++)
        {
            double offStart = Math.Abs(start - (before * unit)), offWidth = Math.Abs(tracks.Columns[i] - ((spans[i] * unit) - g));
            if (offStart > SpanTolerancePx || offWidth > SpanTolerancePx)
            {
                return new(LayoutRealisation.CssGrid, [],
                    Invariant($"column {i + 1} is {Math.Max(offStart, offWidth):0.##} px off its 12-column span (more than ±{SpanTolerancePx} px): CSS grid keeps the tracks"));
            }

            start += tracks.Columns[i] + (i < tracks.ColumnGaps.Count ? tracks.ColumnGaps[i] : 0);
            before += spans[i];
        }

        return new(LayoutRealisation.BootstrapColumns, spans,
            Invariant($"{spans.Length} columns fit the 12-column grid within ±{SpanTolerancePx} px: spans {string.Join(' ', spans)}"));
    }

    private static string Invariant(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}
