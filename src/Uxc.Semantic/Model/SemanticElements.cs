using System.Text.Json.Serialization;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Serialization;
using Uxc.Text.Effects;

namespace Uxc.Semantic.Model;

/// <summary>A recognised control (data-model §8, <c>SemanticControl</c>).</summary>
public sealed record SemanticControl
{
    /// <summary>The <c>sem:</c> id.</summary>
    public required ElementId Id { get; init; }

    /// <summary>The VOM element it was recognised from.</summary>
    public required ElementId VomId { get; init; }

    /// <summary>
    /// Its absolute source box: the box of its VOM element (FR-087, FR-089; tasks.md T127). The pipeline's geometry invariant
    /// requires it; a model built by hand may leave it out.
    /// </summary>
    public Box? SourceGeometry { get; init; }

    /// <summary>The control type.</summary>
    public required ControlType Type { get; init; }

    /// <summary>For a heading: its level, 1 (the largest) to 6, by relative size on the page (tasks.md T136).</summary>
    public int? HeadingLevel { get; init; }

    /// <summary>Observed state (FR-102, FR-103).</summary>
    public ControlState State { get; init; } = ControlState.None;

    /// <summary>The control's text (its value, caption or content), if any.</summary>
    public string? Text { get; init; }

    /// <summary>Whether <see cref="Text"/> was recognised; false means the text is preserved as raster (FR-095).</summary>
    public bool TextRecognized { get; init; }

    private readonly bool? _interactive;

    /// <summary>
    /// Whether the control is interactive: as set, else the type's default. The styled non-interactive text types are
    /// always false, whatever is set (data-model §8, FR-212).
    /// </summary>
    public bool Interactive
    {
        get => !SemanticTypeFacts.NonInteractiveText.Contains(Type) && (_interactive ?? SemanticTypeFacts.DefaultInteractive(Type));
        init => _interactive = value;
    }

    /// <summary>Detected text effects (FR-214).</summary>
    public TextEffectSet TextEffects { get; init; } = TextEffectSet.None;

    /// <summary>For a label: the control it labels; an unresolved label is emitted as plain text (FR-215).</summary>
    public ElementId? LabelFor { get; init; }

    /// <summary>Help text, validation message, prefix, suffix, attached button (FR-104, FR-105).</summary>
    public ControlRelations Relations { get; init; } = ControlRelations.None;

    /// <summary>The presentation variant, for buttons and links.</summary>
    public ControlVariant? Variant { get; init; }

    /// <summary>
    /// For a text-entry field showing a masked value (a password's dots, asterisks or any repeated mask glyph): the mask,
    /// whose marks belong to the field. Generation shows it as the field's placeholder, never as a value.
    /// </summary>
    public MaskedValue? Mask { get; init; }

    /// <summary>
    /// For a list box drawing a scrollbar: its track, a column of one colour at the inner right edge, too close to the list's
    /// fill to be a region of its own. Generation paints it under the scrollbar's marks.
    /// </summary>
    public ScrollTrack? Track { get; init; }

    /// <summary>How sure the classification is.</summary>
    public required Confidence Confidence { get; init; }

    /// <summary>The key of this control's entry in <c>explanations.json</c>.</summary>
    public string? ExplanationId { get; init; }
}

/// <summary>A field's masked value as drawn (data-model §8).</summary>
/// <param name="Count">The number of mask characters.</param>
/// <param name="Extent">The box from the first character's left to the last's right, device px.</param>
/// <param name="Ink">The characters' colour.</param>
/// <param name="Pitch">The mean distance between neighbouring characters' centres, device px.</param>
public sealed record MaskedValue(int Count, Box Extent, Color Ink, double Pitch);

/// <summary>A list box's scrollbar track as drawn.</summary>
/// <param name="Bounds">The track's box, device px.</param>
/// <param name="Color">Its colour.</param>
public sealed record ScrollTrack(Box Bounds, Color Color);

/// <summary>A recognised container (data-model §8, <c>SemanticContainer</c>).</summary>
public sealed record SemanticContainer
{
    /// <summary>The <c>sem:</c> id.</summary>
    public required ElementId Id { get; init; }

    /// <summary>The VOM element it was recognised from; absent for containers inferred from layout alone.</summary>
    public ElementId? VomId { get; init; }

    /// <summary>The layout node it projects (required for rows, columns and flex groups).</summary>
    public ElementId? LayoutNodeId { get; init; }

    /// <summary>The analysis-layer container node it maps 1:1 from, if any.</summary>
    public ElementId? ContainerNodeId { get; init; }

