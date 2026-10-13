using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;

namespace Uxc.Layout;

/// <summary>The direction of a row or stack (data-model §8 <c>LayoutModel</c>: <c>VerticalLayout</c>, <c>HorizontalLayout</c>).</summary>
public enum LayoutDirection
{
    /// <summary>Items stacked top to bottom.</summary>
    Vertical,

    /// <summary>Items side by side, left to right.</summary>
    Horizontal,
}

/// <summary>Cross-axis placement of a group's items.</summary>
public enum CrossAlignment
{
    /// <summary>Items share their leading edge (left in a column, top in a row).</summary>
    Start,

    /// <summary>Items share their centre line.</summary>
    Center,

    /// <summary>Items share their trailing edge.</summary>
    End,

    /// <summary>Items fill the group's cross extent.</summary>
    Stretch,

    /// <summary>No shared edge or centre.</summary>
    None,
}

/// <summary>One item of a layout group: a VOM element, or a nested row of several.</summary>
/// <param name="ElementId">The VOM element, for an element item.</param>
/// <param name="GroupId">The nested group (<c>lay:</c>), for a row item.</param>
/// <param name="Box">The item's absolute box (FR-089).</param>
public sealed record LayoutItem(ElementId? ElementId, ElementId? GroupId, Box Box);

/// <summary>
/// A layout group (analysis layer; the semantic stage projects it to a <c>LayoutNode</c>): a container's children
/// arranged in one direction, with their measured gaps, padding and alignment, and every item's absolute box.
/// </summary>
/// <param name="Id">The <c>lay:</c> id.</param>
/// <param name="ContainerId">The VOM container laid out; <see langword="null"/> for a row derived from the layout alone.</param>
/// <param name="ParentGroupId">For a derived row: the group it is an item of.</param>
/// <param name="Direction">Vertical or horizontal.</param>
/// <param name="Items">The items in layout order.</param>
/// <param name="Gap">The median gap between consecutive items along the direction, in px (0 for one item).</param>
/// <param name="Padding">Top, right, bottom and left distances from the container's edges to the items (zero for a derived row).</param>
/// <param name="Cross">The cross-axis alignment.</param>
/// <param name="Bounds">The union of the items' boxes.</param>
/// <param name="Confidence">How regular the arrangement is (see <see cref="LayoutInferrer"/>).</param>
public sealed record LayoutGroup(
    ElementId Id, ElementId? ContainerId, ElementId? ParentGroupId, LayoutDirection Direction, IReadOnlyList<LayoutItem> Items,
    double Gap, (double Top, double Right, double Bottom, double Left) Padding, CrossAlignment Cross, Box Bounds, Confidence Confidence)
{
    /// <summary>The arrangement (tasks.md T120; FR-082). It defaults from the direction (a row or a stack).</summary>
    public LayoutGroupKind Kind { get; init; } = Direction == LayoutDirection.Horizontal ? LayoutGroupKind.Horizontal : LayoutGroupKind.Vertical;

    /// <summary>For a <see cref="LayoutGroupKind.Grid"/>: its tracks and gaps, items in row-major order.</summary>
    public GridTracks? Grid { get; init; }

    /// <summary>For an <see cref="LayoutGroupKind.AbsoluteOverlay"/>: the VOM element the overlay lies over.</summary>
    public ElementId? AnchorId { get; init; }

    /// <summary>For a group that more than one realisation can express: the one chosen and why (tasks.md T121).</summary>
    public LayoutChoice? Choice { get; init; }

    /// <summary>
    /// Main-axis placement: where the items sit along the direction when they do not fill it (a right-aligned button is a
    /// row placed at its <see cref="CrossAlignment.End"/>). <see cref="CrossAlignment.Start"/> unless measured otherwise.
    /// </summary>
    public CrossAlignment Main { get; init; } = CrossAlignment.Start;
}

/// <summary>
/// The arrangement of a layout group (data-model §8 <c>LayoutModel.kind</c>; FR-082). Nesting (NestedLayout, FR-086) is
/// not a kind of its own: it is a group whose container lies inside another group's item, or a group whose items are groups.
/// </summary>
public enum LayoutGroupKind
{
    /// <summary>Items side by side: similar Y, consistent horizontal gaps, comparable heights (FR-083).</summary>
    Horizontal,

    /// <summary>Items stacked: similar X, consistent vertical gaps (FR-084).</summary>
    Vertical,

    /// <summary>Rows and columns that align, with repeated widths, heights and spacing (FR-085).</summary>
    Grid,

    /// <summary>Wrapping rows of similar items whose columns do not align.</summary>
    Flow,

    /// <summary>An element over siblings whose removal leaves the rest a valid flow layout; never the whole page.</summary>
    AbsoluteOverlay,
}

/// <summary>
/// A grid's tracks (data-model §8 <c>GridLayout{rows, cols, tracks}</c>): each column's width and row's height, and each gap
/// between consecutive columns and rows as measured. Gaps are never forced uniform: a grid drawn with intentionally unequal
/// spacing keeps it.
/// </summary>
/// <param name="Columns">Column widths, left to right, in px.</param>
/// <param name="Rows">Row heights, top to bottom, in px.</param>
/// <param name="ColumnGaps">The gap after each column but the last, in px.</param>
/// <param name="RowGaps">The gap after each row but the last, in px.</param>
public sealed record GridTracks(IReadOnlyList<double> Columns, IReadOnlyList<double> Rows, IReadOnlyList<double> ColumnGaps, IReadOnlyList<double> RowGaps);

/// <summary>How a layout group is realised in the output (contracts/generated-output.md §3).</summary>
public enum LayoutRealisation
{
    /// <summary>A flex row or column (normal flow).</summary>
    Flex,

    /// <summary>A Bootstrap <c>.row</c> of <c>.col-{span}</c> on the 12-column grid.</summary>
    BootstrapColumns,

    /// <summary>A CSS grid in <c>uxc.css</c>.</summary>
    CssGrid,
}

/// <summary>A realisation choice and its reason (tasks.md T121).</summary>
/// <param name="Realisation">The realisation chosen.</param>
/// <param name="Spans">For <see cref="LayoutRealisation.BootstrapColumns"/>: each column's span, summing to 12; otherwise empty.</param>
/// <param name="Reason">Why, in words, for explanations.</param>
public sealed record LayoutChoice(LayoutRealisation Realisation, IReadOnlyList<int> Spans, string Reason);

/// <summary>The layout of a whole VOM: groups in id order, a container's group before its derived rows.</summary>
public sealed class LayoutTree
{
    private readonly Dictionary<ElementId, LayoutGroup> _byContainer;
    private readonly Dictionary<ElementId, LayoutGroup> _byId;

    internal LayoutTree(IReadOnlyList<LayoutGroup> groups)
    {
        Groups = groups;
        _byId = groups.ToDictionary(g => g.Id);
        _byContainer = groups.Where(g => g.ContainerId is not null).ToDictionary(g => g.ContainerId!.Value);
    }

    /// <summary>Every group.</summary>
    public IReadOnlyList<LayoutGroup> Groups { get; }

    /// <summary>The group with id <paramref name="id"/>.</summary>
    public LayoutGroup this[ElementId id] => _byId[id];

    /// <summary>The group laying out VOM container <paramref name="containerId"/>, if it has children.</summary>
    public LayoutGroup? Of(ElementId containerId) => _byContainer.GetValueOrDefault(containerId);
}

