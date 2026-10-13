using System.Globalization;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Grammar.Rules;
using Uxc.Primitives;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Shapes;
using Uxc.Spatial;
using Uxc.Vom;

namespace Uxc.Grammar.Features.Geometric;

/// <summary>
/// A full-score band of a ratio, given per <see cref="RelativeTo"/> reference: the ratio of a length to the element's
/// local scale means different things against an x-height, a sibling median, the page width or the local density, so
/// each reference has its own defaults (FR-114).
/// </summary>
/// <param name="FontXHeight">The band in x-heights.</param>
/// <param name="SiblingMedian">The band in sibling-median heights.</param>
/// <param name="PageWidth">The band as a share of the page width.</param>
/// <param name="LocalDensity">The band in local neighbour gaps.</param>
internal sealed record ScaledBand(Band FontXHeight, Band SiblingMedian, Band PageWidth, Band LocalDensity)
{
    /// <summary>The band for <paramref name="relativeTo"/>, with <c>minRatio</c>/<c>maxRatio</c> params overriding its full-score range.</summary>
    public Band For(FeatureParameters p)
    {
        Band b = p.RelativeTo switch
        {
            RelativeTo.FontXHeight => FontXHeight,
            RelativeTo.SiblingMedian => SiblingMedian,
            RelativeTo.PageWidth => PageWidth,
            _ => LocalDensity,
        };
        double low = p.GetDouble("minRatio", b.Low), high = p.GetDouble("maxRatio", b.High);
        return b with { Low = low, High = high };
    }
}

/// <summary>
/// A soft band: 1 inside [<paramref name="Low"/>, <paramref name="High"/>], falling linearly to 0 at
/// <paramref name="Low"/> − <paramref name="SoftLow"/> and <paramref name="High"/> + <paramref name="SoftHigh"/>.
/// An infinite bound is open.
/// </summary>
internal sealed record Band(double Low, double High, double SoftLow, double SoftHigh)
{
    /// <summary>The score of <paramref name="x"/>.</summary>
    public double Score(double x) =>
        x < Low ? (SoftLow > 0 ? Measure.Ramp(x, Low - SoftLow, Low) : 0)
        : x > High ? (SoftHigh > 0 ? Measure.Ramp(x, High + SoftHigh, High) : 0)
        : 1;

    /// <summary>The band as text, for details.</summary>
    public override string ToString() => $"[{Measure.F(Low)}, {Measure.F(High)}]";
}

/// <summary>Shared measurements for the geometric extractors. Everything is deterministic and culture-invariant.</summary>
internal static class Measure
{
    /// <summary>0 at <paramref name="zeroAt"/>, 1 at <paramref name="oneAt"/>, linear between, clamped (either direction).</summary>
    public static double Ramp(double x, double zeroAt, double oneAt)
    {
        if (zeroAt == oneAt)
        {
            return x >= oneAt ? 1 : 0;   // a step
        }

        return Math.Clamp((x - zeroAt) / (oneAt - zeroAt), 0, 1);
    }

    /// <summary>A number for a detail: at most two decimals, invariant.</summary>
    public static string F(double x) =>
        double.IsPositiveInfinity(x) ? "∞" : double.IsNegativeInfinity(x) ? "-∞" : x.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>The element's local scale in px for the rule's resolution, never below 1 device pixel.</summary>
    public static double Scale(VomElement e, InferenceContext context, FeatureParameters p) =>
        Math.Max(context.Vom.ScaleFactor, context.Scale(e.Id, p.RelativeTo));

    /// <summary>The unit name of a scale, for details.</summary>
    public static string Unit(FeatureParameters p) => p.RelativeTo switch
    {
        RelativeTo.FontXHeight => "x-height",
        RelativeTo.SiblingMedian => "sibling median",
        RelativeTo.PageWidth => "page width",
        _ => "local gap",
    };

