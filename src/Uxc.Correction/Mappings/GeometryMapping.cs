using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Generation.Css;
using Uxc.Primitives.Shapes;
using Uxc.Semantic.Model;
using Uxc.Validation;
using Uxc.Validation.Matching;

namespace Uxc.Correction.Mappings;

/// <summary>One correction: the difference that caused it, the element and property changed, and by how much (px).</summary>
/// <param name="DifferenceId">The <c>diff:</c> id of the causing difference (SC-019).</param>
/// <param name="SemanticId">The corrected element.</param>
/// <param name="Property">The layout property: <c>gap.top</c>, <c>gap.left</c>, <c>padding.top</c>, <c>padding.left</c>, <c>width</c> or <c>height</c>.</param>
/// <param name="Delta">The change in px.</param>
public sealed record AppliedCorrection(ElementId DifferenceId, ElementId SemanticId, string Property, double Delta)
{
    /// <summary>The style change itself, for corrections that are not a single geometry delta (T150: border, text, generic, hide).</summary>
    public StyleAdjustment? Adjustment { get; init; }

    /// <summary>The log form used in the report: <c>diff:00003→sem:00042.padding.left</c>.</summary>
    public string Log => $"{DifferenceId}→{SemanticId}.{Property}";
}

/// <summary>
/// Maps Position and Size differences to geometry corrections (research R-012; tasks.md T076).
/// </summary>
/// <remarks>
/// <para>
/// <b>Relative to the flow.</b> The generated CSS places each element by its margin from the previous sibling (gap) or
/// from its parent's content edge (padding), so an element moves whenever what it is placed against moves. Each
/// element's measured offset is therefore corrected only by the part that is its own: the offset minus that of its
/// reference (the previous sibling's far edge along the flow, the parent's edge otherwise). Correcting a parent or a
/// predecessor and its followers in the same iteration then never double-counts.
/// </para>
/// <para>
/// <b>Properties.</b> Along the flow, an element after a sibling corrects its <c>gap</c>; the first element, and every
/// element across the flow, corrects its <c>padding</c> offset from the parent. Size differences correct
/// <c>width</c> and <c>height</c>. Text elements are measured by their ink, which a box size cannot change, so their
/// size differences are left to text correction (T150) and they never pass a size change on to their followers.
/// </para>
/// <para>
/// <b>Thresholds.</b> Offsets and sizes are whole source pixels; a correction is made when its own part is at least
/// 1 px. A correction with no difference of its own (a follower compensating its predecessor's move) cites the
/// difference that caused it, so every correction has a <c>diff:</c> id. Elements without a matched render element are
/// assumed to move with their reference and are not corrected.
/// </para>
/// </remarks>
public static class GeometryMapping
{
    private readonly record struct Delta(int X, int Y, int W, int H)
    {
        public static Delta Zero => default;
    }

    /// <summary>The corrections for <paramref name="evaluation"/>, in document order.</summary>
    public static IReadOnlyList<AppliedCorrection> Plan(SemanticUiModel model, ValidationEvaluation evaluation) => Plan(model, evaluation, out _);

