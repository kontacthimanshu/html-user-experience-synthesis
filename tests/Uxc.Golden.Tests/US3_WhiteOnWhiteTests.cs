using System.Collections.Concurrent;
using Uxc.Cli;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Golden.Tests.Harness;
using Uxc.Primitives;
using Uxc.Semantic.Model;
using Uxc.Testing;
using Uxc.Vom;

namespace Uxc.Golden.Tests;

// US3 acceptance (tasks.md T099; spec US3 scenarios 1–5 and the white-on-white edge cases): the real `uxc generate` on the
// goldens white-minimal-form (T097: borderless white fields on a white card on a white page, a placeholder field with no
// label, an ambiguous blank slot) and low-contrast-ui (T098: fields bordered at ΔE00 1.6, nested panels told apart only by a
// shadow), read back from the published output only (contracts/cli.md §9). Boxes match at IoU ≥ 0.7 (T047).
//
// Written first, per the tasks.md conventions: these tests FAIL until the latent-boundary pass, its rules and the background
// classifier land (T101–T106). They carry the trait Story=US3; run the rest with --filter "Story!=US3".
[Trait("Story", "US3")]
public sealed class US3_WhiteOnWhiteTests
{
    private static readonly UserStory Us3 = UserStory.Parse("US3");

    private static readonly string WhiteForm = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "white-minimal-form");

    private static readonly string LowContrast = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "low-contrast-ui");

    private sealed record Compilation(int Exit, string Stderr, string OutDirectory, GoldenExpectation Expectation)
    {
        public CompiledRun Run => CompiledRun.Load(OutDirectory);

        public override string ToString() => $"exit {Exit}; stderr: {Stderr.Trim()}";
    }

    private static readonly ConcurrentDictionary<string, Lazy<Task<Compilation>>> Compiled = new(StringComparer.Ordinal);

    private static readonly Lazy<string> RunRoot = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "uxc-us3-e2e");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        return root;
    });

    private static async Task<Compilation> Compile(string golden)
    {
        Compilation c = await Compiled.GetOrAdd(golden, g => new(async () =>
        {
            string output = Path.Combine(RunRoot.Value, Path.GetFileName(g) + "-" + Guid.NewGuid().ToString("N"));
            StringWriter stdout = new(), stderr = new();
            int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Path.Combine(g, "mockup.png"), "--out", output, "--json"], stdout, stderr);
            return new Compilation(exit, stderr.ToString(), output, GoldenExpectation.Load(g));
        })).Value;
        Assert.True(c.Exit is 0 or 1, c.ToString());
        return c;
    }

    // The semantic control matched to expected item `id` (IoU ≥ 0.7), required to have the expected type.
    private static SemanticControl Control(Compilation c, string id)
    {
        CompiledRun run = c.Run;
        ItemMatch m = ExpectationMatcher.MatchControls(c.Expectation, run.Output.Controls, Us3).Matches.Single(x => x.ExpectedId == id);
        Assert.True(m.Actual is not null, $"{id} ({m.ExpectedType} at {m.ExpectedBox}) was not produced as any control");
        Assert.True(m.TypeCorrect, $"{id}: expected {m.ExpectedType}, got {m.Actual!.Type} (IoU {m.IoU:0.##})");
        return run.ControlOf[m.Actual!];
    }

    private static Box Expected(Compilation c, string id) =>
        c.Expectation.Controls.FirstOrDefault(x => x.Id == id)?.Box ?? c.Expectation.Containers.Single(x => x.Id == id).Box!.Value;

    // The page: the VOM element with no parent.
    private static VomElement Root(Compilation c) => c.Run.Output.Vom.Elements.Single(e => e.ParentId is null);

    private static VomElement Vom(Compilation c, ElementId id) => c.Run.Output.Vom.Elements.Single(e => e.Id == id);

    // The VOM element that best covers `box` (IoU ≥ 0.7), or null.
    private static VomElement? ElementAt(Compilation c, Box box) =>
        c.Run.Output.Vom.Elements.Where(e => e.Bounds.IoU(box) >= 0.7).OrderByDescending(e => e.Bounds.IoU(box)).ThenBy(e => e.Id).FirstOrDefault();

    // ---- Scenario 1: a white textbox with no border -----------------------------------------------------------------

    [Theory]
    [InlineData("name")]      // holding a value
    [InlineData("email")]     // empty: nothing drawn but its label above
    [InlineData("company")]   // holding a value
    public async Task A_white_textbox_with_no_border_is_a_text_input_on_a_latent_boundary(string id)
    {
        Compilation c = await Compile(WhiteForm);
        SemanticControl input = Control(c, id);

        Assert.Equal(BoundaryKind.Latent, Vom(c, input.VomId).BoundaryKind);   // inferred from context, not from drawn edges
        // Every TextInput reading (the latent rule's and any other rule agreeing with it) carries its evidence.
        Assert.All(c.Run.Output.Candidates.ByElement[input.VomId].Where(k => k.CandidateType == "TextInput"), k => Assert.NotEmpty(k.Evidence));
    }

    [Theory]
    [InlineData("label-name", "name")]
    [InlineData("label-email", "email")]
    [InlineData("label-company", "company")]
    [InlineData("label-about", "about")]
    public async Task Labels_above_latent_fields_are_linked_to_them(string labelId, string fieldId)
    {
        Compilation c = await Compile(WhiteForm);
        SemanticControl label = Control(c, labelId), field = Control(c, fieldId);

        Assert.Equal(field.Id, label.LabelFor);
    }

    [Fact]
    public async Task A_placeholder_field_with_no_label_is_still_a_text_input()
    {
        // Edge case: the muted text, its inset and its place in the column of fields are the only evidence.
        Compilation c = await Compile(WhiteForm);
        SemanticControl search = Control(c, "search");

        Assert.Equal(BoundaryKind.Latent, Vom(c, search.VomId).BoundaryKind);
        Assert.DoesNotContain(c.Run.Output.Model.Controls, l => l.Type == ControlType.Label && l.LabelFor == search.Id);
    }

    // ---- Scenario 2: a large white region in a form is a text area, not background -----------------------------------

    [Fact]
    public async Task A_borderless_text_area_is_not_discarded_as_page_background()
    {
        Compilation c = await Compile(WhiteForm);
        SemanticControl about = Control(c, "about");

        Assert.Equal(BoundaryKind.Latent, Vom(c, about.VomId).BoundaryKind);
        Assert.NotEqual(Root(c).Id, about.VomId);   // its own element, not the page's
    }

    // ---- Scenario 3: the largest white region does not swallow nested white structures --------------------------------

    [Fact]
    public async Task Nested_white_panels_told_apart_only_by_a_shadow_stay_separate_and_nested()
    {
        Compilation c = await Compile(LowContrast);
        VomElement? settings = ElementAt(c, Expected(c, "settings")), notifications = ElementAt(c, Expected(c, "notifications"));

        Assert.True(settings is not null, "the Account settings panel was swallowed by the white page");
        Assert.True(notifications is not null, "the Notifications panel was swallowed by the white settings panel");
        Assert.NotEqual(settings!.Id, notifications!.Id);
        Assert.NotEqual(Root(c).Id, settings.Id);

        // Nested: the inner panel's ancestors include the outer one.
        Dictionary<ElementId, VomElement> byId = c.Run.Output.Vom.Elements.ToDictionary(e => e.Id);
        List<ElementId> ancestors = [];
        for (ElementId? p = notifications.ParentId; p is ElementId id; p = byId[id].ParentId)
        {
            ancestors.Add(id);
        }

        Assert.Contains(settings.Id, ancestors);
    }

    [Fact]
    public async Task The_white_page_does_not_swallow_the_white_fields_of_the_white_card()
    {
        Compilation c = await Compile(WhiteForm);
        foreach (string id in new[] { "name", "email", "company", "search", "about" })
        {
            VomElement? field = ElementAt(c, Expected(c, id));
            Assert.True(field is not null && field.Id != Root(c).Id, $"{id} has no element of its own: it went into the page background");
        }
    }

    // ---- Scenario 4: a candidate whose fill equals its parent's is still recognised -----------------------------------

    [Theory]
    [InlineData("display")]
    [InlineData("timezone")]
    [InlineData("digest")]
    [InlineData("quiet")]
    public async Task A_field_whose_fill_equals_its_parents_is_still_a_text_input(string id)
    {
        Compilation c = await Compile(LowContrast);
        SemanticControl input = Control(c, id);
        VomElement e = Vom(c, input.VomId);
        VomElement parent = Vom(c, e.ParentId!.Value);

        // The scenario's premise holds in the output: the field and what holds it are the same white.
        Assert.True(e.Fill is Color fill && parent.Fill is Color under && DeltaE.Ciede2000(fill, under) < 1,
            $"{id}: fill {e.Fill} against its parent's {parent.Fill}");
    }

    // ---- Scenario 5: insufficient evidence keeps the candidate without forcing a class --------------------------------

    [Fact]
    public async Task The_ambiguous_blank_region_is_not_forced_into_a_control()
    {
        Compilation c = await Compile(WhiteForm);
        Box blank = Expected(c, "blank");

        Assert.DoesNotContain(c.Run.Output.Controls, a => a.Type != "Unknown" && a.Box.IoU(blank) >= 0.5);

        // Whatever was inferred there is preserved generically, with the reason it stays generic.
        foreach (VomElement e in c.Run.Output.Vom.Elements.Where(e => e.Bounds.IoU(blank) >= 0.5))
        {
            UnknownRegion region = Assert.Single(c.Run.Output.Model.UnknownRegions, u => u.VomId == e.Id);
            Assert.False(string.IsNullOrWhiteSpace(region.Reason));
        }
    }

    // ---- Both goldens as a whole --------------------------------------------------------------------------------------

    [Theory]
    [InlineData("white-minimal-form")]
    [InlineData("low-contrast-ui")]
    public async Task Every_us3_item_matches_by_type_and_box_and_nothing_is_missing_from_the_render(string golden)
    {
        Compilation c = await Compile(golden == "white-minimal-form" ? WhiteForm : LowContrast);
        MatchReport m = ExpectationMatcher.MatchControls(c.Expectation, c.Run.Output.Controls, Us3);

        Assert.Empty(m.Misses.Where(x => x.ExpectedType != "Unknown").Select(x => $"{x.ExpectedId} ({x.ExpectedType})"));
        Assert.Empty(m.WrongType.Select(x => $"{x.ExpectedId}: expected {x.ExpectedType}, got {x.Actual!.Type}"));
        Assert.DoesNotContain(c.Run.HardGateBoxes(), b => c.Expectation.Controls.Any(x => x.IsAssertedAt(Us3) && x.Box.IoU(b) > 0));
    }
}
