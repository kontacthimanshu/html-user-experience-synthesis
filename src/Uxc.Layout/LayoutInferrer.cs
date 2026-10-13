using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Primitives.Shapes;
using Uxc.Spatial;
using Uxc.Vom;

namespace Uxc.Layout;

/// <summary>
/// Layout inference (tasks.md T120; FR-081–FR-086; data-model §8): every container of the VOM laid out from geometry and the
/// spatial graph alone. It never reads a control type (FR-081) and keeps every item's absolute box (FR-089).
/// </summary>
/// <remarks>
/// <para>
/// <b>What is laid out.</b> Every element with children, except text, icons and images, whose children are marks drawn on
/// them. A child lying wholly inside a larger sibling's box (a glyph's detached dot beside a heading's silhouette) is drawn
/// over that sibling, not placed in the flow, and is left out of the items; it remains the container's child. Nested layouts
/// (FR-086) are recursion: each container is laid out in its own right, and its group is an item of its parent's.
/// </para>
/// <para>
/// <b>Overlays.</b> A child that overlaps a sibling — neither enclosing the other, the shared area at least a fifth of the
/// smaller box and at least 2 px × scale each way, or a non-text element crossing a sibling rule (a <c>Line</c>) through its
/// whole thickness (a floating button over a list's divider; text grazing a rule does not count) — is an overlay when it is
/// the smaller of the two and taking
/// every such child out leaves the rest free of overlaps (a valid flow). Each gets a
/// <see cref="LayoutGroupKind.AbsoluteOverlay"/> group of its own (no container; an item of the container's group by
/// <see cref="LayoutGroup.ParentGroupId"/>), anchored to the sibling it overlaps most. The container keeps its flow layout of
/// the rest: an overlay never makes a whole container, let alone the page, absolute (US5 scenario 5).
/// </para>
/// <para>
/// <b>Kinds.</b> Children that share a horizontal band are <see cref="LayoutGroupKind.Horizontal"/> (FR-083), in x order;
/// heights that are not comparable (the tallest more than 1.5 times the median) weaken it. Otherwise children that share a
/// column, or a single child, are <see cref="LayoutGroupKind.Vertical"/> (FR-084), in y order. Otherwise the children are cut
/// into rows at horizontal whitespace, and:
/// </para>
/// <list type="bullet">
/// <item>rows of equal count whose columns align (left edges within the tolerance), with repeated widths per column, repeated
/// heights per row and the same gap after each column on every row, are a <see cref="LayoutGroupKind.Grid"/> (FR-085), items
/// row-major, with <see cref="LayoutGroup.Grid"/> tracks: the gaps are measured per column and row and never forced uniform,
/// so intentionally unequal spacing is kept;</item>
/// <item>rows of similar heights starting at one left edge, with consistent gaps inside them, whose columns do not align and
/// where each row but the last could not take the next row's first item without passing the container's content edge, are a
/// <see cref="LayoutGroupKind.Flow"/> (wrapping rows), items in reading order;</item>
/// <item>anything else stacks its rows vertically, and each row of several children is a nested horizontal group (a derived
/// row, which has no element of its own).</item>
/// </list>
/// <para>
/// <b>Placed items.</b> In a stack of three or more whose items mostly (at least half) share its leading edge, an item flush with the stack's trailing edge but not
/// its leading one (a right-aligned button under a form's fields), or centred on it and touching neither, is a derived row of
/// one placed at <see cref="CrossAlignment.End"/> or <see cref="CrossAlignment.Center"/> (<see cref="LayoutGroup.Main"/>), so
/// the placement survives a responsive reflow instead of being a left margin.
/// </para>
/// <para>
/// <b>Confidence.</b> A group's score starts at 1 and loses the spread of its gaps beyond the tolerance (consistent gaps are
/// the evidence of a row or column), the share of items overlapping in the direction of flow, and for a row, incomparable
/// heights. Thresholds are <see cref="Probable"/> and <see cref="Confirmed"/>. The tolerance is a quarter of the items' median
/// local scale from the spatial graph (their x-height, or the median height among their siblings), at least 2 px × scale
/// (FR-114), so the same drawing at 2× is laid out the same way.
/// </para>
/// <para>
/// <b>Ids.</b> Groups take <c>lay:</c> ordinals in container id order, each container's derived rows and overlays straight
/// after it. Every group but an overlay records its realisation (<see cref="LayoutGroup.Choice"/>): <see cref="LayoutChoicePolicy"/>'s
/// deterministic choice between Bootstrap columns, a CSS grid and flex, with its reason (T121).
/// </para>
/// </remarks>
public sealed class LayoutInferrer
{
    /// <summary>The probable threshold for a layout group.</summary>
    public const double Probable = 0.60;

