using System.Globalization;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Grammar.Scoring;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Shapes;
using Uxc.Spatial;
using Uxc.Vom;

namespace Uxc.Grammar.Patterns;

/// <summary>The look the members of a pattern share (the prototype's).</summary>
/// <param name="Fill">Its fill.</param>
/// <param name="BorderColor">Its border colour, if bordered.</param>
/// <param name="BorderWidth">Its border width (the widest side), 0 without a border.</param>
/// <param name="Radius">Its largest corner radius.</param>
public sealed record PatternLook(Color? Fill, Color? BorderColor, double BorderWidth, double Radius);

/// <summary>A group of repeated sibling structures (FR-078; data-model §8 <c>PatternGroup</c>), over VOM elements.</summary>
/// <param name="Id">The group id, <c>pat-NNN</c>, in prototype order.</param>
/// <param name="PrototypeId">The member the others are compared with.</param>
/// <param name="MemberIds">Every member, prototype included, in id order.</param>
/// <param name="Width">The members' median width, in px.</param>
/// <param name="Height">The members' median height, in px.</param>
/// <param name="Look">The look they share.</param>
/// <param name="Spacing">The median gap from each member to its nearest fellow member, in px; null for a group of one pair overlapping.</param>
/// <param name="ClassificationConsistency">The share of members whose winning classification is the group's most common one (0 to 1).</param>
/// <param name="OutlierIds">Siblings of the members' size that differ materially (look or structure): never members, never propagated to.</param>
/// <param name="Reason">Why the members form a group, and why each outlier is one.</param>
public sealed record DetectedPattern(
    string Id, ElementId PrototypeId, IReadOnlyList<ElementId> MemberIds, double Width, double Height, PatternLook Look, double? Spacing,
    double ClassificationConsistency, IReadOnlyList<ElementId> OutlierIds, string Reason);

/// <summary>
/// Detects pattern groups (tasks.md T165; FR-078): repeated sibling structures with their prototype, members, common geometry,
/// look and spacing, classification consistency and outliers.
/// </summary>
/// <remarks>
/// <para>
/// <b>Candidates.</b> Siblings joined by <see cref="RelationKind.RepeatedWith"/> edges (same primitive type and size, colours
/// within ΔE00 2, radii within tolerance: the spatial graph's repetition) form connected groups; a group needs at least
/// <see cref="MinMembers"/>.
/// </para>
/// <para>
/// <b>Structure.</b> The prototype is the member with the most repetition edges (then the lowest id). Each other member's
/// children are matched to the prototype's: same primitive type, left and top offsets within the parent and, for shapes, width
/// and height within the tolerance (a text line's width and height follow its content — "Europe" has a descender, "Online"
/// none — and are not compared). The structural similarity is the matched share of
/// the larger child count (specks of at most <see cref="SpeckSide"/> px left out); a member below <see cref="MinStructuralSimilarity"/> differs materially and leaves the group as an
/// outlier.
/// </para>
/// <para>
/// <b>Outliers</b> are also the siblings of the members' size (within the tolerance) outside the group: they sit where a member
/// would but look or are built differently, like one warning card in a grid of stat cards. Outliers are recorded so nothing is
/// propagated to them (FR-080).
/// </para>
/// <para>
/// <b>Consistency</b> is the share of members whose winning candidate type (none counts as its own) is the group's most common
/// one. <b>Spacing</b> is the median, over members, of the gap to the nearest fellow member that does not overlap it.
/// </para>
/// </remarks>
public sealed class PatternGroupDetector
{
    /// <summary>The fewest members of a group.</summary>
    public const int MinMembers = 2;

    /// <summary>The largest side, in px, of a child that is a speck rather than structure.</summary>
    public const int SpeckSide = 2;

    /// <summary>The least structural similarity of a member to the prototype.</summary>
    public const double MinStructuralSimilarity = 0.75;

