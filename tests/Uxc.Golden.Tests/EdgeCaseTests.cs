using System.Collections.Concurrent;
using System.Reflection;
using Uxc.Cli;
using Uxc.Core.Geometry;
using Uxc.Golden.Tests.Harness;
using Uxc.Testing;
using Xunit.Sdk;

namespace Uxc.Golden.Tests;

/// <summary>
/// The golden-wide edge-case sweep (tasks.md T204): every bullet of the spec's Edge Cases section maps to at least one golden
/// assertion — either a golden test that already asserts it (named, and checked by reflection to exist and not be skipped),
/// or an assertion made here on a golden — or to an explicit Skip whose reason names a follow-up in
/// <c>docs/follow-ups.md</c>. A further test keeps the map and the spec's list identical, bullet for bullet.
/// </summary>
/// <remarks>
/// <para>Each case is <c>(bullet, mapping)</c>: <c>tests:Class.Method[;Class.Method]</c> names golden tests;
/// <c>golden:key</c> runs the assertion <c>key</c> below. A referenced test that fails today (a known recognition gap) is
/// still the edge case's assertion: its own result is the edge case's result.</para>
/// <para>The direct assertions compile their golden once (<c>--no-validate</c>) and match expected items by IoU ≥ 0.7, as the
/// story tests do.</para>
/// </remarks>
public sealed class EdgeCaseTests
{
    private static readonly string Synthetic = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic");

    private static readonly string Spec = Path.Combine(TestPaths.RepositoryRoot, "specs", "001-pxr-ux-to-html", "spec.md");

    private const string FollowUps = "docs/follow-ups.md";