    /// <summary>A length in device px expressed in CSS px (resolution-independent absolute evidence, FR-117).</summary>
    public static double CssPx(double px, InferenceContext context) => px / context.Vom.ScaleFactor;

    /// <summary>
    /// Blends a relative score with an absolute-pixel score as secondary evidence (FR-117): the absolute score only
    /// contributes <paramref name="share"/>, and nothing when the rule disallows absolute px.
    /// </summary>
    public static double WithAbsolute(double relative, double absolute, FeatureParameters p, double share = 0.15) =>
        p.AllowAbsolutePx ? ((1 - share) * relative) + (share * absolute) : relative;

    /// <summary>True for a box-shaped element: a rectangle, a rounded rectangle, or an inferred (latent) boundary.</summary>
    public static bool IsBox(VomElement e) =>
        e.PrimitiveType is PrimitiveType.Rectangle or PrimitiveType.RoundedRectangle || e.BoundaryKind == BoundaryKind.Latent;

    /// <summary>True for text.</summary>
    public static bool IsText(VomElement e) => e.PrimitiveType == PrimitiveType.TextRegion;

    /// <summary>The largest corner radius.</summary>
    public static double MaxRadius(VomElement e) => e.Radius.All.Max();

    /// <summary>How the element is named in details: its recognised text in quotes, else its id.</summary>
    public static string Name(VomElement e, InferenceContext context) =>
        context.RecognizedText(e.Id) is { Length: > 0 } text ? $"\"{text}\"" : e.Id.ToString();

    /// <summary>The content box: the bounds less any border.</summary>
    public static (double X, double Y, double Right, double Bottom) Content(VomElement e)
    {
        Sides w = e.Border?.Widths ?? new Sides(0, 0, 0, 0);
        return (e.Bounds.X + w.Left, e.Bounds.Y + w.Top, e.Bounds.Right - w.Right, e.Bounds.Bottom - w.Bottom);
    }

    /// <summary>The union of the element's children's bounds, or <see langword="null"/> without children.</summary>
    public static Box? ContentUnion(VomElement e, InferenceContext context)
    {
        Box? union = null;
        foreach (VomElement c in context.Children(e).Where(c => !IsEdgeArtefact(e, c)))
        {
            union = union is Box u ? u.Union(c.Bounds) : c.Bounds;
        }

        // An opaque region (a small control the detector kept whole) has no children: its content is the marks inside it,
        // read from the pixels (T093: an icon-only button's glyph, a small pill's caption).
        if (union is null && e.PrimitiveType is PrimitiveType.IconRegion or PrimitiveType.UnknownRegion or PrimitiveType.CompositeRegion
            && Controls.ControlPixels.Analysable(e, context)
            && Controls.ControlPixels.Inside(e, context, Controls.ControlPixels.EdgeInset(e, context)) is Controls.Interior inner)
        {
            // A mark spanning most of the interior both ways is the region's own outline (a round one the inset misses).
            double minArea = 3 * context.Vom.ScaleFactor * context.Vom.ScaleFactor;
            Box r = inner.Region;
            foreach (Controls.Blob b in inner.Blobs.Where(b => b.Area >= minArea && !(b.Width >= 0.8 * r.Width && b.Height >= 0.8 * r.Height)))
            {
                Box mark = new(b.X, b.Y, b.Width, b.Height);
                union = union is Box u ? u.Union(mark) : mark;
            }
        }

        return union;
    }

