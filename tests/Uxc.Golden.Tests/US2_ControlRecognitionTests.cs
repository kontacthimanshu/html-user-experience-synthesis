using System.Collections.Concurrent;
using Uxc.Cli;
using Uxc.Core.Geometry;
using Uxc.Core.Inference;
using Uxc.Golden.Tests.Harness;
using Uxc.Grammar.Scoring;
using Uxc.Semantic.Model;
using Uxc.Testing;

namespace Uxc.Golden.Tests;

// US2 acceptance (tasks.md T082; spec US2 scenarios 1–7): the real `uxc generate` on the controls-gallery golden (T080) and
// on the curated projectmock, read back from the published output only (contracts/cli.md §9). Each scenario is asserted on
// the expected.json item that embodies it; boxes match at IoU ≥ 0.7 (T047).
//
// Written first, per the tasks.md conventions: these tests FAIL until the US2 rules, state evaluation and generation land
// (T083–T096). They carry the trait Story=US2; run the rest with --filter "Story!=US2".
[Trait("Story", "US2")]
public sealed class US2_ControlRecognitionTests
{
    private static readonly UserStory Us2 = UserStory.Parse("US2");

    private static readonly string Gallery = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "controls-gallery");

    private static readonly string Projectmock = TestPaths.Curated("projectmock");

    private sealed record Compilation(int Exit, string Stderr, string OutDirectory, GoldenExpectation Expectation)
    {
        public CompiledRun Run => CompiledRun.Load(OutDirectory);

        public override string ToString() => $"exit {Exit}; stderr: {Stderr.Trim()}";
    }

    private static readonly ConcurrentDictionary<string, Lazy<Task<Compilation>>> Compiled = new(StringComparer.Ordinal);

    private static readonly Lazy<string> RunRoot = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "uxc-us2-e2e");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        return root;
    });

    private static Task<Compilation> Compile(string golden, string input) => Compiled.GetOrAdd(golden, g => new(async () =>
    {
        string output = Path.Combine(RunRoot.Value, Path.GetFileName(g) + "-" + Guid.NewGuid().ToString("N"));
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Path.Combine(g, input), "--out", output, "--json"], stdout, stderr);
        return new Compilation(exit, stderr.ToString(), output, GoldenExpectation.Load(g));
    })).Value;

    private static async Task<Compilation> CompileGallery()
    {
        Compilation c = await Compile(Gallery, "mockup.png");
        Assert.True(c.Exit is 0 or 1, c.ToString());
        return c;
    }

    private static async Task<Compilation> CompileProjectmock()
    {
        Compilation c = await Compile(Projectmock, "source.pxr");
        Assert.True(c.Exit is 0 or 1, c.ToString());
        return c;
    }

    // The semantic control matched to expected item `id` (IoU ≥ 0.7), required to have the expected type.
    private static SemanticControl Control(Compilation c, string id)
    {
        CompiledRun run = c.Run;
        ItemMatch m = ExpectationMatcher.MatchControls(c.Expectation, run.Output.Controls, Us2).Matches.Single(x => x.ExpectedId == id);
        Assert.True(m.Actual is not null, $"{id} ({m.ExpectedType} at {m.ExpectedBox}) was not produced as any control");
        Assert.True(m.TypeCorrect, $"{id}: expected {m.ExpectedType}, got {m.Actual!.Type} (IoU {m.IoU:0.##})");
        return run.ControlOf[m.Actual!];
    }

    private static Box Expected(Compilation c, string id) => c.Expectation.Controls.Single(x => x.Id == id).Box;

    private static bool Has(SemanticControl c, ControlStateFlags flag) => (c.State.Flags & flag) == flag;

    // ---- Scenario 1: input with context → TextInput with an evidence-based score ----------------------------------

    [Fact]
    public async Task A_labelled_input_in_a_form_is_a_text_input_with_an_evidence_based_score()
    {
        Compilation c = await CompileGallery();
        SemanticControl name = Control(c, "name");

        Assert.True(name.Confidence.State >= ConfidenceState.Probable, $"name: {name.Confidence}");
        IReadOnlyList<SemanticCandidate> candidates = c.Run.Output.Candidates.ByElement[name.VomId];
        SemanticCandidate winner = Assert.Single(candidates, k => k.CandidateType == "TextInput" && k.Confidence.Score == name.Confidence.Score);
        Assert.NotEmpty(winner.Evidence);
        Assert.Contains(winner.Evidence, e => e.Contribution > 0);
    }

    // ---- Scenario 2: bare rectangle → not TextInput ---------------------------------------------------------------

    [Fact]
    public async Task A_bare_rectangle_is_not_classified_as_a_text_input()
    {
        Compilation c = await CompileGallery();
        Box decor = Expected(c, "decor");

        Assert.DoesNotContain(c.Run.Output.Controls, a => a.Type == "TextInput" && a.Box.IoU(decor) >= 0.5);
    }

    // ---- Scenario 3: circle with a dot → selected RadioButton ------------------------------------------------------

    [Theory]
    [InlineData("radio-monthly", true)]
    [InlineData("radio-yearly", false)]
    [InlineData("radio-light", true)]
    [InlineData("radio-dark", false)]
    public async Task Circles_beside_text_in_a_group_are_radio_buttons_selected_by_their_dot(string id, bool selected)
    {
        SemanticControl radio = Control(await CompileGallery(), id);
        Assert.Equal(selected, Has(radio, ControlStateFlags.Selected));
    }

    // ---- Scenario 4: square with a check → checked Checkbox --------------------------------------------------------

    [Theory]
    [InlineData("check-email", ControlStateFlags.Checked)]
    [InlineData("check-all", ControlStateFlags.Indeterminate)]
    public async Task Squares_beside_text_are_checkboxes_in_their_drawn_state(string id, ControlStateFlags state)
    {
        SemanticControl box = Control(await CompileGallery(), id);
        Assert.True(Has(box, state), $"{id}: {box.State.Flags}");
    }

    [Fact]
    public async Task An_empty_square_is_an_unchecked_checkbox()
    {
        SemanticControl box = Control(await CompileGallery(), "check-sms");
        Assert.False(Has(box, ControlStateFlags.Checked) || Has(box, ControlStateFlags.Indeterminate), $"check-sms: {box.State.Flags}");
    }

    // ---- Scenario 5: chevron → Select ------------------------------------------------------------------------------

    [Fact]
    public async Task An_input_like_body_with_a_chevron_is_a_select_with_its_value()
    {
        SemanticControl select = Control(await CompileGallery(), "country");
        Assert.Equal("Germany", select.State.SelectedValue);
    }

    // ---- Scenario 6: capsule → Toggle with state -------------------------------------------------------------------

    [Theory]
    [InlineData("toggle-wifi", ControlStateFlags.On)]
    [InlineData("toggle-bluetooth", ControlStateFlags.Off)]
    public async Task A_capsule_with_a_knob_is_a_toggle_with_its_state(string id, ControlStateFlags state)
    {
        SemanticControl toggle = Control(await CompileGallery(), id);
        Assert.True(Has(toggle, state), $"{id}: {toggle.State.Flags}");
    }

    // ---- Scenario 7: insufficient confidence → generic -------------------------------------------------------------

    [Fact]
    public async Task A_region_without_enough_evidence_stays_a_generic_visual_region()
    {
        Compilation c = await CompileGallery();
        CompiledRun run = c.Run;
        Box decor = Expected(c, "decor");

        // Represented generically: an Unknown control or an unknown region at its box, never a specialised control.
        bool unknownControl = run.Output.Controls.Any(a => a.Type == "Unknown" && a.Box.IoU(decor) >= 0.7);
        bool unknownRegion = run.Output.Model.UnknownRegions.Any(u => u.Bounds.IoU(decor) >= 0.7);
        Assert.True(unknownControl || unknownRegion, "the decorative rectangle is neither an Unknown control nor an unknown region");
        Assert.DoesNotContain(run.Output.Controls, a => a.Type != "Unknown" && a.Box.IoU(decor) >= 0.7);

        // And still rendered: a pxr-visual-region in the page, with no missing-region failure at its box.
        Assert.Contains("pxr-visual-region", run.Html, StringComparison.Ordinal);
        Assert.DoesNotContain(run.HardGateBoxes(), b => b.IoU(decor) > 0);
    }

    // ---- The whole gallery ----------------------------------------------------------------------------------------

    [Fact]
    public async Task Every_us2_item_of_the_gallery_matches_by_type_and_box()
    {
        Compilation c = await CompileGallery();
        MatchReport m = ExpectationMatcher.MatchControls(c.Expectation, c.Run.Output.Controls, Us2);

        Assert.Empty(m.Misses.Select(x => $"{x.ExpectedId} ({x.ExpectedType})"));
        Assert.Empty(m.WrongType.Select(x => $"{x.ExpectedId}: expected {x.ExpectedType}, got {x.Actual!.Type}"));
    }

    [Theory]
    [InlineData("primary", ControlVariant.Primary)]
    [InlineData("secondary", ControlVariant.Secondary)]
    [InlineData("danger", ControlVariant.Danger)]
    [InlineData("outlined", ControlVariant.Outlined)]
    [InlineData("icon-only", ControlVariant.IconOnly)]
    [InlineData("link-button", ControlVariant.LinkStyle)]
    public async Task Button_variants_are_recorded(string id, ControlVariant variant)
    {
        Assert.Equal(variant, Control(await CompileGallery(), id).Variant);
    }

    [Theory]
    [InlineData("size", new[] { "Medium" })]
    [InlineData("colours", new[] { "Green", "Blue" })]
    public async Task List_boxes_record_exactly_their_highlighted_rows(string id, string[] selected)
    {
        Assert.Equal(selected, Control(await CompileGallery(), id).State.SelectedOptions);
    }

    // ---- projectmock's US2 items -----------------------------------------------------------------------------------

    [Fact]
    public async Task Projectmock_business_purpose_is_a_text_area()
    {
        Control(await CompileProjectmock(), "purpose");
    }

    [Fact]
    public async Task Projectmock_default_regions_is_a_select_with_its_value()
    {
        Assert.Equal("Central India (centralindia)", Control(await CompileProjectmock(), "regions").State.SelectedValue);
    }

    [Fact]
    public async Task Projectmock_environments_is_a_multi_select_list_box_with_development_and_test_selected()
    {
        SemanticControl list = Control(await CompileProjectmock(), "environments");
        Assert.Equal(["Development", "Test"], list.State.SelectedOptions);   // FR-218, FR-102: exactly the highlighted rows
    }
}
