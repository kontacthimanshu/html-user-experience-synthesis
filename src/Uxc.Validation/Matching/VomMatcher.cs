using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Vom;

namespace Uxc.Validation.Matching;

/// <summary>A source element and the render element assigned to it.</summary>
/// <param name="Source">The source VOM element.</param>
/// <param name="Render">The render VOM element.</param>
/// <param name="IoU">Intersection over union of their bounds.</param>
/// <param name="FillDeltaE">CIEDE2000 between their fills; 0 when both have none, <see cref="VomMatcher.ColorCap"/> when one has none.</param>
public sealed record VomPair(VomElement Source, VomElement Render, double IoU, double FillDeltaE);

/// <summary>The result of matching a source VOM to a render VOM.</summary>
/// <param name="Pairs">Matched pairs, in source id order.</param>
/// <param name="UnmatchedSource">Comparable source elements without a render match, in id order.</param>
/// <param name="UnmatchedRender">Comparable render elements without a source match, in id order.</param>
public sealed record VomMatching(IReadOnlyList<VomPair> Pairs, IReadOnlyList<VomElement> UnmatchedSource, IReadOnlyList<VomElement> UnmatchedRender);

/// <summary>
/// Matches the source VOM to the VOM of the browser render by Hungarian assignment on IoU plus fill colour distance
/// (research R-011; tasks.md T075).
/// </summary>
/// <remarks>
/// <para>
/// <b>Comparable elements.</b> The two roots (the pages) are matched by definition and left out, as are latent
/// elements, which have no pixels of their own to find again in the render, and elements within a text line (the
/// background its letters enclose, the specks of its anti-aliasing), which belong to that text.
/// </para>
/// <para>
/// <b>Cost.</b> A pair is a candidate only when its IoU is at least <see cref="MinIoU"/>. Its cost is
/// <c>(1 − IoU) + ColorWeight · min(ΔE00, ColorCap) / ColorCap</c> on the fills. Candidates are grouped into connected
/// components, and each component is solved as a square assignment in which a non-candidate cell costs more than
/// any candidate, so an element stays unmatched only when no overlapping counterpart is left for it.
/// </para>
/// <para>
/// <b>Determinism.</b> Elements enter in id order and the assignment breaks ties by index, so identical VOMs give
/// identical matchings (R-014).
/// </para>
/// </remarks>
public static class VomMatcher
{
    /// <summary>The smallest IoU at which two elements may be matched.</summary>
    public const double MinIoU = 0.2;

    /// <summary>The weight of the fill colour term in the pair cost.</summary>
    public const double ColorWeight = 0.5;

    /// <summary>The ΔE00 at which the colour term saturates (the same cap as ColorError).</summary>
    public const double ColorCap = 20;

    // Above every candidate's cost (at most (1 − MinIoU) + ColorWeight).
    private const double NoPair = 2;

    /// <summary>Matches <paramref name="source"/> to <paramref name="render"/>.</summary>
    /// <param name="source">The source VOM.</param>
    /// <param name="render">The render's VOM.</param>
    /// <param name="wholes">
    /// Areas compared as a whole (a field's masked value: its marks are the field's, drawn by the browser as characters that
    /// segment differently): the elements lying within one, on either side, are not matched one by one.
    /// </param>
    public static VomMatching Match(Uxc.Vom.Vom source, Uxc.Vom.Vom render, IReadOnlyList<Box>? wholes = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(render);

        bool Apart(VomElement e) => wholes is null || !wholes.Any(w => w.Contains(e.Bounds));
        VomElement[] s = [.. Comparable(source).Where(Apart)], r = [.. Comparable(render).Where(Apart)];
        List<(int S, int R, double IoU, double DeltaE)> candidates = [];
        for (int i = 0; i < s.Length; i++)
        {
            for (int j = 0; j < r.Length; j++)
            {
                if (s[i].Bounds.Intersect(r[j].Bounds) is null)
                {
                    continue;
                }

                double iou = s[i].Bounds.IoU(r[j].Bounds);
                if (iou >= MinIoU)
                {
                    candidates.Add((i, j, iou, FillDeltaE(s[i], r[j])));
                }
            }
        }

        // Connected components over sources (0..s-1) and renders (s..s+r-1).
        int[] parent = [.. Enumerable.Range(0, s.Length + r.Length)];
        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }

