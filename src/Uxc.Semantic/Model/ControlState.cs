using Uxc.Core.Ids;

namespace Uxc.Semantic.Model;

/// <summary>
/// Visually grounded control state flags (FR-102, FR-103; data-model §8). A flag is set only when the image shows it;
/// an unset flag means "not observed", not "false", which is why opposites (on/off, enabled/disabled, open/collapsed)
/// are separate flags.
/// </summary>
[Flags]
public enum ControlStateFlags
{
    /// <summary>Nothing observed.</summary>
    None = 0,

    /// <summary>A checked checkbox.</summary>
    Checked = 1 << 0,

    /// <summary>A selected radio button, tab or navigation item.</summary>
    Selected = 1 << 1,

    /// <summary>An indeterminate checkbox.</summary>
    Indeterminate = 1 << 2,

    /// <summary>A toggle that is on.</summary>
    On = 1 << 3,

    /// <summary>A toggle that is off.</summary>
    Off = 1 << 4,

    /// <summary>Drawn as enabled.</summary>
    Enabled = 1 << 5,

    /// <summary>Drawn as disabled.</summary>
    Disabled = 1 << 6,

    /// <summary>The active tab or navigation item.</summary>
    Active = 1 << 7,

    /// <summary>A field drawn with focus.</summary>
    Focused = 1 << 8,

    /// <summary>A field drawn in error.</summary>
    Error = 1 << 9,

    /// <summary>A field drawn as valid.</summary>
    Success = 1 << 10,

    /// <summary>An expanded accordion or drop-down.</summary>
    Open = 1 << 11,

    /// <summary>A collapsed accordion or drop-down.</summary>
    Collapsed = 1 << 12,

    /// <summary>The field shows a placeholder hint, not a value (low-contrast text at its left; tasks.md T135).</summary>
    Placeholder = 1 << 13,
}

/// <summary>A control's observed state: flags, plus the selected value(s) of a select or list box.</summary>
public sealed record ControlState
{
    private static readonly (ControlStateFlags A, ControlStateFlags B)[] Exclusive =
    [
        (ControlStateFlags.On, ControlStateFlags.Off),
        (ControlStateFlags.Enabled, ControlStateFlags.Disabled),
        (ControlStateFlags.Open, ControlStateFlags.Collapsed),
        (ControlStateFlags.Error, ControlStateFlags.Success),
        (ControlStateFlags.Checked, ControlStateFlags.Indeterminate),
    ];

    /// <summary>No state observed.</summary>
    public static ControlState None { get; } = new();

    /// <summary>The observed flags.</summary>
    /// <exception cref="ArgumentException">Both flags of an opposite pair are set.</exception>
    public ControlStateFlags Flags
    {
        get;
        init
        {
            foreach ((ControlStateFlags a, ControlStateFlags b) in Exclusive)
            {
                if (value.HasFlag(a) && value.HasFlag(b))
                {
                    throw new ArgumentException($"A control cannot be both {a} and {b}.", nameof(value));
                }
            }

            field = value;
        }
    }

    /// <summary>The selected value shown by a select, when visible.</summary>
    public string? SelectedValue { get; init; }

    /// <summary>The selected options of a list box, in display order (empty when none are shown selected).</summary>
    public IReadOnlyList<string> SelectedOptions { get; init; } = [];

    /// <summary>
    /// A progress bar's fill, or a slider's thumb position, as a percentage of its track (0–100), when the image shows one
    /// (tasks.md T096).
    /// </summary>
    public double? Value { get; init; }
}

/// <summary>Relations from a control to the text and controls around it (FR-104, FR-105).</summary>
public sealed record ControlRelations
{
    /// <summary>No relations.</summary>
    public static ControlRelations None { get; } = new();

    /// <summary>The help text describing the control.</summary>
    public ElementId? HelpText { get; init; }

    /// <summary>The validation message shown for the control.</summary>
    public ElementId? ValidationMessage { get; init; }

    /// <summary>A prefix attached to the start of the field.</summary>
    public ElementId? Prefix { get; init; }

    /// <summary>A suffix attached to the end of the field.</summary>
    public ElementId? Suffix { get; init; }

    /// <summary>A button attached to the field.</summary>
    public ElementId? AttachedButton { get; init; }

    /// <summary>
    /// For a tag or status label: its dismiss glyph, a separate interactive button nested in it, named "Remove &lt;text&gt;"
    /// (FR-213; tasks.md T191). The tag's own text stays non-interactive.
    /// </summary>
    public ElementId? Dismiss { get; init; }

    /// <summary>The related ids that are set, in field order.</summary>
    public IEnumerable<ElementId> All() =>
        new[] { HelpText, ValidationMessage, Prefix, Suffix, AttachedButton, Dismiss }.Where(id => id is not null).Select(id => id!.Value);
}

/// <summary>A container's observed state (data-model §8).</summary>
public sealed record ContainerState
{
    /// <summary>No state observed.</summary>
    public static ContainerState None { get; } = new();

    /// <summary>The active item (a tab, a navigation entry).</summary>
    public ElementId? ActiveItem { get; init; }

    /// <summary>Whether an accordion or panel is drawn open (true) or collapsed (false); null when not observed.</summary>
    public bool? Open { get; init; }

    /// <summary>The current page of a paginated container, 1-based.</summary>
    public int? CurrentPage { get; init; }
}
