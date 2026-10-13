using System.Text.Json.Nodes;
using Uxc.Cli;
using Uxc.Testing;

namespace Uxc.Contract.Tests;

// The manual-overrides file against contracts/overrides.md (tasks.md T194; FR-194–FR-199) and its strict reader, through
// `uxc analyze --overrides` (contracts/cli.md §2): the golden's file and an empty list are accepted; every violation of the
// schema `uxc/overrides@1` is refused with exit 4 (invalid request, cli.md §8) before any analysis, the message naming the JSON
// path at fault (as the configuration reader names its key). Nothing is applied silently and nothing is written on refusal.
//
// Black-box on purpose: the reader's types arrive with T195, and this project must build before then.
// Written first: red until T195–T197 (`--overrides` is refused as not implemented today). Story=US14.
[Trait("Story", "US14")]
public sealed class OverridesContractTests : IDisposable
{
    private static readonly string Golden = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "white-minimal-form");
    private static readonly string Mockup = Path.Combine(Golden, "mockup.png");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-overrides-contract-" + Guid.NewGuid().ToString("N"));

    public OverridesContractTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private async Task<(int Exit, string Said, string Out)> Analyze(string overridesPath)
    {
        string output = Path.Combine(_root, "out-" + Guid.NewGuid().ToString("N"));
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["analyze", Mockup, "--out", output, "--overrides", overridesPath], stdout, stderr);
        return (exit, stdout.ToString() + stderr, output);
    }

    private string Write(string json)
    {
        string path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, json);
        return path;
    }

    // One valid entry of each kind (the golden's), as a mutable document.
    private static JsonObject Valid() => JsonNode.Parse(File.ReadAllText(Path.Combine(Golden, "overrides.json")))!.AsObject();

    private string WithEntry(Action<JsonObject> edit)
    {
        JsonObject doc = Valid();
        edit(doc["overrides"]![0]!.AsObject());
        return Write(doc.ToJsonString());
    }

    private async Task Refused(string path, string jsonPath)
    {
        (int exit, string said, string output) = await Analyze(path);
        Assert.True(exit == 4, $"expected exit 4 for {jsonPath}, got {exit}: {said}");
        Assert.Contains(jsonPath, said, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(output, "artifacts")), "refused before any analysis: nothing written");
    }

    // ---- Accepted ---------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_golden_overrides_file_with_one_entry_of_each_kind_is_accepted()
    {
        (int exit, string said, _) = await Analyze(Path.Combine(Golden, "overrides.json"));
        Assert.True(exit == 0, said);
    }

    [Fact]
    public async Task An_empty_list_is_accepted()
    {
        (int exit, string said, _) = await Analyze(Write("""{ "schema": "uxc/overrides@1", "overrides": [] }"""));
        Assert.True(exit == 0, said);
    }

    // ---- The document -----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_missing_unreadable_or_malformed_file_is_refused()
    {
        (int exit, string said, _) = await Analyze(Path.Combine(_root, "no-such.json"));
        Assert.True(exit == 4, said);

        (int truncated, string why, string output) = await Analyze(Write("{ \"schema\": \"uxc/overrides@1\", \"overrides\": [ "));
        Assert.True(truncated == 4, why);
        Assert.False(Directory.Exists(Path.Combine(output, "artifacts")));
    }

    [Theory]
    [InlineData("""{ "overrides": [] }""", "schema")]
    [InlineData("""{ "schema": "uxc/overrides@2", "overrides": [] }""", "schema")]
    [InlineData("""{ "schema": "uxc/overrides@1" }""", "overrides")]
    [InlineData("""{ "schema": "uxc/overrides@1", "overrides": {} }""", "overrides")]
    [InlineData("""{ "schema": "uxc/overrides@1", "overrides": [], "extra": 1 }""", "extra")]
    public async Task The_document_must_be_exactly_the_schema(string json, string jsonPath) => await Refused(Write(json), jsonPath);

    // ---- An entry ---------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task An_entry_with_an_unknown_property_is_refused() =>
        await Refused(WithEntry(e => e["targett"] = "vom:00025"), "overrides[0].targett");

    [Theory]
    [InlineData("target")]
    [InlineData("kind")]
    [InlineData("value")]
    public async Task An_entry_needs_its_target_kind_and_value(string property) =>
        await Refused(WithEntry(e => e.Remove(property)), $"overrides[0].{property}");

    [Theory]
    [InlineData("button1")]
    [InlineData("vom:25")]
    [InlineData("px:00025")]
    public async Task A_target_is_a_vom_id(string target) =>
        await Refused(WithEntry(e => e["target"] = target), "overrides[0].target");

    [Fact]
    public async Task An_anchor_is_a_box_of_positive_size() =>
        await Refused(WithEntry(e => e["anchor"] = new JsonObject { ["x"] = 10, ["y"] = 10, ["width"] = 0, ["height"] = 40 }), "overrides[0].anchor");

    [Fact]
    public async Task An_unknown_kind_is_refused() =>
        await Refused(WithEntry(e => e["kind"] = "colour"), "overrides[0].kind");

    // ---- Each kind's value ------------------------------------------------------------------------------------------------

    public static TheoryData<string, string> BadValues() => new()
    {
        { "controlType", "\"Widget\"" },                                   // not a control type
        { "controlType", "7" },
        { "containerType", "\"Drawer\"" },                                 // not a container type
        { "layout", "{ \"columns\": 3 }" },                                // no kind
        { "layout", "{ \"kind\": \"MasonryLayout\" }" },                   // not a layout kind
        { "layout", "{ \"kind\": \"GridLayout\", \"columns\": 0 }" },      // columns ≥ 1
        { "layout", "{ \"kind\": \"VerticalLayout\", \"gap\": -4 }" },     // gap ≥ 0
        { "text", "42" },                                                  // a string
        { "responsive", "{ \"stackBelow\": \"tablet\" }" },                // a breakpoint name
        { "responsive", "{ \"spans\": 6 }" },                              // a list
        { "confidenceDecision", "\"maybe\"" },                             // keepGeneric | acceptProbable
    };

    [Theory]
    [MemberData(nameof(BadValues))]
    public async Task Each_kinds_value_must_have_its_shape(string kind, string value) =>
        await Refused(WithEntry(e =>
        {
            e["kind"] = kind;
            e["value"] = JsonNode.Parse(value);
        }), "overrides[0].value");

    [Fact]
    public async Task A_text_value_is_data_even_when_it_looks_like_markup()
    {
        // Accepted: its encoding on output is the emitter's job (SecurityTests), not a reason to refuse the file.
        (int exit, string said, _) = await Analyze(WithEntry(e =>
        {
            e["kind"] = "text";
            e["value"] = "<script>alert(1)</script>";
        }));
        Assert.True(exit == 0, said);
    }
}
