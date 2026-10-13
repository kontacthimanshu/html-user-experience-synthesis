using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Grammar.Features.Controls;
using Uxc.Grammar.Features.Text;
using Uxc.Primitives.Shapes;
using Uxc.Vom;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Containers;

// The container features (tasks.md T110; constitution § Container Recognition: contained child regions, padding, shared
// background, shared border, shadow, title placement, repeated child arrangement, alignment, whitespace enclosure; FR-074–
// FR-079, FR-107–FR-109). They judge a candidate container by what it holds and where it sits, never by its size alone
// (FR-077). A container may be a drawn box or an inferred group spanning its members (T114); lengths are relative to the
// local x-height, so 1× and 2× score alike.

/// <summary>Shared measurements for the container features.</summary>
internal static class ContainerMeasure
{
    /// <summary>
    /// The elements <paramref name="e"/> holds directly, in id order, without its outline: anti-aliasing specks, and thin
    /// pieces (at most two device px thick) hugging its edges, which is how a 1 px outline around a rounded or pill shape, or
    /// the 1 px row of fill between a border and a band, is detected. A single box child filling at least 85 % of it is its
    /// inner surface (the fill inside a border, kept apart from the ring), and its members are read instead. So is a surface
    /// split into pieces (<see cref="SplitSurface"/>): the members of every piece, without what lies on top of the pieces.
    /// </summary>
    public static IReadOnlyList<VomElement> Members(VomElement e, InferenceContext c)
    {
        VomElement[] members = [.. c.Children(e).Where(k => !IsEdgeArtefact(e, k) && !IsOutlinePiece(e, k, c)).OrderBy(k => k.Id)];
        if (InnerSurface(e, members) is VomElement inner)
        {
            return Members(inner, c);
        }

        return SplitSurface(e, members, c) is { } pieces ? [.. pieces.SelectMany(piece => Members(piece, c)).OrderBy(k => k.Id)] : members;
    }

    /// <summary>
    /// The pieces of an inner surface split by a rule across it (T215; a card's body and its footer, apart from the ring around
    /// them) of a drawn element: two or more solid (not hollow) box members of one fill, each spanning the element's width
    /// (within two device px of both sides), stacked without overlap and at most two device px apart (the rule between them),
    /// together covering at least 85 % of it. Every other member must lie on a piece (an overlay such as a corner ribbon, not
    /// content). Null when the members are no such surface: an inferred group of cards is no split surface.
    /// </summary>
    public static IReadOnlyList<VomElement>? SplitSurface(VomElement e, IReadOnlyList<VomElement> members, InferenceContext c)
    {
        if (e.BoundaryKind != Uxc.Primitives.BoundaryKind.Explicit)
        {
            return null;
        }

        double near = 2 * c.Vom.ScaleFactor;
        Box b = e.Bounds;
        VomElement[] pieces = [.. members.Where(k => !IsText(k) && !k.Hollow && k.Fill is not null && Math.Abs(k.Bounds.X - b.X) <= near && Math.Abs(b.Right - k.Bounds.Right) <= near)
            .OrderBy(k => k.Bounds.Y)];
        if (pieces.Length < 2 || pieces.Any(k => ContainerMeasure.Differ(k.Fill!.Value, pieces[0].Fill!.Value))
            || pieces.Zip(pieces.Skip(1)).Any(p => p.Second.Bounds.Y < p.First.Bounds.Bottom || p.Second.Bounds.Y - p.First.Bounds.Bottom > near)
            || pieces.Sum(k => (double)k.Bounds.Area) < 0.85 * b.Area
            || members.Except(pieces).Any(k => !pieces.Any(piece => piece.Bounds.Contains(k.Bounds))))
        {
            return null;
        }

        return pieces;
    }

    /// <summary>
    /// A thin non-text piece (at most two device px thick) within two device px of an edge of a drawn <paramref name="e"/>. An
    /// inferred group draws no outline: a rule along its edge (under a row of tabs) is a member.
    /// </summary>
    public static bool IsOutlinePiece(VomElement e, VomElement k, InferenceContext c)
    {
        if (e.BoundaryKind != Uxc.Primitives.BoundaryKind.Explicit)
        {
            return false;
        }

        double near = 2 * c.Vom.ScaleFactor;
        Box b = e.Bounds, o = k.Bounds;
        return !IsText(k) && Math.Min(o.Width, o.Height) <= near
            && (o.Y - b.Y <= near || b.Bottom - o.Bottom <= near || o.X - b.X <= near || b.Right - o.Right <= near);
    }

