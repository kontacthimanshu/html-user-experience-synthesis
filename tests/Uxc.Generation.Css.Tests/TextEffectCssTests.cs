using Uxc.Core.Colors;
using Uxc.Text.Effects;

namespace Uxc.Generation.Css.Tests;

/// <summary>
/// The CSS of the FR-214 text effects (tasks.md T189; contracts/generated-output.md §4), the candidate the text-effect verifier
/// renders and the stylesheet ships: one declaration group per effect, lengths in CSS px (device px ÷ scale), uppercase as the
/// recognised characters (no declaration), hollow lettering as a transparent fill; and the declaration type admits exactly the
/// <c>-webkit-</c> prefix among leading dashes.
/// </summary>
public sealed class TextEffectCssTests
{
    private static readonly Color Ink = new(0x21, 0x25, 0x29), Grey = new(0xA6, 0xA6, 0xA6);

    private static string Css(TextEffectSet set, double scale = 1, Color? text = null) =>
        string.Join(";", TextEffectCss.Declarations(set, scale, text).Select(d => $"{d.Property}:{d.Value}"));

    [Fact]
    public void No_effects_and_uppercase_alone_have_no_css()
    {
        Assert.Empty(TextEffectCss.Declarations(TextEffectSet.None, 1));
        Assert.Empty(TextEffectCss.Declarations(new() { Uppercase = new() { Confidence = 1, CssReproducible = true } }, 1));   // FR-217
    }

    [Fact]
    public void Decorations_name_their_lines_colour_and_thickness_in_css_px()
    {
        TextEffectSet set = new() { Decoration = new() { Underline = true, LineThrough = true, Color = Grey, Thickness = 4, Confidence = 1, CssReproducible = true } };
        Assert.Equal("text-decoration-line:underline line-through;text-decoration-color:#A6A6A6;text-decoration-thickness:2px", Css(set, scale: 2));
    }

    [Fact]
    public void A_shadow_and_an_outline_are_written_in_css_px()
    {
        TextEffectSet set = new()
        {
            Shadows = [new() { Dx = 4, Dy = 6, Blur = 0, Color = Grey, Confidence = 1, CssReproducible = true }],
            Stroke = new() { Width = 2, Color = new Color(0xDC, 0x35, 0x45), Confidence = 1, CssReproducible = true },
        };

        Assert.Equal("text-shadow:2px 3px 0 #A6A6A6;-webkit-text-stroke:1px #DC3545;paint-order:stroke fill", Css(set, scale: 2, text: Ink));
    }

    [Fact]
    public void An_outline_in_the_texts_own_colour_is_hollow_lettering()
    {
        TextEffectSet set = new() { Stroke = new() { Width = 1, Color = Ink, Confidence = 1, CssReproducible = true } };
        Assert.EndsWith("color:transparent", Css(set, text: Ink), StringComparison.Ordinal);
        Assert.DoesNotContain("color:transparent", Css(set), StringComparison.Ordinal);   // the text colour unknown: the fill stays
    }

    [Fact]
    public void A_gradient_clips_its_background_to_the_text()
    {
        TextEffectSet set = new()
        {
            GradientFill = new() { Angle = 90, Stops = [new(0, new Color(0x6F, 0x42, 0xC1)), new(1, new Color(0xD6, 0x33, 0x84))], Confidence = 1, CssReproducible = true },
        };

        Assert.Equal("background-image:linear-gradient(90deg, #6F42C1 0%, #D63384 100%);-webkit-background-clip:text;background-clip:text;color:transparent", Css(set));
    }

    [Fact]
    public void Rotation_and_vertical_writing_map_to_transform_and_writing_mode()
    {
        Assert.Equal("transform:rotate(-45deg);transform-origin:center", Css(new() { Rotation = new() { Degrees = -45, Confidence = 1, CssReproducible = true } }));
        Assert.Equal("writing-mode:vertical-rl;text-orientation:mixed", Css(new() { WritingMode = new() { Mode = WritingMode.VerticalRl, Confidence = 1, CssReproducible = true } }));
        Assert.Equal("writing-mode:vertical-lr;text-orientation:mixed", Css(new() { WritingMode = new() { Mode = WritingMode.VerticalLr, Confidence = 1, CssReproducible = true } }));
    }

    [Fact]
    public void A_rotated_band_is_drawn_as_a_box_of_its_size_moved_onto_it_then_rotated()
    {
        // A corner ribbon (T215): the band's box at the region's corner, its lettering on one centred line, moved by the shift.
        RotatedBand band = new() { Length = 190, Thickness = 52, ShiftX = 7.6, ShiftY = 41.4, Fill = new Color(0xDC, 0x35, 0x45) };
        Assert.Equal("display:block;width:95px;height:26px;line-height:26px;text-align:center;white-space:nowrap;overflow:hidden;background-color:#DC3545;"
            + "translate:3.796875px 20.703125px;transform:rotate(45deg);transform-origin:center",   // lengths quantised to 1/64 px
            Css(new() { Rotation = new() { Degrees = 45, Band = band, Confidence = 1, CssReproducible = true } }, scale: 2));
    }

    [Theory]
    [InlineData("-webkit-text-stroke", true)]
    [InlineData("--pxr-text-1", true)]
    [InlineData("-moz-appearance", false)]
    [InlineData("-x", false)]
    public void Only_the_webkit_prefix_is_admitted_among_leading_dashes(string property, bool admitted)
    {
        Exception? refused = Record.Exception(() => new CssDeclaration(property, "1px"));
        Assert.Equal(admitted, refused is null);
    }
}
