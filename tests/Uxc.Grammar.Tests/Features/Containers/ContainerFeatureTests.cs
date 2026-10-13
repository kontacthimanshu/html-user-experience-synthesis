using Cssimg.Core.Pixels;
using Cssimg.Decoding;
using Uxc.Core.Geometry;
using Uxc.Grammar.Features;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Grammar.Tests.Rules.Containers;
using Uxc.Testing;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Grammar.Tests.Features.Containers;

// The container feature extractors (tasks.md T110), measured on the T109 container scenes at 1× and 2× in both palettes:
// each feature is high on the parts that show its evidence and low on the parts that do not. Values are in [0, 1].
public sealed class ContainerFeatureTests
{
    public static TheoryData<MatrixStyle> Plain =>
    [
        new MatrixStyle(1, true, RadiusStyle.Small, Palette.BootstrapLike, false),
        new MatrixStyle(2, true, RadiusStyle.Small, Palette.Custom, false),
    ];

    private static readonly MatrixStyle WhiteOnWhite = new(1, false, RadiusStyle.Small, Palette.BootstrapLike, true);

    private static FeatureValue Feature(string name, ContainerScene scene, string key) => Feature(name, scene, scene.Element(key));

    private static FeatureValue Feature(string name, ContainerScene scene, VomElement e) =>
        BaselineRules.Features.Evaluate(name, e, scene.Context, FeatureParameters.Empty);

    private static void High(string name, ContainerScene scene, string key, double min = 0.8)
    {
        FeatureValue v = Feature(name, scene, key);
        Assert.True(v.Value >= min, $"{name}({key}) = {v.Value:0.###} < {min}: {v.Detail}");
    }

    private static void Low(string name, ContainerScene scene, string key, double max = 0.3)
    {
        FeatureValue v = Feature(name, scene, key);
        Assert.True(v.Value <= max, $"{name}({key}) = {v.Value:0.###} > {max}: {v.Detail}");
    }

    private static Box Css(MatrixStyle s, int x, int y, int w, int h) => new(x * s.Scale, y * s.Scale, w * s.Scale, h * s.Scale);

    [Fact]
    public void Every_container_feature_is_registered()
    {
        string[] names =
        [
            "containsChildRegions", "uniformInnerPadding", "sharedBackground", "sharedBorder", "hasShadow", "titleAtTop",
            "repeatedChildArrangement", "whitespaceEnclosure", "spansPageWidthTop", "spansHeightSide", "rowColumnGrid",
            "headerRowDistinct", "stripedRows", "sharedBaselines", "overlaysWithBackdrop",
            "headerBand", "legendOnTopEdge", "labelledControlPair", "labelledFieldCount",   // T111
            "activeItem", "currentItem", "openItem", "itemsOnRule", "separatedItems", "rowOfEqualBoxes", "stackedChevronHeaders",
            "singleColumnStack", "cutsContent", "leadingIcon", "singleRowContent", "darkFill", "pointerTail",   // T112
        ];
        Assert.All(names, n => Assert.True(BaselineRules.Features.Names.Contains(n), $"{n} is not registered"));
    }

    [Theory]
    [MemberData(nameof(Plain))]
    public void ContainsChildRegions_counts_what_a_box_holds_and_never_its_size(MatrixStyle style)
    {
        ContainerScene boxes = ContainerScenes.Boxes(style);
        High("containsChildRegions", boxes, "card", 1);
        Low("containsChildRegions", boxes, "empty", 0);   // FR-077: a large box holding nothing
        FeatureValue lone = Feature("containsChildRegions", boxes, "lone");
        Assert.InRange(lone.Value, 0.4, 0.6);
        High("containsChildRegions", ContainerScenes.Form(style), "g1", 1);
    }

    [Theory]
    [MemberData(nameof(Plain))]
    public void UniformInnerPadding_is_high_for_a_padded_card_and_low_for_a_tight_group(MatrixStyle style)
    {
        High("uniformInnerPadding", ContainerScenes.Boxes(style), "card", 0.7);
        Low("uniformInnerPadding", ContainerScenes.Navigation(style), "toolbar");   // its buttons touch its edges
    }