    // The single box child filling at least 85 % of the element, if any.
    private static VomElement? InnerSurface(VomElement e, VomElement[] members) =>
        members.Length == 1 && !IsText(members[0]) && members[0].Bounds.Area >= 0.85 * e.Bounds.Area ? members[0] : null;

    /// <summary>The fill the members sit on: the inner surface's (or its first piece's), else the element's own.</summary>
    public static Color? Surface(VomElement e, InferenceContext c)
    {
        VomElement[] members = [.. c.Children(e).Where(k => !IsEdgeArtefact(e, k) && !IsOutlinePiece(e, k, c))];
        return InnerSurface(e, members) is VomElement inner ? Surface(inner, c)
            : SplitSurface(e, members, c) is { } pieces ? Surface(pieces[0], c)
            : EffectiveFill(e, c);
    }

    /// <summary>
    /// The label and control of a label–control pair among <paramref name="members"/>: the one box, and the one text directly
    /// above it (left edges within half a scale unit) or to its left (overlapping it vertically); text below it (help) is
    /// allowed. The gap between them in px, or null when there is no such pair.
    /// </summary>
    public static (VomElement Label, VomElement Control, double Gap)? Pair(IReadOnlyList<VomElement> members, double scale, InferenceContext c)
    {
        VomElement[] boxes = [.. members.Where(m => !IsText(m))];
        if (boxes.Length != 1)
        {
            return null;
        }

        VomElement control = boxes[0];
        double tolerance = Math.Max(c.Vom.ScaleFactor, 0.5 * scale);
        VomElement[] above = [.. members.Where(m => IsText(m) && m.Bounds.Bottom <= control.Bounds.Y + c.Vom.ScaleFactor && Math.Abs(m.Bounds.X - control.Bounds.X) <= tolerance)];
        VomElement[] left = [.. members.Where(m => IsText(m) && m.Bounds.Right <= control.Bounds.X && m.Bounds.Y < control.Bounds.Bottom && m.Bounds.Bottom > control.Bounds.Y)];
        return (above.Length, left.Length) switch
        {
            (1, 0) => (above[0], control, control.Bounds.Y - above[0].Bounds.Bottom),
            (0, 1) => (left[0], control, control.Bounds.X - left[0].Bounds.Right),
            _ => null,
        };
    }

    /// <summary>Every text element below <paramref name="e"/>, at any depth, in id order.</summary>
    public static IReadOnlyList<VomElement> TextBelow(VomElement e, InferenceContext c)
    {
        List<VomElement> found = [];
        Stack<VomElement> todo = new(c.Children(e));
        while (todo.TryPop(out VomElement? k))
        {
            if (IsText(k))
            {
                found.Add(k);
            }

            foreach (VomElement g in c.Children(k))
            {
                todo.Push(g);
            }
        }

        return [.. found.OrderBy(t => t.Id)];
    }

    /// <summary>
    /// <paramref name="items"/> grouped into rows by vertical centre: an item starts a new row when its centre lies below the
    /// current row's mean centre by more than half the median item height. Rows top to bottom, items left to right.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<VomElement>> Rows(IEnumerable<VomElement> items)
    {
        VomElement[] sorted = [.. items.OrderBy(i => i.Bounds.Y + (i.Bounds.Height / 2.0)).ThenBy(i => i.Bounds.X).ThenBy(i => i.Id)];
        if (sorted.Length == 0)
        {
            return [];
        }

        double half = sorted.Select(i => (double)i.Bounds.Height).Order().ElementAt(sorted.Length / 2) / 2;
        List<List<VomElement>> rows = [];
        foreach (VomElement i in sorted)
        {
            double centre = i.Bounds.Y + (i.Bounds.Height / 2.0);
            if (rows.Count > 0 && centre - rows[^1].Average(r => r.Bounds.Y + (r.Bounds.Height / 2.0)) <= half)
            {
                rows[^1].Add(i);
            }
            else
            {
                rows.Add([i]);
            }
        }

        return [.. rows.Select(r => (IReadOnlyList<VomElement>)[.. r.OrderBy(i => i.Bounds.X).ThenBy(i => i.Id)])];
    }

    /// <summary>
    /// The cells a row/column structure is judged on: the box members holding content when those of one size lie side by side
    /// (cards in a grid, or a single row of cards, which is then one row and no grid: the text inside the cards does not make
    /// one, T120), else every text below the element (a table's cells; its rules and stacked stripes hold no cell of their own).
    /// </summary>
    public static IReadOnlyList<VomElement> Cells(VomElement e, InferenceContext c)
    {
        VomElement[] boxes = [.. Members(e, c).Where(m => !IsText(m) && Members(m, c).Count > 0)];
        VomElement[] cluster = Largest(boxes);
        return cluster.Length >= 2 && Rows(cluster).Any(r => r.Count >= 2) ? cluster : TextBelow(e, c);
    }

