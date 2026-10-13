using System.Text.Json;
using Cssimg.Core.Pixels;
using Cssimg.Decoding;
using Uxc.Core.Geometry;
using Uxc.Grammar.Features;
using Uxc.Grammar.Features.Controls;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Grammar.Tests.Rules.Controls;
using Uxc.Primitives.Content;
using Uxc.Testing;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Grammar.Tests.Features.Controls;

// Control feature extractors (tasks.md T083): each feature's positive and negative cases on the drawn control scenes (T081)
// at 1× and 2× and in both palettes, and on the controls-gallery golden as Chrome rendered it (T080), the realistic case.
// Elements are looked up by box whatever type the detector gave them (opaque icon regions included), because the
// features read the control's pixels. Controls the detector merges into a neighbouring text line have no element of their
// own; the lone, unlabelled scene keeps choice controls apart so their features can be measured.
public sealed class ControlFeatureTests
{
    private static readonly string[] TaskFeatures =
    [
        "centerDotPresent", "checkGlyphInside", "filledInterior", "indeterminateBar", "selectIndicatorRight", "optionRowsStacked",
        "rowSelectionHighlight", "scrollbarAffordance", "innerCircleInCapsule", "innerCirclePosition", "longThinTrack", "thumbOnTrack",
        "filledProgressPortion", "resizeAffordance", "placeholderLikeText", "maskedDots", "magnifierIconLeft", "numericSpinner",
        "underlinedText", "containsChildControls", "sameSizeSiblings", "captionInside",   // from T085, T088 and T092
        "amongControls", "buttonEmphasis", "buttonVariant",   // from T093
        "photographicTexture", "enclosingOutline",   // from T094
        "mediaKind",   // from T159
    ];

    private static readonly FeatureRegistry Registry = new FeatureRegistry().RegisterControls();

    private static FeatureValue Eval(string feature, VomElement e, InferenceContext c, FeatureParameters? p = null) =>
        Registry.Evaluate(feature, e, c, p ?? FeatureParameters.Empty);

    private static FeatureParameters Params(params (string Name, object Value)[] values) =>
        FeatureParameters.From(values.ToDictionary(v => v.Name, v => JsonSerializer.SerializeToElement(v.Value)));

    // The element whose bounds best match the box, of any type (IoU ≥ 0.6: a slider's or a progress bar's element is one
    // part of the drawn control).
    private static VomElement At(InferenceContext c, Box box)
    {
        VomElement best = c.Vom.Elements.Where(e => e.Id != c.Vom.Root.Id).OrderByDescending(e => e.Bounds.IoU(box)).ThenBy(e => e.Id).First();
        Assert.True(best.Bounds.IoU(box) >= 0.6, $"no element at {box}; nearest {best.Id} {best.PrimitiveType} {best.Bounds}");
        return best;
    }

    private static void High(string feature, Scene scene, string key, FeatureParameters? p = null, string? what = null)
    {
        FeatureValue v = Eval(feature, At(scene.Context, scene.Boxes[key]), scene.Context, p);
        Assert.True(v.Value >= 0.9, $"{what} {feature} on {key}: {v.Value:0.##} ({v.Detail})");
    }

    private static void Low(string feature, Scene scene, string key, FeatureParameters? p = null, string? what = null)
    {
        FeatureValue v = Eval(feature, At(scene.Context, scene.Boxes[key]), scene.Context, p);
        Assert.True(v.Value <= 0.1, $"{what} {feature} on {key}: {v.Value:0.##} ({v.Detail})");
    }

    public static TheoryData<MatrixStyle> Styles() =>
    [
        MatrixStyle.Default,
        MatrixStyle.Default with { Scale = 2 },
        MatrixStyle.Default with { Palette = Palette.Custom },
        MatrixStyle.Default with { Scale = 2, Palette = Palette.Custom },
    ];

    // ---- Registration ----------------------------------------------------------------------------------------------

