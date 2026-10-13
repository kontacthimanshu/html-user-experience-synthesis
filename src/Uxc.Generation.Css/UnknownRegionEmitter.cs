using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Shapes;
using Uxc.Semantic.Model;
using Uxc.Vom;

namespace Uxc.Generation.Css;

/// <summary>How an unknown region is represented in the output.</summary>
public enum UnknownRendering
{
    /// <summary>A CSS-only <c>pxr-visual-region</c>: its fill, border, radius, shadow and gradient reproduce it.</summary>
    Css,

    /// <summary>A raster crop of its exact source pixels, its live descendants masked out (they draw themselves).</summary>
    Raster,

    /// <summary>Inside an ancestor's crop, which already shows it: its own box is drawn transparent.</summary>
    Covered,
}

/// <summary>What the emitter decided for one generic element, and why.</summary>
/// <param name="SemanticId">The generic element (an Unknown control or container).</param>
/// <param name="VomId">Its VOM element.</param>
/// <param name="Rendering">How it is represented.</param>
/// <param name="Reason">Why: the CSS fidelity, what CSS cannot draw, or the covering crop.</param>
public sealed record UnknownRegionDecision(ElementId SemanticId, ElementId VomId, UnknownRendering Rendering, string Reason);

/// <summary>One whole-element crop the exporter makes.</summary>
/// <param name="SemanticId">The element cropped.</param>
/// <param name="VomId">Its VOM element.</param>
/// <param name="Usage">An <c>&lt;img&gt;</c> or a background layer.</param>
/// <param name="Reason">Why it is a raster (for the run report).</param>
/// <param name="Masks">The boxes of its live descendants and recognised text, each painted with the colour behind it.</param>
public sealed record WholeCrop(ElementId SemanticId, ElementId VomId, RasterUsage Usage, string Reason, IReadOnlyList<CropMask> Masks);

/// <summary>A box blanked out of a crop with the colour behind it, so the live element drawn there is not doubled.</summary>
/// <param name="Box">The box, in source pixels.</param>
/// <param name="Fill">The colour painted over it.</param>
public sealed record CropMask(Box Box, Color Fill);

/// <summary>The emitter's plan: a decision per generic element, the crops to make and the elements those crops cover.</summary>
/// <param name="Decisions">One per generic element, in document order.</param>
/// <param name="Crops">The whole-element crops.</param>
/// <param name="Covered">Generic elements inside a crop (drawn transparent; their own text lines are not cropped again).</param>
public sealed record UnknownRegionPlan(IReadOnlyList<UnknownRegionDecision> Decisions, IReadOnlyList<WholeCrop> Crops, IReadOnlySet<ElementId> Covered);

/// <summary>The emitter's result: its plan and the raster export made from it.</summary>
/// <param name="Plan">The decisions.</param>
/// <param name="Raster">The crops, their CSS and the raster-fallback ratio.</param>
public sealed record UnknownRegionEmission(UnknownRegionPlan Plan, RasterExport Raster);

/// <summary>
/// Represents every region the recognition engine did not understand (tasks.md T142; spec US8; FR-110–FR-113; research R-016).
/// </summary>
/// <remarks>
/// <para>
/// <b>Generic elements</b> are the Unknown controls and the Unknown containers drawn in the source. Each is decided once,
/// outermost first, in document order:
/// </para>
/// <list type="bullet">
/// <item><b>CSS</b> when its appearance is representable: its shape is one the box model draws (a rectangle, rounded rectangle,
/// circle, ellipse, line or gradient box) and the paint CSS would produce from its measured fill or gradient, border and radii
/// matches at least <see cref="RepresentableShare"/> of its own source pixels (ΔE00 ≤ <see cref="Jnd"/>; its descendants, which
/// are drawn or decided on their own, its text and its anti-aliased edges left out). It stays a <c>pxr-visual-region</c> styled
/// by <see cref="CssGenerator"/>. A generic text line is not decided: its text, or its own line crop, draws it.</item>
/// <item><b>Raster</b> otherwise, through <see cref="RasterRegionExporter"/>: a crop of its exact source pixels. Meaningful media
/// (an image region holding nothing live) becomes an <c>&lt;img&gt;</c>; anything else is a background layer, so the element
/// keeps its place in the tree and in the flow. Its recognisable descendants are not rasterised: they stay semantic and draw
/// themselves, and their boxes (and its own recognised text) are masked out of the crop with the colour behind them, so nothing
/// is doubled. Generic descendants on the way down are <b>covered</b>: the crop shows them, so their own boxes are drawn
/// transparent and keep only their geometry.</item>
/// </list>
/// <para>
/// <b>Recognised media</b> (an Image, Avatar or Icon control) is never redrawn in CSS: it is a crop of its exact source pixels, an
/// <c>&lt;img&gt;</c> when nothing live lies on it (tasks.md T160; FR-101), unless <see cref="RasterInputs.Substituted"/> says a
/// Bootstrap Icons glyph draws it.
/// </para>
/// <para>Layout-derived containers (no VOM element) are transparent wrappers: the descent passes through them.</para>
/// </remarks>
public sealed class UnknownRegionEmitter
{
    /// <summary>The share of an element's pixels CSS must reproduce for it to stay CSS-only.</summary>
    public const double RepresentableShare = 0.97;