    [Theory]
    [InlineData("A white textbox is placed on a white form over a white page and has no explicit border.", "tests:US3_WhiteOnWhiteTests.A_white_textbox_with_no_border_is_a_text_input_on_a_latent_boundary")]
    [InlineData("A text area has no border, no placeholder, and no visible resize indicator.", "tests:US3_WhiteOnWhiteTests.A_borderless_text_area_is_not_discarded_as_page_background")]
    [InlineData("Two adjacent rectangles are visually identical but one is a button and the other is a decorative badge.", "tests:US15_StyledTextTests.The_pill_identical_to_the_button_is_non_interactive_with_button_as_a_competing_candidate")]
    [InlineData("A rectangle contains text but represents a card rather than an input.", "golden:card-with-text-is-no-input")]
    [InlineData("An input field and a select box have identical geometry except for a subtle chevron.", "tests:US2_ControlRecognitionTests.An_input_like_body_with_a_chevron_is_a_select_with_its_value")]
    [InlineData("A radio button has a non-standard appearance using a filled outer circle rather than a conventional center dot.", "tests:US2_ControlRecognitionTests.Circles_beside_text_in_a_group_are_radio_buttons_selected_by_their_dot")]
    [InlineData("A checkbox uses a rounded rectangle rather than a square.", "tests:US2_ControlRecognitionTests.Squares_beside_text_are_checkboxes_in_their_drawn_state")]
    [InlineData("Custom controls use shapes not defined by the initial grammar.", "tests:US8_UnknownPreservationTests.An_unidentified_component_is_an_unknown_control_or_unknown_visual_region")]
    [InlineData("A page contains multiple nested regions with exactly the same background color.", "tests:US3_WhiteOnWhiteTests.A_field_whose_fill_equals_its_parents_is_still_a_text_input")]
    [InlineData("A shadow is the only visible boundary between a card and the page background.", "tests:US3_WhiteOnWhiteTests.Nested_white_panels_told_apart_only_by_a_shadow_stay_separate_and_nested")]
    [InlineData("An icon visually overlaps a text field.", "golden:icon-inside-field-is-a-search-input")]
    [InlineData("A floating label crosses the boundary of an input.", "skip", Skip = "no golden has a floating label: follow-up FU-1 in " + FollowUps)]
    [InlineData("A button contains both text and an icon.", "skip", Skip = "no golden has a button with both text and an icon: follow-up FU-2 in " + FollowUps)]
    [InlineData("A control contains a prefix or suffix icon.", "golden:suffix-icon-field-is-a-search-input")]
    [InlineData("A mock-up uses placeholder text but no visible label.", "tests:US3_WhiteOnWhiteTests.A_placeholder_field_with_no_label_is_still_a_text_input")]
    [InlineData("A control's text is partially clipped.", "skip", Skip = "no golden has a control whose text is clipped: follow-up FU-3 in " + FollowUps)]
    [InlineData("A design uses very low contrast that is technically distinguishable in PXR but difficult perceptually.", "golden:low-contrast-field-is-a-text-input")]
    [InlineData("Two controls overlap deliberately.", "golden:overlapping-controls-are-both-kept")]
    [InlineData("A modal overlays the main page and includes semitransparent backdrop regions.", "tests:US4_ContainerTests.The_modal_is_painted_above_what_it_overlaps;US4_ContainerTests.The_dimmed_page_behind_the_backdrop_is_still_recognised")]
    [InlineData("The mock-up contains a photographic image inside a card.", "tests:US9_TextMediaTests.A_photograph_an_avatar_and_an_icon_are_classified_as_such")]
    [InlineData("The same visual pattern appears once as a button and elsewhere as a non-interactive label.", "tests:US15_StyledTextTests.No_styled_text_has_interactive_semantics_and_the_page_has_exactly_the_three_real_buttons")]
    [InlineData("A desktop mock-up gives no explicit evidence about intended mobile stacking behavior.", "tests:US7_GenerationTests.Two_equal_side_by_side_fields_are_twelve_column_halves")]
    [InlineData("A grid has inconsistent spacing intentionally.", "tests:US10_PatternTokenTests.Inconsistent_values_never_become_tokens")]
    [InlineData("OCR cannot confidently identify text.", "tests:US9_TextMediaTests.Unreadable_text_is_preserved_visually_and_reported;US1_TextTests.With_ocr_none_the_report_warns_and_the_raster_fallback_ratio_includes_the_text")]
    [InlineData("The exact font used by the mock-up is not available.", "tests:US9_TextMediaTests.An_unavailable_face_is_substituted_by_the_nearest_vendored_one_and_the_substitution_is_reported")]
    [InlineData("Browser font rendering produces small glyph differences despite equivalent CSS.", "tests:US11_ValidationTests.An_antialiasing_only_difference_passes_under_the_floor")]
    [InlineData("The browser renders sub-pixel dimensions differently from source geometry.", "tests:US11_ValidationTests.A_sub_pixel_rendering_difference_is_tolerated")]
    [InlineData("The PXR converter changes between source and validation runs.", "tests:US11_ValidationTests.Environment_drift_is_refused_with_exit_4_unless_accepted_and_then_recorded")]
    [InlineData("A region disappears because it is incorrectly treated as page background.", "tests:US3_WhiteOnWhiteTests.The_white_page_does_not_swallow_the_white_fields_of_the_white_card;US8_UnknownPreservationTests.Suppressed_background_is_explicit_in_the_ledger_and_the_run_report")]
    [InlineData("An unknown region contains children that are themselves recognizable.", "tests:US8_UnknownPreservationTests.The_unknown_containers_children_stay_semantic_inside_it")]
    [InlineData("One member of a repeated pattern differs materially from its siblings.", "tests:US10_PatternTokenTests.A_member_that_differs_materially_is_an_outlier_and_inherits_nothing")]
    [InlineData("A layout can be represented either as grid or flexbox with visually identical results.", "tests:US5_LayoutTests.The_card_grid_materialises_as_rows_of_columns_derived_from_its_layout_node")]
    [InlineData("A page is visually faithful at the source viewport but behaves poorly at smaller Bootstrap breakpoints.", "tests:US11_ValidationTests.Extra_breakpoints_are_rendered_and_checked_for_regressions_without_a_fidelity_score;US7_GenerationTests.At_600_px_the_two_fields_stack_without_horizontal_overflow")]
    [InlineData("A Bootstrap component's default style conflicts with source appearance.", "tests:US7_GenerationTests.The_rendered_style_is_the_pxr_style_not_bootstraps_default")]
    [InlineData("A control is visually disabled but its semantic type is otherwise unclear.", "skip", Skip = "no golden has a visually disabled control: follow-up FU-4 in " + FollowUps)]
    [InlineData("A table visually resembles a CSS grid.", "tests:US4_ContainerTests.The_table_has_a_header_row_and_five_rows_of_five_cells")]
    [InlineData("A decorative horizontal line resembles a slider track.", "golden:rules-are-no-sliders")]
    [InlineData("A status pill in a table cell has exactly the same shape and colour as an action button elsewhere on the page.", "tests:US15_StyledTextTests.The_pill_identical_to_the_button_is_non_interactive_with_button_as_a_competing_candidate")]
    [InlineData("A tag chip contains a dismiss glyph, making only part of it interactive.", "tests:US15_StyledTextTests.The_chip_text_is_non_interactive_and_its_dismiss_glyph_is_its_only_button")]
    [InlineData("Text appears above an input but belongs to a section heading rather than labelling the field.", "tests:US15_StyledTextTests.Every_label_names_a_generated_control_and_the_section_heading_is_not_a_label")]
    [InlineData("An eyebrow line is rendered in uppercase letters, so its original casing cannot be known from the image.", "tests:US15_StyledTextTests.The_uppercase_eyebrow_is_emitted_as_displayed_and_is_not_a_heading")]
    [InlineData("A watermark or oversized background word sits behind other content at very low contrast.", "tests:US15_StyledTextTests.The_watermark_is_real_text_hidden_from_assistive_technology")]
    [InlineData("A heading uses a gradient fill, outline stroke, or text shadow that standard font properties cannot express.", "tests:US15_StyledTextTests.Each_text_effect_is_detected_and_reproduced_in_css_or_reported_as_a_raster_fallback")]
    [InlineData("Text is rotated (corner ribbon) or set vertically (sidebar caption).", "tests:US15_StyledTextTests.The_ribbon_is_a_rotated_overlay_and_its_card_keeps_its_flow_layout;US15_StyledTextTests.Each_text_effect_is_detected_and_reproduced_in_css_or_reported_as_a_raster_fallback")]
    [InlineData("A price is struck through next to a discounted price.", "tests:US15_StyledTextTests.Each_text_effect_is_detected_and_reproduced_in_css_or_reported_as_a_raster_fallback")]
    [InlineData("A circular avatar resembles a radio button but is much larger and contains image content.", "golden:avatars-are-no-radio-buttons")]
    [InlineData("A search icon inside an input could be mistaken for an independent control.", "golden:embedded-icon-is-no-control")]
    [InlineData("A large blank region could be a textarea, panel, or intentionally empty whitespace.", "tests:US4_ContainerTests.A_large_empty_rectangle_is_preserved_but_not_a_container;US3_WhiteOnWhiteTests.The_ambiguous_blank_region_is_not_forced_into_a_control")]
    [InlineData("A border radius is only one or two pixels and may be lost during approximation.", "tests:US10_PatternTokenTests.Each_card_keeps_its_own_radius_and_each_field_its_own_height")]
    [InlineData("Similarity is numerically high even though one semantically important element is missing.", "tests:US11_ValidationTests.High_similarity_with_a_missing_element_fails_the_hard_gate")]
    [InlineData("Similarity is numerically lower because of antialiasing despite structurally correct output.", "tests:US11_ValidationTests.An_antialiasing_only_difference_passes_under_the_floor")]
    public async Task Each_edge_case_is_asserted_on_a_golden(string edgeCase, string mapping)
    {
        Assert.False(string.IsNullOrWhiteSpace(edgeCase));
        if (mapping.StartsWith("tests:", StringComparison.Ordinal))
        {
            foreach (string reference in mapping["tests:".Length..].Split(';'))
            {
                AssertGoldenTest(reference);
            }

            return;
        }

        Assert.StartsWith("golden:", mapping, StringComparison.Ordinal);
        await Assertions[mapping["golden:".Length..]]();
    }

