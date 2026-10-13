using Uxc.Core.Ids;
using Uxc.Primitives.Shapes;
using Uxc.Semantic.Model;
using Uxc.Vom;

namespace Uxc.Generation.Css;

/// <summary>Why an element asks to be positioned absolutely (FR-156).</summary>
public enum AbsoluteReason
{
    /// <summary>It is an overlay: its layout node is an <see cref="LayoutKind.AbsoluteOverlay"/>.</summary>
    Overlay,

    /// <summary>A badge over what it marks.</summary>
    Badge,

    /// <summary>A floating icon over other content.</summary>
    FloatingIcon,

    /// <summary>A decorative shape, without content, layered over others.</summary>
    DecorativeShape,

    /// <summary>Fidelity cannot otherwise be preserved; the reason is recorded in the source-map comment.</summary>
    FidelityFallback,
}

/// <summary>A request to position an element absolutely.</summary>
/// <param name="SemanticId">The element.</param>
/// <param name="Reason">Why.</param>
/// <param name="Detail">For <see cref="AbsoluteReason.FidelityFallback"/>: what flow cannot reproduce (required).</param>
public sealed record PositioningRequest(ElementId SemanticId, AbsoluteReason Reason, string? Detail = null);

/// <summary>The policy's answer.</summary>
/// <param name="Absolute">Whether the element is positioned absolutely.</param>
/// <param name="Why">Why the request was granted or refused, in words.</param>
/// <param name="SourceMapNote">For a granted fidelity fallback: the note appended to the rule's source-map comment.</param>
public sealed record PositioningDecision(bool Absolute, string Why, string? SourceMapNote = null);

/// <summary>
/// The single gate that may emit <c>position: absolute</c> (tasks.md T128; FR-154–FR-156; contracts/generated-output.md §3):
/// the page is laid out in flow, and an element is taken out of it only for what FR-156 lists, each checked against the model.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><see cref="AbsoluteReason.Overlay"/>: the element has an <see cref="LayoutKind.AbsoluteOverlay"/> layout node.</item>
/// <item><see cref="AbsoluteReason.Badge"/>: a <see cref="ControlType.Badge"/> control whose VOM element overlaps another.</item>
/// <item><see cref="AbsoluteReason.FloatingIcon"/>: an icon region overlapping another element.</item>
/// <item><see cref="AbsoluteReason.DecorativeShape"/>: a shape (rectangle, rounded rectangle, circle, ellipse, polygon, line)
/// that the model leaves generic (an Unknown control or container without children) and that overlaps another element.</item>
/// <item><see cref="AbsoluteReason.FidelityFallback"/>: any element, when the request says what flow cannot reproduce; the
/// reason is recorded in the rule's source-map comment, so the exception is visible in the output.</item>
/// </list>
/// <para>
/// The page itself is never absolute. Everything else is refused, and the element stays in flow. No other code in the
/// generators writes the <c>absolute</c> value (an architecture test holds that).
/// </para>
/// </remarks>
public sealed class PositioningPolicy
{
    /// <summary>The CSS value the policy alone may write.</summary>
    private const string AbsoluteValue = "absolute";

    private static readonly HashSet<PrimitiveType> Shapes =
        [PrimitiveType.Rectangle, PrimitiveType.RoundedRectangle, PrimitiveType.Circle, PrimitiveType.Ellipse, PrimitiveType.Polygon, PrimitiveType.Line];

    private readonly SemanticUiModel _model;
    private readonly Uxc.Vom.Vom _vom;
    private readonly HashSet<ElementId> _overlays;
    private readonly Dictionary<ElementId, SemanticControl> _controls;
    private readonly Dictionary<ElementId, SemanticContainer> _containers;

    /// <summary>The policy over <paramref name="model"/> and its VOM.</summary>
    public PositioningPolicy(SemanticUiModel model, Uxc.Vom.Vom vom)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(vom);
        _model = model;
        _vom = vom;
        _overlays = [.. model.Layout.Where(n => n.Kind == LayoutKind.AbsoluteOverlay).Select(n => n.ContainerId)];
        _controls = model.Controls.ToDictionary(c => c.Id);
        _containers = model.Containers.ToDictionary(c => c.Id);
    }

    /// <summary>Grants or refuses <paramref name="request"/>.</summary>
    public PositioningDecision Decide(PositioningRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ElementId id = request.SemanticId;
        if (id == _model.Page.Id)
        {
            return new(false, "the page is never absolutely positioned (FR-154)");
        }

        VomElement? vom = VomOf(id);
        bool overlaps = vom is { Overlaps.Count: > 0 };
        return request.Reason switch
        {
            AbsoluteReason.Overlay => _overlays.Contains(id)
                ? new(true, "an absolute overlay (its layout node)")
                : new(false, "no AbsoluteOverlay layout node"),
            AbsoluteReason.Badge => _controls.TryGetValue(id, out SemanticControl? badge) && badge.Type == ControlType.Badge && overlaps
                ? new(true, "a badge over what it marks")
                : new(false, "not a badge overlapping another element"),
            AbsoluteReason.FloatingIcon => vom is { PrimitiveType: PrimitiveType.IconRegion } && overlaps
                ? new(true, "a floating icon")
                : new(false, "not an icon overlapping another element"),
            AbsoluteReason.DecorativeShape => vom is not null && Shapes.Contains(vom.PrimitiveType) && overlaps && Generic(id)
                ? new(true, "a decorative shape")
                : new(false, "not a generic shape overlapping another element"),
            AbsoluteReason.FidelityFallback => Note(request.Detail) is string note
                ? new(true, "fidelity cannot otherwise be preserved", $"absolute: {note}")
                : new(false, "a fidelity fallback must say what flow cannot reproduce"),
            _ => new(false, "not a reason FR-156 allows"),
        };
    }

    /// <summary>The declarations a granted decision adds: <c>position: absolute</c>; none for a refusal.</summary>
    public static IReadOnlyList<CssDeclaration> Declarations(PositioningDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        return decision.Absolute ? [new CssDeclaration("position", AbsoluteValue)] : [];
    }

    private VomElement? VomOf(ElementId id) =>
        _controls.TryGetValue(id, out SemanticControl? c) ? _vom.Elements.FirstOrDefault(e => e.Id == c.VomId)
        : _containers.TryGetValue(id, out SemanticContainer? k) && k.VomId is ElementId v ? _vom.Elements.FirstOrDefault(e => e.Id == v)
        : null;

    // Left generic by the model: an Unknown control, or an Unknown container holding nothing.
    private bool Generic(ElementId id) =>
        (_controls.TryGetValue(id, out SemanticControl? c) && c.Type == ControlType.Unknown && string.IsNullOrEmpty(c.Text))
        || (_containers.TryGetValue(id, out SemanticContainer? k) && k.Type == ContainerType.Unknown && k.ChildIds.Count == 0);

    // A reason fit for a source-map comment: lower case, safe characters only, at most 120 of them; null when none remains.
    private static string? Note(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return null;
        }

        string safe = new([.. detail.ToLowerInvariant().Select(ch => char.IsAsciiLetterOrDigit(ch) || ch is ' ' or ',' or '.' or '-' or '(' or ')' ? ch : ' ')]);
        safe = string.Join(' ', safe.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return safe.Length == 0 ? null : safe.Length > 120 ? safe[..120].TrimEnd() : safe;
    }
}
