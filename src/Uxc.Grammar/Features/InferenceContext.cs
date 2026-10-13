using Cssimg.Core.Pixels;
using Uxc.Core.Ids;
using Uxc.Grammar.Rules;
using Uxc.Primitives.Shapes;
using Uxc.Spatial;
using Uxc.Vom;

namespace Uxc.Grammar.Features;

/// <summary>
/// Everything a feature extractor may consult: the VOM, the spatial graph, relational geometry, local scales, text
/// lines (research R-007; tasks.md T041) and, when given, the source pixels (tasks.md T083: control features look inside
/// small controls the detector reports as opaque regions). Read-only; one instance per run.
/// </summary>
public sealed class InferenceContext
{
    private readonly IReadOnlyDictionary<ElementId, string> _recognizedText;
    private readonly double _pageXHeight;

    /// <summary>Creates the context.</summary>
    /// <param name="vom">The VOM.</param>
    /// <param name="graph">Its spatial graph.</param>
    /// <param name="geometry">Its relational geometry.</param>
    /// <param name="recognizedText">OCR text per text element, when available (US9); absent text is <see langword="null"/>.</param>
    /// <param name="pixels">The source matrix the VOM was built from, for features that read a control's interior.</param>
    public InferenceContext(Uxc.Vom.Vom vom, SpatialGraph graph, RelationalGeometry geometry, IReadOnlyDictionary<ElementId, string>? recognizedText = null, PixelMatrix? pixels = null)
    {
        ArgumentNullException.ThrowIfNull(vom);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(geometry);
        Vom = vom;
        Graph = graph;
        Geometry = geometry;
        if (pixels is not null && (pixels.Width != vom.Width || pixels.Height != vom.Height))
        {
            throw new ArgumentException($"The pixel matrix is {pixels.Width}×{pixels.Height}; the VOM is {vom.Width}×{vom.Height}.", nameof(pixels));
        }

        Pixels = pixels;
        _recognizedText = recognizedText ?? new Dictionary<ElementId, string>();
        TextLines = [.. vom.Elements.Where(e => e.PrimitiveType == PrimitiveType.TextRegion)];
        _pageXHeight = Median(TextLines.Where(t => t.Text is { XHeight: > 0 }).Select(t => t.Text!.XHeight)) ?? 0;
    }

    /// <summary>The VOM.</summary>
    public Uxc.Vom.Vom Vom { get; }

    /// <summary>The spatial graph.</summary>
    public SpatialGraph Graph { get; }

    /// <summary>Relational geometry.</summary>
    public RelationalGeometry Geometry { get; }

    /// <summary>The source pixels, when the context was built with them; features that need them score 0 without.</summary>
    public PixelMatrix? Pixels { get; }

    /// <summary>The text-line elements, in id order.</summary>
    public IReadOnlyList<VomElement> TextLines { get; }

    /// <summary>The OCR text of a text element, or <see langword="null"/> when not recognised.</summary>
    public string? RecognizedText(ElementId id) => _recognizedText.TryGetValue(id, out string? text) ? text : null;

    /// <summary>Every recognised text by element id, so a context rebuilt around inserted elements keeps it (ids are stable).</summary>
    public IReadOnlyDictionary<ElementId, string> RecognizedTexts => _recognizedText;

    /// <summary>The element's parent, or <see langword="null"/> for the root.</summary>
    public VomElement? Parent(VomElement element) => element.ParentId is ElementId p ? Vom[p] : null;

    /// <summary>The element's children, in (y, x) order.</summary>
    public IEnumerable<VomElement> Children(VomElement element) => element.ChildIds.Select(id => Vom[id]);

    /// <summary>The element's siblings, in (y, x) order.</summary>
    public IEnumerable<VomElement> Siblings(VomElement element) => element.SiblingIds.Select(id => Vom[id]);

    /// <summary>The spatial edge (<paramref name="from"/>, <paramref name="kind"/>, <paramref name="to"/>), if any.</summary>
    public SpatialRelationship? Edge(ElementId from, RelationKind kind, ElementId to) => Graph.Find(from, kind, to);

    /// <summary>
    /// The element's local scale in pixels for <paramref name="relativeTo"/> (FR-114):
    /// <list type="bullet">
    /// <item><see cref="RelativeTo.FontXHeight"/>: its own x-height if text, else the median x-height of its text
    /// children, of its text siblings, or of the page; with no text anywhere, the sibling median.</item>
    /// <item><see cref="RelativeTo.SiblingMedian"/>: the spatial graph's local scale (median height of it and its siblings).</item>
    /// <item><see cref="RelativeTo.PageWidth"/>: the page width.</item>
    /// <item><see cref="RelativeTo.LocalDensity"/>: the median gap to its laid-out neighbours (above, below, left,
    /// right, near), else the sibling median.</item>
    /// </list>
    /// </summary>
    public double Scale(ElementId id, RelativeTo relativeTo)
    {
        VomElement e = Vom[id];
        double siblingMedian = Graph.LocalScale[id];
        switch (relativeTo)
        {
            case RelativeTo.FontXHeight:
                if (e.Text is { XHeight: > 0 } own)
                {
                    return own.XHeight;
                }

                return Median(Children(e).Where(c => c.Text is { XHeight: > 0 }).Select(c => c.Text!.XHeight))
                    ?? Median(Siblings(e).Where(s => s.Text is { XHeight: > 0 }).Select(s => s.Text!.XHeight))
                    ?? (_pageXHeight > 0 ? _pageXHeight : siblingMedian);

            case RelativeTo.SiblingMedian:
                return siblingMedian;

            case RelativeTo.PageWidth:
                return Vom.Width;

            default:
                return Median(Graph.EdgesFrom(id)
                    .Where(r => r.Kind is RelationKind.Above or RelationKind.Below or RelationKind.LeftOf or RelationKind.RightOf or RelationKind.Near && r.Measure > 0)
                    .Select(r => r.Measure)) ?? siblingMedian;
        }
    }

    private static double? Median(IEnumerable<double> values)
    {
        double[] sorted = [.. values.Order()];
        return sorted.Length == 0 ? null
            : sorted.Length % 2 == 1 ? sorted[sorted.Length / 2]
            : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2;
    }
}