    [Fact]
    public void Every_spec_edge_case_is_mapped_exactly_once()
    {
        List<string> spec = SpecEdgeCases();
        List<string> mapped = [.. typeof(EdgeCaseTests).GetMethod(nameof(Each_edge_case_is_asserted_on_a_golden))!
            .GetCustomAttributes<InlineDataAttribute>().Select(a => (string)a.GetData(null!).Single()[0])];

        Assert.True(spec.Count >= 50, $"the spec's Edge Cases section was not found or is short ({spec.Count} bullets)");
        Assert.Empty(spec.Except(mapped, StringComparer.Ordinal));          // every bullet mapped
        Assert.Empty(mapped.Except(spec, StringComparer.Ordinal));          // nothing mapped that the spec does not list
        Assert.Equal(mapped.Count, mapped.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Every_skipped_edge_case_names_a_follow_up_that_exists()
    {
        string followUps = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, FollowUps.Replace('/', Path.DirectorySeparatorChar)));
        foreach (InlineDataAttribute a in typeof(EdgeCaseTests).GetMethod(nameof(Each_edge_case_is_asserted_on_a_golden))!.GetCustomAttributes<InlineDataAttribute>()
            .Where(a => a.Skip is not null))
        {
            string id = a.Skip!.Split("follow-up ")[1].Split(' ')[0];
            Assert.Contains($"## {id} ", followUps, StringComparison.Ordinal);
        }
    }

