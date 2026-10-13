using Uxc.Grammar.Scoring;
using Uxc.Semantic.Model;

namespace Uxc.Semantic;

/// <summary>
/// Maps grounded states (<see cref="StateEvaluator"/>; tasks.md T084) onto a control's <see cref="ControlState"/> and
/// <see cref="ControlVariant"/> (data-model §8). Names that are not control states (a list box's <c>multiple</c>, which the
/// generator reads from the selected options) are left out.
/// </summary>
public static class StateMapping
{
    private static readonly Dictionary<string, ControlStateFlags> Flags = new(StringComparer.Ordinal)
    {
        ["checked"] = ControlStateFlags.Checked,
        ["selected"] = ControlStateFlags.Selected,
        ["indeterminate"] = ControlStateFlags.Indeterminate,
        ["on"] = ControlStateFlags.On,
        ["off"] = ControlStateFlags.Off,
        ["enabled"] = ControlStateFlags.Enabled,
        ["disabled"] = ControlStateFlags.Disabled,
        ["active"] = ControlStateFlags.Active,
        ["focused"] = ControlStateFlags.Focused,
        ["error"] = ControlStateFlags.Error,
        ["success"] = ControlStateFlags.Success,
        ["open"] = ControlStateFlags.Open,
        ["collapsed"] = ControlStateFlags.Collapsed,
        ["placeholder"] = ControlStateFlags.Placeholder,
    };

    /// <summary>The control state of <paramref name="states"/>.</summary>
    public static ControlState State(IReadOnlyList<GroundedState> states)
    {
        ArgumentNullException.ThrowIfNull(states);
        if (states.Count == 0)
        {
            return ControlState.None;
        }

        ControlStateFlags flags = ControlStateFlags.None;
        foreach (GroundedState s in states)
        {
            flags |= Flags.GetValueOrDefault(s.Name);
        }

        return new ControlState
        {
            Flags = flags,
            SelectedValue = states.FirstOrDefault(s => s.Name == "selectedValue")?.Value,
            SelectedOptions = states.FirstOrDefault(s => s.Name == "selectedOptions")?.Items ?? [],
            Value = states.FirstOrDefault(s => s.Name == "value")?.Value is string v
                && double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double percent)
                ? Math.Clamp(percent, 0, 100) : null,
        };
    }

    /// <summary>The variant named by a <c>variant</c> state (<c>icon-only</c> → <see cref="ControlVariant.IconOnly"/>), if any.</summary>
    public static ControlVariant? Variant(IReadOnlyList<GroundedState> states)
    {
        ArgumentNullException.ThrowIfNull(states);
        string? name = states.FirstOrDefault(s => s.Name == "variant")?.Value?.Replace("-", string.Empty, StringComparison.Ordinal);
        return name is not null && Enum.TryParse(name, ignoreCase: true, out ControlVariant v) ? v : null;
    }
}