            return x;
        }

        foreach ((int si, int rj, _, _) in candidates)
        {
            int a = Find(si), b = Find(s.Length + rj);
            if (a != b)
            {
                parent[Math.Max(a, b)] = Math.Min(a, b);
            }
        }

        int?[] renderOf = new int?[s.Length];
        bool[] renderUsed = new bool[r.Length];
        Dictionary<(int, int), (double IoU, double DeltaE)> byPair = candidates.ToDictionary(c => (c.S, c.R), c => (c.IoU, c.DeltaE));
        foreach (IGrouping<int, (int S, int R, double IoU, double DeltaE)> component in candidates.GroupBy(c => Find(c.S)).OrderBy(g => g.Key))
        {
            int[] rows = [.. component.Select(c => c.S).Distinct().Order()];
            int[] cols = [.. component.Select(c => c.R).Distinct().Order()];
            int n = Math.Max(rows.Length, cols.Length);
            double[,] cost = new double[n, n];
            for (int a = 0; a < n; a++)
            {
                for (int b = 0; b < n; b++)
                {
                    cost[a, b] = a < rows.Length && b < cols.Length && byPair.TryGetValue((rows[a], cols[b]), out var pair)
                        ? Cost(pair.IoU, pair.DeltaE)
                        : NoPair;
                }
            }

            int[] assigned = HungarianAssignment.Solve(cost);
            for (int a = 0; a < rows.Length; a++)
            {
                int b = assigned[a];
                if (b < cols.Length && byPair.ContainsKey((rows[a], cols[b])))
                {
                    renderOf[rows[a]] = cols[b];
                    renderUsed[cols[b]] = true;
                }
            }
        }

        List<VomPair> pairs = [];
        List<VomElement> unmatchedSource = [];
        for (int i = 0; i < s.Length; i++)
        {
            if (renderOf[i] is int j)
            {
                (double iou, double deltaE) = byPair[(i, j)];
                pairs.Add(new VomPair(s[i], r[j], iou, deltaE));
            }
            else
            {
                unmatchedSource.Add(s[i]);
            }
        }

        return new VomMatching(pairs, unmatchedSource, [.. r.Where((_, j) => !renderUsed[j])]);
    }

    /// <summary>The elements that take part in matching: all but the root and latent elements, in id order.</summary>
    public static VomElement[] Comparable(Uxc.Vom.Vom vom)
    {
        ArgumentNullException.ThrowIfNull(vom);
        ElementId root = vom.Root.Id;
        return [.. vom.Elements.Where(e => e.Id != root && e.BoundaryKind == BoundaryKind.Explicit && !InsideText(vom, e)).OrderBy(e => e.Id)];
    }

    // Whether an element lies within a text line (a speck of its anti-aliasing, the background its letters enclose): part of
    // that text, which is matched whole and compared glyph by glyph (TextError), as the semantic model takes it.
    private static bool InsideText(Uxc.Vom.Vom vom, VomElement e)
    {
        for (ElementId? p = e.ParentId; p is ElementId parent; p = vom[parent].ParentId)
        {
            if (vom[parent].PrimitiveType == PrimitiveType.TextRegion)
            {
                return true;
            }
        }

        return false;
    }

    private static double Cost(double iou, double deltaE) => (1 - iou) + (ColorWeight * Math.Min(deltaE, ColorCap) / ColorCap);

    private static double FillDeltaE(VomElement a, VomElement b) => (a.Fill, b.Fill) switch
    {
        (Color x, Color y) => DeltaE.Ciede2000(x, y),
        (null, null) => 0,
        _ => ColorCap,
    };
}