    // The spec's Edge Cases bullets, verbatim.
    private static List<string> SpecEdgeCases()
    {
        List<string> bullets = [];
        bool inSection = false;
        foreach (string line in File.ReadLines(Spec))
        {
            if (line.StartsWith('#'))
            {
                inSection = line.Trim() == "### Edge Cases";
                continue;
            }

            if (inSection && line.StartsWith("- ", StringComparison.Ordinal))
            {
                bullets.Add(line[2..].Trim());
            }
        }

        return bullets;
    }

    // A golden test the edge case relies on: it exists in this assembly as a fact or theory and is not skipped.
    private static void AssertGoldenTest(string reference)
    {
        string[] parts = reference.Split('.');
        Assert.True(parts.Length == 2, $"'{reference}' is not Class.Method");
        Type? type = typeof(EdgeCaseTests).Assembly.GetType("Uxc.Golden.Tests." + parts[0]);
        Assert.True(type is not null, $"no golden test class {parts[0]}");
        MethodInfo? method = type!.GetMethod(parts[1]);
        Assert.True(method is not null, $"no golden test {reference}");
        FactAttribute? fact = method!.GetCustomAttribute<FactAttribute>(inherit: true);
        Assert.True(fact is not null, $"{reference} is not a test");
        Assert.True(fact!.Skip is null, $"{reference} is skipped: {fact.Skip}");
    }

    // ---- Direct assertions ------------------------------------------------------------------------------------------------

    private static readonly Dictionary<string, Func<Task>> Assertions = new(StringComparer.Ordinal)
    {
        // A card holding a heading and a paragraph (layout-mix card-1) is no input; nor is the large-text form's help panel a
        // text area.
        ["card-with-text-is-no-input"] = async () =>
        {
            NotProducedAs(await Compile("layout-mix"), "card-1", "TextInput", "TextArea");
            NotProducedAs(await Compile("large-text-form"), "help", "TextInput", "TextArea");
        },

        // The header search field, a magnifier drawn inside it before the placeholder, is a search input.
        ["icon-inside-field-is-a-search-input"] = async () => ProducedAs(await Compile("search-ui"), "search"),

        // The filter field, the magnifier at its right end, is a search input.
        ["suffix-icon-field-is-a-search-input"] = async () => ProducedAs(await Compile("search-ui"), "filter"),

        // A field drawn at very low contrast (low-contrast-ui) is still a text input.
        ["low-contrast-field-is-a-text-input"] = async () => ProducedAs(await Compile("low-contrast-ui"), "display"),

        // The notification count overlapping the bell (overlay-heavy): both are kept, neither swallowed by the other.
        ["overlapping-controls-are-both-kept"] = async () =>
        {
            Compilation c = await Compile("overlay-heavy");
            Kept(c, "bell");
            Kept(c, "bell-count");
        },

        // The 1 px rules between the settings rows and between the table rows are no slider tracks.
        ["rules-are-no-sliders"] = async () =>
        {
            foreach (string golden in new[] { "settings-panel", "data-table" })
            {
                Compilation c = await Compile(golden);
                Assert.True(!c.Run.Output.Controls.Any(i => i.Type == "Slider"), $"{golden}: a rule became a Slider");
            }
        },

        // A circular avatar (mixed-media-card, navigation-screen) is no radio button.
        ["avatars-are-no-radio-buttons"] = async () =>
        {
            NotProducedAs(await Compile("mixed-media-card"), "avatar", "RadioButton");
            NotProducedAs(await Compile("navigation-screen"), "avatar", "RadioButton");
        },

        // The magnifiers inside the search fields are no controls of their own: nothing interactive lies inside either field.
        ["embedded-icon-is-no-control"] = async () =>
        {
            Compilation c = await Compile("search-ui");
            foreach (string field in new[] { "search", "filter" })
            {
                Box box = ExpectedBox(c, field);
                ActualItem[] inside = [.. c.Run.Output.Controls.Where(i => i.Type is "Button" or "Link" or "Checkbox" or "RadioButton" or "Toggle"
                    && box.Contains(i.Box) && i.Box != box)];
                Assert.True(inside.Length == 0, $"{field}: interactive controls inside the field: {string.Join(", ", inside.Select(i => $"{i.Type} {i.Box}"))}");
            }
        },
    };