    /// <summary>The container type.</summary>
    public required ContainerType Type { get; init; }

    /// <summary>Child controls and containers, in reading order.</summary>
    public IReadOnlyList<ElementId> ChildIds { get; init; } = [];

    /// <summary>The control that titles it (a heading or legend).</summary>
    public ElementId? Title { get; init; }

    /// <summary>Observed state.</summary>
    public ContainerState State { get; init; } = ContainerState.None;

    /// <summary>The absolute geometry it covers (required for layout-derived types, FR-089).</summary>
    public Box? SourceGeometry { get; init; }

    /// <summary>How sure the classification is.</summary>
    public required Confidence Confidence { get; init; }
}

/// <summary>Per-side lengths in px.</summary>
public sealed record Insets([property: JsonConverter(typeof(GeometryDoubleConverter))] double Top, [property: JsonConverter(typeof(GeometryDoubleConverter))] double Right, [property: JsonConverter(typeof(GeometryDoubleConverter))] double Bottom, [property: JsonConverter(typeof(GeometryDoubleConverter))] double Left)
{
    /// <summary>All zero.</summary>
    public static Insets Zero { get; } = new(0, 0, 0, 0);
}

/// <summary>Layout kinds (data-model §8).</summary>
public enum LayoutKind
{
    /// <summary>Children side by side.</summary>
    Horizontal,

    /// <summary>Children stacked.</summary>
    Vertical,

    /// <summary>Children in rows and columns.</summary>
    Grid,

    /// <summary>Children wrapping in lines.</summary>
    Flow,

    /// <summary>Children overlapping, positioned absolutely.</summary>
    AbsoluteOverlay,

    /// <summary>A layout of layouts.</summary>
    Nested,
}

/// <summary>Placement along an axis.</summary>
public enum Alignment
{
    /// <summary>At the start.</summary>
    Start,

    /// <summary>Centred.</summary>
    Center,

    /// <summary>At the end.</summary>
    End,

    /// <summary>Filling the axis.</summary>
    Stretch,

    /// <summary>Spread with equal space between.</summary>
    SpaceBetween,

    /// <summary>Spread with equal space around.</summary>
    SpaceAround,
}

/// <summary>Main- and cross-axis alignment.</summary>
public sealed record LayoutAlignment(Alignment Main, Alignment Cross);

/// <summary>Row and column gaps in px.</summary>
public sealed record LayoutGaps([property: JsonConverter(typeof(GeometryDoubleConverter))] double Row, [property: JsonConverter(typeof(GeometryDoubleConverter))] double Column);

/// <summary>A grid's shape: rows, columns and the measured column track widths in px.</summary>
public sealed record GridSpec(int Rows, int Columns, IReadOnlyList<double> Tracks);

/// <summary>The span a child takes from a viewport width up (in px, never a framework breakpoint name).</summary>
public sealed record ResponsiveSpan(int MinViewportWidth, int Span);

/// <summary>Responsive hints: below which viewport width children stack, and spans per viewport width.</summary>
public sealed record ResponsiveHints
{
    /// <summary>No hints.</summary>
    public static ResponsiveHints None { get; } = new();

    /// <summary>The viewport width in px below which children stack.</summary>
    public int? StackBelow { get; init; }

    /// <summary>Spans per viewport width, ascending.</summary>
    public IReadOnlyList<ResponsiveSpan> Spans { get; init; } = [];
}

/// <summary>The absolute box of one child, kept alongside the relative layout (FR-089).</summary>
/// <param name="Id">The child's semantic id.</param>
/// <param name="Box">Its absolute source box.</param>
/// <param name="VomId">The VOM element the box is, for a child drawn in the source; null for a layout-derived row (T127).</param>
public sealed record ChildGeometry(ElementId Id, Box Box, ElementId? VomId = null);

/// <summary>
/// A layout node (data-model §8, <c>LayoutModel</c>). Computed from the VOM and spatial graph only; it never depends
/// on a control type (FR-081).
/// </summary>
public sealed record LayoutNode
{
    /// <summary>The <c>lay:</c> id.</summary>
    public required ElementId Id { get; init; }

    /// <summary>The container laid out.</summary>
    public required ElementId ContainerId { get; init; }

    /// <summary>The kind.</summary>
    public required LayoutKind Kind { get; init; }

    /// <summary>The grid shape, for <see cref="LayoutKind.Grid"/>.</summary>
    public GridSpec? Grid { get; init; }

    /// <summary>Children in layout order.</summary>
    public IReadOnlyList<ElementId> OrderedChildren { get; init; } = [];