    /// <summary>The largest group of elements of one size (width and height within 10 %), first by id on ties.</summary>
    public static VomElement[] Largest(IReadOnlyList<VomElement> items)
    {
        static bool Same(Box a, Box b) =>
            Math.Abs(a.Width - b.Width) <= 0.1 * Math.Max(a.Width, b.Width) && Math.Abs(a.Height - b.Height) <= 0.1 * Math.Max(a.Height, b.Height);

        return items.Select(i => items.Where(o => Same(i.Bounds, o.Bounds)).ToArray())
            .OrderByDescending(g => g.Length).ThenBy(g => g[0].Id).FirstOrDefault() ?? [];
    }

    /// <summary>The colour behind a row of text: the pixel 3 device px left of its first item, at its vertical centre.</summary>
    public static Color? RowBackground(IReadOnlyList<VomElement> row, VomElement container, InferenceContext c)
    {
        if (c.Pixels is not PixelMatrix m)
        {
            return null;
        }

        VomElement first = row[0];
        int x = Math.Max(container.Bounds.X, first.Bounds.X - (int)Math.Ceiling(3 * c.Vom.ScaleFactor));
        int y = first.Bounds.Y + (first.Bounds.Height / 2);
        return m.Contains(x, y) ? ControlPixels.At(m, x, y) : null;
    }

    /// <summary>Whether two colours are visibly different (ΔE00 above 2).</summary>
    public static bool Differ(Color a, Color b) => ControlPixels.Distance(a, b) > 2;

    /// <summary>
    /// Whether two row backgrounds differ at all (ΔE00 above 0.5): table stripes are often subtle (#F8F9FA on white is about
    /// one ΔE00), well below what separates two fills.
    /// </summary>
    public static bool Shade(Color a, Color b) => ControlPixels.Distance(a, b) > 0.5;

    /// <summary>
    /// Whether the first row of text stands apart from the second: a different background behind it (<see cref="Shade"/>), a
    /// heavier rule under it than under the second (a header's 2 px rule over 1 px row rules), or heavier strokes (1.25×).
    /// </summary>
    public static (bool Distinct, string Detail) HeaderRow(IReadOnlyList<IReadOnlyList<VomElement>> rows, VomElement container, InferenceContext c)
    {
        if (rows.Count < 2)
        {
            return (false, "fewer than two rows of text");
        }

        Color? first = RowBackground(rows[0], container, c), second = RowBackground(rows[1], container, c);
        if (first is Color a && second is Color b && Shade(a, b))
        {
            return (true, $"header background {a} against {b}");
        }

        int Rule(int top, int bottom) => Members(container, c).Where(m => !IsText(m) && m.Bounds.Height <= 3 * c.Vom.ScaleFactor && m.Bounds.Y >= top && m.Bounds.Bottom <= bottom)
            .Select(m => m.Bounds.Height).DefaultIfEmpty(0).Max();
        int r0 = Rule(rows[0].Max(t => t.Bounds.Bottom), rows[1].Min(t => t.Bounds.Y));
        int r1 = rows.Count >= 3 ? Rule(rows[1].Max(t => t.Bounds.Bottom), rows[2].Min(t => t.Bounds.Y)) : 0;
        if (r0 > 0 && r1 > 0 && r0 > r1)
        {
            return (true, $"a {r0}px rule under the header over {r1}px rules under the rows");
        }

        static double Stroke(IReadOnlyList<VomElement> row) => row.Where(t => t.Text is { StrokeWidth: > 0 }).Select(t => t.Text!.StrokeWidth).DefaultIfEmpty(0).Average();
        double heavy = Stroke(rows[1]) > 0 ? Stroke(rows[0]) / Stroke(rows[1]) : 1;
        return heavy >= 1.25 ? (true, $"header strokes ×{F(heavy)} the next row's") : (false, $"the first row is like the second (background {first}, strokes ×{F(heavy)})");
    }
}

/// <summary>
/// <c>containsChildRegions</c>: what the candidate holds (FR-077: size alone is never enough). Nothing scores 0, one element
/// 0.5, two or more 1.
/// </summary>
public sealed class ContainsChildRegionsFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "containsChildRegions";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        int n = ContainerMeasure.Members(element, context).Count;
        return new(n switch { 0 => 0, 1 => 0.5, _ => 1 }, $"holds {n} element{(n == 1 ? "" : "s")}");
    }
}