    private sealed record Compilation(string OutDirectory, GoldenExpectation Expectation)
    {
        private readonly Lazy<CompiledRun> _run = new(() => CompiledRun.Load(OutDirectory));

        public CompiledRun Run => _run.Value;
    }

    private static readonly ConcurrentDictionary<string, Lazy<Task<Compilation>>> Compiled = new(StringComparer.Ordinal);

    private static async Task<Compilation> Compile(string golden) => await Compiled.GetOrAdd(golden, g => new(async () =>
    {
        string output = Path.Combine(Path.GetTempPath(), "uxc-edge-cases", g + "-" + Guid.NewGuid().ToString("N"));
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Path.Combine(Synthetic, g, "mockup.png"), "--out", output, "--no-validate"], stdout, stderr);
        Assert.True(exit is 0 or 1, $"{g}: compile exit {exit}: {stderr}");
        return new Compilation(output, GoldenExpectation.Load(Path.Combine(Synthetic, g)));
    })).Value;

    private static Box ExpectedBox(Compilation c, string id) =>
        c.Expectation.Controls.FirstOrDefault(x => x.Id == id)?.Box
        ?? c.Expectation.Containers.FirstOrDefault(x => x.Id == id)?.Box
        ?? throw new XunitException($"no expected item {id} with a box");

    private static string ExpectedType(Compilation c, string id) =>
        c.Expectation.Controls.FirstOrDefault(x => x.Id == id)?.Type ?? c.Expectation.Containers.Single(x => x.Id == id).Type;

    // The produced controls and containers best overlapping expected item `id` (IoU ≥ 0.7).
    private static IEnumerable<ActualItem> At(Compilation c, string id)
    {
        Box box = ExpectedBox(c, id);
        return c.Run.Output.Controls.Concat(c.Run.Output.Containers).Where(i => i.Box.IoU(box) >= ExpectationMatcher.MinIoU);
    }

    private static void ProducedAs(Compilation c, string id)
    {
        string type = ExpectedType(c, id);
        ActualItem[] at = [.. At(c, id)];
        Assert.True(at.Any(i => i.Type == type), $"{id}: expected {type} at {ExpectedBox(c, id)}, produced {(at.Length == 0 ? "nothing" : string.Join(", ", at.Select(i => i.Type)))}");
    }

    private static void NotProducedAs(Compilation c, string id, params string[] types)
    {
        ActualItem[] wrong = [.. At(c, id).Where(i => types.Contains(i.Type))];
        Assert.True(wrong.Length == 0, $"{id}: produced as {string.Join(", ", wrong.Select(i => i.Type))}");
    }

    private static void Kept(Compilation c, string id)
    {
        Box box = ExpectedBox(c, id);
        Assert.True(c.Run.Output.Controls.Concat(c.Run.Output.Containers).Any(i => i.Box.IoU(box) >= 0.5),
            $"{id}: nothing produced at {box}");
    }
}
