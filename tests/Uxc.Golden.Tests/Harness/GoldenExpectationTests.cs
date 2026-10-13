using Uxc.Core.Geometry;
using Uxc.Testing;

namespace Uxc.Golden.Tests.Harness;

// The golden expectation format, loader and matchers (tasks.md T047), exercised on the curated projectmock
// (review.status "draft": provisional) and on small hand-written expectations.
public sealed class GoldenExpectationTests : IDisposable
{
    private static readonly string Projectmock = TestPaths.Curated("projectmock");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "uxc-golden-" + Guid.NewGuid().ToString("N"));

    public GoldenExpectationTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static GoldenExpectation Load() => GoldenExpectation.Load(Projectmock);

    // The expectation's own controls as a "perfect" pipeline output.
    private static List<ActualItem> Perfect(GoldenExpectation e) => [.. e.Controls.Select(c => new ActualItem(c.Type, c.Box, c.Text))];

    private const string Minimal = """
        {
          "controls": [
            { "id": "label", "type": "Label", "text": "Email", "box": { "x": 10, "y": 10, "width": 40, "height": 12 }, "labelFor": "email" },
            { "id": "email", "type": "TextInput", "box": { "x": 10, "y": 30, "width": 200, "height": 38 }, "state": "focused" },
            { "id": "ok", "type": "Button", "text": "OK", "box": { "x": 10, "y": 90, "width": 80, "height": 38 }, "assertFrom": "US2" }
          ],
          "containers": [ { "id": "group", "type": "FormGroup", "children": ["label", "email"] } ],
          "layouts": [ { "container": "group", "kind": "VerticalLayout" } ],
          "metrics": { "minSimilarity": 0.99, "maxComponentErrors": { "missingRegion": 0 } }
        }
        """;

    // ---- Loading -------------------------------------------------------------------------------------------------

    [Fact]
    public void The_curated_projectmock_expectation_loads_with_all_its_documented_fields()
    {
        GoldenExpectation e = Load();

        Assert.True(e.IsProvisional);
        Assert.Equal(15, e.Controls.Count);
        Assert.Equal(8, e.Containers.Count);
        Assert.Equal(3, e.Layouts.Count);
        Assert.Equal((0.99, 0.999), (e.Metrics.MinSimilarity, e.Metrics.SnapshotSimilarity));
        Assert.Equal(0, e.Metrics.MaxComponentErrors["missingRegion"]);
        ExpectedControl regions = e.Controls.Single(c => c.Id == "regions");
        Assert.Equal(new Box(1074, 535, 14, 9), System.Text.Json.JsonSerializer.Deserialize<Box>(regions.Extra["chevronBox"].GetRawText()));
        Assert.Equal("Central India (centralindia)", regions.State!.Value.GetProperty("selectedValue").GetString());
        Assert.Equal("email", GoldenExpectation.Parse(Minimal).Controls[0].Extra["labelFor"].GetString());
    }

    [Fact]
    public void Container_and_layout_boxes_are_the_union_of_their_children()
    {
        GoldenExpectation e = Load();

        Assert.Equal(new Box(10, 60, 1085, 93), e.BoxOf("group-name"));   // label-name ∪ name
        Assert.Equal(e.BoxOf("group-environments")!.Value.Union(e.BoxOf("group-regions")!.Value), e.BoxOf("row-env-regions"));
        Assert.Equal(new Box(0, 0, 1099, 913), e.BoxOf("page"));          // an explicit box wins
        Assert.Equal(e.BoxOf("form"), e.BoxOf(e.Layouts.Single(l => l.Container == "form")));
        Assert.Null(e.BoxOf("nope"));
    }

    [Theory]
    [InlineData("""{ "controls": [{ "type": "Button" }], "metrics": { "minSimilarity": 0.99 } }""", "box")]
    [InlineData("""{ "controls": [{ "box": { "x": 0, "y": 0, "width": 5, "height": 5 } }], "metrics": { "minSimilarity": 0.99 } }""", "type")]
    [InlineData("""{ "controls": [] }""", "metrics")]
    [InlineData("""{ "controls": [{ "type": "B", "box": { "x": 0, "y": 0, "width": 0, "height": 5 } }], "metrics": { "minSimilarity": 0.99 } }""", "width")]
    [InlineData("""{ "controls": [{ "type": "B", "box": { "x": 0, "y": 0, "width": 5, "height": 5 }, "assertFrom": "US16" }], "metrics": { "minSimilarity": 0.99 } }""", "US16")]
    [InlineData("""{ "containers": [{ "id": "g", "type": "Form", "children": ["missing"] }], "metrics": { "minSimilarity": 0.99 } }""", "missing")]
    [InlineData("""{ "controls": [{ "id": "a", "type": "B", "box": { "x": 0, "y": 0, "width": 5, "height": 5 } }, { "id": "a", "type": "B", "box": { "x": 0, "y": 0, "width": 5, "height": 5 } }], "metrics": { "minSimilarity": 0.99 } }""", "duplicate")]
    [InlineData("""{ "layouts": [{ "kind": "VerticalLayout" }], "metrics": { "minSimilarity": 0.99 } }""", "neither")]
    [InlineData("""{ "metrics": { "minSimilarity": 1.5 } }""", "[0, 1]")]
    public void Malformed_expectations_are_refused_with_the_reason(string json, string reason)
    {
        InvalidDataException x = Assert.Throws<InvalidDataException>(() => GoldenExpectation.Parse(json, "fixture/expected.json"));

        Assert.Contains("fixture/expected.json", x.Message, StringComparison.Ordinal);
        Assert.Contains(reason, x.Message, StringComparison.Ordinal);
    }

    // ---- Story scoping -------------------------------------------------------------------------------------------

    [Fact]
    public void Stories_are_ordered_by_delivery_not_by_number()
    {
        Assert.True(UserStory.Parse("US11").CompareTo(UserStory.Parse("US9")) < 0);   // P1 US11 before P2 US9
        Assert.True(UserStory.Parse("US15").CompareTo(UserStory.Parse("US14")) < 0);  // P2 US15 before P3 US14
        Assert.True(UserStory.Parse("US8").CompareTo(UserStory.Parse("US11")) < 0);
        Assert.Throws<FormatException>(() => UserStory.Parse("US0"));
    }

    [Fact]
    public void Items_are_asserted_from_their_story_on()
    {
        GoldenExpectation e = Load();

        Assert.Equal(12, e.Controls.Count(c => c.IsAssertedAt(UserStory.Parse("US1"))));
        Assert.Equal(15, e.Controls.Count(c => c.IsAssertedAt(UserStory.Parse("US2"))));   // + text area, list box, select
        Assert.Equal(1, e.Containers.Count(c => c.IsAssertedAt(UserStory.Parse("US3"))));     // the page only
        Assert.Equal(8, e.Containers.Count(c => c.IsAssertedAt(UserStory.All)));
    }

    // ---- Matching ------------------------------------------------------------------------------------------------

    [Fact]
    public void A_perfect_output_scores_full_precision_and_recall()
    {
        GoldenExpectation e = Load();

        MatchReport r = ExpectationMatcher.MatchControls(e, Perfect(e), UserStory.All);

        Assert.Equal((1.0, 1.0), (r.Overall.Precision, r.Overall.Recall));
        Assert.Empty(r.Misses);
        Assert.Empty(r.Unmatched);
        Assert.All(r.PerType.Values, s => Assert.Equal(1.0, s.Recall));
        Assert.Empty(r.TargetFailures(new SemanticTargets { Overall = new() { Precision = 0.95, Recall = 0.95 } }));
    }

    [Fact]
    public void Boxes_match_at_IoU_seven_tenths_and_types_score_per_type()
    {
        GoldenExpectation e = GoldenExpectation.Parse(Minimal);
        List<ActualItem> actual =
        [
            new("Label", new Box(11, 10, 40, 12), "Email"),          // IoU ≈ 0.95
            new("Select", new Box(10, 30, 200, 38)),                 // right box, wrong type
            new("Icon", new Box(300, 300, 16, 16)),                   // nothing expected there
        ];

        MatchReport r = ExpectationMatcher.MatchControls(e, actual, UserStory.All);

        Assert.Equal(["label", "email", "ok"], r.Matches.Select(m => m.ExpectedId));
        Assert.True(r.Matches[0].TypeCorrect);
        Assert.Equal("email", Assert.Single(r.WrongType).ExpectedId);
        Assert.Equal("ok", Assert.Single(r.Misses).ExpectedId);
        Assert.Equal("Icon", Assert.Single(r.Unmatched).Type);
        Assert.Equal(new TypeScore(0, 1, 0), r.PerType["TextInput"]);
        Assert.Equal(new TypeScore(0, 0, 1), r.PerType["Select"]);
        Assert.Equal(new TypeScore(1, 3, 3), r.Overall);
        Assert.Equal(["overall recall 0.333 < 0.9", "TextInput recall 0 < 1"],
            r.TargetFailures(new SemanticTargets { Overall = new() { Recall = 0.9 }, PerType = new Dictionary<string, PrecisionTarget> { ["TextInput"] = new() { Recall = 1 } } }));
    }

    [Fact]
    public void A_box_below_the_IoU_threshold_is_a_miss_and_a_stray()
    {
        GoldenExpectation e = GoldenExpectation.Parse(Minimal);
        ActualItem shifted = new("TextInput", new Box(70, 30, 200, 38));   // IoU 140/260 ≈ 0.54

        MatchReport r = ExpectationMatcher.MatchControls(e, [shifted], UserStory.All);

        Assert.Contains(r.Misses, m => m.ExpectedId == "email");
        Assert.Equal(shifted, Assert.Single(r.Unmatched));
    }

    [Fact]
    public void Items_asserted_later_are_neither_misses_nor_false_positives()
    {
        GoldenExpectation e = GoldenExpectation.Parse(Minimal);
        List<ActualItem> actual = [.. Perfect(e)];
        actual[2] = actual[2] with { Type = "Link" };   // the US2 button is not asserted at US1

        MatchReport r = ExpectationMatcher.MatchControls(e, actual, UserStory.Parse("US1"));

        Assert.Equal(["label", "email"], r.Matches.Select(m => m.ExpectedId));
        Assert.Equal(new TypeScore(2, 2, 2), r.Overall);
        Assert.False(r.PerType.ContainsKey("Link"));
        Assert.Empty(r.Unmatched);
    }

    [Fact]
    public void Text_is_compared_after_whitespace_normalisation()
    {
        GoldenExpectation e = GoldenExpectation.Parse(Minimal);

        MatchReport same = ExpectationMatcher.MatchControls(e, [new("Label", new Box(10, 10, 40, 12), "  Email ")], UserStory.All);
        MatchReport differs = ExpectationMatcher.MatchControls(e, [new("Label", new Box(10, 10, 40, 12), "Emall")], UserStory.All);

        Assert.Null(same.Matches[0].TextMismatch);
        Assert.Equal("expected \"Email\", got \"Emall\"", differs.Matches[0].TextMismatch);
    }

    [Fact]
    public void Containers_and_layouts_are_matched_by_the_box_they_cover()
    {
        GoldenExpectation e = Load();
        List<ActualItem> containers = [.. e.Containers.Select(c => new ActualItem(c.Type, e.BoxOf(c.Id)!.Value))];
        List<ActualItem> layouts = [.. e.Layouts.Select(l => new ActualItem(l.Kind, e.BoxOf(l)!.Value))];

        Assert.Equal(1.0, ExpectationMatcher.MatchContainers(e, containers, UserStory.All).Overall.Recall);
        Assert.Equal(1.0, ExpectationMatcher.MatchLayouts(e, layouts, UserStory.All).Overall.Recall);
        MatchReport stacked = ExpectationMatcher.MatchLayouts(e, [.. layouts.Select(l => l.Type == "HorizontalLayout" ? l with { Type = "VerticalLayout" } : l)], UserStory.All);
        Assert.Contains(stacked.WrongType, m => m.ExpectedId == "row-env-regions");
    }

    [Fact]
    public void Matching_is_deterministic_when_two_outputs_overlap_one_expectation()
    {
        GoldenExpectation e = GoldenExpectation.Parse(Minimal);
        List<ActualItem> actual = [new("TextInput", new Box(10, 31, 200, 38)), new("TextInput", new Box(10, 30, 200, 38))];

        MatchReport r = ExpectationMatcher.MatchControls(e, actual, UserStory.All);

        Assert.Equal(actual[1], r.Matches.Single(m => m.ExpectedId == "email").Actual);   // the higher IoU wins
        Assert.Equal(actual[0], Assert.Single(r.Unmatched));
    }

    // ---- Metrics -------------------------------------------------------------------------------------------------

    [Fact]
    public void Source_failures_cover_similarity_hard_gates_and_component_limits()
    {
        GoldenMetrics m = Load().Metrics;
        Dictionary<string, double> clean = new() { ["missingRegion"] = 0, ["color"] = 0.4 };

        Assert.Empty(m.SourceFailures(0.995, [], clean));
        Assert.Equal(
            ["similarity 0.98 < minSimilarity 0.99", "hard gate: px:00117 unmatched", "missingRegion error 0.01 > max 0"],
            m.SourceFailures(0.98, ["px:00117 unmatched"], new Dictionary<string, double> { ["missingRegion"] = 0.01 }));
    }

    // ---- Primitive snapshot --------------------------------------------------------------------------------------

    [Fact]
    public void Primitive_counts_may_drift_ten_percent_and_key_boxes_must_be_found_again()
    {
        KeyPrimitive input = new("RoundedRectangle", new Box(10, 88, 1085, 65));
        PrimitiveSnapshot blessed = PrimitiveSnapshot.Of(
            [input, .. Enumerable.Range(0, 20).Select(i => new KeyPrimitive("TextRegion", new Box(10, 200 + (30 * i), 50, 14)))],
            new HashSet<string> { "RoundedRectangle" });
        PrimitiveSnapshot similar = blessed with { Counts = new Dictionary<string, int> { ["RoundedRectangle"] = 1, ["TextRegion"] = 22 } };
        PrimitiveSnapshot drifted = blessed with
        {
            Counts = new Dictionary<string, int> { ["RoundedRectangle"] = 1, ["TextRegion"] = 23, ["IconRegion"] = 1 },
            KeyBoxes = [input with { Box = new Box(10, 120, 1085, 65) }],
        };

        Assert.Equal(new Dictionary<string, int> { ["RoundedRectangle"] = 1, ["TextRegion"] = 20 }, blessed.Counts);
        Assert.Equal(input, Assert.Single(blessed.KeyBoxes));
        Assert.Empty(blessed.Differences(similar));
        Assert.Equal(["IconRegion: 1 primitives, expected 0 ±10 %", "TextRegion: 23 primitives, expected 20 ±10 %", $"key RoundedRectangle at {input.Box} not found"],
            blessed.Differences(drifted));
        Assert.Equal(blessed.ToJson(), PrimitiveSnapshot.FromJson(blessed.ToJson()).ToJson());
    }

    // ---- HTML snapshot -------------------------------------------------------------------------------------------

    [Fact]
    public void The_html_snapshot_keeps_structure_classes_and_aria_but_not_text_ids_or_numbers()
    {
        const string html = """
            <!doctype html>
            <html lang="en"><head><title>Create Project</title><style>.uxc-button-3 { color: red }</style></head>
            <body class="uxc-page">
              <!-- generated -->
              <form class="uxc-form-1" data-uxc-confidence="0.94">
                <label for="sem-00003" class="form-label uxc-label-2">Name</label>
                <input id="sem-00003" class="form-control uxc-textinput-12" type=text aria-describedby='sem-00004'>
                <div id="sem-00004" class="form-text">Help</div>
                <button type="button" class="uxc-button-3 btn">Create</button>
                <span class="badge" aria-hidden="true">New</span><br/>
              </form>
              <script>document.write("<p>not structure</p>")</script>
            </body></html>
            """;

        Assert.Equal("""
            body.uxc-page
              form.uxc-form
                label.form-label.uxc-label for="#ref"
                input.form-control.uxc-textinput aria-describedby="#ref" type="text"
                div.form-text
                button.btn.uxc-button type="button"
                span.badge aria-hidden="true"
                br
              script

            """.Replace("\r\n", "\n", StringComparison.Ordinal), HtmlSnapshot.Normalise(html));
    }

    [Fact]
    public void Html_structure_ignores_regenerated_ids_numbers_text_and_attribute_order()
    {
        const string a = """<div class="row"><div class="col-12 uxc-card-7" id="sem-00001"><p>Hello</p></div></div>""";
        const string b = """<div class="row"><div id="sem-00042" class="uxc-card-9 col-12"><p>Bonjour</p></div></div>""";
        const string c = """<div class="row"><div class="col-12 col-md-6 uxc-card-7"><p>Hello</p></div></div>""";

        Assert.True(HtmlSnapshot.SameStructure(a, b));
        Assert.False(HtmlSnapshot.SameStructure(a, c));
        Assert.Equal("div.row\n  div.col-12.uxc-card\n    p\n", HtmlSnapshot.Normalise(a));
    }

    // ---- Render snapshot -----------------------------------------------------------------------------------------

    [Fact]
    public void A_missing_platform_snapshot_is_an_explicit_skip_never_a_pass()
    {
        bool compared = false;

        SnapshotResult r = RenderSnapshot.Compare(_dir, "linux-x64", Load().Metrics, _ => { compared = true; return new(1, []); });

        Assert.Equal(SnapshotOutcome.Skipped, r.Outcome);
        Assert.StartsWith("SKIPPED (not a pass): no expected-render.linux-x64.png", r.Notice, StringComparison.Ordinal);
        Assert.False(compared);
    }

    [Theory]
    [InlineData(0.9995, false, SnapshotOutcome.Passed)]
    [InlineData(0.999, false, SnapshotOutcome.Passed)]
    [InlineData(0.9985, false, SnapshotOutcome.Failed)]
    [InlineData(0.9999, true, SnapshotOutcome.Failed)]
    public void A_render_passes_its_own_platform_snapshot_by_similarity_and_hard_gates(double similarity, bool hardGate, SnapshotOutcome expected)
    {
        File.WriteAllBytes(Path.Combine(_dir, "expected-render.win-x64.png"), [0x89, 0x50]);
        string? comparedWith = null;

        SnapshotResult r = RenderSnapshot.Compare(_dir, "win-x64", Load().Metrics, path =>
        {
            comparedWith = path;
            return new(similarity, hardGate ? ["px:00009 unmatched"] : []);
        });

        Assert.Equal(expected, r.Outcome);
        Assert.Equal(Path.Combine(_dir, "expected-render.win-x64.png"), comparedWith);   // never another platform's file
        Assert.Equal(SnapshotOutcome.Skipped, RenderSnapshot.Compare(_dir, "linux-x64", Load().Metrics, _ => new(1, [])).Outcome);
    }

    [Fact]
    public void Only_the_ci_platforms_have_render_snapshots()
    {
        Assert.Equal("expected-render.win-x64.png", RenderSnapshot.FileName("win-x64"));
        Assert.Throws<ArgumentException>(() => RenderSnapshot.FileName("osx-arm64"));
        Assert.True(RenderSnapshot.CurrentPlatform is null or "win-x64" or "linux-x64");
    }
}