    /// <summary>
    /// True when <paramref name="child"/> is an anti-aliasing speck of <paramref name="parent"/>'s own outline rather than
    /// content: not text, tiny against the parent (longest side at most 15 % of the parent's shorter side) and lying in its
    /// edge band (within 25 % of the shorter side of an edge). Curved corners and pill ends leave such specks as separate
    /// regions; placed symmetrically, their union spans the whole box and would make an empty box look centred and
    /// unpadded. Real marks are larger (a radio's centre dot, an icon in a field) or away from the edges.
    /// </summary>
    public static bool IsEdgeArtefact(VomElement parent, VomElement child)
    {
        if (child.PrimitiveType == PrimitiveType.TextRegion)
        {
            return false;
        }

        Box p = parent.Bounds, c = child.Bounds;
        double shorter = Math.Min(p.Width, p.Height);
        double band = 0.25 * shorter;
        double toEdge = Math.Min(Math.Min(c.X - p.X, p.Right - c.Right), Math.Min(c.Y - p.Y, p.Bottom - c.Bottom));
        return Math.Max(c.Width, c.Height) <= 0.15 * shorter && toEdge <= band;
    }

    /// <summary>The content whose placement is judged: the union of the inner text, else of all children; <see langword="null"/> when empty.</summary>
    public static Box? PlacedContent(VomElement e, InferenceContext context)
    {
        IReadOnlyList<VomElement> texts = InnerText(e, context);
        return texts.Count == 0 ? ContentUnion(e, context) : texts.Skip(1).Aggregate(texts[0].Bounds, (u, t) => u.Union(t.Bounds));
    }

    /// <summary>The text elements inside <paramref name="e"/> (children and foreground marks), in id order.</summary>
    public static IReadOnlyList<VomElement> InnerText(VomElement e, InferenceContext context) =>
        [.. e.ChildIds.Concat(e.ForegroundRegions).Distinct().Order().Select(id => context.Vom[id]).Where(IsText)];

    /// <summary>The number of text rows: text elements grouped by vertical overlap.</summary>
    public static int TextRows(IReadOnlyList<VomElement> texts)
    {
        int rows = 0;
        double bottom = double.NegativeInfinity;
        foreach (VomElement t in texts.OrderBy(t => t.Bounds.Y).ThenBy(t => t.Id))
        {
            // A new row starts when the line begins below the middle of the current row's last line.
            if (t.Bounds.Y >= bottom)
            {
                rows++;
                bottom = t.Bounds.Y + (t.Bounds.Height / 2.0);
            }
            else
            {
                bottom = Math.Max(bottom, t.Bounds.Y + (t.Bounds.Height / 2.0));
            }
        }

        return rows;
    }

    /// <summary>The element's fill composited over its parent's, or <see langword="null"/> without a fill.</summary>
    public static Color? EffectiveFill(VomElement e, InferenceContext context)
    {
        if (e.Fill is not Color fill)
        {
            return null;
        }

        double alpha = (fill.A / 255.0) * Math.Clamp(e.Opacity, 0, 1);
        if (alpha >= 1 || context.Parent(e) is not VomElement parent || EffectiveFill(parent, context) is not Color under)
        {
            return fill with { A = 255 };
        }

        byte Mix(byte f, byte b) => (byte)Math.Round((alpha * f) + ((1 - alpha) * b), MidpointRounding.ToEven);
        return new Color(Mix(fill.R, under.R), Mix(fill.G, under.G), Mix(fill.B, under.B));
    }

    /// <summary>The nearest element related to <paramref name="e"/> by <paramref name="kind"/> (smallest gap, then id), if any.</summary>
    public static (VomElement Element, SpatialRelationship Edge)? Nearest(VomElement e, InferenceContext context, RelationKind kind) =>
        context.Graph.EdgesFrom(e.Id).Where(r => r.Kind == kind)
            .OrderBy(r => r.Measure).ThenBy(r => r.To)
            .Select(r => ((VomElement, SpatialRelationship)?)(context.Vom[r.To], r))
            .FirstOrDefault();

    /// <summary>The alignment tolerance in px: the rule's <c>alignment</c> tolerance (in scale units, default 0.2), at least one device pixel.</summary>
    public static double AlignmentTolerance(double scale, InferenceContext context, FeatureParameters p) =>
        Math.Max(context.Vom.ScaleFactor, p.Tolerance("alignment", 0.2) * scale);
}
