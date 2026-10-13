using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Primitives;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Content;
using Uxc.Primitives.Shapes;

namespace Uxc.Vom;

/// <summary>
/// A node of the visual object model (data-model §4, <c>VOMElement</c>): a detected primitive, or an inferred
/// (latent) element, placed in the containment tree.
/// </summary>
public sealed record VomElement
{
    /// <summary>The <c>vom:</c> id (the primitive's id; inferred elements take the next free ordinal).</summary>
    public required ElementId Id { get; init; }

    /// <summary>The primitive type (FR-009).</summary>
    public required PrimitiveType PrimitiveType { get; init; }

    /// <summary>Absolute geometry, never discarded (FR-087, FR-089).</summary>
    public required Box Bounds { get; init; }

    /// <summary>The fill (or ink, for text and icons).</summary>
    public required Color? Fill { get; init; }

    /// <summary>A smooth fill.</summary>
    public GradientInfo? Gradient { get; init; }

    /// <summary>The border.</summary>
    public BorderInfo? Border { get; init; }

    /// <summary>Corner radii (zero for non-rectangles).</summary>
    public required Corners Radius { get; init; }

    /// <summary>The fill's opacity, in [0, 1].</summary>
    public required double Opacity { get; init; }

    /// <summary>Drop shadows (evidence and a visual property).</summary>
    public required IReadOnlyList<ShadowInfo> Shadow { get; init; }

    /// <summary>Edge evidence.</summary>
    public required EdgeInfo Edges { get; init; }

    /// <summary><see cref="BoundaryKind.Explicit"/> for detected elements, <see cref="BoundaryKind.Latent"/> for inferred ones.</summary>
    public required BoundaryKind BoundaryKind { get; init; }

    /// <summary>The children that are internal marks: text, icons, and small shapes (dots, checks) drawn inside it.</summary>
    public required IReadOnlyList<ElementId> ForegroundRegions { get; init; }

    /// <summary>The enclosing element, or <see langword="null"/> for the root.</summary>
    public required ElementId? ParentId { get; init; }

    /// <summary>Enclosed elements, ordered by (y, x).</summary>
    public required IReadOnlyList<ElementId> ChildIds { get; init; }

    /// <summary>The parent's other children, ordered by (y, x).</summary>
    public required IReadOnlyList<ElementId> SiblingIds { get; init; }

    /// <summary>Paint order: 0 is painted first (the page). Children are above their parent (FR-023).</summary>
    public required int ZOrder { get; init; }

    /// <summary>Elements whose bounds intersect this one's while neither encloses the other.</summary>
    public required IReadOnlyList<ElementId> Overlaps { get; init; }

    /// <summary>For inferred properties: the latent boundary of an inferred element.</summary>
    public Confidence? Confidence { get; init; }

    /// <summary>The <c>px:</c> regions covered (empty for inferred elements) (FR-020, SC-025).</summary>
    public required IReadOnlyList<ElementId> SourceRegions { get; init; }

    /// <summary>SHA-256 of the covered pixel set (absent for inferred elements).</summary>
    public required string? PixelSetDigest { get; init; }

    /// <summary>True for an outline with no interior of its own.</summary>
    public required bool Hollow { get; init; }

    /// <summary>Text measurements, for text elements.</summary>
    public TextMetrics? Text { get; init; }

    /// <summary>What an icon or image element depicts (FR-099); null for every other element.</summary>
    public MediaKind? Media { get; init; }
}

/// <summary>An element inferred from context, to be inserted with <see cref="VomBuilder.AddInferred"/> (research R-006).</summary>
/// <param name="Type">The inferred primitive type.</param>
/// <param name="Bounds">The inferred bounds.</param>
/// <param name="Fill">The fill, usually the parent's (white on white).</param>
/// <param name="Confidence">How sure the inference is.</param>
public sealed record InferredElement(PrimitiveType Type, Box Bounds, Color? Fill, Confidence Confidence);

