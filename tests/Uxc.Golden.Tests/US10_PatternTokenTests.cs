using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uxc.Cli;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Golden.Tests.Harness;
using Uxc.Semantic.Model;
using Uxc.Testing;

namespace Uxc.Golden.Tests;

// Acceptance tests for spec US10 "Infer Repeated Patterns and Design Tokens" (tasks.md T163), scenarios 1–5 and the edge case
// "one member of a repeated pattern differs materially": the real `uxc generate` on the goldens dashboard and
// inconsistent-design (T162), read back from the output. What to expect comes from the goldens themselves: their
// `patterns`, `tokens` and `inconsistent` sections (generated with the fixtures by tools/golden/us10_goldens.py).
//
// Written first, per the tasks.md conventions: pattern groups, propagation, design tokens and CSS consolidation arrive with
// T165–T168, so most of these fail until then. They carry the trait Story=US10; run the rest with --filter "Story!=US10".
[Trait("Story", "US10")]
public sealed partial class US10_PatternTokenTests
{
    private static readonly string Dashboard = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "dashboard");
    private static readonly string Inconsistent = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "inconsistent-design");

    private sealed record Compilation(int Exit, string Stdout, string Stderr, string Out, GoldenExpectation Expectation)
    {
        public CompiledRun Run { get; } = CompiledRun.Load(Out);

        public string Css { get; } = File.ReadAllText(Path.Combine(Out, "styles", "uxc.css"));

        public override string ToString() => $"exit {Exit}; stderr: {Stderr.Trim()}";
    }

    private static readonly ConcurrentDictionary<string, Lazy<Task<Compilation>>> Compiled = new(StringComparer.Ordinal);

    private static readonly Lazy<string> RunRoot = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "uxc-us10-e2e");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        return root;
    });

    private static async Task<Compilation> Compile(string golden)
    {
        Compilation c = await Compiled.GetOrAdd(golden, _ => new(async () =>
        {
            string output = Path.Combine(RunRoot.Value, Path.GetFileName(golden) + "-" + Guid.NewGuid().ToString("N"));
            StringWriter stdout = new(), stderr = new();
            int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Path.Combine(golden, "mockup.png"), "--out", output], stdout, stderr);
            return new Compilation(exit, stdout.ToString(), stderr.ToString(), output, GoldenExpectation.Load(golden));
        })).Value;
        Assert.True(c.Exit is 0 or 1, c.ToString());
        return c;
    }

    // ---- Mapping the golden's ids to the run ---------------------------------------------------------------------------------

    private static Box ExpectedBox(Compilation c, string id) =>
        c.Expectation.Controls.FirstOrDefault(x => x.Id == id)?.Box
        ?? c.Expectation.Containers.Single(x => x.Id == id).Box
        ?? throw new InvalidOperationException($"{id} has no expected box");

    // The VOM element drawn at the golden item's box (IoU ≥ 0.9; the page root excluded).
    private static ElementId? VomOf(Compilation c, string id)
    {
        Box box = ExpectedBox(c, id);
        return c.Run.Output.Vom.Elements.Where(e => e.ParentId is not null && e.Bounds.IoU(box) >= 0.9)
            .OrderByDescending(e => e.Bounds.IoU(box)).ThenBy(e => e.Id).Select(e => (ElementId?)e.Id).FirstOrDefault();
    }

    // Model ids share the VOM element's ordinal (vom:00012 ↔ sem:00012), so a group member is compared by ordinal.
    private static int? OrdinalOf(Compilation c, string id) => VomOf(c, id)?.Ordinal;

    private static JsonElement Section(Compilation c, string name) =>
        c.Expectation.Extra.TryGetValue(name, out JsonElement e) ? e : throw new InvalidOperationException($"the golden has no '{name}' section");

    private static string[] Strings(JsonElement array) => [.. array.EnumerateArray().Select(e => e.GetString()!)];

    // The pattern group holding most of the expected group's members.
    private static PatternGroup? GroupFor(Compilation c, string[] members)
    {
        int[] ordinals = [.. members.Select(m => OrdinalOf(c, m)).OfType<int>()];
        return c.Run.Output.Model.Patterns
            .OrderByDescending(g => g.MemberIds.Count(m => ordinals.Contains(m.Ordinal)))
            .ThenBy(g => g.Id, StringComparer.Ordinal)
            .FirstOrDefault(g => g.MemberIds.Any(m => ordinals.Contains(m.Ordinal)));
    }

    private static JsonElement ExpectedPattern(Compilation c, string id) =>
        Section(c, "patterns").EnumerateArray().Single(p => p.GetProperty("id").GetString() == id);

    // ---- Scenario 1: repeated structures are grouped ------------------------------------------------------------------------

    [Theory]
    [InlineData("stat-cards")]
    [InlineData("filter-fields")]
    public async Task Repeated_cards_and_fields_form_a_pattern_group(string pattern)
    {
        Compilation c = await Compile(Dashboard);
        JsonElement expected = ExpectedPattern(c, pattern);
        string[] members = Strings(expected.GetProperty("members"));

        PatternGroup group = GroupFor(c, members) ?? throw new Xunit.Sdk.XunitException($"no pattern group holds any of {string.Join(", ", members)}");

        int[] ordinals = [.. members.Select(m => OrdinalOf(c, m) ?? throw new Xunit.Sdk.XunitException($"{m} has no element of its own"))];
        Assert.Equal(ordinals.Order(), group.MemberIds.Select(m => m.Ordinal).Where(ordinals.Contains).Order());
        Assert.Equal(members.Length, group.MemberIds.Count);
        JsonElement geometry = expected.GetProperty("commonGeometry");
        Assert.NotNull(group.CommonGeometry);
        Assert.InRange(group.CommonSpacing ?? -1, expected.GetProperty("commonSpacing").GetDouble() - 1, expected.GetProperty("commonSpacing").GetDouble() + 1);
        Assert.Contains(members.Select(m => ExpectedBox(c, m)), b => Math.Abs(b.Width - geometry.GetProperty("width").GetInt32()) <= 1);
    }

    // ---- Scenarios 2–3 and the edge case: propagation helps similar siblings, never the outlier ---------------------------

    private static IEnumerable<(string VomId, string? PropagatedFrom, string Type)> Candidates(Compilation c)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(c.Run.PathOf("artifacts/candidates.json")));
        List<(string, string?, string)> all = [];
        foreach (JsonProperty element in doc.RootElement.GetProperty("payload").GetProperty("byElement").EnumerateObject())
        {
            foreach (JsonElement candidate in element.Value.EnumerateArray())
            {
                string? from = candidate.TryGetProperty("propagatedFrom", out JsonElement f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
                all.Add((element.Name, from, candidate.GetProperty("candidateType").GetString()!));
            }
        }

        return all;
    }

    // The VOM ids inside an expected container's box (its own element and every element within it).
    private static HashSet<string> Within(Compilation c, string id)
    {
        Box box = ExpectedBox(c, id);
        return [.. c.Run.Output.Vom.Elements.Where(e => box.Contains(e.Bounds)).Select(e => e.Id.ToString())];
    }

    [Fact]
    public async Task A_confident_classification_raises_its_similar_siblings_through_the_group()
    {
        Compilation c = await Compile(Dashboard);
        string[] members = Strings(ExpectedPattern(c, "filter-fields").GetProperty("members"));
        HashSet<string> inGroup = [.. members.SelectMany(m => Within(c, m))];

        (string VomId, string? PropagatedFrom, string Type)[] propagated = [.. Candidates(c).Where(x => x.PropagatedFrom is not null && inGroup.Contains(x.VomId))];

        Assert.NotEmpty(propagated);
        Assert.All(propagated, p => Assert.Contains(p.PropagatedFrom!, inGroup));   // from a sibling in the same group
        Assert.All(members, m => Assert.Equal(ControlType.TextInput, c.Run.Output.Model.Controls.Single(x => x.VomId == VomOf(c, m)).Type));
    }

    [Fact]
    public async Task A_member_that_differs_materially_is_an_outlier_and_inherits_nothing()
    {
        Compilation c = await Compile(Dashboard);
        JsonElement expected = ExpectedPattern(c, "stat-cards");
        string outlier = Strings(expected.GetProperty("outliers")).Single();
        PatternGroup group = GroupFor(c, Strings(expected.GetProperty("members"))) ?? throw new Xunit.Sdk.XunitException("no stat-card group");
        int outlierOrdinal = OrdinalOf(c, outlier) ?? throw new Xunit.Sdk.XunitException($"{outlier} has no element of its own");

        Assert.DoesNotContain(group.MemberIds, m => m.Ordinal == outlierOrdinal && !group.OutlierIds.Contains(m));
        HashSet<string> inOutlier = Within(c, outlier);
        Assert.DoesNotContain(Candidates(c), x => x.PropagatedFrom is not null && inOutlier.Contains(x.VomId));
    }

    // ---- Scenario 4: recurring values become tokens --------------------------------------------------------------------------

    private static JsonElement Tokens(Compilation c)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(c.Run.PathOf("artifacts/design-tokens.json")));
        return doc.RootElement.GetProperty("payload").Clone();
    }

    // A token value as text, for comparison: colours upper-case hex, lengths rounded to 0.5 px.
    private static string Text(JsonElement value) => value.ValueKind == JsonValueKind.String
        ? value.GetString()!.ToUpperInvariant()
        : (Math.Round(value.GetDouble() * 2) / 2).ToString(CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("colors")]
    [InlineData("radii")]
    [InlineData("controlHeights")]
    [InlineData("spacing")]
    public async Task Recurring_values_are_design_tokens(string kind)
    {
        Compilation c = await Compile(Dashboard);
        JsonElement tokens = Tokens(c);
        Dictionary<string, int> actual = tokens.TryGetProperty(kind, out JsonElement list)
            ? list.EnumerateArray().ToDictionary(t => Text(t.GetProperty("value")), t => t.GetProperty("usageCount").GetInt32(), StringComparer.Ordinal)
            : [];

        foreach (JsonElement want in Section(c, "tokens").GetProperty(kind).EnumerateArray())
        {
            string value = Text(want.GetProperty("value"));
            Assert.True(actual.TryGetValue(value, out int uses), $"no {kind} token {value}; tokens: {string.Join(", ", actual.Keys)}");
            Assert.True(uses >= want.GetProperty("minUses").GetInt32(), $"{kind} token {value} used {uses} times");
        }
    }

    [Fact]
    public async Task A_value_used_fewer_than_three_times_is_no_token()
    {
        Compilation c = await Compile(Dashboard);
        JsonElement tokens = Tokens(c);

        foreach (JsonElement not in Section(c, "tokens").GetProperty("notTokens").EnumerateArray())
        {
            string kind = not.GetProperty("kind").GetString()!, value = Text(not.GetProperty("value"));
            Assert.False(tokens.TryGetProperty(kind, out JsonElement list) && list.EnumerateArray().Any(t => Text(t.GetProperty("value")) == value),
                $"{kind} {value} became a token: {not.GetProperty("reason").GetString()}");
        }
    }

    [Fact]
    public async Task The_stylesheet_shares_classes_and_pxr_variables()
    {
        Compilation c = await Compile(Dashboard);

        Assert.Matches(PxrVariable(), c.Css);                          // tokens as --pxr-* custom properties
        Assert.Matches(@"var\(--pxr-[a-z0-9-]+\)", c.Css);             // and used
        string[] cards = [.. Strings(ExpectedPattern(c, "stat-cards").GetProperty("members"))];
        string[][] classes = [.. cards.Select(card => ClassesOf(c, card))];
        string[] shared = [.. classes.Aggregate((a, b) => [.. a.Intersect(b, StringComparer.Ordinal)])
            .Where(cls => cls.StartsWith("uxc-", StringComparison.Ordinal))];
        Assert.True(shared.Length > 0, "the five identical cards share no uxc class: " + string.Join(" | ", classes.Select(x => string.Join(' ', x))));
    }

    // The classes of the element generated for a golden item: the class attribute holding a uxc class numbered like its
    // semantic element (uxc-<type>-<ordinal>, one per element in the US1 baseline).
    private static string[] ClassesOf(Compilation c, string id)
    {
        ElementId vom = VomOf(c, id) ?? throw new Xunit.Sdk.XunitException($"{id} has no element of its own");
        string suffix = "-" + vom.Ordinal.ToString(CultureInfo.InvariantCulture);
        string[]? classes = ClassAttribute().Matches(c.Run.Html).Select(m => m.Groups[1].Value.Split(' '))
            .FirstOrDefault(cls => cls.Any(x => x.StartsWith("uxc-", StringComparison.Ordinal) && x.EndsWith(suffix, StringComparison.Ordinal)));
        return classes ?? throw new Xunit.Sdk.XunitException($"no generated element for {id} ({vom})");
    }

    [GeneratedRegex("class=\"([^\"]*)\"")]
    private static partial Regex ClassAttribute();

    [GeneratedRegex(@"--pxr-[a-z0-9-]+\s*:")]
    private static partial Regex PxrVariable();

    // ---- Scenario 5: inconsistent values are kept --------------------------------------------------------------------------

    [Theory]
    [InlineData("radii")]
    [InlineData("controlHeights")]
    public async Task Inconsistent_values_never_become_tokens(string kind)
    {
        Compilation c = await Compile(Inconsistent);
        JsonElement tokens = Tokens(c);
        string[] values = [.. Section(c, "inconsistent").GetProperty(kind).GetProperty("values").EnumerateArray().Select(Text)];

        Assert.False(tokens.TryGetProperty(kind, out JsonElement list) && list.EnumerateArray().Any(t => values.Contains(Text(t.GetProperty("value")))),
            $"a deliberately inconsistent {kind} value became a token");
    }

    [Fact]
    public async Task Each_card_keeps_its_own_radius_and_each_field_its_own_height()
    {
        Compilation c = await Compile(Inconsistent);
        JsonElement inconsistent = Section(c, "inconsistent");

        // Every measured radius and height appears in the stylesheet as written, never only through a shared variable.
        foreach (string kind in (string[])["radii", "controlHeights"])
        {
            foreach (JsonElement v in inconsistent.GetProperty(kind).GetProperty("values").EnumerateArray())
            {
                string px = Text(v) + "px";
                Assert.True(c.Css.Contains($"border-radius: {px}", StringComparison.Ordinal) || c.Css.Contains($"height: {px}", StringComparison.Ordinal)
                    || Regex.IsMatch(c.Css, $@"--pxr-[a-z0-9-]+:\s*{Regex.Escape(px)};"),
                    $"{kind} {px} does not appear in uxc.css");
            }
        }

        string[] cards = Strings(inconsistent.GetProperty("radii").GetProperty("of"));
        Assert.Equal(cards.Length, cards.Select(card => VomOf(c, card)).OfType<ElementId>().Select(v => c.Run.Output.Vom.Elements.Single(e => e.Id == v).Radius.TopLeft).Distinct().Count());
    }
}