/// <summary>
/// <c>uniformInnerPadding</c>: the content (its members' union) keeps its distance from the left, top and bottom edges (the
/// right edge follows the text): the smallest of the three insets from 0 → 0 to one scale unit → 1, times the evenness of
/// the top and bottom insets (smaller over larger, 0.2 → 0 to 0.5 → 1; the left inset of a rounded or pill shape is large
/// by design).
/// </summary>
public sealed class UniformInnerPaddingFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "uniformInnerPadding";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        IReadOnlyList<VomElement> members = ContainerMeasure.Members(element, context);
        if (members.Count == 0)
        {
            return new(0, "holds nothing");
        }

        Box content = members.Skip(1).Aggregate(members[0].Bounds, (u, m) => u.Union(m.Bounds));
        double scale = Scale(element, context, parameters);
        (double x, double y, _, double bottom) = Content(element);
        double left = content.X - x, top = content.Y - y, below = bottom - content.Bottom;
        double least = Math.Max(0, Math.Min(left, Math.Min(top, below))), most = Math.Max(top, below);
        double value = Ramp(least / scale, 0, 1) * (most <= 0 ? 0 : Ramp(Math.Min(top, below) / most, 0.2, 0.5));
        return new(value, $"insets left {F(left)}, top {F(top)}, bottom {F(below)}px; smallest {F(least / scale)}× {Unit(parameters)}");
    }
}

/// <summary><c>sharedBackground</c>: the candidate's own fill differs from what surrounds it (ΔE00 above 2): its members share it.</summary>
public sealed class SharedBackgroundFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "sharedBackground";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (EffectiveFill(element, context) is not Color fill)
        {
            return new(0, "no fill");
        }

        Color around = context.Parent(element) is VomElement p && EffectiveFill(p, context) is Color pf ? pf : ControlPixels.Around(element, context);
        bool own = ContainerMeasure.Differ(fill, around);
        return new(own ? 1 : 0, $"fill {fill} against {around} (ΔE00 {F(ControlPixels.Distance(fill, around))})");
    }
}

/// <summary>
/// <c>sharedBorder</c>: a border ring, the candidate's own outline, or thin outline pieces along at least two of its edges,
/// inside it or hugging it from outside (a 1 px outline around a pill is detected as its straight runs, apart from the fill
/// they enclose), enclose the members: 1, else 0.
/// </summary>
public sealed class SharedBorderFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "sharedBorder";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (element.Border is { } b)
        {
            return new(1, $"border {b.Color}");
        }

        if (element.Hollow)
        {
            return new(1, $"an outline {element.Fill}");
        }

        Color? surface = ContainerMeasure.Surface(element, context);
        double near = 2 * context.Vom.ScaleFactor;
        Box box = element.Bounds;
        bool Hugs(VomElement k)
        {
            Box o = k.Bounds;
            bool alongX = o.X < box.Right && o.Right > box.X, alongY = o.Y < box.Bottom && o.Bottom > box.Y;
            return !IsText(k) && Math.Min(o.Width, o.Height) <= near
                && ((alongX && (Math.Abs(o.Bottom - box.Y) <= near || Math.Abs(o.Y - box.Bottom) <= near))
                    || (alongY && (Math.Abs(o.Right - box.X) <= near || Math.Abs(o.X - box.Right) <= near)));
        }

        VomElement[] pieces = [.. context.Children(element).Where(k => ContainerMeasure.IsOutlinePiece(element, k, context)).Concat(context.Siblings(element).Where(Hugs))
            .Where(k => EffectiveFill(k, context) is Color f && (surface is not Color s || ContainerMeasure.Differ(f, s)))];
        return pieces.Length >= 2 ? new(1, $"{pieces.Length} outline pieces along its edges") : new(0, "no border");
    }
}

/// <summary><c>hasShadow</c>: a drop shadow around the candidate (read by boundary analysis from the raw pixels): 1, else 0.</summary>
public sealed class HasShadowFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "hasShadow";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters) =>
        element.Shadow.Count > 0
            ? new(1, $"shadow dy {F(element.Shadow[0].Dy)}, blur {F(element.Shadow[0].Blur)}")
            : new(0, "no shadow");
}