    /// <summary>The colour difference (ΔE00) under which a pixel matches: one just-noticeable difference.</summary>
    public const double Jnd = 2.3;

    private static readonly HashSet<PrimitiveType> BoxShapes =
        [PrimitiveType.Rectangle, PrimitiveType.RoundedRectangle, PrimitiveType.Circle, PrimitiveType.Ellipse, PrimitiveType.Line, PrimitiveType.GradientRegion];

    /// <summary>Decides every generic element and makes the crops.</summary>
    public UnknownRegionEmission Emit(RasterInputs inputs)
    {
        UnknownRegionPlan plan = Plan(inputs);
        return new UnknownRegionEmission(plan, new RasterRegionExporter().Export(inputs, plan));
    }

    /// <summary>Decides every generic element.</summary>
    public UnknownRegionPlan Plan(RasterInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        return new Planning(inputs).Run();
    }

    private sealed class Planning(RasterInputs inputs)
    {
        private readonly SemanticUiModel _model = inputs.Model;
        private readonly Uxc.Vom.Vom _vom = inputs.Vom;
        private readonly Dictionary<ElementId, SemanticControl> _controls = inputs.Model.Controls.ToDictionary(c => c.Id);
        private readonly Dictionary<ElementId, SemanticContainer> _containers = inputs.Model.Containers.ToDictionary(c => c.Id);
        private readonly ILookup<ElementId, TextContent> _text = inputs.Model.TextContent.ToLookup(t => t.SemanticId);
        private readonly List<UnknownRegionDecision> _decisions = [];
        private readonly List<WholeCrop> _crops = [];
        private readonly HashSet<ElementId> _covered = [];

        public UnknownRegionPlan Run()
        {
            Visit(_model.Page.Id);
            return new UnknownRegionPlan(_decisions, _crops, _covered);
        }

        private void Visit(ElementId id)
        {
            // A generic text line needs no decision: it is drawn as its text, or as its own line crop.
            if (VomOf(id) is VomElement element && Generic(id) && !_covered.Contains(id) && element.PrimitiveType != PrimitiveType.TextRegion)
            {
                Decide(id, element);
            }
            else if (VomOf(id) is VomElement media && Media(id) && !_covered.Contains(id))
            {
                // A recognised image, avatar or icon (not drawn as a glyph) is its own pixels: an <img> of the whole box (T160).
                List<CropMask> masks = [];
                List<ElementId> covered = [];
                Collect(id, media, masks, covered);
                Raster(id, media, masks, covered, masks.Count == 0 ? RasterUsage.Image : RasterUsage.Background, $"{_controls[id].Type} keeps its exact pixels");
            }

            foreach (ElementId child in ChildrenOf(id))
            {
                Visit(child);
            }
        }

        private void Decide(ElementId id, VomElement element)
        {
            List<CropMask> masks = [];
            List<ElementId> covered = [];
            Collect(id, element, masks, covered);

            // Its own text: recognised lines are drawn live (masked); unrecognised ones are part of its pixels.
            foreach (TextContent line in _text[id].Where(t => t.Text is not null))
            {
                masks.Add(new CropMask(_vom[line.VomId].Bounds, Behind(_vom[line.VomId], element)));
            }

            if (element.PrimitiveType == PrimitiveType.ImageRegion)
            {
                Raster(id, element, masks, covered, masks.Count == 0 ? RasterUsage.Image : RasterUsage.Background, "ImageRegion is meaningful media");
                return;
            }

            if (!BoxShapes.Contains(element.PrimitiveType))
            {
                Raster(id, element, masks, covered, RasterUsage.Background, $"{element.PrimitiveType} is not representable in CSS");
                return;
            }

            // Its own paint, every descendant (each drawn or decided on its own) and its own text left out.
            Box[] excluded = [.. masks.Select(m => m.Box), .. covered.Select(BoxOf).OfType<Box>(), .. _text[id].Select(t => _vom[t.VomId].Bounds)];
            double fidelity = Fidelity(inputs.Matrix, element, excluded);
            if (fidelity >= RepresentableShare)
            {
                _decisions.Add(new UnknownRegionDecision(id, element.Id, UnknownRendering.Css, $"CSS reproduces {fidelity:P1} of its pixels"));
                return;
            }

            Raster(id, element, masks, covered, RasterUsage.Background, $"CSS reproduces only {fidelity:P1} of its pixels");
        }

