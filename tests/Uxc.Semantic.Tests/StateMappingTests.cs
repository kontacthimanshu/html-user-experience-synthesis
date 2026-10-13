using Uxc.Grammar.Scoring;
using Uxc.Semantic.Model;

namespace Uxc.Semantic.Tests;

// StateMapping (tasks.md T084): grounded states onto SemanticControl.State and Variant (data-model §8).
public sealed class StateMappingTests
{
    private static GroundedState S(string name, string? value = null, params string[] items) => new(name, value, items, "r", "f", 1, "d");

    [Fact]
    public void No_states_map_to_none()
    {
        Assert.Same(ControlState.None, StateMapping.State([]));
        Assert.Null(StateMapping.Variant([]));
    }

    [Fact]
    public void State_names_map_to_flags_and_values_to_their_fields()
    {
        ControlState state = StateMapping.State([S("checked"), S("focused"), S("error"), S("selectedValue", "Germany"), S("selectedOptions", null, "Green", "Blue"), S("multiple")]);

        Assert.Equal(ControlStateFlags.Checked | ControlStateFlags.Focused | ControlStateFlags.Error, state.Flags);
        Assert.Equal("Germany", state.SelectedValue);
        Assert.Equal(["Green", "Blue"], state.SelectedOptions);
    }

    [Theory]
    [InlineData("40", 40.0)]
    [InlineData("100", 100.0)]
    [InlineData("140", 100.0)]   // clamped to a percentage
    [InlineData("n/a", null)]
    public void A_range_value_maps_to_a_percentage(string text, double? expected)
    {
        // T096: the progress bar's fill or the slider's thumb position, as the evaluator reads it.
        Assert.Equal(expected, StateMapping.State([S("value", text)]).Value);
    }

    [Theory]
    [InlineData("selected", ControlStateFlags.Selected)]
    [InlineData("indeterminate", ControlStateFlags.Indeterminate)]
    [InlineData("on", ControlStateFlags.On)]
    [InlineData("off", ControlStateFlags.Off)]
    [InlineData("enabled", ControlStateFlags.Enabled)]
    [InlineData("disabled", ControlStateFlags.Disabled)]
    [InlineData("active", ControlStateFlags.Active)]
    [InlineData("success", ControlStateFlags.Success)]
    [InlineData("open", ControlStateFlags.Open)]
    [InlineData("collapsed", ControlStateFlags.Collapsed)]
    public void Every_control_state_name_has_its_flag(string name, ControlStateFlags flag)
    {
        Assert.Equal(flag, StateMapping.State([S(name)]).Flags);
    }

    [Theory]
    [InlineData("primary", ControlVariant.Primary)]
    [InlineData("secondary", ControlVariant.Secondary)]
    [InlineData("danger", ControlVariant.Danger)]
    [InlineData("outlined", ControlVariant.Outlined)]
    [InlineData("icon-only", ControlVariant.IconOnly)]
    [InlineData("link-style", ControlVariant.LinkStyle)]
    public void Variant_values_map_to_the_enum(string value, ControlVariant variant)
    {
        Assert.Equal(variant, StateMapping.Variant([S("variant", value)]));
    }

    [Fact]
    public void An_unknown_variant_is_not_guessed()
    {
        Assert.Null(StateMapping.Variant([S("variant", "glowing")]));
    }

    [Fact]
    public void Opposite_flags_are_refused_by_the_model_so_the_evaluator_must_resolve_them_first()
    {
        Assert.Throws<ArgumentException>(() => StateMapping.State([S("checked"), S("indeterminate")]));
    }
}