/// <summary>The visual object model of one source image: elements in id order, with their containment tree.</summary>
public sealed class Vom
{
    private readonly Dictionary<ElementId, VomElement> _byId;

    internal Vom(int width, int height, double scaleFactor, IReadOnlyList<VomElement> elements, VomContext? context)
    {
        Width = width;
        Height = height;
        ScaleFactor = scaleFactor;
        Elements = elements;
        Context = context;
        _byId = elements.ToDictionary(e => e.Id);
        Root = elements.Where(e => e.ParentId is null).OrderByDescending(e => e.Bounds.Area).ThenBy(e => e.Id).First();
    }

    /// <summary>Source width in pixels.</summary>
    public int Width { get; }

    /// <summary>Source height in pixels.</summary>
    public int Height { get; }

    /// <summary>The device scale factor (research R-004).</summary>
    public double ScaleFactor { get; }

    /// <summary>All elements, in id order.</summary>
    public IReadOnlyList<VomElement> Elements { get; }

    /// <summary>The root: the largest element without a parent (the page).</summary>
    public VomElement Root { get; }

    // Null for a VOM restored from its artefact (Restore): it cannot take inferred elements.
    internal VomContext? Context { get; }

    /// <summary>
    /// A VOM restored from its published elements (<c>vom.json</c>; tasks.md T152), for re-validating a run without
    /// re-analysing it. It answers every query the original did, but cannot take inferred elements.
    /// </summary>
    public static Vom Restore(int width, int height, double scaleFactor, IReadOnlyList<VomElement> elements)
    {
        ArgumentNullException.ThrowIfNull(elements);
        if (elements.Count == 0)
        {
            throw new ArgumentException("A VOM has at least its page element.", nameof(elements));
        }

        return new Vom(width, height, scaleFactor, [.. elements.OrderBy(e => e.Id)], null);
    }

    private VomContext Analysis => RequireContext();

    internal VomContext RequireContext() => Context ?? throw new InvalidOperationException("A VOM restored from its artefact cannot take inferred elements or lose elements.");

    /// <summary>The element with id <paramref name="id"/>.</summary>
    public VomElement this[ElementId id] => _byId[id];

    /// <summary>
    /// A copy without the leaf element <paramref name="id"/> — a fault-injection seam for tests only (tasks.md T141): the
    /// element's source regions keep their <c>Recognized</c> ledger entries, and no later stage can account for them.
    /// </summary>
    internal Vom Without(ElementId id)
    {
        VomElement gone = _byId[id];
        if (gone.ParentId is null || gone.ChildIds.Count > 0)
        {
            throw new ArgumentException($"{id} is not a leaf element.", nameof(id));
        }

        VomElement Strip(VomElement e) => e with
        {
            ChildIds = [.. e.ChildIds.Where(c => c != id)],
            SiblingIds = [.. e.SiblingIds.Where(s => s != id)],
            Overlaps = [.. e.Overlaps.Where(o => o != id)],
        };
        VomContext context = new()
        {
            Regions = Analysis.Regions,
            ElementOfRegion = Analysis.ElementOfRegion.Where(p => p.Value != id).ToDictionary(p => p.Key, p => p.Value),
            Silhouettes = Analysis.Silhouettes,
            Nodes = [.. Analysis.Nodes.Where(n => n.Id != id).Select(Strip)],
        };
        return new Vom(Width, Height, ScaleFactor, [.. Elements.Where(e => e.Id != id).Select(Strip)], context);
    }

    /// <summary>True when <paramref name="id"/> lies anywhere below <paramref name="ancestor"/>.</summary>
    public bool IsDescendantOf(ElementId id, ElementId ancestor)
    {
        for (ElementId? p = _byId[id].ParentId; p is ElementId current; p = _byId[current].ParentId)
        {
            if (current == ancestor)
            {
                return true;
            }
        }

        return false;
    }
}
