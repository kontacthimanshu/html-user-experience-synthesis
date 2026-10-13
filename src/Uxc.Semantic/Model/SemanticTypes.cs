namespace Uxc.Semantic.Model;

// The Semantic UI Model is framework-neutral (FR-121, SC-008): type names describe what a region IS, never how a
// framework renders it. No HTML element names, CSS text or Bootstrap class names appear in this namespace.

/// <summary>
/// Control types (FR-043; data-model §8). Composite widgets that FR-043 lists as controls (pagination, breadcrumb,
/// alert, tooltip-like element) are controls here; the structural FR-043 items (card, panel, form, form group, navbar,
/// sidebar, toolbar, tabs, accordion, table, list, modal, dialog) are <see cref="ContainerType"/>s.
/// </summary>
public enum ControlType
{
    /// <summary>A visual control no rule recognised with enough confidence.</summary>
    Unknown,

    /// <summary>A single-line text field.</summary>
    TextInput,

    /// <summary>A masked text field.</summary>
    PasswordInput,

    /// <summary>A numeric field.</summary>
    NumericInput,

    /// <summary>A search field.</summary>
    SearchInput,

    /// <summary>A multi-line text field.</summary>
    TextArea,

    /// <summary>A push button.</summary>
    Button,

    /// <summary>A navigational link.</summary>
    Link,

    /// <summary>A checkbox.</summary>
    Checkbox,

    /// <summary>A radio button.</summary>
    RadioButton,

    /// <summary>A drop-down selection.</summary>
    Select,

    /// <summary>A toggle switch.</summary>
    Toggle,

    /// <summary>A range slider.</summary>
    Slider,

    /// <summary>A progress bar.</summary>
    ProgressBar,

    /// <summary>A list box (single- or multi-select).</summary>
    ListBox,

    /// <summary>A label tied to a control (or plain text when unresolved, FR-215).</summary>
    Label,

    /// <summary>A heading.</summary>
    Heading,

    /// <summary>A paragraph of body text.</summary>
    Paragraph,

    /// <summary>A small count or status badge.</summary>
    Badge,

    /// <summary>An image.</summary>
    Image,

    /// <summary>An icon.</summary>
    Icon,

    /// <summary>An avatar.</summary>
    Avatar,

    /// <summary>A pagination control.</summary>
    Pagination,

    /// <summary>A breadcrumb trail.</summary>
    Breadcrumb,

    /// <summary>An alert or notice.</summary>
    Alert,

    /// <summary>A tooltip-like callout.</summary>
    TooltipLike,

    /// <summary>A tag or chip (non-interactive text; its dismiss glyph is a separate button, FR-213).</summary>
    Tag,

    /// <summary>A status label (non-interactive text).</summary>
    StatusLabel,

    /// <summary>A ribbon (non-interactive text).</summary>
    Ribbon,

    /// <summary>Eyebrow or overline text (non-interactive text).</summary>
    EyebrowText,

    /// <summary>Decorative text, hidden from assistive technology (non-interactive, SC-027).</summary>
    DecorativeText,
}

/// <summary>Container types (FR-074, plus the structural FR-043 types; data-model §8).</summary>
public enum ContainerType
{
    /// <summary>A container no rule recognised with enough confidence.</summary>
    Unknown,

    /// <summary>The page (the model's root).</summary>
    Page,

    /// <summary>A page section.</summary>
    Section,

    /// <summary>A card.</summary>
    Card,

    /// <summary>A panel.</summary>
    Panel,

    /// <summary>A form.</summary>
    Form,

    /// <summary>A fieldset (a titled group of fields).</summary>
    Fieldset,

    /// <summary>A form group: a label, its control and related text.</summary>
    FormGroup,

    /// <summary>A toolbar.</summary>
    Toolbar,

    /// <summary>A navigation bar.</summary>
    Navbar,

    /// <summary>A sidebar.</summary>
    Sidebar,

    /// <summary>A modal.</summary>
    Modal,

    /// <summary>A dialog.</summary>
    Dialog,

    /// <summary>A list of items.</summary>
    List,

    /// <summary>A grid of items.</summary>
    Grid,

    /// <summary>A table.</summary>
    Table,

    /// <summary>A tab set.</summary>
    Tabs,

    /// <summary>An accordion.</summary>
    Accordion,

    /// <summary>A layout row (created only from a layout node, FR-074, FR-081).</summary>
    Row,

    /// <summary>A layout column (created only from a layout node).</summary>
    Column,

    /// <summary>A flowing group (created only from a layout node).</summary>
    FlexGroup,
}

/// <summary>Control presentation variants (data-model §8).</summary>
public enum ControlVariant
{
    /// <summary>The main action.</summary>
    Primary,

    /// <summary>A secondary action.</summary>
    Secondary,

    /// <summary>A destructive action.</summary>
    Danger,

    /// <summary>Outline only, no fill.</summary>
    Outlined,

    /// <summary>An icon without text.</summary>
    IconOnly,

    /// <summary>Drawn like a link.</summary>
    LinkStyle,
}

/// <summary>Facts about the type enums.</summary>
public static class SemanticTypeFacts
{
    /// <summary>The styled-text types that are always non-interactive (data-model §8; FR-212).</summary>
    public static IReadOnlySet<ControlType> NonInteractiveText { get; } = new HashSet<ControlType>
    {
        ControlType.Tag, ControlType.StatusLabel, ControlType.Ribbon, ControlType.EyebrowText, ControlType.DecorativeText,
    };

    /// <summary>The container types that exist only as projections of layout nodes (FR-074, FR-081).</summary>
    public static IReadOnlySet<ContainerType> LayoutDerived { get; } = new HashSet<ContainerType>
    {
        ContainerType.Row, ContainerType.Column, ContainerType.FlexGroup,
    };

    /// <summary>Whether a control of <paramref name="type"/> is interactive unless stated otherwise.</summary>
    public static bool DefaultInteractive(ControlType type) => type switch
    {
        ControlType.TextInput or ControlType.PasswordInput or ControlType.NumericInput or ControlType.SearchInput or ControlType.TextArea
            or ControlType.Button or ControlType.Link or ControlType.Checkbox or ControlType.RadioButton or ControlType.Select
            or ControlType.Toggle or ControlType.Slider or ControlType.ListBox or ControlType.Pagination or ControlType.Breadcrumb => true,
        _ => false,
    };
}
