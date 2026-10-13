using Uxc.Core.Geometry;
using Uxc.Grammar.Features;
using Uxc.Grammar.Rules;
using Uxc.Primitives.Shapes;
using Uxc.Vom;

namespace Uxc.Containers;

/// <summary>A structural group proposed for container inference: its box, what proposed it, and its members.</summary>
/// <param name="Bounds">The union of its members (the inserted group adopts what it encloses).</param>
/// <param name="Generator">What proposed it: <c>pair</c>, <c>form</c>, <c>row</c>, <c>stack</c>, <c>box-grid</c> or <c>text-grid</c>.</param>
public sealed record GroupProposal(Box Bounds, string Generator);

/// <summary>
/// Proposes the structural groups that have no box of their own (tasks.md T114; FR-074–FR-079): groups that container rules
/// of kind <c>container</c> then score as inferred elements, as US3 proposes latent fields.
/// </summary>
/// <remarks>
/// <para>Lengths are in units of <see cref="XHeightUnit"/> page x-heights (the median text x-height), so 1× and 2× propose alike. Proposals are made among
/// the children of one element, so they nest the way the VOM does:</para>
/// <list type="bullet">
/// <item><b>pair</b>: a control-like box (at least 1.5 x-heights tall and 3 wide) with one text directly above it (within two
/// x-heights, left edges within half an x-height) or to its left (within three, across its height), and any text within 2.5
/// x-heights under it on its left edge that labels no other control and is not set larger than its label (help text, FR-105:
/// small print; body text after a form is larger).</item>
/// <item><b>form</b>: two or more pairs on one left edge, stacked with gaps of at most four x-heights, with the boxes (a
/// button row) that follow within four x-heights inside their span.</item>
/// <item><b>row</b>: two or more items (text or boxes) sharing a vertical centre (within 35 % of the taller), of comparable
/// height (at most twice), with gaps of at most six x-heights, together with a thin rule under them that spans them; items
/// standing on such a rule (tabs) sit centred in boxes ending at it, so the group starts as far above them as the rule lies
/// below them.</item>
/// <item><b>stack</b>: two or more boxes on one left edge and of one width (within 5 %), with gaps of at most two
/// x-heights.</item>
/// <item><b>box-grid</b>: four or more boxes of one size (within 10 %) in at least two rows and two aligned columns.</item>
/// <item><b>text-grid</b> (over the whole page): two or more consecutive rows (at most four line heights apart: a header row
/// is taller) of at least two texts each whose cells share left or right edges with the previous row, widened to the row
/// bands drawn behind them.</item>
/// </list>
/// <para>Proposals that repeat another's box (IoU ≥ 0.95) are dropped; the order is deterministic.</para>
/// </remarks>
public sealed class GroupProposer
{
    /// <summary>
    /// The length unit of the thresholds below, in text-line x-heights. They were set on the primitive x-height, which touching
    /// letters inflated to about 1.4 true x-heights on the goldens (FU-5); measured on the true x-height since, they keep that
    /// unit, so a form's 3.4-unit gaps stay inside its four.
    /// </summary>
    public const double XHeightUnit = 1.4;

    /// <summary>Proposes the groups of <paramref name="context"/>, in a deterministic order.</summary>
    public IReadOnlyList<GroupProposal> Propose(InferenceContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Uxc.Vom.Vom vom = context.Vom;
        double x = Math.Max(vom.ScaleFactor, XHeightUnit * context.Scale(vom.Root.Id, RelativeTo.FontXHeight));
        List<GroupProposal> found = [];

        foreach (VomElement parent in vom.Elements.OrderBy(e => e.Id))
        {
            VomElement[] kids = [.. context.Children(parent).Where(k => Math.Max(k.Bounds.Width, k.Bounds.Height) > 0.5 * x).OrderBy(k => k.Id)];
            if (kids.Length < 2)
            {
                continue;
            }

            List<(Box Box, VomElement Control)> pairs = Pairs(kids, x, vom.ScaleFactor);
            found.AddRange(pairs.Select(p => new GroupProposal(p.Box, "pair")));
            found.AddRange(Forms(pairs, kids, x).Select(b => new GroupProposal(b, "form")));
            found.AddRange(Rows(kids, x).Select(b => new GroupProposal(b, "row")));
            found.AddRange(Stacks(kids, x).Select(b => new GroupProposal(b, "stack")));
            if (BoxGrid(kids, x) is Box grid)
            {
                found.Add(new GroupProposal(grid, "box-grid"));
            }
        }

        found.AddRange(TextGrids(context, x).Select(b => new GroupProposal(b, "text-grid")));

        List<GroupProposal> unique = [];
        foreach (GroupProposal p in found)
        {
            if (!unique.Any(u => u.Bounds.IoU(p.Bounds) >= 0.95))
            {
                unique.Add(p);
            }
        }

        return unique;
    }