    /// <summary>The confirmed threshold for a layout group.</summary>
    public const double Confirmed = 0.80;

    /// <summary>The share of the smaller box two siblings must have in common for one to overlay the other.</summary>
    public const double OverlayShare = 0.2;

    /// <summary>The height ratio (tallest to median) beyond which a row's heights are not comparable.</summary>
    public const double ComparableHeights = 1.5;

    /// <summary>Infers the layout of every container of <paramref name="vom"/> from its geometry and <paramref name="graph"/>.</summary>
    public LayoutTree Infer(Uxc.Vom.Vom vom, SpatialGraph graph)
    {
        ArgumentNullException.ThrowIfNull(vom);
        ArgumentNullException.ThrowIfNull(graph);

        List<LayoutGroup> groups = [];
        int next = 0;
        ElementId NextId() => new(IdStage.Lay, next++);
        foreach (VomElement container in vom.Elements.Where(e => e.ChildIds.Count > 0 && !IsMark(e)).OrderBy(e => e.Id))
        {
            VomElement[] all = [.. container.ChildIds.Select(id => vom[id])];
            VomElement[] children = [.. all.Where(c => !all.Any(o => o.Id != c.Id && o.Bounds.Contains(c.Bounds) && (o.Bounds.Area > c.Bounds.Area || (o.Bounds.Area == c.Bounds.Area && o.Id < c.Id))))];
            double itemScale = Median(children.Select(c => Math.Round(graph.LocalScale.GetValueOrDefault(c.Id, c.Bounds.Height))));
            Context ctx = new(container, Math.Max(2 * vom.ScaleFactor, itemScale / 4), 2 * vom.ScaleFactor, NextId);
            groups.AddRange(Arrange(ctx, children, Inside(all, children)));
        }

        LayoutChoicePolicy policy = new();
        return new LayoutTree([.. groups.Select(g => g.Kind == LayoutGroupKind.AbsoluteOverlay ? g : g with { Choice = policy.Choose(g) })]);
    }

    private sealed record Context(VomElement Container, double Tolerance, double MinOverlap, Func<ElementId> NextId);

    private static bool IsMark(VomElement e) => e.PrimitiveType is PrimitiveType.TextRegion or PrimitiveType.IconRegion or PrimitiveType.ImageRegion;

    private static IEnumerable<LayoutGroup> Arrange(Context ctx, VomElement[] children, (VomElement Overlay, VomElement Anchor)[] inside)
    {
        (VomElement[] flow, (VomElement Overlay, VomElement Anchor)[] split) = SplitOverlays(ctx, children);
        (VomElement Overlay, VomElement Anchor)[] overlays = [.. split, .. inside];
        List<LayoutGroup> after = [];
        ElementId id = ctx.NextId();
        LayoutGroup main = Flow(ctx, id, flow, after);
        yield return main;
        foreach (LayoutGroup g in after)
        {
            yield return g;
        }

        foreach ((VomElement overlay, VomElement anchor) in overlays.OrderBy(o => o.Overlay.Id))
        {
            LayoutItem[] items = [Item(overlay)];
            yield return new LayoutGroup(ctx.NextId(), null, id, LayoutDirection.Vertical, items, 0, (0, 0, 0, 0), CrossAlignment.Start, overlay.Bounds,
                Scored(1))
            {
                Kind = LayoutGroupKind.AbsoluteOverlay,
                AnchorId = anchor.Id,
            };
        }
    }

    // ---- overlays --------------------------------------------------------------------------------------------------------

