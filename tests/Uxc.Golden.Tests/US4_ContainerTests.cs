using System.Collections.Concurrent;
using Uxc.Cli;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Golden.Tests.Harness;
using Uxc.Semantic.Model;
using Uxc.Testing;
using Uxc.Vom;

namespace Uxc.Golden.Tests;

// US4 acceptance tests (tasks.md T108; spec User Story 4 "Infer Containers and Hierarchical Structure", scenarios 1–5) on the
// T107 goldens (form-card, data-table, navigation-screen, modal-dialog) and the curated projectmock, read back from the
// published output only (contracts/cli.md §9). Boxes match at IoU ≥ 0.7 (T047).
//
// Written first, per the tasks.md conventions: these tests FAIL until container features, rules, inference, form structure
// and mapping land (T110–T116). They carry the trait Story=US4; run the rest with
// --filter "Story!=US1&Story!=US2&Story!=US3&Story!=US4".
[Trait("Story", "US4")]
public sealed class US4_ContainerTests
{
    private static readonly UserStory Us4 = UserStory.Parse("US4");

    private static readonly string Synthetic = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic");

    private static readonly string Projectmock = TestPaths.Curated("projectmock");

    private sealed record Compilation(int Exit, string Stderr, string OutDirectory, GoldenExpectation Expectation)
    {
        private readonly Lazy<CompiledRun> _run = new(() => CompiledRun.Load(OutDirectory));

        public CompiledRun Run => _run.Value;

        public override string ToString() => $"exit {Exit}; stderr: {Stderr.Trim()}";
    }

    private static readonly ConcurrentDictionary<string, Lazy<Task<Compilation>>> Compiled = new(StringComparer.Ordinal);

