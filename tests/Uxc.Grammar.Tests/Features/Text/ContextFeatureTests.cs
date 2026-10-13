using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Grammar.Features;
using Uxc.Grammar.Features.Text;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Grammar.Tests.Rules.Controls;
using Uxc.Grammar.Tests.Rules.Text;
using Uxc.Primitives.Shapes;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Grammar.Tests.Features.Text;

// The US15 context features (tasks.md T186; FR-211, research R-021) on the text-rule scenes (TextScenes), each positive and
// negative at 1× and 2× in both palettes: inTableCell, inDataColumn, metadataRowPlacement, toolbarOrFormFooterPlacement,
// repeatedVariedShortText, actionWording, relativeSizeToControls, affordanceGlyph, dismissGlyph, lowContrastOversizedText,
// rotatedBaseline and numericOnlyContent; and the two added with the text rules (T187): precedesHeading (an eyebrow's placement)
// and marksInsideFill (a ribbon's lettering). Every value is bounded, deterministic and registered in the built-in registry.
public sealed class ContextFeatureTests
{
    private static readonly string[] Names =
    [
        "inTableCell", "inDataColumn", "metadataRowPlacement", "toolbarOrFormFooterPlacement", "repeatedVariedShortText", "actionWording",
        "relativeSizeToControls", "affordanceGlyph", "dismissGlyph", "lowContrastOversizedText", "rotatedBaseline", "numericOnlyContent",
        "precedesHeading", "marksInsideFill",
    ];

    public static TheoryData<MatrixStyle> Styles()
    {
        TheoryData<MatrixStyle> data = [];
        foreach (int scale in new[] { 1, 2 })
        {
            foreach (Palette palette in Enum.GetValues<Palette>())
            {
                data.Add(new MatrixStyle(scale, Bordered: true, RadiusStyle.Small, palette, FillEqualsParent: false));
            }
        }

        return data;
    }

    private static FeatureValue V(string feature, VomElement e, InferenceContext c, FeatureParameters? p = null) =>
        BaselineRules.Features.Evaluate(feature, e, c, p ?? FeatureParameters.Empty);

    private static VomElement ShapeAt(Scene s, string key) => ControlRules.Shape(s.Context, s.Boxes[key]);

    private static VomElement TextAt(Scene s, string key) => BaselineRules.At(s.Context, s.Boxes[key]);

    // The scene's context with recognised text for the given parts (each part's inner text lines, or the part itself).
    private static InferenceContext WithText(Scene s, params (string Key, string Text)[] texts)
    {
        Dictionary<ElementId, string> read = [];
        foreach ((string key, string text) in texts)
        {
            VomElement part = s.Context.Vom.Elements.Where(e => e.ParentId is not null).OrderByDescending(e => e.Bounds.IoU(s.Boxes[key])).First();
            IReadOnlyList<VomElement> lines = part.PrimitiveType == PrimitiveType.TextRegion ? [part]
                : [.. part.ChildIds.Concat(part.ForegroundRegions).Select(id => s.Context.Vom[id]).Where(e => e.PrimitiveType == PrimitiveType.TextRegion)];
            foreach (VomElement line in lines.DefaultIfEmpty(part))
            {
                read[line.Id] = text;
            }
        }

        InferenceContext c = s.Context;
        return new InferenceContext(c.Vom, c.Graph, c.Geometry, read, c.Pixels);
    }