    [Theory]
    [MemberData(nameof(Plain))]
    public void SharedBackground_and_sharedBorder_read_the_box_itself(MatrixStyle style)
    {
        ContainerScene plain = ContainerScenes.Boxes(style), white = ContainerScenes.Boxes(WhiteOnWhite with { Scale = style.Scale, Palette = style.Palette });
        High("sharedBackground", plain, "card", 1);
        Low("sharedBackground", white, "card", 0);
        High("sharedBorder", plain, "card", 1);
        Low("sharedBorder", white, "card", 0);
        Low("sharedBorder", ContainerScenes.Form(style), "form", 0);   // a group draws nothing
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void HasShadow_reads_a_soft_shadow_around_a_box(int s)
    {
        // A tinted card on a white page with a soft shadow (a ramp darkest against the card), holding two lines.
        MatrixBuilder b = new(320 * s, 220 * s, MatrixBuilder.White);
        byte[] ramp = [252, 249, 246, 243, 240, 237];
        for (int k = ramp.Length; k >= 1; k--)
        {
            Rgba c = new(ramp[ramp.Length - k], ramp[ramp.Length - k], ramp[ramp.Length - k], 255);
            b.Fill((40 - k) * s, (30 - Math.Max(0, k - 4)) * s, (200 + (2 * k)) * s, (140 + Math.Max(0, k - 4) + k) * s, c);
        }

        b.Fill(40 * s, 30 * s, 200 * s, 140 * s, MatrixBuilder.Hex("#CFE2FF"));   // tinted, so the card is a region of its own
        BaselineRules.Word(b, s, 56, 70, "lono", MatrixBuilder.Hex("#212529"));
        BaselineRules.Word(b, s, 56, 100, "nol lon", MatrixBuilder.Hex("#212529"));
        InferenceContext context = BaselineRules.Context(b.Build(), s);
        VomElement card = BaselineRules.At(context, new Box(40 * s, 30 * s, 200 * s, 140 * s), e => e.PrimitiveType != Uxc.Primitives.Shapes.PrimitiveType.TextRegion);

        FeatureValue v = BaselineRules.Features.Evaluate("hasShadow", card, context, FeatureParameters.Empty);
        Assert.True(v.Value >= 0.99, $"{v.Value}: {v.Detail}");
        Low("hasShadow", ContainerScenes.Boxes(MatrixStyle.Default with { Scale = s }), "card", 0);
    }

    [Theory]
    [MemberData(nameof(Plain))]
    public void TitleAtTop_finds_a_heading_leading_the_content(MatrixStyle style)
    {
        ContainerScene boxes = ContainerScenes.Boxes(style), sections = ContainerScenes.Sections(style);
        High("titleAtTop", boxes, "card");
        High("titleAtTop", sections, "section");
        Low("titleAtTop", boxes, "empty", 0);
        Low("titleAtTop", sections, "loose");
    }

    [Theory]
    [MemberData(nameof(Plain))]
    public void RepeatedChildArrangement_counts_equal_children(MatrixStyle style)
    {
        ContainerScene lists = ContainerScenes.Lists(style);
        High("repeatedChildArrangement", lists, "list", 1);
        Low("repeatedChildArrangement", lists, "mixed");
        Assert.InRange(Feature("repeatedChildArrangement", lists, "pair").Value, 0.4, 0.6);
        High("repeatedChildArrangement", ContainerScenes.Form(style), "form", 0.75);
    }

    [Theory]
    [MemberData(nameof(Plain))]
    public void WhitespaceEnclosure_is_high_for_a_freestanding_card_and_low_for_an_attached_panel_body(MatrixStyle style)
    {
        High("whitespaceEnclosure", ContainerScenes.Boxes(style), "card");
        ContainerScene lists = ContainerScenes.Lists(style);
        VomElement body = BaselineRules.At(lists.Context, Css(style, 24, 325, 300, 71), e => e.PrimitiveType != Uxc.Primitives.Shapes.PrimitiveType.TextRegion);
        FeatureValue v = Feature("whitespaceEnclosure", lists, body);
        Assert.True(v.Value <= 0.3, $"{v.Value}: {v.Detail}");   // the open accordion body touches its header
    }

    [Theory]
    [MemberData(nameof(Plain))]
    public void SpansPageWidthTop_and_spansHeightSide_find_the_navbar_and_the_sidebar(MatrixStyle style)
    {
        ContainerScene nav = ContainerScenes.Navigation(style);
        High("spansPageWidthTop", nav, "navbar", 0.9);
        Low("spansPageWidthTop", nav, "footer", 0.1);
        Low("spansPageWidthTop", nav, "sidebar", 0.1);
        High("spansHeightSide", nav, "sidebar", 0.9);
        Low("spansHeightSide", nav, "column", 0.1);
        Low("spansHeightSide", nav, "navbar", 0.1);
    }

    [Theory]
    [MemberData(nameof(Plain))]
    public void RowColumnGrid_is_high_for_aligned_rows_and_columns_only(MatrixStyle style)
    {
        ContainerScene tables = ContainerScenes.Tables(style);
        High("rowColumnGrid", tables, "table");
        High("rowColumnGrid", tables, "grid");
        Low("rowColumnGrid", tables, "ragged", 0.5);
        Low("rowColumnGrid", ContainerScenes.Lists(style), "list", 0.1);   // one column
    }

    [Theory]
    [MemberData(nameof(Plain))]
    public void HeaderRowDistinct_stripedRows_and_sharedBaselines_read_a_table(MatrixStyle style)
    {
        ContainerScene tables = ContainerScenes.Tables(style);
        High("headerRowDistinct", tables, "table", 1);
        Low("headerRowDistinct", tables, "grid", 0);
        High("stripedRows", tables, "table", 1);
        Low("stripedRows", tables, "grid", 0);
        Low("stripedRows", ContainerScenes.Tables(WhiteOnWhite with { Scale = style.Scale, Palette = style.Palette }), "table", 0);   // stripes in the page colour
        High("sharedBaselines", tables, "table", 0.9);
        Low("sharedBaselines", ContainerScenes.Sections(style), "loose", 0);
    }

    [Theory]
    [MemberData(nameof(Plain))]
    public void OverlaysWithBackdrop_is_high_for_a_centred_box_over_a_dimmed_page(MatrixStyle style)
    {
        ContainerScene modal = ContainerScenes.Modal(style);
        High("overlaysWithBackdrop", modal, "modal", 0.9);
        Assert.InRange(Feature("overlaysWithBackdrop", modal, "empty-modal").Value, 0.3, 0.7);   // over the backdrop, off-centre
        Low("overlaysWithBackdrop", modal, "dim-card");
        Low("overlaysWithBackdrop", ContainerScenes.Dialog(style), "dialog", 0.5);   // no backdrop
    }

    // ---- T111 ----------------------------------------------------------------------------------------------------------

    public static TheoryData<MatrixStyle> Radii =>
    [
        new MatrixStyle(1, true, RadiusStyle.None, Palette.BootstrapLike, false),
        new MatrixStyle(2, true, RadiusStyle.Pill, Palette.Custom, true),
        new MatrixStyle(1, false, RadiusStyle.Pill, Palette.Custom, false),
    ];

    [Theory]
    [MemberData(nameof(Plain))]
    [MemberData(nameof(Radii))]
    public void HeaderBand_finds_a_panel_header_and_halves_without_content_below(MatrixStyle style)
    {
        ContainerScene boxes = ContainerScenes.Boxes(style);
        High("headerBand", boxes, "panel", 1);
        Assert.Equal(0.5, Feature("headerBand", boxes, "headed").Value);
        Low("headerBand", boxes, "card", 0);
    }

    [Theory]
    [MemberData(nameof(Plain))]
    public void LegendOnTopEdge_finds_a_legend_on_the_outline_and_not_a_title_inside(MatrixStyle style)
    {
        ContainerScene f = ContainerScenes.Fieldsets(style);
        High("legendOnTopEdge", f, "fieldset", 1);
        High("legendOnTopEdge", f, "legend-only", 1);
        Low("legendOnTopEdge", f, "titled", 0);
    }

    [Theory]
    [MemberData(nameof(Plain))]
    public void LabelledControlPair_and_labelledFieldCount_read_form_structure(MatrixStyle style)
    {
        ContainerScene form = ContainerScenes.Form(style);
        High("labelledControlPair", form, "g1", 1);
        Low("labelledControlPair", form, "far", 0);        // the label is 56 px above its input
        Low("labelledControlPair", form, "words", 0);      // no control
        Low("labelledControlPair", form, "actions", 0);    // two buttons, no label
        High("labelledFieldCount", form, "form", 1);
        Assert.Equal(0.5, Feature("labelledFieldCount", form, "single").Value);
        Low("labelledFieldCount", form, "bare", 0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_pill_outline_detected_as_its_straight_runs_is_a_border_and_not_content(int s)
    {
        ContainerScene boxes = ContainerScenes.Boxes(new MatrixStyle(s, true, RadiusStyle.Pill, Palette.BootstrapLike, false));
        High("sharedBorder", boxes, "card", 1);
        High("titleAtTop", boxes, "card");   // the heading, not the outline's top run, leads it
    }

    // ---- T112 ----------------------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Plain))]
    public void The_item_states_read_an_active_item_a_current_item_and_an_open_item(MatrixStyle style)
    {
        ContainerScene nav = ContainerScenes.Navigation(style), lists = ContainerScenes.Lists(style);
        foreach ((string stated, string unstated) in new[] { ("navbar", "footer"), ("sidebar", "column"), ("tabs", "flat-tabs"), ("pagination", "pages-flat") })
        {
            High("activeItem", nav, stated, 1);
            Low("activeItem", nav, unstated, 0);
        }

        High("currentItem", nav, "breadcrumb", 1);
        Low("currentItem", nav, "crumb2", 0);   // every item a link
        High("openItem", lists, "accordion", 1);
        Low("openItem", lists, "accordion-closed", 0);
    }

    [Theory]
    [MemberData(nameof(Plain))]
    public void Navigation_arrangements_tell_tabs_breadcrumbs_and_toolbars_apart(MatrixStyle style)
    {
        ContainerScene nav = ContainerScenes.Navigation(style);
        High("itemsOnRule", nav, "tabs", 1);
        Low("itemsOnRule", nav, "linkrow", 0);
        High("separatedItems", nav, "breadcrumb", 1);
        Assert.Equal(0.5, Feature("separatedItems", nav, "crumb2").Value);
        Low("separatedItems", nav, "linkrow", 0);
        High("rowOfEqualBoxes", nav, "toolbar", 1);
        Assert.Equal(0.5, Feature("rowOfEqualBoxes", nav, "pair").Value);
        Low("rowOfEqualBoxes", nav, "breadcrumb", 0);   // separator marks are no buttons
    }

    [Theory]
    [MemberData(nameof(Plain))]
    public void Stacks_tell_lists_and_accordions_apart(MatrixStyle style)
    {
        ContainerScene lists = ContainerScenes.Lists(style);
        High("stackedChevronHeaders", lists, "accordion", 1);
        Low("stackedChevronHeaders", lists, "list", 0);
        High("singleColumnStack", lists, "list");
    }

    [Theory]
    [MemberData(nameof(Plain))]
    public void Overlay_marks_find_a_floating_dialog_an_alert_and_a_tooltip(MatrixStyle style)
    {
        ContainerScene dialog = ContainerScenes.Dialog(style), feedback = ContainerScenes.Feedback(style);
        High("cutsContent", dialog, "dialog", 1);
        Low("cutsContent", dialog, "card", 0);
        High("leadingIcon", feedback, "alert", 1);
        Low("leadingIcon", feedback, "bar", 0);
        High("singleRowContent", feedback, "alert", 1);
        Low("singleRowContent", feedback, "card", 0.5);
        High("darkFill", feedback, "tooltip", 1);
        Low("darkFill", feedback, "light-tip", 0);
        High("pointerTail", feedback, "tooltip", 1);
        Low("pointerTail", feedback, "dark-button", 0);
    }

    // ---- A surface split by a rule (styled-text-gallery's card, T215) -----------------------------------------------------

    private static readonly Lazy<InferenceContext> StyledText = new(() => BaselineRules.Context(
        new ImageSharpDecoder().Decode(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "styled-text-gallery", "mockup.png")), 1));

    [Fact]
    public void A_card_ring_reads_through_its_split_body_to_the_content()
    {
        // The ring holds the body and the footer (one white surface split by the footer rule) and the corner ribbon over the
        // body: its members are the content of both pieces, inset 24 px, not the pieces themselves (inset 1 px). (Its title under
        // the eyebrow needs the eyebrow's recognised capitals, so the compiled acceptance test covers it.)
        InferenceContext c = StyledText.Value;
        VomElement ring = c.Vom.Elements.Single(e => e.Bounds == new Box(96, 112, 540, 300));
        FeatureValue padding = BaselineRules.Features.Evaluate("uniformInnerPadding", ring, c, FeatureParameters.Empty);

        Assert.StartsWith("insets left 24,", padding.Detail, StringComparison.Ordinal);
        Assert.Equal("holds 10 elements", BaselineRules.Features.Evaluate("containsChildRegions", ring, c, FeatureParameters.Empty).Detail);
    }
}