    // The drawn children inside a sibling's box but not its child (outside its silhouette), each with that sibling: a coloured
    // shape (not a mark) over a solid surface (not a mark either) of another colour (ΔE00 above 10), the smallest such sibling of the flow, such as
    // a corner ribbon over a card's body (T215). They are overlays of it. Text and marks inside a sibling's box stay out of the
    // layout, as before.
    private static (VomElement Overlay, VomElement Anchor)[] Inside(VomElement[] all, VomElement[] children) =>
        [.. all.Except(children).Where(c => !IsMark(c) && c.Fill is not null)
            .Select(c => (Overlay: c, Anchor: children.Where(o => o.Bounds.Contains(c.Bounds) && !IsMark(o) && !o.Hollow && o.Fill is Color f && DeltaE.Ciede2000(f, c.Fill!.Value) > 10)
                .OrderBy(o => o.Bounds.Area).ThenBy(o => o.Id).FirstOrDefault()))
            .Where(p => p.Anchor is not null)
            .Select(p => (p.Overlay, p.Anchor!))];

    private static (VomElement[] Flow, (VomElement, VomElement)[] Overlays) SplitOverlays(Context ctx, VomElement[] children)
    {
        if (children.Length < 2)
        {
            return (children, []);
        }

        Dictionary<ElementId, (VomElement Anchor, long Area)> best = [];
        for (int i = 0; i < children.Length; i++)
        {
            for (int j = i + 1; j < children.Length; j++)
            {
                if (Overlapping(ctx, children[i], children[j]) is not long area)
                {
                    continue;
                }

                (VomElement overlay, VomElement anchor) = Smaller(children[i], children[j]);
                if (!best.TryGetValue(overlay.Id, out (VomElement Anchor, long Area) b) || area > b.Area || (area == b.Area && anchor.Id < b.Anchor.Id))
                {
                    best[overlay.Id] = (anchor, area);
                }
            }
        }

        VomElement[] flow = [.. children.Where(c => !best.ContainsKey(c.Id))];
        bool valid = best.Count > 0 && flow.Length > 0 && !flow.Any(a => flow.Any(b => a.Id < b.Id && Overlapping(ctx, a, b) is not null));
        return valid ? (flow, [.. children.Where(c => best.ContainsKey(c.Id)).Select(c => (c, best[c.Id].Anchor))]) : (children, []);
    }

    // The shared area when a and b overlap enough for one to overlay the other, else null.
    private static long? Overlapping(Context ctx, VomElement a, VomElement b)
    {
        if (a.Bounds.Contains(b.Bounds) || b.Bounds.Contains(a.Bounds) || a.Bounds.Intersect(b.Bounds) is not Box shared)
        {
            return null;
        }

        if (Crosses(a, b) || Crosses(b, a))
        {
            return shared.Area;
        }

        long smaller = Math.Min(a.Bounds.Area, b.Bounds.Area);
        return shared.Width >= ctx.MinOverlap && shared.Height >= ctx.MinOverlap && shared.Area >= OverlayShare * smaller ? shared.Area : null;
    }

    // A non-text element crossing a rule through its whole thickness (the rule's short side lies within the element's span).
    private static bool Crosses(VomElement e, VomElement rule)
    {
        if (rule.PrimitiveType != PrimitiveType.Line || e.PrimitiveType is PrimitiveType.Line or PrimitiveType.TextRegion)
        {
            return false;
        }

        Box r = rule.Bounds, b = e.Bounds;
        return r.Width >= r.Height ? b.Y <= r.Y && b.Bottom >= r.Bottom : b.X <= r.X && b.Right >= r.Right;
    }

    // The overlay of a pair: the element crossing a rule, else the smaller (equal areas: the one painted later).
    private static (VomElement Overlay, VomElement Anchor) Smaller(VomElement a, VomElement b) =>
        Crosses(a, b) ? (a, b)
        : Crosses(b, a) ? (b, a)
        : a.Bounds.Area < b.Bounds.Area || (a.Bounds.Area == b.Bounds.Area && a.ZOrder > b.ZOrder) ? (a, b) : (b, a);

    // ---- flow kinds ------------------------------------------------------------------------------------------------------

