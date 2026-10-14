using System.Globalization;
using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Primitives.Shapes;
using Uxc.Semantic.Model;
using Uxc.Validation.Matching;
using Uxc.Vom;

namespace Uxc.Validation;

/// <summary>Where a source VOM element's corrections apply: the semantic element standing for it.</summary>
public sealed class SemanticTargets
{
    private readonly Dictionary<ElementId, ElementId> _semanticOf = [];
    private readonly Uxc.Vom.Vom? _vom;
    private readonly ElementId? _page;

    private SemanticTargets(Uxc.Vom.Vom? vom, ElementId? page)
    {
        _vom = vom;
        _page = page;
    }

    /// <summary>
    /// The targets of <paramref name="model"/> over <paramref name="vom"/>: each control's and drawn container's VOM element,
    /// and each text line (its owning control); any other element resolves to its nearest VOM ancestor that has one.
    /// </summary>
    public static SemanticTargets For(SemanticUiModel model, Uxc.Vom.Vom vom)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(vom);
        SemanticTargets t = new(vom, model.Page.Id);
        foreach (SemanticContainer c in model.Containers.Where(c => c.VomId is not null))
        {
            t._semanticOf.TryAdd(c.VomId!.Value, c.Id);
        }

        foreach (SemanticControl c in model.Controls)
        {
            t._semanticOf[c.VomId] = c.Id;
        }

        foreach (TextContent text in model.TextContent)
        {
            t._semanticOf.TryAdd(text.VomId, text.SemanticId);
        }

        return t;
    }

    /// <summary>No targets: differences are listed without a correction target.</summary>
    public static SemanticTargets None { get; } = new(null, null);

    /// <summary>The semantic element for source VOM element <paramref name="vomId"/>, or <see langword="null"/>.</summary>
    public ElementId? Of(ElementId vomId)
    {
        if (_vom is null)
        {
            return null;
        }

        for (ElementId? id = vomId; id is ElementId current; id = _vom[current].ParentId)
        {
            if (_semanticOf.TryGetValue(current, out ElementId sem))
            {
                return sem;
            }
        }

        return _page;
    }

    /// <summary>The semantic element whose output covers render box <paramref name="box"/>: that of the smallest source element containing its centre.</summary>
    public ElementId? Covering(Box box)
    {
        if (_vom is null)
        {
            return null;
        }

        int cx = box.X + (box.Width / 2), cy = box.Y + (box.Height / 2);
        VomElement? owner = _vom.Elements.Where(e => e.Bounds.Contains(cx, cy)).OrderBy(e => e.Bounds.Area).ThenBy(e => e.Id).FirstOrDefault();
        return owner is null ? _page : Of(owner.Id);
    }
}

/// <summary>
/// The visual differences of one validation pass (tasks.md T149; data-model §13; research R-011, R-012, R-014): one record per
/// differing aspect of each matched pair, each missing meaningful source region and each unexpected meaningful render region,
/// with its category, region, magnitude in [0, 1], source and generated values and, when the semantic model is known, its
/// correction target (the semantic element and the property a correction would change).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>Position</b>: a centroid offset of at least 1 px → <c>margin</c>.</item>
/// <item><b>Size</b>: any width or height change → <c>width</c> or <c>height</c>, whichever changed relatively more.</item>
/// <item><b>Color</b>: fills ΔE00 ≥ <see cref="ColourDeltaE"/> apart → <c>color</c> for text, <c>background-color</c> otherwise.</item>
/// <item><b>Boundary</b>: the borders differ (<see cref="ErrorModel.BordersDiffer"/>) → <c>border-width</c> (presence or width),
/// <c>border-color</c> or <c>border-radius</c>, the first that differs.</item>
/// <item><b>Text</b>: a matched text pair whose glyph-mask IoU is below <see cref="TextIoU"/> → <c>font-size</c> when the ink is a
/// different height, else <c>line-height</c> when it sits lower or higher, else <c>text-align</c>.</item>
/// <item><b>MissingRegion</b>: a meaningful source element without a match → <c>emit-generic</c> on its semantic element.</item>
/// <item><b>UnexpectedRegion</b>: a meaningful render element without a match → <c>remove</c>, aimed at the semantic element of
/// the smallest source element covering it.</item>
/// </list>
/// Ids follow source element order, then category order; unexpected regions follow, in render element order.
/// </remarks>
public static class DifferenceExtractor
{
    /// <summary>The fill difference (ΔE00) from which a matched pair's colours differ.</summary>
    public const double ColourDeltaE = 5;

