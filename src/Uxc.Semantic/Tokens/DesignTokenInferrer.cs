using System.Globalization;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Primitives.Boundaries;
using Uxc.Semantic.Model;
using Uxc.Vom;

namespace Uxc.Semantic.Tokens;

/// <summary>
/// Design-token inference (tasks.md T167; data-model §10; FR-152, FR-159): the colours, spacing, radii, shadows, font sizes and
/// weights, and control heights a mock-up uses often enough, and identically enough, to be named.
/// </summary>
/// <remarks>
/// <para>
/// <b>Clustering.</b> The distinct values are taken most frequent first (then smallest, or by hex); each joins the first cluster
/// whose seed is within the tolerance (<see cref="LengthTolerance"/> px, or ΔE00 <see cref="ColorTolerance"/>) and otherwise
/// seeds a new one. Every member is within the tolerance of its seed, so clusters never chain across a run of near values, and
/// the token's value is its seed: a value the source uses, never an average. A cluster becomes a token from
/// <see cref="DesignToken{T}.MinimumUses"/> uses. Tokens are named <c>&lt;kind&gt;-&lt;n&gt;</c>, most used first.
/// </para>
/// <para>
/// <b>Never normalising (FR-159).</b> A source value uses a token only when it lies within the tolerance of the token's value
/// (<see cref="TokenFor"/>); every other value keeps its own. Deliberately inconsistent values (radii 5, 8, 11, 15) each
/// stay single and become no token.
/// </para>
/// <para>
/// <b>Uses.</b> Colours: every element's fill and border colour, and every text line's colour. Radii: every element's largest
/// corner radius above 0. Shadows: every element shadow. Font sizes and weights: every text line's style. Control heights: the
/// fields, selects and buttons. Spacing: in every layout node, the gap from each child to its nearest neighbour to the right
/// (in its row) and below (in its column), each pair once.
/// </para>
/// </remarks>
public static class DesignTokenInferrer
{
    /// <summary>The length tolerance of a token, in px.</summary>
    public const double LengthTolerance = 0.5;

    /// <summary>The colour tolerance of a token, in ΔE00.</summary>
    public const double ColorTolerance = 0.5;

    private static readonly HashSet<ControlType> Controls =
    [
        ControlType.TextInput, ControlType.PasswordInput, ControlType.NumericInput, ControlType.SearchInput, ControlType.Select, ControlType.Button,
    ];