    private static bool IsText(VomElement e) => e.PrimitiveType == PrimitiveType.TextRegion;

    private static bool IsControlBox(VomElement e, double x) => !IsText(e) && e.Bounds.Height >= 1.5 * x && e.Bounds.Width >= 3 * x;

    private static Box Union(IEnumerable<Box> boxes) => boxes.Aggregate((a, b) => a.Union(b));

    // Label–control pairs (with help text under the control: any text there that labels no other control).
    private static List<(Box Box, VomElement Control)> Pairs(VomElement[] kids, double x, double sf)
    {
        VomElement[] texts = [.. kids.Where(IsText)];
        List<(VomElement Box, VomElement Label)> labelled = [];
        foreach (VomElement box in kids.Where(k => IsControlBox(k, x)))
        {
            Box b = box.Bounds;
            VomElement? label = texts.Where(t => t.Bounds.Bottom <= b.Y + sf && b.Y - t.Bounds.Bottom <= 2 * x && Math.Abs(t.Bounds.X - b.X) <= 0.5 * x)
                .OrderBy(t => b.Y - t.Bounds.Bottom).ThenBy(t => t.Id).FirstOrDefault()
                ?? texts.Where(t => t.Bounds.Right <= b.X && b.X - t.Bounds.Right <= 3 * x && t.Bounds.Y + (t.Bounds.Height / 2.0) is var cy && cy >= b.Y && cy <= b.Bottom)
                .OrderBy(t => b.X - t.Bounds.Right).ThenBy(t => t.Id).FirstOrDefault();
            if (label is not null)
            {
                labelled.Add((box, label));
            }
        }

        HashSet<VomElement> labels = [.. labelled.Select(l => l.Label)];
        return [.. labelled.Select(l =>
        {
            Box b = l.Box.Bounds;
            // Help text is small print: never set larger than the field's label (body text after a form is).
            double labelX = l.Label.Text?.XHeight ?? double.MaxValue;
            IEnumerable<Box> help = texts.Where(t => !labels.Contains(t) && t.Bounds.Y >= b.Bottom && t.Bounds.Y - b.Bottom <= 2.5 * x && Math.Abs(t.Bounds.X - b.X) <= 0.5 * x
                && (t.Text?.XHeight ?? 0) <= labelX).Select(t => t.Bounds);
            return (Union([l.Label.Bounds, b, .. help]), l.Box);
        })];
    }

    // Stacked pairs on one left edge, with the button rows that follow them.
    private static IEnumerable<Box> Forms(List<(Box Box, VomElement Control)> pairs, VomElement[] kids, double x)
    {
        foreach (IGrouping<int, (Box Box, VomElement Control)> column in pairs.GroupBy(p => (int)Math.Round(p.Box.X / Math.Max(1, 0.5 * x))))
        {
            (Box Box, VomElement Control)[] stacked = [.. column.OrderBy(p => p.Box.Y)];
            List<Box> run = [stacked[0].Box];
            for (int i = 1; i <= stacked.Length; i++)
            {
                if (i < stacked.Length && stacked[i].Box.Y - run[^1].Bottom <= 4 * x && stacked[i].Box.Y >= run[^1].Bottom - x)
                {
                    run.Add(stacked[i].Box);
                    continue;
                }

                if (run.Count >= 2)
                {
                    Box form = Union(run);
                    HashSet<VomElement> used = [.. pairs.Select(p => p.Control)];
                    bool grew = true;
                    while (grew)
                    {
                        grew = false;
                        foreach (VomElement k in kids.Where(k => !IsText(k) && !used.Contains(k) && k.Bounds.Y >= form.Bottom - x && k.Bounds.Y - form.Bottom <= 4 * x
                            && k.Bounds.X >= form.X - (0.5 * x) && k.Bounds.Right <= form.Right + (0.5 * x)).OrderBy(k => k.Id))
                        {
                            form = form.Union(k.Bounds);
                            used.Add(k);
                            grew = true;
                        }
                    }

                    yield return form;
                }

                if (i < stacked.Length)
                {
                    run = [stacked[i].Box];
                }
            }
        }
    }