    /// <summary>Alignment.</summary>
    public LayoutAlignment Alignment { get; init; } = new(Model.Alignment.Start, Model.Alignment.Start);

    /// <summary>Gaps.</summary>
    public LayoutGaps Gaps { get; init; } = new(0, 0);

    /// <summary>Padding.</summary>
    public Insets Padding { get; init; } = Insets.Zero;

    /// <summary>Responsive hints.</summary>
    public ResponsiveHints ResponsiveHints { get; init; } = ResponsiveHints.None;

    /// <summary>
    /// How the layout is realised and why (tasks.md T121): twelve columns with their spans, a grid keeping its tracks, or
    /// linear; null for an overlay, which is positioned rather than laid out.
    /// </summary>
    public LayoutRealisationChoice? Realisation { get; init; }

    /// <summary>Each child's absolute box, in <see cref="OrderedChildren"/> order.</summary>
    public IReadOnlyList<ChildGeometry> SourceGeometry { get; init; } = [];

    /// <summary>How sure the layout is.</summary>
    public required Confidence Confidence { get; init; }
}

/// <summary>
/// How a layout node is realised, framework-neutral (tasks.md T121; FR-121): generation maps it to its output
/// (contracts/generated-output.md §3).
/// </summary>
public enum LayoutRealisationKind
{
    /// <summary>A row, a stack or wrapping rows, laid out along one axis.</summary>
    Linear,

    /// <summary>Columns on the 12-column grid, with their spans.</summary>
    TwelveColumns,

    /// <summary>A grid that keeps its measured tracks.</summary>
    Tracks,
}

/// <summary>A layout node's realisation and the reason for it (tasks.md T121).</summary>
/// <param name="Kind">The realisation.</param>
/// <param name="Spans">For <see cref="LayoutRealisationKind.TwelveColumns"/>: each column's span, summing to 12; otherwise empty.</param>
/// <param name="Reason">Why, in words (explanations).</param>
public sealed record LayoutRealisationChoice(LayoutRealisationKind Kind, IReadOnlyList<int> Spans, string Reason);

/// <summary>Shared size of a pattern's members, in px.</summary>
public sealed record PatternGeometry([property: JsonConverter(typeof(GeometryDoubleConverter))] double Width, [property: JsonConverter(typeof(GeometryDoubleConverter))] double Height);

/// <summary>Shared look of a pattern's members.</summary>
public sealed record PatternStyle(Color? Fill, Color? BorderColor, double BorderWidth, double Radius);

/// <summary>A group of repeated, similar elements (data-model §8, FR-078–FR-080).</summary>
public sealed record PatternGroup
{
    /// <summary>The group id.</summary>
    public required string Id { get; init; }

    /// <summary>The member the others are compared with.</summary>
    public required ElementId PrototypeId { get; init; }

    /// <summary>The members, prototype included.</summary>
    public required IReadOnlyList<ElementId> MemberIds { get; init; }

    /// <summary>Shared size.</summary>
    public PatternGeometry? CommonGeometry { get; init; }

    /// <summary>Shared look.</summary>
    public PatternStyle? CommonStyle { get; init; }

    /// <summary>Shared spacing between members in px.</summary>
    public double? CommonSpacing { get; init; }

    /// <summary>How consistently the members are classified, in [0, 1].</summary>
    public required double ClassificationConsistency { get; init; }

    /// <summary>Members that differ materially (never propagated to, FR-080).</summary>
    public IReadOnlyList<ElementId> OutlierIds { get; init; } = [];
}

/// <summary>Estimated typography (FR-093).</summary>
public sealed record TextStyle
{
    /// <summary>The estimated font family, if identified.</summary>
    public string? FontFamily { get; init; }

    /// <summary>
    /// When <see cref="FontFamily"/> is an installed (system) face rather than a bundled one: the bundled family drawn where it
    /// is not installed (the font verification's closest bundled match).
    /// </summary>
    public string? FallbackFamily { get; init; }

    /// <summary>Font size in px.</summary>
    public double? FontSize { get; init; }

    /// <summary>Font weight (100–900).</summary>
    public int? FontWeight { get; init; }

    /// <summary>Whether the text is italic.</summary>
    public bool Italic { get; init; }

    /// <summary>Line height in px.</summary>
    public double? LineHeight { get; init; }

    /// <summary>Letter spacing in px.</summary>
    public double? LetterSpacing { get; init; }

    /// <summary>
    /// Where the text's origin lies (source px): its ink's start less its face's side bearing there, from the font verification.
    /// A field's value is inset to it. Null when unmeasured.
    /// </summary>
    public double? OriginX { get; init; }