    private static LayoutGroup Flow(Context ctx, ElementId id, VomElement[] children, List<LayoutGroup> nested)
    {
        Box[] boxes = [.. children.Select(c => c.Bounds)];
        if (children.Length > 1 && SharedBand(boxes, vertical: false))
        {
            VomElement[] row = [.. children.OrderBy(c => c.Bounds.X).ThenBy(c => c.Bounds.Y).ThenBy(c => c.Id)];
            return Group(ctx, id, ctx.Container, null, LayoutDirection.Horizontal, [.. row.Select(Item)]);
        }

        VomElement[] column = [.. children.OrderBy(c => c.Bounds.Y).ThenBy(c => c.Bounds.X).ThenBy(c => c.Id)];
        if (children.Length == 1 || SharedBand(boxes, vertical: true))
        {
            return Placed(ctx, Group(ctx, id, ctx.Container, null, LayoutDirection.Vertical, [.. column.Select(Item)]), nested);
        }

        List<VomElement[]> rows = Rows(column);
        if (GridOf(ctx, id, rows) is LayoutGroup grid)
        {
            return grid;
        }

        if (FlowOf(ctx, id, rows) is LayoutGroup flow)
        {
            return flow;
        }

        // Derived rows: the container stacks its rows; a row of several children is a nested horizontal group.
        List<LayoutItem> items = [];
        foreach (VomElement[] row in rows)
        {
            if (row.Length == 1)
            {
                items.Add(Item(row[0]));
                continue;
            }

            LayoutGroup group = Group(ctx, ctx.NextId(), null, id, LayoutDirection.Horizontal, [.. row.Select(Item)]);
            nested.Add(group);
            items.Add(new LayoutItem(null, group.Id, group.Bounds));
        }

        return Placed(ctx, Group(ctx, id, ctx.Container, null, LayoutDirection.Vertical, [.. items]), nested);
    }

    // A stack's items placed off its leading edge (flush with its trailing edge, or centred) become derived rows of one with
    // that main-axis placement; the stack itself keeps its other items' leading edge.
    private static LayoutGroup Placed(Context ctx, LayoutGroup stack, List<LayoutGroup> nested)
    {
        double t = ctx.Tolerance, lead = stack.Bounds.X, trail = stack.Bounds.Right, centre = stack.Bounds.X + (stack.Bounds.Width / 2.0);
        if (stack.Items.Count < 3 || stack.Items.Count(i => Math.Abs(i.Box.X - lead) <= t) * 2 < stack.Items.Count)
        {
            return stack;   // the stack's items do not share its leading edge
        }

        List<LayoutItem> items = [];
        bool changed = false;
        foreach (LayoutItem item in stack.Items)
        {
            Box b = item.Box;
            bool starts = Math.Abs(b.X - lead) <= t, ends = Math.Abs(b.Right - trail) <= t;
            CrossAlignment place = item.ElementId is null || starts ? CrossAlignment.Start
                : ends ? CrossAlignment.End
                : Math.Abs(b.X + (b.Width / 2.0) - centre) <= t ? CrossAlignment.Center
                : CrossAlignment.Start;
            if (place == CrossAlignment.Start)
            {
                items.Add(item);
                continue;
            }

            LayoutGroup row = Shape(ctx, ctx.NextId(), null, stack.Id, LayoutDirection.Horizontal, [item], 0, 1) with { Main = place };
            nested.Add(row);
            items.Add(new LayoutItem(null, row.Id, row.Bounds));
            changed = true;
        }

        return changed ? stack with { Items = items } : stack;
    }

    // Rows at horizontal whitespace: an element joins the current row while it starts above the row's bottom; each row in x order.
    private static List<VomElement[]> Rows(VomElement[] column)
    {
        List<List<VomElement>> rows = [];
        int rowBottom = int.MinValue;
        foreach (VomElement c in column)
        {
            if (rows.Count == 0 || c.Bounds.Y >= rowBottom)
            {
                rows.Add([]);
            }

            rows[^1].Add(c);
            rowBottom = Math.Max(rows[^1].Count == 1 ? int.MinValue : rowBottom, c.Bounds.Bottom);
        }

        return [.. rows.Select(r => r.OrderBy(c => c.Bounds.X).ThenBy(c => c.Bounds.Y).ThenBy(c => c.Id).ToArray())];
    }

    private static bool Within(IEnumerable<double> values, double tolerance)
    {
        double[] v = [.. values];
        return v.Length == 0 || v.Max() - v.Min() <= tolerance;
    }

    private static double RowGap(VomElement[] upper, VomElement[] lower) => lower.Min(c => c.Bounds.Y) - upper.Max(c => c.Bounds.Bottom);