/// <summary>
/// <c>titleAtTop</c>: the topmost member (under an eyebrow leading it) is a line of text alone on its row (or a band holding one, as a panel header), with
/// content below it: its left edge aligned with something below scores 0.4, its size against the other text (x-height ratio
/// 1.0 → 0 to 1.4 → 1) 0.6.
/// </summary>
public sealed class TitleAtTopFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "titleAtTop";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        VomElement[] members = [.. ContainerMeasure.Members(element, context).OrderBy(m => m.Bounds.Y).ThenBy(m => m.Bounds.X)];
        if (members.Length < 2)
        {
            return new(0, "no title over content");
        }

        // An eyebrow (a small line leading a heading, T215) is not the title: the heading under it is.
        int lead = members.Length >= 3 && IsText(members[0]) && IsText(members[1])
            && new PrecedesHeadingFeature().Evaluate(members[0], context, parameters).Value >= 0.5 ? 1 : 0;
        VomElement top = members[lead];
        VomElement? title = IsText(top) ? top : ContainerMeasure.Members(top, context).Where(IsText).OrderBy(t => t.Bounds.Y).FirstOrDefault();
        if (title is null)
        {
            return new(0, $"{top.Id} at the top is no text");
        }

        VomElement[] below = [.. members.Skip(lead + 1)];
        if (below.Any(m => m.Bounds.Y < top.Bounds.Bottom - (top.Bounds.Height / 2.0)))
        {
            return new(0, $"{title.Id} shares its row");
        }

        double scale = Scale(element, context, parameters), tolerance = Math.Max(context.Vom.ScaleFactor, 0.5 * scale);
        bool aligned = below.Any(m => Math.Abs(m.Bounds.X - title.Bounds.X) <= tolerance)
            || ContainerMeasure.TextBelow(element, context).Any(t => t.Id != title.Id && t.Bounds.Y > title.Bounds.Bottom && Math.Abs(t.Bounds.X - title.Bounds.X) <= tolerance);
        double[] others = [.. ContainerMeasure.TextBelow(element, context).Where(t => t.Id != title.Id && t.Text is { XHeight: > 0 }).Select(t => t.Text!.XHeight).Order()];
        double ratio = others.Length == 0 || title.Text is not { XHeight: > 0 } own ? 1 : own.XHeight / others[others.Length / 2];
        double value = (aligned ? 0.4 : 0) + (0.6 * Ramp(ratio, 1.0, 1.4));
        return new(value, $"{title.Id} on top, {(aligned ? "aligned with" : "not aligned with")} the content below, x-height ×{F(ratio)} the other text");
    }
}

/// <summary>
/// <c>repeatedChildArrangement</c>: members repeat (FR-078): the largest set of one size (box members when two or more, else
/// text; thin rules are not members that repeat): three or more score 1, two 0.5, none 0.
/// </summary>
public sealed class RepeatedChildArrangementFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "repeatedChildArrangement";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        IReadOnlyList<VomElement> members = ContainerMeasure.Members(element, context);
        double scale = Scale(element, context, parameters);
        VomElement[] boxes = [.. members.Where(m => !IsText(m) && Math.Min(m.Bounds.Width, m.Bounds.Height) > 0.5 * scale)];   // not rules
        VomElement[] group = ContainerMeasure.Largest(boxes.Length >= 2 ? boxes : [.. members.Where(IsText)]);
        double value = group.Length switch { >= 3 => 1, 2 => 0.5, _ => 0 };
        return new(value, $"{group.Length} members of one size ({(boxes.Length >= 2 ? "boxes" : "text")})");
    }
}

/// <summary>
/// <c>whitespaceEnclosure</c>: whitespace on every side: the smallest gap to a sibling beside it (overlapping it across that
/// side), or to its parent's edge, from 0 → 0 to 1.5 scale units → 1.
/// </summary>
public sealed class WhitespaceEnclosureFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "whitespaceEnclosure";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        Box b = element.Bounds;
        Box frame = context.Parent(element) is VomElement p ? p.Bounds : new Box(0, 0, context.Vom.Width, context.Vom.Height);
        double left = b.X - frame.X, right = frame.Right - b.Right, top = b.Y - frame.Y, bottom = frame.Bottom - b.Bottom;
        foreach (VomElement s in context.Siblings(element).Where(s => s.Bounds.IoU(b) == 0 && !IsEdgeArtefact(element, s)))
        {
            Box o = s.Bounds;
            bool acrossRows = o.Y < b.Bottom && o.Bottom > b.Y, acrossColumns = o.X < b.Right && o.Right > b.X;
            if (acrossRows && o.Right <= b.X)
            {
                left = Math.Min(left, b.X - o.Right);
            }
            else if (acrossRows && o.X >= b.Right)
            {
                right = Math.Min(right, o.X - b.Right);
            }
            else if (acrossColumns && o.Bottom <= b.Y)
            {
                top = Math.Min(top, b.Y - o.Bottom);
            }
            else if (acrossColumns && o.Y >= b.Bottom)
            {
                bottom = Math.Min(bottom, o.Y - b.Bottom);
            }
        }

        double scale = Scale(element, context, parameters), least = Math.Max(0, Math.Min(Math.Min(left, right), Math.Min(top, bottom)));
        return new(Ramp(least / scale, 0, 1.5), $"gaps left {F(left)}, right {F(right)}, top {F(top)}, bottom {F(bottom)}px; smallest {F(least / scale)}× {Unit(parameters)}");
    }
}