    /// <summary>The design tokens of <paramref name="model"/> over its <paramref name="vom"/>.</summary>
    public static DesignTokenSet Infer(SemanticUiModel model, Uxc.Vom.Vom vom)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(vom);
        VomElement[] drawn = [.. vom.Elements.Where(e => e.ParentId is not null)];
        Color?[] colours = [.. drawn.Select(e => e.PrimitiveType == Primitives.Shapes.PrimitiveType.TextRegion ? null : e.Fill), .. drawn.Select(e => e.Border?.Color),
            .. model.TextContent.Select(t => t.Style.Color)];
        return new DesignTokenSet
        {
            Colors = Colors(colours.OfType<Color>()),
            Spacing = Lengths(model.Layout.SelectMany(Gaps), "spacing"),
            Radii = Lengths(drawn.Select(e => e.Radius.All.Max()).Where(r => r > 0), "radius"),
            Shadows = Shadows(drawn.SelectMany(e => e.Shadow)),
            FontSizes = Lengths(model.TextContent.Select(t => t.Style.FontSize).OfType<double>(), "font-size"),
            FontWeights = Exact(model.TextContent.Select(t => t.Style.FontWeight).OfType<int>(), "font-weight"),
            ControlHeights = Lengths(model.Controls.Where(c => Controls.Contains(c.Type) && c.SourceGeometry is not null).Select(c => (double)c.SourceGeometry!.Value.Height), "control-height"),
        };
    }

    /// <summary>The length tokens among <paramref name="values"/>, named <paramref name="prefix"/>-n.</summary>
    public static IReadOnlyList<DesignToken<double>> Lengths(IEnumerable<double> values, string prefix)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        return Tokens(values.Select(v => Math.Round(v, 4)), (a, b) => Math.Abs(a - b) <= LengthTolerance + 1e-9, (a, b) => a.CompareTo(b), prefix);
    }

    /// <summary>The colour tokens among <paramref name="values"/>, named color-n.</summary>
    public static IReadOnlyList<DesignToken<Color>> Colors(IEnumerable<Color> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return Tokens(values, (a, b) => DeltaE.Ciede2000(a, b) <= ColorTolerance, (a, b) => string.CompareOrdinal(a.ToHex(), b.ToHex()), "color");
    }

    /// <summary>The token a source <paramref name="value"/> may use: the nearest within the tolerance, else null (FR-159).</summary>
    public static string? TokenFor(IReadOnlyList<DesignToken<double>> tokens, double value)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        return tokens.Where(t => Math.Abs(t.Value - value) <= LengthTolerance + 1e-9)
            .OrderBy(t => Math.Abs(t.Value - value)).ThenBy(t => t.Name, StringComparer.Ordinal)
            .FirstOrDefault()?.Name;
    }

    private static IReadOnlyList<DesignToken<int>> Exact(IEnumerable<int> values, string prefix) =>
        Tokens(values, (a, b) => a == b, (a, b) => a.CompareTo(b), prefix);

    private static IReadOnlyList<DesignToken<ShadowValue>> Shadows(IEnumerable<ShadowInfo> shadows) =>
        Tokens(shadows.Select(s => new ShadowValue(s.Dx, s.Dy, s.Blur, s.Spread, s.Color)),
            (a, b) => Math.Abs(a.Dx - b.Dx) <= LengthTolerance && Math.Abs(a.Dy - b.Dy) <= LengthTolerance && Math.Abs(a.Blur - b.Blur) <= LengthTolerance
                && Math.Abs(a.Spread - b.Spread) <= LengthTolerance && DeltaE.Ciede2000(a.Color, b.Color) <= ColorTolerance,
            (a, b) => string.CompareOrdinal(Key(a), Key(b)), "shadow");

    private static string Key(ShadowValue s) => string.Create(CultureInfo.InvariantCulture, $"{s.Dx} {s.Dy} {s.Blur} {s.Spread} {s.Color.ToHex()}");

    // Mode-seeded clustering: distinct values most frequent first; each joins the first seed it is close to, or seeds a cluster.
    private static IReadOnlyList<DesignToken<T>> Tokens<T>(IEnumerable<T> values, Func<T, T, bool> close, Comparison<T> order, string prefix)
        where T : notnull
    {
        List<(T Value, int Count)> distinct = [.. values.GroupBy(v => v).Select(g => (g.Key, g.Count()))];
        distinct.Sort((a, b) => a.Count != b.Count ? b.Count.CompareTo(a.Count) : order(a.Value, b.Value));
        List<(T Seed, int Uses)> clusters = [];
        foreach ((T value, int count) in distinct)
        {
            int i = clusters.FindIndex(c => close(c.Seed, value));
            if (i >= 0)
            {
                clusters[i] = (clusters[i].Seed, clusters[i].Uses + count);
            }
            else
            {
                clusters.Add((value, count));
            }
        }

        return [.. clusters.Where(c => c.Uses >= DesignToken<T>.MinimumUses)
            .OrderByDescending(c => c.Uses).ThenBy(c => c.Seed, Comparer<T>.Create(order))
            .Select((c, i) => new DesignToken<T>(string.Create(CultureInfo.InvariantCulture, $"{prefix}-{i + 1}"), c.Seed, c.Uses))];
    }

    // The gaps between a layout node's neighbouring children: right (same row) and below (same column), each pair once.
    private static IEnumerable<double> Gaps(LayoutNode node)
    {
        Box[] boxes = [.. node.SourceGeometry.Select(g => g.Box)];
        HashSet<(int, int)> seen = [];
        for (int i = 0; i < boxes.Length; i++)
        {
            Box a = boxes[i];
            int right = Nearest(boxes, i, b => b.X >= a.Right && b.Y < a.Bottom && a.Y < b.Bottom, b => b.X - a.Right);
            int below = Nearest(boxes, i, b => b.Y >= a.Bottom && b.X < a.Right && a.X < b.Right, b => b.Y - a.Bottom);
            if (right >= 0 && seen.Add((i, right)))
            {
                yield return boxes[right].X - a.Right;
            }

            if (below >= 0 && seen.Add((i, below)))
            {
                yield return boxes[below].Y - a.Bottom;
            }
        }
    }

    private static int Nearest(Box[] boxes, int from, Func<Box, bool> where, Func<Box, int> distance)
    {
        int best = -1;
        for (int j = 0; j < boxes.Length; j++)
        {
            if (j != from && where(boxes[j]) && (best < 0 || distance(boxes[j]) < distance(boxes[best])))
            {
                best = j;
            }
        }

        return best;
    }
}