    // A grid: equal counts, aligned columns, repeated widths per column and heights per row, the same gap after each column.
    private static LayoutGroup? GridOf(Context ctx, ElementId id, List<VomElement[]> rows)
    {
        int columns = rows[0].Length;
        if (rows.Count < 2 || columns < 2 || rows.Any(r => r.Length != columns))
        {
            return null;
        }

        double t = ctx.Tolerance;
        for (int j = 0; j < columns; j++)
        {
            int col = j;
            if (!Within(rows.Select(r => (double)r[col].Bounds.X), t) || !Within(rows.Select(r => (double)r[col].Bounds.Width), t))
            {
                return null;
            }

            if (col < columns - 1 && !Within(rows.Select(r => (double)(r[col + 1].Bounds.X - r[col].Bounds.Right)), t))
            {
                return null;
            }
        }

        if (rows.Any(r => !Within(r.Select(c => (double)c.Bounds.Height), t)) || rows.Any(r => r.Zip(r.Skip(1)).Any(p => p.Second.Bounds.X < p.First.Bounds.Right)))
        {
            return null;
        }

        double[] widths = [.. Enumerable.Range(0, columns).Select(j => Median(rows.Select(r => (double)r[j].Bounds.Width)))];
        double[] heights = [.. rows.Select(r => Median(r.Select(c => (double)c.Bounds.Height)))];
        double[] columnGaps = [.. Enumerable.Range(0, columns - 1).Select(j => Median(rows.Select(r => (double)(r[j + 1].Bounds.X - r[j].Bounds.Right))))];
        double[] rowGaps = [.. rows.Zip(rows.Skip(1), (a, b) => RowGap(a, b))];
        if (rowGaps.Any(g => g < 0))
        {
            return null;
        }

        // Regular when the row gaps agree (the column gaps already repeat row to row; unequal ones are intentional).
        LayoutItem[] items = [.. rows.SelectMany(r => r).Select(Item)];
        double score = 1 - Spread(rowGaps, t);
        return Shape(ctx, id, ctx.Container, null, LayoutDirection.Vertical, items, columnGaps.Length > 0 ? Median(columnGaps) : 0, score) with
        {
            Kind = LayoutGroupKind.Grid,
            Grid = new GridTracks(widths, heights, columnGaps, rowGaps),
        };
    }

    // A flow: similar heights, one left edge, consistent gaps in rows, columns that do not align, and rows that wrap.
    private static LayoutGroup? FlowOf(Context ctx, ElementId id, List<VomElement[]> rows)
    {
        double t = ctx.Tolerance;
        VomElement[] all = [.. rows.SelectMany(r => r)];
        if (rows.Count < 2 || all.Length < 3 || !Within(all.Select(c => (double)c.Bounds.Height), t) || !Within(rows.Select(r => (double)r[0].Bounds.X), t))
        {
            return null;
        }

        double[] gaps = [.. rows.SelectMany(r => r.Zip(r.Skip(1), (a, b) => (double)(b.Bounds.X - a.Bounds.Right)))];
        if (gaps.Length == 0 || gaps.Any(g => g < 0) || !Within(gaps, 2 * t))
        {
            return null;
        }

        bool aligned = rows.All(r => r.Length == rows[0].Length)
            && Enumerable.Range(0, rows[0].Length).All(j => Within(rows.Select(r => (double)r[j].Bounds.X), t));
        if (aligned)
        {
            return null;
        }

        // Each row but the last is full: the next row's first item would pass the content edge (padding mirrored from the left).
        Box frame = ctx.Container.Bounds;
        double contentRight = frame.Right - (rows[0][0].Bounds.X - frame.X);
        double gap = Median(gaps);
        if (!rows.Zip(rows.Skip(1)).All(p => p.First[^1].Bounds.Right + gap + p.Second[0].Bounds.Width > contentRight - t))
        {
            return null;
        }

        return Shape(ctx, id, ctx.Container, null, LayoutDirection.Horizontal, [.. all.Select(Item)], gap, 1 - Spread(gaps, t)) with { Kind = LayoutGroupKind.Flow };
    }

    // ---- groups ----------------------------------------------------------------------------------------------------------

    private static LayoutItem Item(VomElement e) => new(e.Id, null, e.Bounds);

    // True when every box overlaps a common band: rows (vertical = false) share y, columns (vertical = true) share x.
    private static bool SharedBand(Box[] boxes, bool vertical) => vertical
        ? boxes.Max(b => b.X) < boxes.Min(b => b.Right)
        : boxes.Max(b => b.Y) < boxes.Min(b => b.Bottom);