    /// <summary>
    /// The corrections for <paramref name="evaluation"/>, in document order, and <paramref name="placed"/>: each source VOM element
    /// and axis (vertical or not) on which its offset is closed, by its own element's correction or by moving with what that is
    /// placed against. Text drawn inside a control (its own VOM element) is not placed by the control's move.
    /// </summary>
    public static IReadOnlyList<AppliedCorrection> Plan(SemanticUiModel model, ValidationEvaluation evaluation, out IReadOnlySet<(ElementId Id, bool Vertical)> placed)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(evaluation);
        Planner planner = new(model, evaluation);
        IReadOnlyList<AppliedCorrection> plan = planner.Run();
        placed = planner.Placed;
        return plan;
    }

    /// <summary>Adds <paramref name="corrections"/> to <paramref name="current"/>.</summary>
    public static IReadOnlyDictionary<ElementId, StyleAdjustment> Apply(
        IReadOnlyDictionary<ElementId, StyleAdjustment> current, IEnumerable<AppliedCorrection> corrections)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(corrections);
        Dictionary<ElementId, StyleAdjustment> next = new(current);
        foreach (AppliedCorrection c in corrections)
        {
            StyleAdjustment change = c.Adjustment ?? c.Property switch
            {
                "gap.top" or "padding.top" => new(Top: c.Delta),
                "gap.left" or "padding.left" => new(Left: c.Delta),
                "width" => new(Width: c.Delta),
                "height" => new(Height: c.Delta),
                _ => throw new ArgumentException($"'{c.Property}' is not a geometry correction property.", nameof(corrections)),
            };
            next[c.SemanticId] = next.GetValueOrDefault(c.SemanticId, StyleAdjustment.None).Plus(change);
        }

        return next;
    }

    private sealed class Planner
    {
        private readonly SemanticUiModel _model;
        private readonly Dictionary<ElementId, SemanticContainer> _containers;
        private readonly Dictionary<ElementId, ElementId> _vomOf = [];
        private readonly Dictionary<ElementId, VomPair> _pairOf;
        private readonly Dictionary<(ElementId, DifferenceCategory), ElementId> _diffOf = [];
        private readonly Dictionary<ElementId, Delta> _box = [];
        private readonly Dictionary<ElementId, ElementId?> _cause = [];
        private readonly List<AppliedCorrection> _out = [];

        public HashSet<(ElementId, bool)> Placed { get; } = [];

        public Planner(SemanticUiModel model, ValidationEvaluation evaluation)
        {
            _model = model;
            _containers = model.Containers.ToDictionary(c => c.Id);
            foreach (SemanticControl c in model.Controls)
            {
                _vomOf[c.Id] = c.VomId;
            }

            foreach (SemanticContainer c in model.Containers)
            {
                if (c.VomId is ElementId v)
                {
                    _vomOf[c.Id] = v;
                }
            }

            _pairOf = evaluation.Matching.Pairs.ToDictionary(p => p.Source.Id);
            foreach (VisualDifference d in evaluation.Measurement.Differences)
            {
                if (d.SourceVomId is ElementId v)
                {
                    _diffOf.TryAdd((v, d.Category), d.Id);
                }
            }
        }

        public IReadOnlyList<AppliedCorrection> Run()
        {
            ElementId page = _model.Page.Id;
            _box[page] = Delta.Zero;
            _cause[page] = null;
            Visit(page);
            return _out;
        }

        private void Visit(ElementId parent)
        {
            if (!_containers.TryGetValue(parent, out SemanticContainer? container))
            {
                return;
            }

            bool horizontal = _model.Layout.FirstOrDefault(n => n.ContainerId == parent && n.Kind != LayoutKind.AbsoluteOverlay)?.Kind == LayoutKind.Horizontal;
            ElementId? previous = null;
            foreach (ElementId child in container.ChildIds)
            {
                if (_box.ContainsKey(child))
                {
                    continue;   // a malformed tree that lists an element twice: place it once
                }

                Place(child, parent, previous, horizontal);
                previous = child;
                Visit(child);
            }
        }

        private void Place(ElementId id, ElementId parent, ElementId? previous, bool horizontal)
        {
            Delta p = _box[parent];
            Delta? s = previous is ElementId prev ? _box[prev] : null;
            (int refX, int refY) = horizontal
                ? (s is Delta a ? a.X + a.W : p.X, p.Y)
                : (p.X, s is Delta b ? b.Y + b.H : p.Y);
            ElementId? inherited = (previous is ElementId q ? _cause[q] : null) ?? _cause[parent];

            if (!_vomOf.TryGetValue(id, out ElementId vom) || !_pairOf.TryGetValue(vom, out VomPair? pair))
            {
                _box[id] = new Delta(refX, refY, 0, 0);
                _cause[id] = inherited;
                return;
            }

            Box sb = pair.Source.Bounds, rb = pair.Render.Bounds;
            bool text = pair.Source.PrimitiveType == PrimitiveType.TextRegion;
            Delta d = new(rb.X - sb.X, rb.Y - sb.Y, text ? 0 : rb.Width - sb.Width, text ? 0 : rb.Height - sb.Height);
            _box[id] = d;

            ElementId? position = _diffOf.TryGetValue((vom, DifferenceCategory.Position), out ElementId pd) ? pd : null;
            ElementId? size = _diffOf.TryGetValue((vom, DifferenceCategory.Size), out ElementId zd) ? zd : null;
            ElementId? cause = position ?? inherited;
            _cause[id] = position ?? size ?? inherited;

            int ownX = d.X - refX, ownY = d.Y - refY;
            bool first = previous is null;
            if (Math.Abs(ownY) >= 1 && cause is ElementId cy)
            {
                _out.Add(new(cy, id, !horizontal && !first ? "gap.top" : "padding.top", -ownY));
            }

            if (Math.Abs(ownX) >= 1 && cause is ElementId cx)
            {
                _out.Add(new(cx, id, horizontal && !first ? "gap.left" : "padding.left", -ownX));
            }

            // Its offset is closed on an axis when its own part is corrected, or it has none and moves with its reference.
            if (d.Y != 0 && (ownY == 0 || cause is not null))
            {
                Placed.Add((vom, true));
            }

            if (d.X != 0 && (ownX == 0 || cause is not null))
            {
                Placed.Add((vom, false));
            }

            if (size is ElementId sz)
            {
                if (Math.Abs(d.W) >= 1)
                {
                    _out.Add(new(sz, id, "width", -d.W));
                }

                if (Math.Abs(d.H) >= 1)
                {
                    _out.Add(new(sz, id, "height", -d.H));
                }
            }
        }
    }
}