    /// <summary>Detects the pattern groups of <paramref name="vom"/> from its spatial <paramref name="graph"/>, with <paramref name="scoring"/>'s winners for consistency.</summary>
    public IReadOnlyList<DetectedPattern> Detect(Uxc.Vom.Vom vom, SpatialGraph graph, CandidateScoring? scoring = null)
    {
        ArgumentNullException.ThrowIfNull(vom);
        ArgumentNullException.ThrowIfNull(graph);
        Dictionary<ElementId, List<ElementId>> repeats = [];
        foreach (SpatialRelationship r in graph.Edges.Where(e => e.Kind == RelationKind.RepeatedWith && vom[e.From].ParentId == vom[e.To].ParentId))
        {
            (repeats.TryGetValue(r.From, out List<ElementId>? list) ? list : repeats[r.From] = []).Add(r.To);
        }

        List<(ElementId Prototype, DetectedPattern Pattern)> found = [];
        HashSet<ElementId> seen = [];
        foreach (ElementId start in repeats.Keys.Order())
        {
            if (!seen.Add(start))
            {
                continue;
            }

            List<ElementId> component = [start];
            for (int i = 0; i < component.Count; i++)
            {
                foreach (ElementId next in repeats[component[i]].Where(seen.Add))
                {
                    component.Add(next);
                }
            }

            if (component.Count >= MinMembers && Group(vom, graph, scoring, repeats, [.. component.Order()]) is DetectedPattern pattern)
            {
                found.Add((pattern.PrototypeId, pattern));
            }
        }

        return [.. found.OrderBy(f => f.Prototype).Select((f, i) => f.Pattern with { Id = string.Create(CultureInfo.InvariantCulture, $"pat-{i + 1:000}") })];
    }

    private static DetectedPattern? Group(Uxc.Vom.Vom vom, SpatialGraph graph, CandidateScoring? scoring, Dictionary<ElementId, List<ElementId>> repeats, ElementId[] component)
    {
        ElementId prototype = component.OrderByDescending(m => repeats[m].Count).ThenBy(m => m).First();
        VomElement proto = vom[prototype];
        double tolerance = Math.Max(2, graph.EdgesFrom(prototype).Where(e => e.Kind == RelationKind.RepeatedWith).Select(e => e.Tolerance).DefaultIfEmpty(2).Max());

        List<ElementId> members = [];
        List<(ElementId Id, string Why)> outliers = [];
        foreach (ElementId m in component)
        {
            double similarity = m == prototype ? 1 : Structure(vom, proto, vom[m], tolerance);
            if (similarity >= MinStructuralSimilarity)
            {
                members.Add(m);
            }
            else
            {
                outliers.Add((m, string.Create(CultureInfo.InvariantCulture, $"{m}: built differently (structural similarity {similarity:0.00})")));
            }
        }

        if (members.Count < MinMembers)
        {
            return null;
        }

        double width = Median(members.Select(m => (double)vom[m].Bounds.Width)), height = Median(members.Select(m => (double)vom[m].Bounds.Height));
        HashSet<ElementId> inGroup = [.. members];
        ElementId? parent = proto.ParentId;
        IEnumerable<VomElement> siblings = parent is ElementId p ? vom[p].ChildIds.Select(c => vom[c]) : [];
        foreach (VomElement s in siblings.Where(s => !inGroup.Contains(s.Id) && outliers.All(o => o.Id != s.Id)
            && Math.Abs(s.Bounds.Width - width) <= tolerance && Math.Abs(s.Bounds.Height - height) <= tolerance))
        {
            outliers.Add((s.Id, $"{s.Id}: a member's size and place, but a different look"));
        }

        Sides w = proto.Border?.Widths ?? default;
        PatternLook look = new(proto.Fill, proto.Border?.Color, Math.Max(Math.Max(w.Top, w.Bottom), Math.Max(w.Left, w.Right)), proto.Radius.All.Max());
        string[] winners = [.. members.Select(m => scoring is not null && scoring.Elements.Any(e => e.ElementId == m) ? scoring[m].Winner?.CandidateType ?? "-" : "-")];
        double consistency = winners.GroupBy(t => t, StringComparer.Ordinal).Max(g => g.Count()) / (double)members.Count;
        outliers.Sort((a, b) => a.Id.CompareTo(b.Id));
        string reason = string.Create(CultureInfo.InvariantCulture,
            $"{members.Count} repeated siblings of {width:0.#}x{height:0.#} px with the prototype's look and children") + (outliers.Count == 0 ? string.Empty : "; outliers: " + string.Join("; ", outliers.Select(o => o.Why)));
        return new DetectedPattern(string.Empty, prototype, [.. members.Order()], width, height, look, Spacing(vom, members), Math.Round(consistency, 4), [.. outliers.Select(o => o.Id)], reason);
    }