    [Fact]
    public void Every_context_feature_is_registered_in_the_built_in_registry()
    {
        Assert.All(Names, n => Assert.Contains(n, BaselineRules.Features.Names));
        Assert.Contains("approve", ActionWordingFeature.DefaultVerbs);   // the embedded vocabulary loads
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Table_cells_and_data_columns_are_recognised_and_tags_are_not(MatrixStyle style)
    {
        Scene table = TextScenes.StatusTable(style), card = TextScenes.CardTags(style);
        foreach (string pill in (string[])["status-1", "status-2", "status-3"])
        {
            Assert.True(V("inTableCell", ShapeAt(table, pill), table.Context).Value >= 0.9, $"{style} {pill}: {V("inTableCell", ShapeAt(table, pill), table.Context).Detail}");
            Assert.True(V("inDataColumn", ShapeAt(table, pill), table.Context).Value >= 0.9, $"{style} {pill}: {V("inDataColumn", ShapeAt(table, pill), table.Context).Detail}");
        }

        foreach (string tag in (string[])["tag-1", "tag-2", "tag-3"])
        {
            Assert.True(V("inTableCell", ShapeAt(card, tag), card.Context).Value < 0.5, $"{style} {tag}: {V("inTableCell", ShapeAt(card, tag), card.Context).Detail}");
            Assert.True(V("inDataColumn", ShapeAt(card, tag), card.Context).Value < 0.5, $"{style} {tag}: {V("inDataColumn", ShapeAt(card, tag), card.Context).Detail}");
        }
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void A_pill_beside_small_text_is_in_a_metadata_row_and_tags_and_table_pills_are_not(MatrixStyle style)
    {
        Scene card = TextScenes.CardTags(style), table = TextScenes.StatusTable(style);
        Assert.True(V("metadataRowPlacement", ShapeAt(card, "meta-pill"), card.Context).Value >= 0.9, $"{style}: {V("metadataRowPlacement", ShapeAt(card, "meta-pill"), card.Context).Detail}");
        Assert.Equal(0, V("metadataRowPlacement", ShapeAt(card, "tag-1"), card.Context).Value);
        Assert.Equal(0, V("metadataRowPlacement", ShapeAt(table, "status-1"), table.Context).Value);
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Pills_under_a_form_are_in_its_footer_and_tags_and_table_pills_are_not(MatrixStyle style)
    {
        Scene footer = TextScenes.FormFooter(style), card = TextScenes.CardTags(style), table = TextScenes.StatusTable(style);
        foreach (string pill in (string[])["footer-primary", "footer-secondary"])
        {
            FeatureValue v = V("toolbarOrFormFooterPlacement", ShapeAt(footer, pill), footer.Context);
            Assert.True(v.Value >= 0.9, $"{style} {pill}: {v.Detail}");
        }

        Assert.True(V("toolbarOrFormFooterPlacement", ShapeAt(card, "tag-1"), card.Context).Value < 0.5, $"{style}: {V("toolbarOrFormFooterPlacement", ShapeAt(card, "tag-1"), card.Context).Detail}");
        Assert.True(V("toolbarOrFormFooterPlacement", ShapeAt(table, "status-1"), table.Context).Value < 0.5,
            $"{style}: a table's header rule is not a footer; {V("toolbarOrFormFooterPlacement", ShapeAt(table, "status-1"), table.Context).Detail}");
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Repeated_pills_with_varied_words_are_found_and_a_lone_pill_is_not(MatrixStyle style)
    {
        Scene card = TextScenes.CardTags(style), table = TextScenes.StatusTable(style), lone = TextScenes.LonePill(style);
        Assert.True(V("repeatedVariedShortText", ShapeAt(card, "tag-2"), card.Context).Value >= 0.9, $"{style}: {V("repeatedVariedShortText", ShapeAt(card, "tag-2"), card.Context).Detail}");
        Assert.True(V("repeatedVariedShortText", ShapeAt(table, "status-2"), table.Context).Value >= 0.9, $"{style}: {V("repeatedVariedShortText", ShapeAt(table, "status-2"), table.Context).Detail}");
        Assert.Equal(0, V("repeatedVariedShortText", ShapeAt(lone, "pill"), lone.Context).Value);
    }

    [Fact]
    public void Repetition_without_variety_is_not_varied()
    {
        // The same word on every tag (and on the chip below them): alike and repeated, but not varied.
        Scene card = TextScenes.CardTags(MatrixStyle.Default);
        InferenceContext same = WithText(card, ("tag-1", "new"), ("tag-2", "new"), ("tag-3", "new"), ("chip", "new"));
        Assert.True(V("repeatedVariedShortText", ShapeAt(card, "tag-2"), same).Value < 0.5, V("repeatedVariedShortText", ShapeAt(card, "tag-2"), same).Detail);
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Action_wording_needs_recognised_text_and_matches_the_vocabulary(MatrixStyle style)
    {
        Scene footer = TextScenes.FormFooter(style), card = TextScenes.CardTags(style);
        Assert.Equal(0, V("actionWording", ShapeAt(footer, "footer-primary"), footer.Context).Value);   // no OCR text: no evidence
        Assert.Contains("no recognised text", V("actionWording", ShapeAt(footer, "footer-primary"), footer.Context).Detail, StringComparison.Ordinal);

        InferenceContext read = WithText(footer, ("footer-primary", "Save changes"), ("footer-secondary", "Draft"));
        Assert.Equal(1, V("actionWording", ShapeAt(footer, "footer-primary"), read).Value);
        Assert.Equal(0, V("actionWording", ShapeAt(footer, "footer-secondary"), read).Value);
        Assert.Equal(0, V("actionWording", ShapeAt(card, "tag-1"), WithText(card, ("tag-1", "Design"))).Value);

        // A rule's own vocabulary replaces the default.
        FeatureParameters german = FeatureParameters.From(new Dictionary<string, System.Text.Json.JsonElement> { ["verbs"] = System.Text.Json.JsonSerializer.SerializeToElement(new[] { "speichern" }) });
        Assert.Equal(1, V("actionWording", ShapeAt(footer, "footer-primary"), WithText(footer, ("footer-primary", "Speichern")), german).Value);
        Assert.Equal(0, V("actionWording", ShapeAt(footer, "footer-primary"), read, german).Value);
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Pills_smaller_than_the_page_controls_score_and_a_page_without_controls_does_not(MatrixStyle style)
    {
        Scene footer = TextScenes.FormFooter(style), card = TextScenes.CardTags(style);
        Assert.True(V("relativeSizeToControls", ShapeAt(footer, "footer-secondary"), footer.Context).Value >= 0.9, $"{style}: {V("relativeSizeToControls", ShapeAt(footer, "footer-secondary"), footer.Context).Detail}");
        Assert.True(V("relativeSizeToControls", ShapeAt(footer, "input-1"), footer.Context).Value < 0.5, $"{style}: {V("relativeSizeToControls", ShapeAt(footer, "input-1"), footer.Context).Detail}");
        Assert.Equal(0, V("relativeSizeToControls", ShapeAt(card, "tag-1"), card.Context).Value);
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void A_dismiss_glyph_is_found_in_a_chip_and_not_in_a_tag(MatrixStyle style)
    {
        Scene card = TextScenes.CardTags(style);
        FeatureValue chip = V("dismissGlyph", ShapeAt(card, "chip"), card.Context);
        Assert.True(chip.Value >= 0.8, $"{style}: {chip.Detail}");
        Assert.True(V("dismissGlyph", ShapeAt(card, "tag-1"), card.Context).Value < 0.5, $"{style}: {V("dismissGlyph", ShapeAt(card, "tag-1"), card.Context).Detail}");
        Assert.True(V("affordanceGlyph", ShapeAt(card, "chip"), card.Context).Value < 0.5, $"{style}: a × is not an affordance chevron; {V("affordanceGlyph", ShapeAt(card, "chip"), card.Context).Detail}");
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void A_chevron_at_the_right_end_is_an_affordance_and_not_a_dismiss_glyph(MatrixStyle style)
    {
        Scene chevron = ControlScenes.Ambiguous("chevron-centred", style), card = TextScenes.CardTags(style);
        FeatureValue a = V("affordanceGlyph", ShapeAt(chevron, "box"), chevron.Context);
        Assert.True(a.Value >= 0.8, $"{style}: {a.Detail}");
        Assert.True(V("dismissGlyph", ShapeAt(chevron, "box"), chevron.Context).Value < 0.5, $"{style}: {V("dismissGlyph", ShapeAt(chevron, "box"), chevron.Context).Detail}");
        Assert.True(V("affordanceGlyph", ShapeAt(card, "tag-3"), card.Context).Value < 0.5, $"{style}: {V("affordanceGlyph", ShapeAt(card, "tag-3"), card.Context).Detail}");
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Oversized_faint_letters_are_a_watermark_and_dark_or_body_text_is_not(MatrixStyle style)
    {
        Scene s = TextScenes.Watermark(style);
        Assert.True(V("lowContrastOversizedText", TextAt(s, "watermark"), s.Context).Value >= 0.8, $"{style}: {V("lowContrastOversizedText", TextAt(s, "watermark"), s.Context).Detail}");
        Assert.True(V("lowContrastOversizedText", TextAt(s, "display"), s.Context).Value < 0.2, $"{style}: {V("lowContrastOversizedText", TextAt(s, "display"), s.Context).Detail}");
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void A_band_across_a_corner_has_a_rotated_baseline_and_a_level_pill_does_not(MatrixStyle style)
    {
        Scene s = TextScenes.Corners(style);
        VomElement band = s.Context.Vom.Elements.Where(e => e.ParentId is not null && e.PrimitiveType != PrimitiveType.TextRegion)
            .OrderByDescending(e => e.Bounds.IoU(s.Boxes["ribbon"])).First();
        FeatureValue rotated = V("rotatedBaseline", band, s.Context);
        Assert.True(rotated.Value >= 0.8, $"{style}: {rotated.Detail}");
        Assert.True(V("rotatedBaseline", ShapeAt(s, "corner-pill"), s.Context).Value < 0.2, $"{style}: {V("rotatedBaseline", ShapeAt(s, "corner-pill"), s.Context).Detail}");
    }

    [Fact]
    public void Numeric_content_needs_recognised_text_and_only_numbers_score()
    {
        Scene card = TextScenes.CardTags(MatrixStyle.Default);
        VomElement tag = ShapeAt(card, "tag-1");
        Assert.Equal(0, V("numericOnlyContent", tag, card.Context).Value);
        foreach (string number in (string[])["3", "12", "99+", "1,024", "40%"])
        {
            Assert.Equal(1, V("numericOnlyContent", tag, WithText(card, ("tag-1", number))).Value);
        }

        foreach (string word in (string[])["Design", "v2", "New 3"])
        {
            Assert.Equal(0, V("numericOnlyContent", tag, WithText(card, ("tag-1", word))).Value);
        }
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Text_lines_are_not_dismiss_glyphs(MatrixStyle style)
    {
        // A block-letter o ends each line: a ring lies on both diagonals of its box, but × is inked where its strokes cross.
        Scene s = TextScenes.Eyebrow(style);
        foreach (string key in (string[])["eyebrow", "heading", "caption", "label"])
        {
            Assert.True(V("dismissGlyph", TextAt(s, key), s.Context).Value < 0.5, $"{style} {key}: {V("dismissGlyph", TextAt(s, key), s.Context).Detail}");
        }
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void A_line_directly_above_a_larger_one_precedes_a_heading_and_others_do_not(MatrixStyle style)
    {
        Scene s = TextScenes.Eyebrow(style);
        Assert.True(V("precedesHeading", TextAt(s, "eyebrow"), s.Context).Value >= 0.9, $"{style}: {V("precedesHeading", TextAt(s, "eyebrow"), s.Context).Detail}");
        foreach (string key in (string[])["heading", "caption", "label"])   // smaller text below; nothing close below; an input below
        {
            Assert.True(V("precedesHeading", TextAt(s, key), s.Context).Value < 0.2, $"{style} {key}: {V("precedesHeading", TextAt(s, key), s.Context).Detail}");
        }

        Assert.Equal(0, V("precedesHeading", ShapeAt(s, "input"), s.Context).Value);   // not text
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Lettering_inside_a_band_is_found_and_a_plain_stripe_has_none(MatrixStyle style)
    {
        Scene s = TextScenes.Corners(style);
        Assert.True(V("marksInsideFill", ShapeAt(s, "ribbon"), s.Context).Value >= 0.9, $"{style}: {V("marksInsideFill", ShapeAt(s, "ribbon"), s.Context).Detail}");
        Assert.True(V("marksInsideFill", ShapeAt(s, "stripe"), s.Context).Value < 0.2, $"{style}: {V("marksInsideFill", ShapeAt(s, "stripe"), s.Context).Detail}");
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Every_context_feature_is_bounded_and_deterministic_on_every_element(MatrixStyle style)
    {
        foreach (Scene s in new[] { TextScenes.CardTags(style), TextScenes.StatusTable(style), TextScenes.FormFooter(style), TextScenes.Corners(style), TextScenes.Watermark(style), TextScenes.Eyebrow(style) })
        {
            foreach (VomElement e in s.Context.Vom.Elements)
            {
                foreach (string n in Names)
                {
                    FeatureValue a = V(n, e, s.Context), b = V(n, e, s.Context);
                    Assert.InRange(a.Value, 0, 1);
                    Assert.Equal((a.Value, a.Detail), (b.Value, b.Detail));
                }
            }
        }
    }
}