/// <summary>
/// <c>spansPageWidthTop</c> (a navbar): at least 95 % of the page width (70 % → 0), at the top (within 2 % of the height; 10 % →
/// 0), and a bar (at most 15 % of the height; 25 % → 0). The product.
/// </summary>
public sealed class SpansPageWidthTopFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "spansPageWidthTop";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double w = element.Bounds.Width / (double)context.Vom.Width, top = element.Bounds.Y / (double)context.Vom.Height, h = element.Bounds.Height / (double)context.Vom.Height;
        double value = Ramp(w, 0.7, 0.95) * Ramp(top, 0.1, 0.02) * Ramp(h, 0.25, 0.15);
        return new(value, $"{F(w * 100)} % of the page width, top at {F(top * 100)} %, {F(h * 100)} % of the height");
    }
}

/// <summary>
/// <c>spansHeightSide</c> (a sidebar): at least 85 % of the page height (60 % → 0), against the left or right edge (within 1 %
/// of the width; 5 % → 0), and narrow (at most 30 % of the width; 40 % → 0). The product.
/// </summary>
public sealed class SpansHeightSideFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "spansHeightSide";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double width = context.Vom.Width, h = element.Bounds.Height / (double)context.Vom.Height, w = element.Bounds.Width / width;
        double side = Math.Min(element.Bounds.X, width - element.Bounds.Right) / width;
        double value = Ramp(h, 0.6, 0.85) * Ramp(side, 0.05, 0.01) * Ramp(w, 0.4, 0.3);
        return new(value, $"{F(h * 100)} % of the page height, {F(side * 100)} % from the side, {F(w * 100)} % of the width");
    }
}

/// <summary>
/// <c>rowColumnGrid</c> (tables, grids; FR-107): cells (equal box members, else text) in two or more rows and columns, each
/// sharing its left or right edge with a cell of another row: the share of such cells, when there are at least two rows and
/// a row of at least two cells (else 0).
/// </summary>
public sealed class RowColumnGridFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "rowColumnGrid";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        IReadOnlyList<IReadOnlyList<VomElement>> rows = ContainerMeasure.Rows(ContainerMeasure.Cells(element, context));
        int columns = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
        if (rows.Count < 2 || columns < 2)
        {
            return new(0, $"{rows.Count} rows of at most {columns} cells");
        }

        double scale = Scale(element, context, parameters), tolerance = Math.Max(1.5 * context.Vom.ScaleFactor, 0.3 * scale);
        int cells = 0, aligned = 0;
        for (int r = 0; r < rows.Count; r++)
        {
            foreach (VomElement cell in rows[r])
            {
                cells++;
                bool shares = rows.Where((_, i) => i != r).SelectMany(o => o)
                    .Any(o => Math.Abs(o.Bounds.X - cell.Bounds.X) <= tolerance || Math.Abs(o.Bounds.Right - cell.Bounds.Right) <= tolerance);
                aligned += shares ? 1 : 0;
            }
        }

        double value = aligned / (double)cells;
        return new(value, $"{rows.Count} rows, up to {columns} columns; {aligned} of {cells} cells share a column edge with another row");
    }
}

/// <summary>
/// <c>headerRowDistinct</c> (tables): the first row of text stands apart from the second: a different background behind it
/// (ΔE00 above 0.5: stripes and header bands are subtle), a heavier rule under it than under the second, or heavier strokes
/// (1.25× the second row's). 1 when any holds, else 0.
/// </summary>
public sealed class HeaderRowDistinctFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "headerRowDistinct";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        (bool distinct, string detail) = ContainerMeasure.HeaderRow(ContainerMeasure.Rows(ContainerMeasure.TextBelow(element, context)), element, context);
        return new(distinct ? 1 : 0, detail);
    }
}