    // Items sharing a row, with a thin rule under them.
    private static IEnumerable<Box> Rows(VomElement[] kids, double x)
    {
        VomElement[] items = [.. kids.Where(k => IsText(k) || Math.Min(k.Bounds.Width, k.Bounds.Height) > 0.5 * x)];
        VomElement[] thin = [.. kids.Where(k => !IsText(k) && Math.Min(k.Bounds.Width, k.Bounds.Height) <= 0.5 * x)];
        HashSet<VomElement> placed = [];
        foreach (VomElement seed in items.OrderBy(i => i.Bounds.Y + (i.Bounds.Height / 2.0)).ThenBy(i => i.Bounds.X).ThenBy(i => i.Id))
        {
            if (placed.Contains(seed))
            {
                continue;
            }

            double cy = seed.Bounds.Y + (seed.Bounds.Height / 2.0);
            VomElement[] row = [.. items.Where(i => !placed.Contains(i)
                    && Math.Abs(i.Bounds.Y + (i.Bounds.Height / 2.0) - cy) <= 0.35 * Math.Max(i.Bounds.Height, seed.Bounds.Height)
                    && Math.Max(i.Bounds.Height, seed.Bounds.Height) <= 2 * Math.Min(i.Bounds.Height, seed.Bounds.Height))
                .OrderBy(i => i.Bounds.X).ThenBy(i => i.Id)];
            List<VomElement> run = [];
            foreach (VomElement i in row)
            {
                if (run.Count > 0 && i.Bounds.X - run[^1].Bounds.Right > 6 * x)
                {
                    if (Emit(run) is Box b)
                    {
                        yield return b;
                    }

                    run = [];
                }

                run.Add(i);
                placed.Add(i);
            }

            if (Emit(run) is Box last)
            {
                yield return last;
            }
        }

        Box? Emit(List<VomElement> run)
        {
            if (run.Count < 2)
            {
                return null;
            }

            Box span = Union(run.Select(r => r.Bounds));
            Box[] rules = [.. thin.Where(l => l.Bounds.Y >= span.Bottom - x && l.Bounds.Y - span.Bottom <= 2 * x && l.Bounds.X <= span.X && l.Bounds.Right >= span.Right
                || (l.Bounds.X >= span.X && l.Bounds.Right <= span.Right && l.Bounds.Y >= span.Y && l.Bounds.Bottom <= span.Bottom + (2 * x))).Select(l => l.Bounds)];
            Box group = Union([span, .. rules]);

            // Items standing on a rule (tabs) sit centred in boxes that end at it: the group starts as far above them as
            // the rule lies below them.
            Box? spanning = rules.Where(l => l.Width >= span.Width && l.Y >= span.Bottom - x).Select(l => (Box?)l).FirstOrDefault();
            if (spanning is Box rule && rule.Y > span.Bottom)
            {
                int top = Math.Max(0, span.Y - (rule.Y - span.Bottom));
                group = group.Union(new Box(group.X, top, group.Width, 1));
            }

            return group;
        }
    }

    // Boxes of one width on one left edge, closely stacked.
    private static IEnumerable<Box> Stacks(VomElement[] kids, double x)
    {
        VomElement[] boxes = [.. kids.Where(k => !IsText(k) && k.Bounds.Height >= 1.5 * x).OrderBy(k => k.Bounds.Y).ThenBy(k => k.Id)];
        HashSet<VomElement> placed = [];
        foreach (VomElement seed in boxes)
        {
            if (placed.Contains(seed))
            {
                continue;
            }

            List<VomElement> run = [seed];
            foreach (VomElement b in boxes.Where(b => b.Bounds.Y > seed.Bounds.Y && !placed.Contains(b)))
            {
                VomElement last = run[^1];
                if (Math.Abs(b.Bounds.X - seed.Bounds.X) <= 0.5 * x && Math.Abs(b.Bounds.Width - seed.Bounds.Width) <= 0.05 * seed.Bounds.Width
                    && b.Bounds.Y >= last.Bounds.Bottom - x && b.Bounds.Y - last.Bounds.Bottom <= 2 * x)
                {
                    run.Add(b);
                }
            }

            if (run.Count >= 2)
            {
                placed.UnionWith(run);
                yield return Union(run.Select(r => r.Bounds));
            }
        }
    }

