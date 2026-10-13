using Uxc.Core.Errors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Run;
using Uxc.Semantic.Model;
using Uxc.Semantic.Overrides;
using Uxc.Testing;

namespace Uxc.Semantic.Tests.Overrides;

/// <summary>
/// <see cref="OverridesLoader"/>, the strict reader of <c>uxc/overrides@1</c> (tasks.md T195; contracts/overrides.md "Reading"):
/// every kind read into its typed value, the file's digest kept for the manifest, and every breach refused with exit 4 naming the
/// JSON path at fault.
/// </summary>
public sealed class OverridesLoaderTests
{
    private static readonly string Golden = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "white-minimal-form", "overrides.json");

    private static string Entry(string body) => $$"""{ "schema": "uxc/overrides@1", "overrides": [ {{body}} ] }""";

    private static string Refusal(string json)
    {
        OverridesRefusedException e = Assert.Throws<OverridesRefusedException>(() => OverridesLoader.Parse(json, "test.json"));
        Assert.Equal(ExitCode.InvalidRequest, e.ExitCode);
        return e.Message;
    }

    [Fact]
    public void The_golden_file_reads_one_typed_value_of_each_kind_and_its_digest()
    {
        OverrideSet set = OverridesLoader.Load(Golden);

        Assert.Equal(Digest.OfFile(Golden), set.Digest);
        Assert.Equal([0, 1, 2, 3, 4, 5], set.Overrides.Select(o => o.Index));
        Assert.Equal(new ControlTypeOverride(ControlType.SearchInput), set.Overrides[0].Value);
        Assert.Equal((ElementId.Parse("vom:00025"), new Box(426, 415, 420, 44)), (set.Overrides[0].TargetId, set.Overrides[0].Anchor!.Value));
        Assert.Equal(new ContainerTypeOverride(ContainerType.Fieldset), set.Overrides[1].Value);
        Assert.Equal(new LayoutOverride(LayoutKind.Horizontal), set.Overrides[2].Value);
        Assert.Equal(new TextOverride("Company name"), set.Overrides[3].Value);
        Assert.Equal(("lg", (IReadOnlyList<int>?)null), (((ResponsiveOverride)set.Overrides[4].Value).StackBelow, ((ResponsiveOverride)set.Overrides[4].Value).Spans));
        Assert.Equal(new ConfidenceDecisionOverride(ConfidenceDecision.AcceptProbable), set.Overrides[5].Value);
        Assert.Equal(
            [OverrideKind.ControlType, OverrideKind.ContainerType, OverrideKind.Layout, OverrideKind.Text, OverrideKind.Responsive, OverrideKind.ConfidenceDecision],
            set.Overrides.Select(o => o.Kind));
        Assert.All(set.Overrides, o => Assert.False(string.IsNullOrEmpty(o.Note)));
    }

    [Fact]
    public void Optional_parts_are_read_when_present_and_absent_otherwise()
    {
        OverrideSet set = OverridesLoader.Parse(Entry("""
            { "target": "vom:00007", "kind": "layout", "value": { "kind": "GridLayout", "columns": 3, "rows": 2, "gap": 12.5 }, "author": "rk" }
            """), "t");
        ManualOverride o = Assert.Single(set.Overrides);
        Assert.Null(o.Anchor);
        Assert.Equal(("rk", (string?)null), (o.Author, o.Note));
        Assert.Equal(new LayoutOverride(LayoutKind.Grid, 3, 2, 12.5), o.Value);
        Assert.Equal("GridLayout columns=3 rows=2 gap=12.5", o.Value.Describe());

        ResponsiveOverride spans = (ResponsiveOverride)OverridesLoader.Parse(Entry("""{ "target": "vom:00007", "kind": "responsive", "value": { "spans": [4, 8] } }"""), "t").Overrides[0].Value;
        Assert.Equal([4, 8], spans.Spans!);
        Assert.Empty(OverridesLoader.Parse("""{ "schema": "uxc/overrides@1", "overrides": [] }""", "t").Overrides);
    }

    [Theory]
    [InlineData("""{ "overrides": [] }""", "schema")]
    [InlineData("""{ "schema": "uxc/overrides@2", "overrides": [] }""", "schema")]
    [InlineData("""{ "schema": "uxc/overrides@1" }""", "overrides")]
    [InlineData("""{ "schema": "uxc/overrides@1", "overrides": {} }""", "overrides")]
    [InlineData("""{ "schema": "uxc/overrides@1", "overrides": [], "extra": 1 }""", "extra")]
    [InlineData("""{ "schema": "uxc/overrides@1", "schema": "uxc/overrides@1", "overrides": [] }""", "schema")]   // a key twice
    [InlineData("""[]""", "document")]
    public void The_document_must_be_exactly_the_schema(string json, string path) => Assert.Contains(path, Refusal(json), StringComparison.Ordinal);

    [Fact]
    public void Comments_trailing_commas_and_truncated_json_are_refused()
    {
        Refusal("""{ "schema": "uxc/overrides@1", /* note */ "overrides": [] }""");
        Refusal("""{ "schema": "uxc/overrides@1", "overrides": [], }""");
        Refusal("""{ "schema": "uxc/overrides@1", "overrides": [ """);
    }

    [Theory]
    [InlineData("""{ "targett": "vom:00025", "kind": "text", "value": "x" }""", "overrides[0].targett")]
    [InlineData("""{ "kind": "text", "value": "x" }""", "overrides[0].target")]
    [InlineData("""{ "target": "vom:00025", "value": "x" }""", "overrides[0].kind")]
    [InlineData("""{ "target": "vom:00025", "kind": "text" }""", "overrides[0].value")]
    [InlineData("""{ "target": "button1", "kind": "text", "value": "x" }""", "overrides[0].target")]
    [InlineData("""{ "target": "vom:25", "kind": "text", "value": "x" }""", "overrides[0].target")]
    [InlineData("""{ "target": "sem:00025", "kind": "text", "value": "x" }""", "overrides[0].target")]
    [InlineData("""{ "target": "vom:00025", "kind": "colour", "value": "x" }""", "overrides[0].kind")]
    [InlineData("""{ "target": "vom:00025", "kind": "text", "value": "x", "anchor": { "x": 1, "y": 1, "width": 0, "height": 4 } }""", "overrides[0].anchor")]
    [InlineData("""{ "target": "vom:00025", "kind": "text", "value": "x", "anchor": { "x": 1, "y": 1, "width": 4 } }""", "overrides[0].anchor.height")]
    [InlineData("""{ "target": "vom:00025", "kind": "text", "value": "x", "note": 3 }""", "overrides[0].note")]
    public void An_entry_must_be_exactly_its_schema(string entry, string path) => Assert.Contains(path, Refusal(Entry(entry)), StringComparison.Ordinal);

    [Theory]
    [InlineData("controlType", "\"Widget\"")]
    [InlineData("controlType", "\"7\"")]
    [InlineData("controlType", "\"textinput\"")]
    [InlineData("controlType", "7")]
    [InlineData("containerType", "\"Drawer\"")]
    [InlineData("layout", "{ \"columns\": 3 }")]
    [InlineData("layout", "{ \"kind\": \"MasonryLayout\" }")]
    [InlineData("layout", "{ \"kind\": \"Grid\" }")]
    [InlineData("layout", "{ \"kind\": \"GridLayout\", \"columns\": 0 }")]
    [InlineData("layout", "{ \"kind\": \"VerticalLayout\", \"gap\": -4 }")]
    [InlineData("layout", "{ \"kind\": \"VerticalLayout\", \"align\": \"start\" }")]
    [InlineData("text", "42")]
    [InlineData("responsive", "{ \"stackBelow\": \"tablet\" }")]
    [InlineData("responsive", "{ \"spans\": 6 }")]
    [InlineData("responsive", "{ \"spans\": [0] }")]
    [InlineData("responsive", "{}")]
    [InlineData("confidenceDecision", "\"maybe\"")]
    public void Each_kinds_value_must_have_its_shape(string kind, string value) =>
        Assert.Contains("overrides[0].value", Refusal(Entry($$"""{ "target": "vom:00025", "kind": "{{kind}}", "value": {{value}} }""")), StringComparison.Ordinal);

    [Fact]
    public void A_text_value_is_data_whatever_it_looks_like()
    {
        ManualOverride o = Assert.Single(OverridesLoader.Parse(Entry("""{ "target": "vom:00025", "kind": "text", "value": "<script>alert(1)</script>" }"""), "t").Overrides);
        Assert.Equal(new TextOverride("<script>alert(1)</script>"), o.Value);
    }

    [Fact]
    public void A_missing_file_is_refused()
    {
        OverridesRefusedException e = Assert.Throws<OverridesRefusedException>(() => OverridesLoader.Load(Path.Combine(Path.GetTempPath(), "uxc-no-such-overrides.json")));
        Assert.Equal(ExitCode.InvalidRequest, e.ExitCode);
    }
}