/// <summary>
/// <c>stripedRows</c> (tables): the backgrounds behind the body rows alternate: each differs from the next (ΔE00 above 0.5)
/// and matches the one after it. The share of neighbouring pairs that differ times the share of every-other pairs that
/// match; needs three body rows (a distinct first row is the header and is left out).
/// </summary>
public sealed class StripedRowsFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "stripedRows";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        IReadOnlyList<IReadOnlyList<VomElement>> rows = ContainerMeasure.Rows(ContainerMeasure.TextBelow(element, context));
        if (rows.Count >= 4 && ContainerMeasure.HeaderRow(rows, element, context).Distinct)
        {
            rows = [.. rows.Skip(1)];   // the header row
        }

        Color[] backgrounds = [.. rows.Select(r => ContainerMeasure.RowBackground(r, element, context)).OfType<Color>()];
        if (backgrounds.Length < 3)
        {
            return new(0, $"{backgrounds.Length} body rows");
        }

        int differ = Enumerable.Range(0, backgrounds.Length - 1).Count(i => ContainerMeasure.Shade(backgrounds[i], backgrounds[i + 1]));
        int match = Enumerable.Range(0, backgrounds.Length - 2).Count(i => !ContainerMeasure.Shade(backgrounds[i], backgrounds[i + 2]));
        double value = (differ / (double)(backgrounds.Length - 1)) * (match / (double)(backgrounds.Length - 2));
        return new(value, $"{backgrounds.Length} body rows: {differ} neighbours differ, {match} every-other rows match");
    }
}

/// <summary>
/// <c>sharedBaselines</c> (tables, toolbars): text sharing a row shares its baseline (within 0.15 scale units, at least a device
/// pixel): the share of text in rows of two or more that does; 0 when no row holds two.
/// </summary>
public sealed class SharedBaselinesFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "sharedBaselines";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double scale = Scale(element, context, parameters), tolerance = Math.Max(context.Vom.ScaleFactor, 0.15 * scale);
        int total = 0, shared = 0;
        foreach (IReadOnlyList<VomElement> row in ContainerMeasure.Rows(ContainerMeasure.TextBelow(element, context)).Where(r => r.Count >= 2))
        {
            double[] baselines = [.. row.Select(t => (double)(t.Text?.Baseline ?? t.Bounds.Bottom))];
            double median = baselines.Order().ElementAt(baselines.Length / 2);
            total += baselines.Length;
            shared += baselines.Count(b => Math.Abs(b - median) <= tolerance);
        }

        return total == 0 ? new(0, "no row holds two pieces of text") : new(shared / (double)total, $"{shared} of {total} texts on their row's baseline");
    }
}

/// <summary>
/// <c>overlaysWithBackdrop</c> (a modal): it sits on a backdrop, a low-chroma mid-grey surround (relative luminance 0.05–0.45)
/// at most 60 % as light as its own fill: 0.5; and it is centred across the page (its centre within 2 % of the width of the
/// page's; 10 % → 0): 0.5.
/// </summary>
public sealed class OverlaysWithBackdropFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "overlaysWithBackdrop";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        Color around = ControlPixels.Around(element, context);
        Color fill = EffectiveFill(element, context) ?? around;
        double lAround = ControlPixels.Luminance(around), lFill = ControlPixels.Luminance(fill);
        bool backdrop = lAround is >= 0.05 and <= 0.45 && ControlPixels.HueOf(around).Chroma < 10 && lAround <= 0.6 * lFill;
        double offset = Math.Abs(element.Bounds.X + (element.Bounds.Width / 2.0) - (context.Vom.Width / 2.0)) / context.Vom.Width;
        double centred = Ramp(offset, 0.1, 0.02);
        return new((backdrop ? 0.5 : 0) + (0.5 * centred),
            $"{(backdrop ? "over a backdrop" : "no backdrop")} ({around}, luminance {F(lAround)} against its fill's {F(lFill)}); centre {F(offset * 100)} % of the width off the page's");
    }
}