    /// <summary>Text colour.</summary>
    public Color? Color { get; init; }

    /// <summary>Horizontal alignment within its box.</summary>
    public Alignment? Alignment { get; init; }

    /// <summary>
    /// Why <see cref="FontFamily"/> is a substitute: no bundled face matches the measured letterforms, and the nearest one is
    /// used (FR-096); null when the text matches the face it is given.
    /// </summary>
    public string? FontSubstitution { get; init; }
}

/// <summary>One text region's content.</summary>
public sealed record TextContent
{
    /// <summary>The owning control.</summary>
    public required ElementId SemanticId { get; init; }

    /// <summary>The text region in the VOM.</summary>
    public required ElementId VomId { get; init; }

    /// <summary>The recognised text, or null when kept as raster.</summary>
    public string? Text { get; init; }

    /// <summary>Recognition confidence in [0, 1] (0 without OCR).</summary>
    public double RecognitionConfidence { get; init; }

    /// <summary>Estimated typography.</summary>
    public TextStyle Style { get; init; } = new();
}

/// <summary>A label resolved to the control it names (FR-104, FR-215).</summary>
public sealed record LabelLink(ElementId LabelId, ElementId ControlId);

/// <summary>Accessibility properties, framework-neutral.</summary>
public enum AccessibilityPropertyKind
{
    /// <summary>The accessible name.</summary>
    AccessibleName,

    /// <summary>An element that describes this one.</summary>
    DescribedBy,

    /// <summary>Hidden from assistive technology (decorative, SC-027).</summary>
    Hidden,

    /// <summary>Required.</summary>
    Required,

    /// <summary>Invalid input.</summary>
    Invalid,

    /// <summary>Expanded.</summary>
    Expanded,

    /// <summary>Selected.</summary>
    Selected,

    /// <summary>Checked.</summary>
    Checked,

    /// <summary>The current item of a set.</summary>
    Current,

    /// <summary>Disabled.</summary>
    Disabled,
}

/// <summary>One accessibility property on a semantic element.</summary>
public sealed record AccessibilityProperty(ElementId Target, AccessibilityPropertyKind Kind, string Value);

/// <summary>Accessibility relations of the model.</summary>
public sealed record AccessibilityInfo
{
    /// <summary>No relations.</summary>
    public static AccessibilityInfo None { get; } = new();

    /// <summary>Resolved label links.</summary>
    public IReadOnlyList<LabelLink> LabelLinks { get; init; } = [];

    /// <summary>Accessibility properties.</summary>
    public IReadOnlyList<AccessibilityProperty> AriaAttributes { get; init; } = [];
}

/// <summary>Where a semantic element's visual style comes from: the VOM element whose fill, border, radius and shadow it keeps.</summary>
public sealed record StyleRef(ElementId SemanticId, ElementId VomId);

/// <summary>What an unclassified region looked like (FR-110; data-model §7: UnknownControl / UnknownVisualRegion).</summary>
public enum UnknownKind
{
    /// <summary>Anything else: decoration, a shape or a picture no rule read as a control (UnknownVisualRegion).</summary>
    VisualRegion,

    /// <summary>Control-like geometry: an interactive control rule found evidence for it, short of Confirmed (UnknownControl).</summary>
    Control,
}

/// <summary>A region preserved without a semantic classification.</summary>
/// <param name="VomId">The VOM element.</param>
/// <param name="Bounds">Its bounds.</param>
/// <param name="SourceRegions">Its source regions.</param>
/// <param name="Reason">Why it stays generic: the probable or ambiguous hint, or no candidate.</param>
/// <param name="Kind">An UnknownControl or an UnknownVisualRegion (tasks.md T095).</param>
public sealed record UnknownRegion(ElementId VomId, Box Bounds, IReadOnlyList<ElementId> SourceRegions, string Reason, UnknownKind Kind = UnknownKind.VisualRegion);

/// <summary>What a manual override changes (data-model §15).</summary>
public enum OverrideKind
{
    /// <summary>A control type.</summary>
    ControlType,

    /// <summary>A container type.</summary>
    ContainerType,

    /// <summary>A layout.</summary>
    Layout,

    /// <summary>Text.</summary>
    Text,

    /// <summary>Responsive behaviour.</summary>
    Responsive,

    /// <summary>A confidence decision.</summary>
    ConfidenceDecision,
}

/// <summary>A manual override that was applied (FR-194–FR-199).</summary>
public sealed record AppliedOverride(ElementId TargetId, OverrideKind Kind, string Value, string? Author = null, string? Note = null);