    /// <summary>The glyph-mask IoU under which a matched text pair's text differs.</summary>
    public const double TextIoU = 0.9;

    /// <summary>The least width difference (px) that, with the height off the same way, reads as a wrong font size.</summary>
    public const int ResizedWidthPx = 2;

    // Whether the render's text is set at another size: its ink both taller and wider, or both shorter and narrower, by at least
    // ResizedWidthPx across. A row more or less of anti-aliasing at the same width is no size difference: a field's value one
    // row taller in the render, as wide as the source, was shrunk from 15 px to 14 px and came out 8 px narrow.
    private static bool Resized(Box s, Box r) =>
        s.Height != r.Height && Math.Abs(s.Width - r.Width) >= ResizedWidthPx && Math.Sign(s.Height - r.Height) == Math.Sign(s.Width - r.Width);

    /// <summary>The differences of one pass.</summary>
    public static IReadOnlyList<VisualDifference> Extract(
        PixelMatrix source, PixelMatrix render, VomMatching matching, IReadOnlyList<VomElement> missing, IReadOnlyList<VomElement> unexpected,
        double aaFloorDeltaE, SemanticTargets? targets = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(render);
        ArgumentNullException.ThrowIfNull(matching);
        ArgumentNullException.ThrowIfNull(missing);
        ArgumentNullException.ThrowIfNull(unexpected);
        targets ??= SemanticTargets.None;

        List<(ElementId Order, DifferenceCategory Category, Func<ElementId, VisualDifference> Make)> drafts = [];
        foreach (VomPair pair in matching.Pairs)
        {
            Box s = pair.Source.Bounds, r = pair.Render.Bounds;
            ElementId? sem = targets.Of(pair.Source.Id);
            bool text = pair.Source.PrimitiveType == PrimitiveType.TextRegion;

            double offset = Offset(s, r);
            if (offset >= 1)
            {
                double diagonal = Math.Sqrt((s.Width * (double)s.Width) + (s.Height * (double)s.Height));
                drafts.Add((pair.Source.Id, DifferenceCategory.Position, id => Pair(id, DifferenceCategory.Position, pair, Math.Min(1, offset / diagonal), At(s), At(r), Target(sem, "margin"))));
            }

            if (s.Width != r.Width || s.Height != r.Height)
            {
                double dw = Math.Abs(r.Width - s.Width) / (double)s.Width, dh = Math.Abs(r.Height - s.Height) / (double)s.Height;
                drafts.Add((pair.Source.Id, DifferenceCategory.Size, id => Pair(id, DifferenceCategory.Size, pair, Math.Min(1, (dw + dh) / 2), Extent(s), Extent(r),
                    Target(sem, dw >= dh ? "width" : "height"))));
            }

            if (pair.FillDeltaE >= ColourDeltaE)
            {
                drafts.Add((pair.Source.Id, DifferenceCategory.Color, id => Pair(id, DifferenceCategory.Color, pair, Math.Min(pair.FillDeltaE, VomMatcher.ColorCap) / VomMatcher.ColorCap,
                    Hex(pair.Source.Fill), Hex(pair.Render.Fill), Target(sem, text ? "color" : "background-color"))));
            }

            if (ErrorModel.BordersDiffer(pair.Source, pair.Render))
            {
                drafts.Add((pair.Source.Id, DifferenceCategory.Boundary, id => Pair(id, DifferenceCategory.Boundary, pair, 1, Border(pair.Source), Border(pair.Render),
                    Target(sem, BorderProperty(pair.Source, pair.Render)))));
            }

            if (text)
            {
                Box box = Clip(s.Union(r), Math.Min(source.Width, render.Width), Math.Min(source.Height, render.Height));
                double iou = ErrorModel.GlyphIoU(source, render, box, Math.Max(ErrorModel.InkDeltaE, aaFloorDeltaE));
                if (iou < TextIoU)
                {
                    string property = Resized(s, r) ? "font-size" : s.Y != r.Y ? "line-height" : "text-align";
                    drafts.Add((pair.Source.Id, DifferenceCategory.Text, id => Pair(id, DifferenceCategory.Text, pair, 1 - iou,
                        string.Create(CultureInfo.InvariantCulture, $"ink {Extent(s)} {At(s)}"), string.Create(CultureInfo.InvariantCulture, $"ink {Extent(r)} {At(r)}; glyph IoU {iou:0.###}"),
                        Target(sem, property))));
                }
            }
        }

        foreach (VomElement e in missing)
        {
            ElementId? sem = targets.Of(e.Id);
            drafts.Add((e.Id, DifferenceCategory.MissingRegion, id => new VisualDifference
            {
                Id = id, Category = DifferenceCategory.MissingRegion, Region = e.Bounds, Magnitude = 1,
                SourceValue = Describe(e), SourceVomId = e.Id, CorrectionTarget = Target(sem, "emit-generic"), Resolved = false,
            }));
        }

        IdAllocator ids = new(IdStage.Diff);
        List<VisualDifference> differences = [.. drafts.OrderBy(d => d.Order).ThenBy(d => d.Category).Select(d => d.Make(ids.Next()))];
        foreach (VomElement e in unexpected.OrderBy(e => e.Id))
        {
            differences.Add(new VisualDifference
            {
                Id = ids.Next(), Category = DifferenceCategory.UnexpectedRegion, Region = e.Bounds,
                Magnitude = Math.Min(1, e.Bounds.Area / Math.Max(1.0, (double)source.Width * source.Height)),
                SourceValue = "none", GeneratedValue = Describe(e), RenderVomId = e.Id, CorrectionTarget = Target(targets.Covering(e.Bounds), "remove"), Resolved = false,
            });
        }

        return differences;
    }