        private void Raster(ElementId id, VomElement element, List<CropMask> masks, List<ElementId> covered, RasterUsage usage, string reason)
        {
            _decisions.Add(new UnknownRegionDecision(id, element.Id, UnknownRendering.Raster, reason));
            _crops.Add(new WholeCrop(id, element.Id, usage, reason, masks));
            foreach (ElementId c in covered)
            {
                _covered.Add(c);
                if (VomOf(c) is VomElement v)
                {
                    _decisions.Add(new UnknownRegionDecision(c, v.Id, UnknownRendering.Covered, $"shown by the crop of {id}"));
                }
            }
        }

        // Down from `id` through generic descendants and layout wrappers, stopping at live ones (masked).
        private void Collect(ElementId id, VomElement outer, List<CropMask> masks, List<ElementId> covered)
        {
            foreach (ElementId child in ChildrenOf(id))
            {
                VomElement? v = VomOf(child);
                if (Live(child))
                {
                    if (BoxOf(child) is Box box)
                    {
                        masks.Add(new CropMask(box, v is null ? outer.Fill ?? White : Behind(v, outer)));
                    }

                    continue;
                }

                if (v is not null)
                {
                    covered.Add(child);
                    foreach (TextContent line in _text[child].Where(t => t.Text is not null))
                    {
                        masks.Add(new CropMask(_vom[line.VomId].Bounds, Behind(_vom[line.VomId], outer)));
                    }
                }

                Collect(child, outer, masks, covered);
            }
        }

        // A recognised element draws itself: a specialised type, or anything showing recognised text. A text line draws itself
        // too, as real text or as its own line crop. A drawn container of a specialised type paints itself; a layout wrapper (no
        // VOM element) does not, and a generic element does not.
        private bool Live(ElementId id) =>
            _controls.TryGetValue(id, out SemanticControl? c)
                ? c.Type != ControlType.Unknown || (c.TextRecognized && !string.IsNullOrEmpty(c.Text)) || _vom[c.VomId].PrimitiveType == PrimitiveType.TextRegion
                : _containers.TryGetValue(id, out SemanticContainer? k) && k.VomId is not null && k.Type != ContainerType.Unknown;

        // A recognised media control that no glyph draws (FR-101).
        private bool Media(ElementId id) =>
            _controls.TryGetValue(id, out SemanticControl? c) && c.Type is ControlType.Image or ControlType.Avatar or ControlType.Icon
            && !(inputs.Substituted?.Contains(id) ?? false);

        private bool Generic(ElementId id) =>
            _controls.TryGetValue(id, out SemanticControl? c) ? c.Type == ControlType.Unknown
            : _containers.TryGetValue(id, out SemanticContainer? k) && k.Type == ContainerType.Unknown && k.VomId is not null;

        private IEnumerable<ElementId> ChildrenOf(ElementId id) => _containers.TryGetValue(id, out SemanticContainer? k) ? k.ChildIds : [];

        private VomElement? VomOf(ElementId id) =>
            _controls.TryGetValue(id, out SemanticControl? c) ? _vom[c.VomId]
            : _containers.TryGetValue(id, out SemanticContainer? k) && k.VomId is ElementId v ? _vom[v] : null;

        private Box? BoxOf(ElementId id) => VomOf(id)?.Bounds ?? _containers.GetValueOrDefault(id)?.SourceGeometry;

        // The colour behind an element: its VOM parent's fill, else the outer element's, else white.
        private Color Behind(VomElement element, VomElement outer) =>
            (element.ParentId is ElementId p ? _vom[p].Fill : null) ?? outer.Fill ?? White;
    }

    private static readonly Color White = new(255, 255, 255);

    // The share of the element's pixels that the CSS paint of its measured appearance reproduces (ΔE00 ≤ Jnd). Pixels on its
    // anti-aliased outer edge or border edge, in an excluded box, or where it has no paint of its own (no fill) are left out.
    internal static double Fidelity(PixelMatrix matrix, VomElement e, IReadOnlyList<Box> excluded)
    {
        Box b = e.Bounds;
        int total = 0, matching = 0;
        for (int y = b.Y; y < b.Bottom; y++)
        {
            for (int x = b.X; x < b.Right; x++)
            {
                if (excluded.Any(box => box.Contains(x, y)))
                {
                    continue;
                }

                Part part = PartAt(e, x, y);
                if (part == Part.Edge || part == Part.Outside
                    || PartAt(e, x - 1, y) != part || PartAt(e, x + 1, y) != part || PartAt(e, x, y - 1) != part || PartAt(e, x, y + 1) != part)
                {
                    continue;
                }

                Color? expected = part == Part.Border ? e.Border!.Color : Paint(e, x, y);
                if (expected is not Color want)
                {
                    continue;
                }

                Rgba p = matrix[x, y];
                total++;
                matching += DeltaE.Ciede2000(want, new Color(p.R, p.G, p.B)) <= Jnd ? 1 : 0;
            }
        }

        return total == 0 ? 1 : (double)matching / total;
    }