    // The matched share of the larger child count: same type and offsets; shapes also the same size (text follows its content).
    private static double Structure(Uxc.Vom.Vom vom, VomElement prototype, VomElement member, double tolerance)
    {
        VomElement[] a = [.. prototype.ChildIds.Select(c => vom[c]).Where(Structural)], b = [.. member.ChildIds.Select(c => vom[c]).Where(Structural)];
        if (a.Length == 0 && b.Length == 0)
        {
            return 1;
        }

        HashSet<ElementId> used = [];
        int matched = 0;
        foreach (VomElement x in a)
        {
            Box rx = Relative(x.Bounds, prototype.Bounds);
            VomElement? y = b.Where(c => !used.Contains(c.Id) && c.PrimitiveType == x.PrimitiveType)
                .Select(c => (Child: c, R: Relative(c.Bounds, member.Bounds)))
                .Where(c => Math.Abs(c.R.X - rx.X) <= tolerance && Math.Abs(c.R.Y - rx.Y) <= tolerance
                    && (x.PrimitiveType == PrimitiveType.TextRegion
                        || (Math.Abs(c.R.Width - rx.Width) <= tolerance && Math.Abs(c.R.Height - rx.Height) <= tolerance)))
                .OrderBy(c => Math.Abs(c.R.X - rx.X) + Math.Abs(c.R.Y - rx.Y)).ThenBy(c => c.Child.Id)
                .Select(c => c.Child).FirstOrDefault();
            if (y is not null)
            {
                used.Add(y.Id);
                matched++;
            }
        }

        return matched / (double)Math.Max(a.Length, b.Length);
    }

    // A speck (at most SpeckSide px on every side: the dot of an "i" split off by segmentation) is not structure.
    private static bool Structural(VomElement child) => Math.Max(child.Bounds.Width, child.Bounds.Height) > SpeckSide;

    private static Box Relative(Box child, Box parent) => new(child.X - parent.X, child.Y - parent.Y, child.Width, child.Height);

    // The median gap from each member to its nearest fellow member it does not overlap.
    private static double? Spacing(Uxc.Vom.Vom vom, List<ElementId> members)
    {
        List<double> gaps = [];
        foreach (ElementId m in members)
        {
            Box a = vom[m].Bounds;
            double[] distances = [.. members.Where(o => o != m).Select(o => vom[o].Bounds).Where(b => a.Intersect(b) is null)
                .Select(b => (double)Math.Max(Math.Max(b.X - a.Right, a.X - b.Right), Math.Max(b.Y - a.Bottom, a.Y - b.Bottom)))];
            if (distances.Length > 0)
            {
                gaps.Add(distances.Min());
            }
        }

        return gaps.Count == 0 ? null : Median(gaps);
    }

    private static double Median(IEnumerable<double> values)
    {
        double[] v = [.. values.Order()];
        return v.Length % 2 == 1 ? v[v.Length / 2] : (v[(v.Length / 2) - 1] + v[v.Length / 2]) / 2;
    }
}