    private static CorrectionTarget? Target(ElementId? semantic, string property) => semantic is ElementId s ? new CorrectionTarget(s, property) : null;

    private static VisualDifference Pair(ElementId id, DifferenceCategory category, VomPair pair, double magnitude, string source, string generated, CorrectionTarget? target) => new()
    {
        Id = id, Category = category, Region = pair.Source.Bounds, Magnitude = Math.Clamp(magnitude, 0, 1), SourceValue = source, GeneratedValue = generated,
        SourceVomId = pair.Source.Id, RenderVomId = pair.Render.Id, CorrectionTarget = target, Resolved = false,
    };

    private static string BorderProperty(VomElement s, VomElement r)
    {
        if (s.Border is null != r.Border is null)
        {
            return "border-width";
        }

        if (s.Border is { } a && r.Border is { } b)
        {
            if (DeltaE.Ciede2000(a.Color, b.Color) >= ErrorModel.BorderColourDeltaE)
            {
                return "border-color";
            }

            double[] sw = [a.Widths.Top, a.Widths.Right, a.Widths.Bottom, a.Widths.Left], rw = [b.Widths.Top, b.Widths.Right, b.Widths.Bottom, b.Widths.Left];
            if (sw.Zip(rw).Any(x => Math.Abs(x.First - x.Second) >= 1))
            {
                return "border-width";
            }
        }

        return "border-radius";
    }

    private static double Offset(Box s, Box r)
    {
        double sx = s.X + s.SubPixel.Dx + ((s.Width + s.SubPixel.Dw) / 2.0), sy = s.Y + s.SubPixel.Dy + ((s.Height + s.SubPixel.Dh) / 2.0);
        double rx = r.X + r.SubPixel.Dx + ((r.Width + r.SubPixel.Dw) / 2.0), ry = r.Y + r.SubPixel.Dy + ((r.Height + r.SubPixel.Dh) / 2.0);
        return Math.Sqrt(((rx - sx) * (rx - sx)) + ((ry - sy) * (ry - sy)));
    }

    private static Box Clip(Box b, int width, int height)
    {
        int x = Math.Max(0, b.X), y = Math.Max(0, b.Y);
        return new Box(x, y, Math.Max(0, Math.Min(width, b.Right) - x), Math.Max(0, Math.Min(height, b.Bottom) - y));
    }

    private static string Describe(VomElement e) => string.Create(CultureInfo.InvariantCulture, $"{e.PrimitiveType} {At(e.Bounds)} {Extent(e.Bounds)}");

    private static string Hex(Color? c) => c?.ToHex() ?? "none";

    private static string Border(VomElement e) => e.Border is { } b
        ? string.Create(CultureInfo.InvariantCulture, $"{b.Widths.Top}/{b.Widths.Right}/{b.Widths.Bottom}/{b.Widths.Left} {b.Color.ToHex()} r{e.Radius.TopLeft}/{e.Radius.TopRight}/{e.Radius.BottomRight}/{e.Radius.BottomLeft}")
        : string.Create(CultureInfo.InvariantCulture, $"none r{e.Radius.TopLeft}/{e.Radius.TopRight}/{e.Radius.BottomRight}/{e.Radius.BottomLeft}");

    private static string At(Box b) => string.Create(CultureInfo.InvariantCulture, $"x={b.X} y={b.Y}");

    private static string Extent(Box b) => string.Create(CultureInfo.InvariantCulture, $"w={b.Width} h={b.Height}");
}