/// <summary>
/// <c>headerBand</c> (a panel): the top member is a band of its own fill, at least 35 % of the width (a pill's ends narrow
/// it) and starting within two scale units of the top, holding text, its fill ΔE00 above 2 from what lies under and below it
/// (the box below it, else the surface): 0.5, and 1 with content below it.
/// </summary>
public sealed class HeaderBandFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "headerBand";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        VomElement[] members = [.. ContainerMeasure.Members(element, context).OrderBy(m => m.Bounds.Y).ThenBy(m => m.Bounds.X)];
        double scale = Scale(element, context, parameters);
        VomElement? band = members.FirstOrDefault(m => !IsText(m));
        if (band is null || band.Bounds.Width < 0.35 * element.Bounds.Width || band.Bounds.Y - element.Bounds.Y > 2 * scale
            || members.Any(m => m.Bounds.Bottom <= band.Bounds.Y) || !context.Children(band).Any(IsText))
        {
            return new(0, "no header band holding text at the top");
        }

        VomElement? body = members.FirstOrDefault(m => !IsText(m) && m.Id != band.Id && m.Bounds.Y >= band.Bounds.Bottom - context.Vom.ScaleFactor);
        Color? under = body is not null ? EffectiveFill(body, context) : ContainerMeasure.Surface(element, context);
        if (EffectiveFill(band, context) is not Color fill || under is not Color surface || !ContainerMeasure.Differ(fill, surface))
        {
            return new(0, $"{band.Id} at the top has the surface's fill");
        }

        // Content below: text, or a box holding something (an empty surface under the band is no content).
        bool below = members.Any(m => m.Id != band.Id && m.Bounds.Y >= band.Bounds.Bottom - context.Vom.ScaleFactor
            && (IsText(m) || ContainerMeasure.Members(m, context).Count > 0));
        return new(below ? 1 : 0.5, $"{band.Id} {fill} across the top over {surface}, {(below ? "content below it" : "nothing below it")}");
    }
}

/// <summary>
/// <c>legendOnTopEdge</c> (a fieldset): a line of text straddles the top edge (its middle within its own half height of the
/// edge, plus a device pixel), starting inside the left half of the width: 1, else 0.
/// </summary>
public sealed class LegendOnTopEdgeFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "legendOnTopEdge";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        Box b = element.Bounds;
        VomElement? legend = context.Vom.Elements.Where(IsText)
            .Where(t => Math.Abs(t.Bounds.Y + (t.Bounds.Height / 2.0) - b.Y) <= (t.Bounds.Height / 2.0) + context.Vom.ScaleFactor
                && t.Bounds.X > b.X && t.Bounds.X < b.X + (b.Width / 2.0) && t.Bounds.Right < b.Right)
            .OrderBy(t => t.Id).FirstOrDefault();
        return legend is null ? new(0, "no text on the top edge") : new(1, $"{legend.Id} {legend.Bounds} on the top edge");
    }
}

/// <summary>
/// <c>labelledControlPair</c> (a form group): the group holds one control and one label directly above it or to its left
/// (help text below it is allowed): the gap between them from six scale units → 0 to 1.5 → 1.
/// </summary>
public sealed class LabelledControlPairFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "labelledControlPair";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double scale = Scale(element, context, parameters);
        if (ContainerMeasure.Pair(ContainerMeasure.Members(element, context), scale, context) is not var (label, control, gap))
        {
            return new(0, "not one label and one control");
        }

        return new(Ramp(gap / scale, 6, 1.5), $"{label.Id} labels {control.Id}, {F(gap / scale)}× {Unit(parameters)} away");
    }
}

/// <summary>
/// <c>labelledFieldCount</c> (a form): the labelled controls below the candidate, at any depth: a box with a text directly
/// above it (within 1.5 scale units, left-aligned) or to its left (within three, overlapping it vertically). None scores 0,
/// one 0.5, two or more 1.
/// </summary>
public sealed class LabelledFieldCountFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "labelledFieldCount";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double scale = Scale(element, context, parameters), tolerance = Math.Max(context.Vom.ScaleFactor, 0.5 * scale);
        List<VomElement> below = [];
        Stack<VomElement> todo = new(context.Children(element));
        while (todo.TryPop(out VomElement? k))
        {
            below.Add(k);
            foreach (VomElement g in context.Children(k))
            {
                todo.Push(g);
            }
        }

        VomElement[] texts = [.. below.Where(IsText)];
        bool Labelled(VomElement box) =>
            texts.Any(t => box.Bounds.Y - t.Bounds.Bottom is >= 0 and var gap && gap <= 1.5 * scale && Math.Abs(t.Bounds.X - box.Bounds.X) <= tolerance)
            || texts.Any(t => box.Bounds.X - t.Bounds.Right is >= 0 and var gap && gap <= 3 * scale && t.Bounds.Y < box.Bounds.Bottom && t.Bounds.Bottom > box.Bounds.Y);
        int fields = below.Count(b => !IsText(b) && IsBox(b) && b.PrimitiveType != PrimitiveType.CompositeRegion && Labelled(b));
        return new(fields switch { 0 => 0, 1 => 0.5, _ => 1 }, $"{fields} labelled control{(fields == 1 ? "" : "s")}");
    }
}