    private static readonly Lazy<string> RunRoot = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "uxc-us4-e2e");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        return root;
    });

    public static TheoryData<string> Goldens => ["form-card", "data-table", "navigation-screen", "modal-dialog", "projectmock"];

    private static string DirOf(string golden) => golden == "projectmock" ? Projectmock : Path.Combine(Synthetic, golden);

    private static async Task<Compilation> Compile(string golden)
    {
        Compilation c = await Compiled.GetOrAdd(golden, g => new(async () =>
        {
            string dir = DirOf(g);
            string output = Path.Combine(RunRoot.Value, g + "-" + Guid.NewGuid().ToString("N"));
            StringWriter stdout = new(), stderr = new();
            int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Path.Combine(dir, "mockup.png"), "--out", output, "--json"], stdout, stderr);
            return new Compilation(exit, stderr.ToString(), output, GoldenExpectation.Load(dir));
        })).Value;
        Assert.True(c.Exit is 0 or 1, c.ToString());
        return c;
    }

    // ---- lookups over the published output ------------------------------------------------------------------------------

    private static SemanticUiModel Model(Compilation c) => c.Run.Output.Model;

    private static IEnumerable<SemanticContainer> AllContainers(Compilation c) => [Model(c).Page, .. Model(c).Containers.Where(x => x.Id != Model(c).Page.Id)];

    private static Box? BoxOf(Compilation c, SemanticContainer s) =>
        s.SourceGeometry ?? (s.VomId is ElementId v ? c.Run.Output.Vom.Elements.FirstOrDefault(e => e.Id == v)?.Bounds : null);

    // The semantic container best covering expected container `id` (IoU ≥ 0.7), required to have the expected type.
    private static SemanticContainer Container(Compilation c, string id)
    {
        ExpectedContainer expected = c.Expectation.Containers.Single(x => x.Id == id);
        Box box = c.Expectation.BoxOf(id)!.Value;
        SemanticContainer? best = AllContainers(c).Where(s => BoxOf(c, s) is Box b && b.IoU(box) >= 0.7).OrderByDescending(s => BoxOf(c, s)!.Value.IoU(box)).ThenBy(s => s.Id).FirstOrDefault();
        Assert.True(best is not null, $"{id} ({expected.Type} at {box}) was not produced as any container; containers: {Describe(c)}");
        Assert.True(best!.Type.ToString() == expected.Type, $"{id}: expected {expected.Type}, got {best.Type} at {BoxOf(c, best)}");
        return best;
    }

    // The semantic control matched to expected item `id` (IoU ≥ 0.7, any type).
    private static SemanticControl Control(Compilation c, string id)
    {
        ItemMatch m = ExpectationMatcher.MatchControls(c.Expectation, c.Run.Output.Controls, UserStory.All).Matches.Single(x => x.ExpectedId == id);
        Assert.True(m.Actual is not null, $"{id} ({m.ExpectedType} at {m.ExpectedBox}) was not produced as any control");
        return c.Run.ControlOf[m.Actual!];
    }

    // Every semantic element below `container`, through container children.
    private static HashSet<ElementId> Descendants(Compilation c, SemanticContainer container)
    {
        Dictionary<ElementId, SemanticContainer> byId = AllContainers(c).ToDictionary(x => x.Id);
        HashSet<ElementId> seen = [];
        Stack<ElementId> todo = new(container.ChildIds);
        while (todo.TryPop(out ElementId id))
        {
            if (seen.Add(id) && byId.TryGetValue(id, out SemanticContainer? inner))
            {
                foreach (ElementId child in inner.ChildIds)
                {
                    todo.Push(child);
                }
            }
        }

        return seen;
    }

    private static VomElement Vom(Compilation c, ElementId id) => c.Run.Output.Vom.Elements.Single(e => e.Id == id);

    private static VomElement? ElementAt(Compilation c, Box box) =>
        c.Run.Output.Vom.Elements.Where(e => e.Bounds.IoU(box) >= 0.7).OrderByDescending(e => e.Bounds.IoU(box)).ThenBy(e => e.Id).FirstOrDefault();

    private static string Describe(Compilation c) => string.Join("; ", AllContainers(c).Select(s => $"{s.Type} {BoxOf(c, s)}"));

    // ---- Scenario 1: a bounded region with a title and repeated controls is a card or form ------------------------------

    [Fact]
    public async Task A_bordered_region_with_a_title_and_repeated_controls_is_a_card_holding_a_form()
    {
        Compilation c = await Compile("form-card");
        SemanticContainer card = Container(c, "card");
        SemanticContainer form = Container(c, "form");

        Assert.Contains(form.Id, card.ChildIds);
        ElementId title = Control(c, "title").Id;
        Assert.True(card.ChildIds.Contains(title) || card.Title == title, "the title belongs to the card");
        Assert.Contains(Control(c, "save").Id, Descendants(c, form));
    }

    // ---- Scenario 2: repeated label-to-control relationships are form groups --------------------------------------------

    [Theory]
    [InlineData("name")]
    [InlineData("email")]
    [InlineData("phone")]
    public async Task Each_label_and_its_input_are_one_form_group(string id)
    {
        Compilation c = await Compile("form-card");
        SemanticContainer group = Container(c, "group-" + id);

        Assert.Equal(new[] { Control(c, "label-" + id).Id, Control(c, id).Id }.Order(), group.ChildIds.Order());
        Assert.Contains(group.Id, Container(c, "form").ChildIds);
    }

    [Fact]
    public async Task The_buttons_row_is_a_group_of_its_own_inside_the_form()
    {
        Compilation c = await Compile("form-card");
        SemanticContainer actions = Container(c, "actions");

        Assert.Equal(new[] { Control(c, "cancel").Id, Control(c, "save").Id }.Order(), actions.ChildIds.Order());
        Assert.Contains(actions.Id, Container(c, "form").ChildIds);
    }

    [Fact]
    public async Task The_projectmock_has_one_form_and_six_form_groups()
    {
        Compilation c = await Compile("projectmock");
        MatchReport m = ExpectationMatcher.MatchContainers(c.Expectation, c.Run.Output.Containers, Us4);

        Assert.Empty(m.Misses.Select(x => $"{x.ExpectedId} ({x.ExpectedType})"));
        Assert.Empty(m.WrongType.Select(x => $"{x.ExpectedId}: expected {x.ExpectedType}, got {x.Actual!.Type}"));
        Assert.Single(Model(c).Containers, x => x.Type == ContainerType.Form);
        Assert.Equal(6, Model(c).Containers.Count(x => x.Type == ContainerType.FormGroup));
    }

    [Fact]
    public async Task The_environments_group_includes_its_help_text_related_to_the_field()
    {
        Compilation c = await Compile("projectmock");
        SemanticContainer group = Container(c, "group-environments");
        SemanticControl field = Control(c, "environments"), help = Control(c, "help-environments");

        Assert.Contains(help.Id, group.ChildIds);
        Assert.Contains(field.Id, group.ChildIds);
        Assert.Equal(help.Id, field.Relations.HelpText);   // helpFor (FR-105)
    }

    // ---- Scenario 3: a large rectangle without meaningful contents is no container --------------------------------------

    [Fact]
    public async Task A_large_empty_rectangle_is_preserved_but_not_a_container()
    {
        Compilation c = await Compile("navigation-screen");
        Box empty = c.Expectation.Controls.Single(x => x.Id == "empty").Box;

        Assert.True(ElementAt(c, empty) is not null, "the empty rectangle must still be preserved in the VOM");
        Assert.DoesNotContain(AllContainers(c), s => BoxOf(c, s) is Box b && b.IoU(empty) >= 0.7 && s.Type != ContainerType.Unknown);
    }

    // ---- Scenario 4: nested containers keep their parent-child links in the VOM and the semantic model ------------------

    [Fact]
    public async Task The_form_card_nesting_is_page_card_form_group_input_in_both_models()
    {
        Compilation c = await Compile("form-card");
        SemanticContainer page = Model(c).Page, card = Container(c, "card"), form = Container(c, "form"), group = Container(c, "group-email");
        SemanticControl input = Control(c, "email");

        Assert.Contains(card.Id, page.ChildIds);
        Assert.Contains(form.Id, card.ChildIds);
        Assert.Contains(group.Id, form.ChildIds);
        Assert.Contains(input.Id, group.ChildIds);

        // The VOM agrees: the input's ancestors include the card's element.
        List<ElementId> ancestors = [];
        for (ElementId? p = Vom(c, input.VomId).ParentId; p is ElementId id; p = Vom(c, id).ParentId)
        {
            ancestors.Add(id);
        }

        Assert.Contains(card.VomId!.Value, ancestors);
    }

    [Theory]
    [InlineData("navigation-screen", "navbar")]
    [InlineData("navigation-screen", "sidebar")]
    [InlineData("navigation-screen", "tabs")]
    [InlineData("data-table", "table")]
    [InlineData("modal-dialog", "modal")]
    public async Task Containers_hold_exactly_their_expected_children(string golden, string id)
    {
        Compilation c = await Compile(golden);
        SemanticContainer container = Container(c, id);
        HashSet<ElementId> below = Descendants(c, container);

        foreach (string child in c.Expectation.Containers.Single(x => x.Id == id).Children)
        {
            ElementId expected = c.Expectation.Containers.Any(x => x.Id == child) ? Container(c, child).Id : Control(c, child).Id;
            Assert.True(below.Contains(expected), $"{id} does not hold {child}");
        }
    }

    [Fact]
    public async Task The_table_has_a_header_row_and_five_rows_of_five_cells()
    {
        Compilation c = await Compile("data-table");
        SemanticContainer table = Container(c, "table");
        SemanticContainer[] rows = [Container(c, "header-row"), .. Enumerable.Range(1, 5).Select(r => Container(c, $"row-{r}"))];

        Assert.All(rows, r => Assert.Contains(r.Id, table.ChildIds));
        Assert.All(rows, r => Assert.Equal(5, r.ChildIds.Count));
    }

    // ---- Scenario 5: overlapping regions keep their z-order -------------------------------------------------------------

    [Fact]
    public async Task The_modal_is_painted_above_what_it_overlaps()
    {
        Compilation c = await Compile("modal-dialog");
        SemanticContainer modal = Container(c, "modal");
        VomElement modalElement = Vom(c, modal.VomId!.Value);
        Box row = c.Expectation.BoxOf("message-3")!.Value;

        // The page content it overlaps (the third message row and its text) is still there, beneath it.
        VomElement[] beneath = [.. c.Run.Output.Vom.Elements.Where(e => e.Id != modalElement.Id && e.Bounds.IoU(modalElement.Bounds) > 0
            && row.Contains(e.Bounds) && !modalElement.Bounds.Contains(e.Bounds))];
        Assert.NotEmpty(beneath);
        Assert.All(beneath, e => Assert.True(modalElement.ZOrder > e.ZOrder, $"{e.Id} {e.Bounds} z {e.ZOrder} is not below the modal (z {modalElement.ZOrder})"));
        Assert.Equal(ContainerType.Modal, modal.Type);
    }

    [Fact]
    public async Task The_dimmed_page_behind_the_backdrop_is_still_recognised()
    {
        Compilation c = await Compile("modal-dialog");

        Assert.Equal(ContainerType.List, Container(c, "inbox").Type);
        Assert.Equal("Button", Control(c, "compose").Type.ToString());
        Assert.DoesNotContain(Descendants(c, Container(c, "modal")), id => id == Control(c, "compose").Id);   // the page is not inside the modal
    }

    // ---- generation (T116) ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_active_tab_is_generated_selected_and_the_others_not()
    {
        Compilation c = await Compile("navigation-screen");
        SemanticContainer tabs = Container(c, "tabs");
        SemanticControl general = Control(c, "tab-general");
        string html = await File.ReadAllTextAsync(Path.Combine(c.OutDirectory, "index.html"));

        Assert.True(tabs.State.ActiveItem is ElementId a && (a == general.Id || Descendants(c, tabs).Contains(a)), $"active item {tabs.State.ActiveItem}, General is {general.Id}");
        Assert.Contains("role=\"tablist\"", html, StringComparison.Ordinal);
        Assert.Single(html.Split("aria-selected=\"true\"").Skip(1));
        Assert.Matches("class=\"nav-link active [^\"]+\" role=\"tab\" aria-selected=\"true\" type=\"button\">General<", html);
    }

    [Fact]
    public async Task The_modal_is_generated_as_a_static_open_dialog_above_the_page()
    {
        Compilation c = await Compile("modal-dialog");
        SemanticContainer modal = Container(c, "modal");
        string html = await File.ReadAllTextAsync(Path.Combine(c.OutDirectory, "index.html"));
        string css = await File.ReadAllTextAsync(Path.Combine(c.OutDirectory, "styles", "uxc.css"));
        string cls = $"uxc-modal-{modal.Id.Ordinal}";

        Assert.Contains($"<div class=\"{cls}\" role=\"dialog\" aria-modal=\"true\">", html, StringComparison.Ordinal);
        Assert.Matches($@"\.{cls}\s*\{{[^}}]*z-index:", css);   // painted above the rows it overlaps
    }

    // ---- every US4 item ---------------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task Every_us4_container_and_control_matches_by_type_and_box(string golden)
    {
        Compilation c = await Compile(golden);
        MatchReport containers = ExpectationMatcher.MatchContainers(c.Expectation, c.Run.Output.Containers, Us4);
        MatchReport controls = ExpectationMatcher.MatchControls(c.Expectation, c.Run.Output.Controls, Us4);

        Assert.Empty(containers.Misses.Select(x => $"container {x.ExpectedId} ({x.ExpectedType})")
            .Concat(containers.WrongType.Select(x => $"container {x.ExpectedId}: expected {x.ExpectedType}, got {x.Actual!.Type}"))
            .Concat(controls.Misses.Where(x => x.ExpectedType != "Unknown").Select(x => $"{x.ExpectedId} ({x.ExpectedType})"))
            .Concat(controls.WrongType.Select(x => $"{x.ExpectedId}: expected {x.ExpectedType}, got {x.Actual!.Type}")));
    }
}