    // Four or more boxes of one size in aligned rows and columns.
    private static Box? BoxGrid(VomElement[] kids, double x)
    {
        VomElement[] boxes = [.. kids.Where(k => !IsText(k) && k.Bounds.Height >= 1.5 * x)];
        static bool Same(Box a, Box b) => Math.Abs(a.Width - b.Width) <= 0.1 * Math.Max(a.Width, b.Width) && Math.Abs(a.Height - b.Height) <= 0.1 * Math.Max(a.Height, b.Height);
        VomElement[] cluster = boxes.Select(b => boxes.Where(o => Same(o.Bounds, b.Bounds)).ToArray()).OrderByDescending(c => c.Length).ThenBy(c => c[0].Id).FirstOrDefault() ?? [];
        if (cluster.Length < 4)
        {
            return null;
        }

        int rows = cluster.Select(c => (int)Math.Round(c.Bounds.Y / x)).Distinct().Count();
        int columns = cluster.Select(c => (int)Math.Round(c.Bounds.X / x)).Distinct().Count();
        return rows >= 2 && columns >= 2 && rows * columns <= cluster.Length * 2 ? Union(cluster.Select(c => c.Bounds)) : null;
    }

    // Rows of aligned text cells (tables), widened to the row bands drawn behind them.
    private static IEnumerable<Box> TextGrids(InferenceContext context, double x)
    {
        VomElement[] texts = [.. context.Vom.Elements.Where(IsText).OrderBy(t => t.Bounds.Y + (t.Bounds.Height / 2.0)).ThenBy(t => t.Bounds.X)];
        if (texts.Length < 4)
        {
            yield break;
        }

        double medianHeight = texts.Select(t => (double)t.Bounds.Height).Order().ElementAt(texts.Length / 2);
        List<List<VomElement>> rows = [];
        foreach (VomElement t in texts)
        {
            double cy = t.Bounds.Y + (t.Bounds.Height / 2.0);
            if (rows.Count > 0 && Math.Abs(cy - rows[^1].Average(r => r.Bounds.Y + (r.Bounds.Height / 2.0))) <= 0.5 * medianHeight)
            {
                rows[^1].Add(t);
            }
            else
            {
                rows.Add([t]);
            }
        }

        bool Aligned(List<VomElement> a, List<VomElement> b) =>
            b.Count(c => a.Any(o => Math.Abs(o.Bounds.X - c.Bounds.X) <= 0.5 * x || Math.Abs(o.Bounds.Right - c.Bounds.Right) <= 0.5 * x)) >= Math.Max(2, 0.6 * b.Count);

        List<List<VomElement>> run = [];
        for (int i = 0; i <= rows.Count; i++)
        {
            bool continues = i < rows.Count && rows[i].Count >= 2 && run.Count > 0
                && rows[i].Min(r => r.Bounds.Y) - run[^1].Max(r => r.Bounds.Bottom) <= 4 * medianHeight && Aligned(run[^1], rows[i]);
            if (continues)
            {
                run.Add(rows[i]);
                continue;
            }

            if (run.Count >= 2)
            {
                Box cells = Union(run.SelectMany(r => r).Select(r => r.Bounds));
                double pitch = (cells.Height - medianHeight) / Math.Max(1, run.Count - 1);
                IEnumerable<Box> bands = context.Vom.Elements.Where(e => !IsText(e) && e.Id != context.Vom.Root.Id
                    && e.Bounds.Width >= 0.9 * cells.Width && e.Bounds.Width <= 1.5 * cells.Width
                    && e.Bounds.Y >= cells.Y - pitch && e.Bounds.Bottom <= cells.Bottom + pitch).Select(e => e.Bounds);
                yield return Union([cells, .. bands]);
            }

            run = i < rows.Count && rows[i].Count >= 2 ? [rows[i]] : [];
        }
    }
}
