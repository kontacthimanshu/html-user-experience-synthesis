using System.Text.Json;
using System.Text.Json.Nodes;
using Uxc.Cli;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;
using Uxc.Testing;

namespace Uxc.Golden.Tests;

// Acceptance tests for spec US14, "Manually Correct Ambiguous Results" (tasks.md T193; FR-194–FR-199; contracts/overrides.md,
// contracts/cli.md §3; quickstart Scenario F), on the white-minimal-form golden and its overrides.json (T192):
//   1. A type override (the "Search projects" field → SearchInput, the About-you group → Fieldset, the title's Probable
//      Heading accepted) is applied in the semantic model: the winner is replaced, Confirmed, source Override; the
//      explanation says "overridden by reviewer"; vom.json is untouched.
//   2. A layout override (the Full-name group → HorizontalLayout) is reflected in the regenerated HTML.
//   3. A text override ("Company" → "Company name") changes the text and leaves the source geometry unchanged.
//   4. A responsive override (stackBelow lg) is reflected in the regenerated output.
//   Plus: `uxc regenerate` reads no pixels (FR-122, SC-009); an override whose id has shifted resolves by its anchor (IoU ≥ 0.8);
//   an unresolved override is reported and nothing is applied for it; two overrides of one kind on one element are a
//   conflict, refused with exit 4 and nothing written; overrides passed to compile reach the manifest's overrides digest.
//
// `uxc regenerate <run-dir> --overrides <file>` regenerates the run in place (contracts/cli.md §3): index.html, styles/uxc.css
// and the model artefacts; vom.json and the source are never rewritten.
//
// Written first: red until T195–T198 (ManualOverride/OverridesLoader, OverrideResolver, OverrideApplier, uxc regenerate). Story=US14.
[Trait("Story", "US14")]
public sealed class US14_OverrideTests
{
    private static readonly string Golden = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "white-minimal-form");
    private static readonly string Overrides = Path.Combine(Golden, "overrides.json");

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "uxc-us14-" + Guid.NewGuid().ToString("N"));

    // The golden compiled once without validation (generate never renders); each test regenerates its own copy.
    private static readonly Lazy<Task<string>> Base = new(async () =>
    {
        string output = Path.Combine(Root, "base");
        (int exit, _, string stderr) = await Run("generate", "--internals", Path.Combine(Golden, "mockup.png"), "--out", output, "--no-validate");
        Assert.True(exit is 0 or 1, $"compile exit {exit}: {stderr}");
        return output;
    });

    private static async Task<(int Exit, string Stdout, string Stderr)> Run(params string[] args)
    {
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(args, stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    // A fresh copy of the base run.
    private static async Task<string> Fresh(string name)
    {
        string source = await Base.Value, target = Path.Combine(Root, name + "-" + Guid.NewGuid().ToString("N"));
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }

        return target;
    }

    // A copy of the golden's overrides with `edit` applied to its entries, written beside the run.
    private static string Edited(string dir, Action<JsonArray> edit)
    {
        JsonNode doc = JsonNode.Parse(File.ReadAllText(Overrides))!;
        edit(doc["overrides"]!.AsArray());
        string path = Path.Combine(dir, "..", Path.GetFileName(dir) + "-overrides.json");
        File.WriteAllText(path, doc.ToJsonString());
        return path;
    }

    private static Task<(int Exit, string Stdout, string Stderr)> Generate(string dir, string overrides) => Run("regenerate", dir, "--overrides", overrides);

    private static SemanticUiModel Model(string dir) => ArtifactSerializer.ReadFile(Artifacts.SemanticModel, Path.Combine(dir, "artifacts")).Payload;

    private static SemanticControl ControlOf(SemanticUiModel model, string vom) => model.Controls.Single(c => c.VomId == ElementId.Parse(vom));

    private static SemanticContainer ContainerOf(SemanticUiModel model, string vom) => model.Containers.Single(c => c.VomId == ElementId.Parse(vom));

    private static string Html(string dir) => File.ReadAllText(Path.Combine(dir, "index.html"));

    private static JsonElement Explanation(string dir, string sem)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "artifacts", "explanations.json")));
        return doc.RootElement.GetProperty("payload").GetProperty(sem).Clone();
    }

    private static async Task<string> Overridden(string name)
    {
        string dir = await Fresh(name);
        (int exit, string stdout, string stderr) = await Generate(dir, Overrides);
        Assert.True(exit == 0, $"generate exit {exit}: {stdout}{stderr}");
        return dir;
    }

    // ---- Scenario 1: type overrides, applied in the semantic model -------------------------------------------------------

    [Fact]
    public async Task A_type_override_replaces_the_winner_confirmed_by_the_reviewer_and_leaves_the_vom_untouched()
    {
        string dir = await Fresh("type");
        byte[] vom = File.ReadAllBytes(Path.Combine(dir, "artifacts", "vom.json"));
        (int exit, string stdout, string stderr) = await Generate(dir, Overrides);
        Assert.True(exit == 0, $"generate exit {exit}: {stdout}{stderr}");

        SemanticUiModel model = Model(dir);
        SemanticControl search = ControlOf(model, "vom:00020");
        Assert.Equal(ControlType.SearchInput, search.Type);
        Assert.Equal((ConfidenceState.Confirmed, ConfidenceSource.Override), (search.Confidence.State, search.Confidence.Source));
        Assert.Matches("<input\\b[^>]*type=\"search\"", Html(dir));   // quickstart F: the overridden region is an <input>

        Assert.Contains(Explanation(dir, search.Id.ToString()).GetProperty("overrides").EnumerateArray(),
            o => o.GetString()!.Contains("overridden by reviewer", StringComparison.Ordinal));
        Assert.Equal(vom, File.ReadAllBytes(Path.Combine(dir, "artifacts", "vom.json")));   // source geometry untouched
    }

    [Fact]
    public async Task A_container_type_override_and_an_accepted_probable_reading_are_applied()
    {
        string dir = await Overridden("container");
        SemanticUiModel model = Model(dir);

        SemanticContainer about = ContainerOf(model, "vom:00025");
        Assert.Equal((ContainerType.Fieldset, ConfidenceSource.Override), (about.Type, about.Confidence.Source));
        Assert.Matches($"<fieldset\\b[^>]*class=\"[^\"]*uxc-fieldset-{about.Id.Ordinal}\\b", Html(dir));

        // acceptProbable: the title's Probable Heading reading is emitted, not kept generic.
        SemanticControl title = ControlOf(model, "vom:00001");
        Assert.Equal(ControlType.Heading, title.Type);
        Assert.Matches("<h1\\b[^>]*>Create account</h1>", Html(dir));
    }

    // ---- Scenario 2: layout -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_layout_override_is_reflected_in_the_regenerated_html()
    {
        string dir = await Overridden("layout");
        SemanticUiModel model = Model(dir);
        SemanticContainer group = ContainerOf(model, "vom:00022");

        Assert.Equal(LayoutKind.Horizontal, model.Layout.Single(n => n.ContainerId == group.Id).Kind);
        Assert.Matches($"class=\"row\\b[^\"]*uxc-formgroup-{group.Id.Ordinal}\\b", Html(dir));   // a horizontal layout is a .row of columns
    }

    // ---- Scenario 3: text -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_text_override_changes_the_text_and_not_the_source_geometry()
    {
        string dir = await Fresh("text");
        SemanticControl before = ControlOf(Model(dir), "vom:00008");
        (int exit, string stdout, string stderr) = await Generate(dir, Overrides);
        Assert.True(exit == 0, $"generate exit {exit}: {stdout}{stderr}");

        SemanticControl after = ControlOf(Model(dir), "vom:00008");
        Assert.Equal("Company name", after.Text);
        Assert.Equal(before.SourceGeometry, after.SourceGeometry);
        Assert.Contains(">Company name<", Html(dir), StringComparison.Ordinal);
    }

    // ---- Scenario 4: responsive -------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_responsive_override_is_reflected_in_the_regenerated_output()
    {
        string dir = await Overridden("responsive");
        SemanticUiModel model = Model(dir);
        SemanticContainer group = ContainerOf(model, "vom:00022");

        Assert.Equal(992, model.Layout.Single(n => n.ContainerId == group.Id).ResponsiveHints.StackBelow);   // lg, in px (config breakpoints)
        Assert.Contains("col-lg-", Html(dir), StringComparison.Ordinal);   // the group's columns stack below lg, not md
    }

    // ---- No pixels --------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Generate_reads_no_pixels()
    {
        string dir = await Fresh("nopixels");
        // The source and every render go; the page's own crops (assets/) are output files, reused as opaque bytes (FR-122).
        string assets = Path.Combine(dir, "assets") + Path.DirectorySeparatorChar;
        foreach (string pixels in Directory.EnumerateFiles(dir, "*.p*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".pxr", StringComparison.Ordinal) || (f.EndsWith(".png", StringComparison.Ordinal) && !f.StartsWith(assets, StringComparison.Ordinal))))
        {
            File.Delete(pixels);
        }

        (int exit, string stdout, string stderr) = await Generate(dir, Overrides);
        Assert.True(exit == 0, $"generate without any pixels: exit {exit}: {stdout}{stderr}");
        Assert.Equal(ControlType.SearchInput, ControlOf(Model(dir), "vom:00020").Type);
    }

    [Fact]
    public async Task Generate_without_overrides_reproduces_the_compile_byte_for_byte()
    {
        // SC-009: regeneration from the serialized model alone is the compile's own generation (only the manifest gains a stage,
        // and with it the run summary page that shows it).
        string dir = await Fresh("same");
        Dictionary<string, byte[]> before = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(dir, f), File.ReadAllBytes);

        (int exit, _, string stderr) = await Run("regenerate", dir);
        Assert.True(exit == 0, $"generate: exit {exit}: {stderr}");

        Dictionary<string, byte[]> after = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(dir, f), File.ReadAllBytes);
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        Assert.Equal([Path.Combine("artifacts", "run-manifest.json"), Path.Combine("reports", "run-manifest.html")],
            before.Keys.Where(k => !before[k].AsSpan().SequenceEqual(after[k])).Order(StringComparer.Ordinal));
        Assert.Contains("\"generate\"", File.ReadAllText(Path.Combine(dir, "artifacts", "run-manifest.json")), StringComparison.Ordinal);
    }

    // ---- Resolution, reporting, conflicts ---------------------------------------------------------------------------------

    [Fact]
    public async Task An_override_whose_id_has_shifted_resolves_by_its_anchor()
    {
        string dir = await Fresh("anchor");
        string shifted = Edited(dir, entries =>
        {
            foreach (JsonNode? e in entries.Where(e => e!["target"]!.GetValue<string>() == "vom:00020"))
            {
                e!["target"] = "vom:09925";   // no such element: the anchor (the field's box) must find it
            }
        });

        (int exit, string stdout, string stderr) = await Generate(dir, shifted);
        Assert.True(exit == 0, $"generate exit {exit}: {stdout}{stderr}");
        Assert.Equal(ControlType.SearchInput, ControlOf(Model(dir), "vom:00020").Type);
    }

    [Fact]
    public async Task An_unresolved_override_is_reported_and_nothing_is_applied_for_it()
    {
        string dir = await Fresh("unresolved");
        string lost = Edited(dir, entries =>
        {
            foreach (JsonNode? e in entries.Where(e => e!["target"]!.GetValue<string>() == "vom:00020"))
            {
                e!["target"] = "vom:09925";
                e["anchor"] = new JsonObject { ["x"] = 10, ["y"] = 10, ["width"] = 30, ["height"] = 30 };   // matches nothing
            }
        });

        (int exit, string stdout, string stderr) = await Generate(dir, lost);
        string said = stdout + stderr;
        Assert.True(exit == 0, $"generate exit {exit}: {said}");
        Assert.Contains("vom:09925", said, StringComparison.Ordinal);
        Assert.Contains("unresolved", said, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ControlType.TextInput, ControlOf(Model(dir), "vom:00020").Type);   // not applied silently
        Assert.Equal(ControlType.Heading, ControlOf(Model(dir), "vom:00001").Type);      // the others still are
    }

    [Fact]
    public async Task Two_overrides_of_one_kind_on_one_element_are_a_conflict_refused_with_exit_4()
    {
        string dir = await Fresh("conflict");
        string html = Html(dir);
        string conflicting = Edited(dir, entries => entries.Add(new JsonObject
        {
            ["target"] = "vom:00020",
            ["anchor"] = new JsonObject { ["x"] = 426, ["y"] = 415, ["width"] = 420, ["height"] = 44 },
            ["kind"] = "controlType",
            ["value"] = "TextArea",
        }));

        (int exit, string stdout, string stderr) = await Generate(dir, conflicting);
        Assert.Equal(4, exit);
        Assert.Contains("conflict", stdout + stderr, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("vom:00020", stdout + stderr, StringComparison.Ordinal);
        Assert.Equal(html, Html(dir));   // nothing written
    }

    // ---- Overrides through compile ----------------------------------------------------------------------------------------

    [Fact]
    public async Task Overrides_passed_to_compile_are_applied_and_digested_in_the_manifest()
    {
        string output = Path.Combine(Root, "compiled-" + Guid.NewGuid().ToString("N"));
        (int exit, string stdout, string stderr) = await Run("generate", "--internals", Path.Combine(Golden, "mockup.png"), "--out", output, "--no-validate", "--overrides", Overrides);
        Assert.True(exit is 0 or 1, $"compile exit {exit}: {stdout}{stderr}");

        Assert.Equal(ControlType.SearchInput, ControlOf(Model(output), "vom:00020").Type);
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "artifacts", "run-manifest.json")));
        string? digest = manifest.RootElement.GetProperty("payload").GetProperty("digests").GetProperty("overrides").GetString();
        Assert.Matches("^sha256:[0-9a-f]{64}$", digest ?? string.Empty);
    }
}