    [Fact]
    public void Every_task_feature_is_registered_once_in_name_order()
    {
        Assert.Equal(TaskFeatures.Order(StringComparer.Ordinal), Registry.Names);
        Assert.Equal(TaskFeatures.Length, ControlFeatures.All.Select(f => f.Name).Distinct().Count());
    }

    [Fact]
    public void The_built_in_registry_includes_every_control_feature()
    {
        Assert.All(TaskFeatures, f => Assert.Contains(f, BaselineRules.Registry().Names));
    }

    [Fact]
    public void Without_pixels_every_control_feature_scores_zero_and_says_so()
    {
        Scene scene = ControlScenes.Inputs(MatrixStyle.Default);
        InferenceContext blind = new(scene.Context.Vom, scene.Context.Graph, scene.Context.Geometry);
        VomElement password = At(blind, scene.Boxes["password"]);

        Assert.All(TaskFeatures.Where(f => f is not ("containsChildControls" or "sameSizeSiblings" or "captionInside" or "amongControls" or "buttonEmphasis" or "buttonVariant" or "mediaKind")), f =>
        {
            FeatureValue v = Eval(f, password, blind);
            Assert.Equal(0, v.Value);
            Assert.Contains("pixels", v.Detail, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void A_pixel_matrix_of_another_size_is_refused()
    {
        Scene scene = ControlScenes.Inputs(MatrixStyle.Default);
        PixelMatrix other = new MatrixBuilder(10, 10, MatrixBuilder.White).Build();

        Assert.Throws<ArgumentException>(() => new InferenceContext(scene.Context.Vom, scene.Context.Graph, scene.Context.Geometry, pixels: other));
    }

    // ---- Fields ----------------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Styles))]
    public void Masked_dots_are_found_in_the_password_field_only(MatrixStyle style)
    {
        Scene s = ControlScenes.Inputs(style);
        High("maskedDots", s, "password", what: style.ToString());
        Low("maskedDots", s, "text", what: style.ToString());
        Low("maskedDots", s, "search", what: style.ToString());
        Low("maskedDots", s, "textarea", what: style.ToString());
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void A_magnifier_and_a_muted_hint_are_found_in_the_search_field_only(MatrixStyle style)
    {
        Scene s = ControlScenes.Inputs(style);
        High("magnifierIconLeft", s, "search", what: style.ToString());
        High("placeholderLikeText", s, "search", what: style.ToString());
        Low("magnifierIconLeft", s, "password", what: style.ToString());
        Low("magnifierIconLeft", s, "text", what: style.ToString());
        Low("placeholderLikeText", s, "text", what: style.ToString());
        Low("placeholderLikeText", ControlScenes.Buttons(style), "primary", what: style.ToString());   // a white caption on a fill is not a hint
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void A_spinner_and_a_chevron_are_told_apart(MatrixStyle style)
    {
        Scene inputs = ControlScenes.Inputs(style), selection = ControlScenes.Selection(style);
        High("numericSpinner", inputs, "numeric", what: style.ToString());
        High("selectIndicatorRight", selection, "select", what: style.ToString());
        Low("numericSpinner", selection, "select", what: style.ToString());
        Low("selectIndicatorRight", inputs, "numeric", what: style.ToString());
        Low("numericSpinner", inputs, "text", what: style.ToString());
        Low("selectIndicatorRight", inputs, "text", what: style.ToString());
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void A_resize_grip_is_found_in_the_textarea_only(MatrixStyle style)
    {
        Scene s = ControlScenes.Inputs(style);
        High("resizeAffordance", s, "textarea", what: style.ToString());
        Low("resizeAffordance", s, "text", what: style.ToString());
        Low("resizeAffordance", s, "numeric", what: style.ToString());
    }

    // ---- Lists -----------------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Styles))]
    public void Stacked_option_rows_and_their_highlights_are_counted(MatrixStyle style)
    {
        Scene selection = ControlScenes.Selection(style), inputs = ControlScenes.Inputs(style);
        High("optionRowsStacked", selection, "single", what: style.ToString());
        High("optionRowsStacked", selection, "multi", what: style.ToString());
        Low("optionRowsStacked", inputs, "textarea", what: style.ToString());   // two lines are not a list
        Low("optionRowsStacked", selection, "select", what: style.ToString());

        High("rowSelectionHighlight", selection, "single", what: style.ToString());
        High("rowSelectionHighlight", selection, "multi", Params(("minRows", 2)), style.ToString());
        Low("rowSelectionHighlight", selection, "single", Params(("minRows", 2)), style.ToString());
        Low("rowSelectionHighlight", inputs, "textarea", what: style.ToString());
    }

    // The custom-palette list box is detected without its scrollbar strip (a separate region), so the scrollbar is measured
    // on the Bootstrap-like palette here and on the gallery below.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_scrollbar_thumb_is_found_at_the_right_edge_of_a_list(int scale)
    {
        MatrixStyle style = MatrixStyle.Default with { Scale = scale };
        High("scrollbarAffordance", ControlScenes.Selection(style), "single", what: style.ToString());
        High("scrollbarAffordance", ControlScenes.Selection(style), "multi", what: style.ToString());
        Low("scrollbarAffordance", ControlScenes.Inputs(style), "textarea", what: style.ToString());
        Low("scrollbarAffordance", ControlScenes.Inputs(style), "numeric", what: style.ToString());
    }

    // ---- Ranges ----------------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Styles))]
    public void A_slider_has_a_thumb_on_its_track_and_a_progress_bar_does_not(MatrixStyle style)
    {
        Scene s = ControlScenes.Ranges(style);
        High("longThinTrack", s, "slider", what: style.ToString());
        High("thumbOnTrack", s, "slider", what: style.ToString());
        High("longThinTrack", s, "progress", what: style.ToString());
        High("filledProgressPortion", s, "progress", what: style.ToString());
        Low("thumbOnTrack", s, "progress", what: style.ToString());
        Low("thumbOnTrack", s, "line", what: style.ToString());
        Low("filledProgressPortion", s, "line", what: style.ToString());
        Low("longThinTrack", ControlScenes.Buttons(style), "primary", what: style.ToString());
        Low("longThinTrack", ControlScenes.Inputs(style), "text", what: style.ToString());
    }

    // ---- Small choice controls -------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Styles))]
    public void Checkbox_marks_tell_checked_unchecked_and_indeterminate_apart(MatrixStyle style)
    {
        Scene s = ControlScenes.LoneChoices(style);
        High("checkGlyphInside", s, "checked", what: style.ToString());
        High("filledInterior", s, "checked", what: style.ToString());
        High("indeterminateBar", s, "mixed", what: style.ToString());
        Low("checkGlyphInside", s, "unchecked", what: style.ToString());
        Low("filledInterior", s, "unchecked", what: style.ToString());
        Low("checkGlyphInside", s, "mixed", what: style.ToString());
        Low("indeterminateBar", s, "checked", what: style.ToString());
        Low("indeterminateBar", s, "unchecked", what: style.ToString());
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void A_centre_dot_marks_a_selected_radio_in_either_drawing(MatrixStyle style)
    {
        Scene s = ControlScenes.LoneChoices(style);
        High("centerDotPresent", s, "radio-on", what: style.ToString());
        High("centerDotPresent", s, "radio-filled", what: style.ToString());
        Low("centerDotPresent", s, "radio-off", what: style.ToString());
        Low("centerDotPresent", s, "checked", what: style.ToString());
        Low("centerDotPresent", s, "mixed", what: style.ToString());
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void A_toggle_knob_is_found_and_its_side_tells_on_from_off(MatrixStyle style)
    {
        Scene s = ControlScenes.LoneChoices(style);
        FeatureParameters left = Params(("side", "left"));
        High("innerCircleInCapsule", s, "toggle-on", what: style.ToString());
        High("innerCircleInCapsule", s, "toggle-off", what: style.ToString());
        High("innerCirclePosition", s, "toggle-on", what: style.ToString());
        High("innerCirclePosition", s, "toggle-off", left, style.ToString());
        Low("innerCirclePosition", s, "toggle-off", what: style.ToString());
        Low("innerCirclePosition", s, "toggle-on", left, style.ToString());
        Low("innerCircleInCapsule", s, "radio-on", what: style.ToString());
        Low("innerCircleInCapsule", ControlScenes.Buttons(style), "primary", what: style.ToString());
    }

    // ---- Links -----------------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Styles))]
    public void An_underline_is_found_under_the_link_only(MatrixStyle style)
    {
        Scene s = ControlScenes.Buttons(style);
        High("underlinedText", s, "link", what: style.ToString());
        Low("underlinedText", s, "primary", what: style.ToString());   // the bottom of a filled box is not an underline
        Low("underlinedText", ControlScenes.LoneChoices(style), "radio-filled", what: style.ToString());
        Low("underlinedText", ControlScenes.Inputs(style), "label", what: style.ToString());
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Same_size_siblings_count_a_choice_group_whatever_its_states(MatrixStyle style)
    {
        Scene s = ControlScenes.LoneChoices(style);
        High("sameSizeSiblings", s, "unchecked", what: style.ToString());   // in a row with a ticked and a barred box: not identical
        High("sameSizeSiblings", s, "radio-off", what: style.ToString());   // beside a selected radio, sharing the top edge
        Low("sameSizeSiblings", ControlScenes.Inputs(style), "textarea", what: style.ToString());   // the only box that tall
    }

    [Fact]
    public void An_empty_gallery_checkbox_has_its_ticked_neighbour_as_a_same_size_sibling()
    {
        FeatureValue v = Eval("sameSizeSiblings", At(Gallery.Value, new Box(885, 136, 16, 16)), Gallery.Value);
        Assert.True(v.Value >= 0.75, $"check-sms: {v.Value:0.##} ({v.Detail})");
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void A_caption_is_found_in_a_badge_and_not_in_a_knob_a_tick_or_a_bar(MatrixStyle style)
    {
        // T092: a small pill is often detected as one opaque region, its caption without a text element of its own.
        High("captionInside", ControlScenes.Buttons(style), "badge", what: style.ToString());
        Scene choices = ControlScenes.LoneChoices(style);
        foreach (string key in new[] { "toggle-on", "toggle-off", "checked", "mixed", "radio-on" })
        {
            Low("captionInside", choices, key, what: style.ToString());
        }
    }

    [Fact]
    public void A_list_whose_content_fits_shows_its_scroll_arrows_without_a_thumb()
    {
        // T092: projectmock's environments list box has a scrollbar with end arrows and no thumb.
        InferenceContext c = BaselineRules.Context(Cssimg.Pxr.PxrDecoder.Decode(File.ReadAllBytes(Path.Combine(TestPaths.Curated("projectmock"), "source.pxr"))), 1);
        VomElement list = At(c, new Box(10, 512, 534, 167));

        FeatureValue scroll = Eval("scrollbarAffordance", list, c), rows = Eval("rowSelectionHighlight", list, c, Params(("minRows", 2)));
        Assert.True(scroll.Value is > 0.5 and < 1, $"{scroll.Value} ({scroll.Detail})");
        Assert.True(rows.Value == 1, $"the light grey highlight of Development and Test: {rows.Detail}");
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Each_button_variant_is_told_from_the_others(MatrixStyle style)
    {
        // T093 (FR-065): one variant per drawn button, none on another.
        Scene s = ControlScenes.Buttons(style);
        (string Key, string Variant, bool Text)[] buttons =
            [("primary", "primary", false), ("secondary", "secondary", false), ("danger", "danger", false), ("outlined", "outlined", false), ("icon-only", "icon-only", false), ("link-style", "link-style", true)];
        foreach ((string key, _, bool text) in buttons)
        {
            VomElement e = text ? BaselineRules.At(s.Context, s.Boxes[key]) : ControlRules.Shape(s.Context, s.Boxes[key]);
            foreach ((_, string variant, _) in buttons)
            {
                FeatureValue v = Eval("buttonVariant", e, s.Context, Params(("variant", variant)));
                bool own = buttons.Single(b => b.Key == key).Variant == variant;
                Assert.True(own ? v.Value == 1 : v.Value == 0, $"{style} {key} as {variant}: {v.Value} ({v.Detail})");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void A_row_of_buttons_places_each_among_controls_and_an_outline_is_emphasis(MatrixStyle style)
    {
        Scene s = ControlScenes.Buttons(style);
        High("amongControls", s, "primary", what: style.ToString());   // primary | secondary | danger, no form
        High("buttonEmphasis", s, "outlined", what: style.ToString());   // no fill of its own, an accent outline
        High("buttonEmphasis", s, "icon-only", what: style.ToString());   // a muted outline
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Photographs_are_textured_and_glyphs_are_not_enclosed(MatrixStyle style)
    {
        // T094: a photograph (rectangular or round) has many colours, a stroke glyph and a choice control a handful; a
        // checkbox's square encloses it close to every side, an icon's strokes leave the rays running.
        Scene media = ControlScenes.Media(style), choices = ControlScenes.LoneChoices(style);
        High("photographicTexture", media, "image", what: style.ToString());
        High("photographicTexture", media, "avatar", what: style.ToString());
        Low("photographicTexture", media, "icon", what: style.ToString());
        Low("photographicTexture", choices, "radio-on", what: style.ToString());
        High("enclosingOutline", choices, "unchecked", what: style.ToString());
        Low("enclosingOutline", media, "icon", what: style.ToString());
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void The_media_classifier_s_verdict_is_a_feature(MatrixStyle style)
    {
        // T159: icon and image regions carry their media kind; mediaKind tests it, and photographicTexture defers to it.
        Scene media = ControlScenes.Media(style);
        High("mediaKind", media, "image", Params(("kind", "PhotographicImage")), style.ToString());
        High("mediaKind", media, "avatar", Params(("kind", "PhotographicImage")), style.ToString());
        High("mediaKind", media, "icon", Params(("kind", "Icon")), style.ToString());
        Low("mediaKind", media, "icon", Params(("kind", "Logo")), style.ToString());
        Low("mediaKind", ControlScenes.Inputs(style), "password", Params(("kind", "Icon")), style.ToString());   // no media kind

        VomElement icon = At(media.Context, media.Boxes["icon"]);
        Assert.Equal(MediaKind.Icon, icon.Media);
        FeatureValue unnamed = Eval("mediaKind", icon, media.Context, Params(("kind", "Sticker")));
        Assert.Equal(0, unnamed.Value);
        Assert.Contains("names no media kind", unnamed.Detail, StringComparison.Ordinal);
    }

    // ---- The real render (controls-gallery, Chrome) ----------------------------------------------------------------

    private static readonly Lazy<InferenceContext> Gallery = new(() => BaselineRules.Context(
        new ImageSharpDecoder().Decode(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "controls-gallery", "mockup.png")), 1));

    // Boxes from the golden's expected.json.
    private static readonly Dictionary<string, Box> GalleryBoxes = new(StringComparer.Ordinal)
    {
        ["name"] = new(65, 127, 332, 38), ["password"] = new(65, 203, 332, 38), ["search"] = new(65, 279, 332, 38),
        ["quantity"] = new(65, 355, 332, 38), ["notes"] = new(65, 431, 332, 110), ["decor"] = new(65, 581, 160, 80),
        ["primary"] = new(475, 105, 96, 38), ["size"] = new(475, 285, 160, 114), ["colours"] = new(647, 285, 160, 114),
        ["country"] = new(475, 455, 332, 38), ["toggle-wifi"] = new(885, 340, 34, 18), ["volume"] = new(885, 446, 260, 20),
        ["upload"] = new(885, 511, 260, 12), ["badge"] = new(885, 553, 45, 22), ["docs"] = new(884, 607, 127, 12),
    };

    public static TheoryData<string, string, bool> GalleryCases() => new()
    {
        { "maskedDots", "password", true }, { "maskedDots", "name", false },
        { "magnifierIconLeft", "search", true }, { "magnifierIconLeft", "name", false },
        { "placeholderLikeText", "search", true }, { "placeholderLikeText", "name", false }, { "placeholderLikeText", "primary", false },
        { "numericSpinner", "quantity", true }, { "numericSpinner", "country", false },
        { "selectIndicatorRight", "country", true }, { "selectIndicatorRight", "quantity", false },
        { "resizeAffordance", "notes", true }, { "resizeAffordance", "name", false },
        { "optionRowsStacked", "size", true }, { "optionRowsStacked", "colours", true }, { "optionRowsStacked", "notes", false },
        { "rowSelectionHighlight", "size", true }, { "rowSelectionHighlight", "colours", true }, { "rowSelectionHighlight", "notes", false },
        { "scrollbarAffordance", "size", true }, { "scrollbarAffordance", "colours", true }, { "scrollbarAffordance", "notes", false },
        { "innerCircleInCapsule", "toggle-wifi", true }, { "innerCirclePosition", "toggle-wifi", true }, { "innerCircleInCapsule", "badge", false },
        { "filledInterior", "toggle-wifi", true }, { "filledInterior", "name", false },
        { "longThinTrack", "volume", true }, { "thumbOnTrack", "volume", true }, { "filledProgressPortion", "volume", true },
        { "longThinTrack", "upload", true }, { "filledProgressPortion", "upload", true }, { "thumbOnTrack", "upload", false },
        { "longThinTrack", "name", false }, { "longThinTrack", "badge", false },
        { "underlinedText", "docs", true }, { "underlinedText", "primary", false },
        { "captionInside", "badge", true }, { "captionInside", "toggle-wifi", false },
    };

    [Theory]
    [MemberData(nameof(GalleryCases))]
    public void Gallery_controls_rendered_by_chrome_show_their_features(string feature, string key, bool present)
    {
        FeatureValue v = Eval(feature, At(Gallery.Value, GalleryBoxes[key]), Gallery.Value);
        Assert.True(present ? v.Value >= 0.9 : v.Value <= 0.1, $"{feature} on {key}: {v.Value:0.##} ({v.Detail})");
    }

    private static readonly Lazy<InferenceContext> Login = new(() => BaselineRules.Context(
        new ImageSharpDecoder().Decode(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic", "mockup.png")), 1));

    [Fact]
    public void The_login_password_shows_its_eight_masked_dots_and_the_email_none()
    {
        // login-basic's dots are 4 px discs about 1.5 px apart (Chrome, 13 px text): their anti-aliased rims nearly touch.
        FeatureValue password = Eval("maskedDots", At(Login.Value, new Box(471, 429, 340, 38)), Login.Value);
        FeatureValue email = Eval("maskedDots", At(Login.Value, new Box(471, 347, 340, 38)), Login.Value);
        Assert.True(password.Value >= 0.9, $"password: {password.Value:0.##} ({password.Detail})");
        Assert.StartsWith("8 repeated glyphs", password.Detail, StringComparison.Ordinal);
        Assert.True(email.Value <= 0.1, $"email: {email.Value:0.##} ({email.Detail})");
    }

    [Fact]
    public void The_login_passwords_mask_run_gives_its_count_span_pitch_and_ink()
    {
        MaskRun? mask = MaskedDotsFeature.Mask(At(Login.Value, new Box(471, 429, 340, 38)), Login.Value);

        Assert.NotNull(mask);
        Assert.Equal(8, mask.Count);
        Assert.Equal(new Box(485, 445, 43, 4), mask.Extent);   // the dots' cores, first left to last right
        Assert.InRange(mask.Pitch, 5.5, 6.0);
        Assert.Equal(new Uxc.Core.Colors.Color(0x21, 0x25, 0x29), mask.Ink);
        Assert.Null(MaskedDotsFeature.Mask(At(Login.Value, new Box(471, 347, 340, 38)), Login.Value));   // the email shows text
    }

    // ---- Masks in any character (a designer picks the glyph; a password can be long) -------------------------------

    // One bordered 300×36 CSS px field per case, 50 px apart; each draws its glyph i at CSS (x, y) of its cell.
    private static readonly (string Key, int Count, double Start, double Pitch, Action<MatrixBuilder, int, double, double, Rgba> Glyph)[] MaskCases =
    [
        ("bullets", 8, 12, 12, (b, s, x, y, ink) => b.Ellipse(x * s, (y - 3) * s, 6 * s, 6 * s, ink)),
        ("asterisks", 10, 12, 12, (b, s, x, y, ink) => Asterisk(b, s, x + 4, y, ink)),
        ("discs", 6, 12, 18, (b, s, x, y, ink) => b.Ellipse(x * s, (y - 6) * s, 12 * s, 12 * s, ink)),
        ("squares", 8, 12, 12, (b, s, x, y, ink) => b.Fill((int)(x * s), (int)((y - 3) * s), 6 * s, 6 * s, ink)),
        ("rings", 8, 12, 13, (b, s, x, y, ink) => b.RoundedOutline(x * s, (y - 4) * s, 9 * s, 9 * s, 4.5 * s, 1.5 * s, ink)),
        ("diamonds", 7, 12, 14, (b, s, x, y, ink) => b.Polygon(ink, ((x + 4) * s, (y - 5) * s), ((x + 8) * s, y * s), ((x + 4) * s, (y + 5) * s), (x * s, y * s))),
        ("colons", 8, 12, 10, (b, s, x, y, ink) => { b.Fill((int)(x * s), (int)((y - 5) * s), 3 * s, 3 * s, ink); b.Fill((int)(x * s), (int)((y + 2) * s), 3 * s, 3 * s, ink); }),
        ("long", 34, 10, 8, (b, s, x, y, ink) => b.Ellipse(x * s, (y - 2.5) * s, 5 * s, 5 * s, ink)),
        ("right-aligned", 8, 194, 12, (b, s, x, y, ink) => b.Ellipse(x * s, (y - 3) * s, 6 * s, 6 * s, ink)),
        ("three", 3, 12, 12, (b, s, x, y, ink) => b.Ellipse(x * s, (y - 3) * s, 6 * s, 6 * s, ink)),
        ("mixed", 8, 12, 12, (b, s, x, y, ink) => { if ((int)(x / 12) % 2 == 0) { b.Ellipse(x * s, (y - 3) * s, 6 * s, 6 * s, ink); } else { b.Polygon(ink, ((x + 3) * s, (y - 5) * s), ((x + 7) * s, (y + 3) * s), ((x - 1) * s, (y + 3) * s)); } }),
    ];

    private static readonly Dictionary<int, Lazy<Scene>> MaskScenes = new()
    {
        [1] = new(() => DrawMasks(1)), [2] = new(() => DrawMasks(2)),
    };

    // A three-pronged asterisk: strokes through (cx, cy) at 90°, 30° and 150°, 9 CSS px across.
    private static void Asterisk(MatrixBuilder b, int s, double cx, double cy, Rgba ink)
    {
        foreach (double angle in new[] { 90.0, 30.0, 150.0 })
        {
            double r = angle * Math.PI / 180, dx = 4.5 * Math.Cos(r), dy = 4.5 * Math.Sin(r), nx = -dy / 4.5 * 0.8, ny = dx / 4.5 * 0.8;
            b.Polygon(ink, ((cx - dx + nx) * s, (cy - dy + ny) * s), ((cx + dx + nx) * s, (cy + dy + ny) * s), ((cx + dx - nx) * s, (cy + dy - ny) * s), ((cx - dx - nx) * s, (cy - dy - ny) * s));
        }
    }

    private static Scene DrawMasks(int s)
    {
        MatrixStyle style = new(s, true, RadiusStyle.Small, Palette.BootstrapLike, false);
        MatrixBuilder b = MatrixBuilder.For(style, 360, 70 + (50 * (MaskCases.Length + 2)));
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal);
        int y = 30;
        foreach ((string key, int count, double start, double pitch, var glyph) in MaskCases)
        {
            boxes[key] = BaselineRules.Control(b, style, 24, y, 300, 36, out _);
            for (int i = 0; i < count; i++)
            {
                glyph(b, s, 24 + start + (i * pitch), y + 18, style.Ink);
            }

            y += 50;
        }

        boxes["words"] = BaselineRules.Control(b, style, 24, y, 300, 36, out _);
        BaselineRules.Word(b, s, 36, y + 23, "nolo lono nol", style.Ink);
        y += 50;
        boxes["uneven"] = BaselineRules.Control(b, style, 24, y, 300, 36, out _);
        foreach (double x in new[] { 36.0, 44, 66, 72, 98, 106, 140 })
        {
            b.Ellipse(x * s, (y + 15) * s, 6 * s, 6 * s, style.Ink);
        }

        return new Scene(BaselineRules.Context(b.Build(), s), boxes, false);
    }

    [Theory]
    [InlineData("bullets", 1)] [InlineData("asterisks", 1)] [InlineData("discs", 1)] [InlineData("squares", 1)] [InlineData("rings", 1)]
    [InlineData("diamonds", 1)] [InlineData("colons", 1)] [InlineData("long", 1)] [InlineData("right-aligned", 1)]
    [InlineData("bullets", 2)] [InlineData("asterisks", 2)] [InlineData("discs", 2)] [InlineData("squares", 2)] [InlineData("rings", 2)]
    [InlineData("diamonds", 2)] [InlineData("colons", 2)] [InlineData("long", 2)] [InlineData("right-aligned", 2)]
    public void A_mask_in_any_repeated_character_is_masked_dots(string key, int scale) =>
        High("maskedDots", MaskScenes[scale].Value, key, what: $"{scale}×");

    [Theory]
    [InlineData("three", 1)] [InlineData("mixed", 1)] [InlineData("words", 1)] [InlineData("uneven", 1)]
    [InlineData("three", 2)] [InlineData("mixed", 2)] [InlineData("words", 2)] [InlineData("uneven", 2)]
    public void Fewer_than_four_or_differing_or_uneven_marks_are_not_a_mask(string key, int scale) =>
        Low("maskedDots", MaskScenes[scale].Value, key, what: $"{scale}×");

    [Fact]
    public void A_long_mask_counts_every_character()
    {
        FeatureValue v = Eval("maskedDots", At(MaskScenes[1].Value.Context, MaskScenes[1].Value.Boxes["long"]), MaskScenes[1].Value.Context);
        Assert.StartsWith("34 repeated glyphs", v.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void The_decorative_rectangle_shows_no_control_feature()
    {
        // Placement among controls, emphasis (a fill) and an enclosing edge describe context and appearance, which a
        // decorative box has too.
        VomElement decor = At(Gallery.Value, GalleryBoxes["decor"]);
        Assert.All(TaskFeatures.Except(["amongControls", "buttonEmphasis", "enclosingOutline"]), f => Assert.True(Eval(f, decor, Gallery.Value).Value <= 0.1, $"{f}: {Eval(f, decor, Gallery.Value).Detail}"));
    }

    [Fact]
    public void Evaluation_is_deterministic_across_independent_runs()
    {
        InferenceContext fresh = BaselineRules.Context(
            new ImageSharpDecoder().Decode(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "controls-gallery", "mockup.png")), 1);
        foreach ((string key, Box box) in GalleryBoxes)
        {
            VomElement a = At(Gallery.Value, box), b = At(fresh, box);
            Assert.Equal(a.Id, b.Id);
            Assert.Equal(TaskFeatures.Select(f => (Eval(f, a, Gallery.Value).Value, Eval(f, a, Gallery.Value).Detail)),
                TaskFeatures.Select(f => (Eval(f, b, fresh).Value, Eval(f, b, fresh).Detail)));
        }
    }
}