    private enum Part
    {
        Outside,
        Edge,
        Border,
        Fill,
    }

    // Where a pixel centre lies in the element's CSS box: outside its rounded outline, on the outline's anti-aliased edge, in its
    // border band, or in its fill.
    private static Part PartAt(VomElement e, int x, int y)
    {
        Box b = e.Bounds;
        double px = x + 0.5, py = y + 0.5;
        double inside = RoundedDistance(px, py, b.X, b.Y, b.Right, b.Bottom, e.Radius);
        if (inside <= 0)
        {
            return Part.Outside;
        }

        if (inside < 1)
        {
            return Part.Edge;
        }

        if (e.Border is BorderInfo border)
        {
            Sides w = border.Widths;
            double widest = Math.Max(Math.Max(w.Top, w.Bottom), Math.Max(w.Left, w.Right));
            bool band = px - b.X < w.Left || b.Right - px < w.Right || py - b.Y < w.Top || b.Bottom - py < w.Bottom || inside < widest;
            return band ? Part.Border : Part.Fill;
        }

        return Part.Fill;
    }

    // The distance from a point to the outline of a rounded rectangle, positive inside.
    private static double RoundedDistance(double px, double py, double left, double top, double right, double bottom, Corners r)
    {
        double Corner(double cx, double cy, double radius) => radius - Math.Sqrt(((px - cx) * (px - cx)) + ((py - cy) * (py - cy)));
        if (px < left + r.TopLeft && py < top + r.TopLeft)
        {
            return Corner(left + r.TopLeft, top + r.TopLeft, r.TopLeft);
        }

        if (px > right - r.TopRight && py < top + r.TopRight)
        {
            return Corner(right - r.TopRight, top + r.TopRight, r.TopRight);
        }

        if (px > right - r.BottomRight && py > bottom - r.BottomRight)
        {
            return Corner(right - r.BottomRight, bottom - r.BottomRight, r.BottomRight);
        }

        if (px < left + r.BottomLeft && py > bottom - r.BottomLeft)
        {
            return Corner(left + r.BottomLeft, bottom - r.BottomLeft, r.BottomLeft);
        }

        return Math.Min(Math.Min(px - left, right - px), Math.Min(py - top, bottom - py));
    }

    // The colour CSS paints at a pixel of the fill: the gradient as CssGenerator writes it (linear at its angle, or radial as
    // an ellipse from the centre to the farthest corner), else the fill; none without either.
    private static Color? Paint(VomElement e, int x, int y)
    {
        if (e.Gradient is not GradientInfo g || g.Stops.Count < 2)
        {
            return e.Fill;
        }

        Box b = e.Bounds;
        double dx = x + 0.5 - (b.X + (b.Width / 2.0)), dy = y + 0.5 - (b.Y + (b.Height / 2.0));
        double t;
        if (g.Kind == GradientKind.Linear)
        {
            double a = g.Angle * Math.PI / 180;
            double length = Math.Abs(b.Width * Math.Sin(a)) + Math.Abs(b.Height * Math.Cos(a));
            t = (((dx * Math.Sin(a)) - (dy * Math.Cos(a))) / Math.Max(1, length)) + 0.5;
        }
        else
        {
            double rx = b.Width / 2.0 * Math.Sqrt(2), ry = b.Height / 2.0 * Math.Sqrt(2);
            t = Math.Sqrt(((dx / rx) * (dx / rx)) + ((dy / ry) * (dy / ry)));
        }

        GradientStop[] stops = [.. g.Stops.OrderBy(s => s.Offset)];
        t = Math.Clamp(t, stops[0].Offset, stops[^1].Offset);
        for (int i = 1; i < stops.Length; i++)
        {
            if (t <= stops[i].Offset)
            {
                double span = stops[i].Offset - stops[i - 1].Offset, f = span <= 0 ? 0 : (t - stops[i - 1].Offset) / span;
                Color c0 = stops[i - 1].Color, c1 = stops[i].Color;
                byte Mix(byte p, byte q) => (byte)Math.Round(p + ((q - p) * f));
                return new Color(Mix(c0.R, c1.R), Mix(c0.G, c1.G), Mix(c0.B, c1.B));
            }
        }

        return stops[^1].Color;
    }
}