    // A row or stack: scored by its gaps, its overlaps and, for a row, how comparable its heights are.
    private static LayoutGroup Group(Context ctx, ElementId id, VomElement? container, ElementId? parent, LayoutDirection direction, LayoutItem[] items)
    {
        bool vertical = direction == LayoutDirection.Vertical;
        double[] gaps = [.. items.Zip(items.Skip(1), (a, b) => (double)(vertical ? b.Box.Y - a.Box.Bottom : b.Box.X - a.Box.Right))];
        double score = 1;
        if (gaps.Length > 0)
        {
            double[] open = [.. gaps.Where(g => g >= 0)];
            score -= Spread(open, ctx.Tolerance);
            score -= 0.7 * gaps.Count(g => g < 0) / gaps.Length;
        }

        if (!vertical && items.Length > 1)
        {
            double ratio = items.Max(i => i.Box.Height) / Math.Max(1, Median(items.Select(i => (double)i.Box.Height)));
            score -= Math.Min(0.15, Math.Max(0, ratio - ComparableHeights) * 0.05);
        }

        return Shape(ctx, id, container, parent, direction, items, gaps.Length == 0 ? 0 : Median(gaps.Where(g => g >= 0)), score);
    }

    // The loss for gaps that disagree beyond the tolerance: up to 0.5, relative to their median.
    private static double Spread(IReadOnlyList<double> gaps, double tolerance)
    {
        if (gaps.Count == 0)
        {
            return 0;
        }

        double median = Median(gaps);
        double spread = gaps.Select(g => Math.Max(0, Math.Abs(g - median) - tolerance)).Max();
        return Math.Min(0.5, spread / Math.Max(median + tolerance, 1) * 0.5);
    }

    private static LayoutGroup Shape(Context ctx, ElementId id, VomElement? container, ElementId? parent, LayoutDirection direction, LayoutItem[] items, double gap, double score)
    {
        Box bounds = items.Skip(1).Aggregate(items[0].Box, (u, i) => u.Union(i.Box));
        Box frame = container?.Bounds ?? bounds;
        (double, double, double, double) padding = container is null
            ? (0, 0, 0, 0)
            : (bounds.Y - frame.Y, frame.Right - bounds.Right, frame.Bottom - bounds.Bottom, bounds.X - frame.X);
        return new LayoutGroup(id, container?.Id, parent, direction, items, gap, padding,
            Cross(items, bounds, direction == LayoutDirection.Vertical, ctx.Tolerance), bounds, Scored(score));
    }

    private static Confidence Scored(double score)
    {
        score = Math.Round(Math.Clamp(score, 0, 1), 4);
        return new Confidence(score, score >= Confirmed ? ConfidenceState.Confirmed : score >= Probable ? ConfidenceState.Probable : ConfidenceState.Unknown);
    }

    // The cross-axis alignment most items share (at least half of them), against the group's own extent: both edges
    // (Stretch), the leading edge, the trailing edge, or the centre line. A column of left-aligned fields with one
    // centred logo is Start.
    private static CrossAlignment Cross(LayoutItem[] items, Box bounds, bool vertical, double tolerance)
    {
        if (items.Length < 2)
        {
            return CrossAlignment.Start;
        }

        (double Lead, double Trail, double Centre) Edges(Box b) => vertical
            ? (b.X, b.Right, b.X + (b.Width / 2.0))
            : (b.Y, b.Bottom, b.Y + (b.Height / 2.0));
        (double lead, double trail, double centre) = Edges(bounds);
        int starts = 0, ends = 0, stretched = 0, centred = 0;
        foreach (LayoutItem item in items)
        {
            (double l, double t, double c) = Edges(item.Box);
            bool s = Math.Abs(l - lead) <= tolerance, e = Math.Abs(t - trail) <= tolerance;
            starts += s ? 1 : 0;
            ends += e ? 1 : 0;
            stretched += s && e ? 1 : 0;
            centred += Math.Abs(c - centre) <= tolerance ? 1 : 0;
        }

        double half = items.Length / 2.0;
        return stretched == items.Length ? CrossAlignment.Stretch
            : starts >= half && starts >= ends && starts >= centred ? CrossAlignment.Start
            : ends >= half && ends >= centred ? CrossAlignment.End
            : centred >= half ? CrossAlignment.Center
            : CrossAlignment.None;
    }

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = [.. values.Order()];
        if (sorted.Length == 0)
        {
            return 0;
        }

        int mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }
}
