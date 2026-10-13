using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Uxc.Cli;
using Uxc.Core.Geometry;
using Uxc.Golden.Tests.Harness;
using Uxc.Grammar.Features;
using Uxc.Testing;

namespace Uxc.Golden.Tests;

// Acceptance tests for spec US13 "Configure and Extend the Visual Grammar" (tasks.md T176), scenarios 1–5, on the real
// `uxc analyze` (the compile's stages up to the Semantic UI Model; T174) and `uxc golden render`:
//
//   1. Evidence weights and thresholds come from the rule files: a copied rule with a changed weight changes that evidence
//      item's weight and contribution, and every explained weight on login-basic is the one in its rule file.
//   2. A new rule (tests/golden/rules/star-rating.rule.json, T175) classifies the star-rating widget and leaves every other
//      rule's candidates byte-identical on every golden, and every other winner unchanged.
//   3. The same controls at 1× and 2× (controls-gallery) get the same classifications.
//   4. Absolute-px features are secondary evidence only: none is required, none weighs more than 0.15, and removing them
//      from every rule changes no golden winner (FR-115–FR-117; the secondaryOnly marker of T180).
//   5. Tolerance ranges: every control's box grown or shrunk by 1 px keeps its classification (login-basic, form-card).
//
// Written first, per the tasks.md conventions: the rule tooling and the secondaryOnly marker (T178–T180) arrive later, so
// some of these fail until then. They carry the trait Story=US13; run the rest with --filter "Story!=US13".
[Trait("Story", "US13")]
public sealed partial class US13_ExtensibilityTests
{
    private static readonly string Synthetic = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic");
    private static readonly string BuiltInRules = Path.Combine(TestPaths.RepositoryRoot, "rules");
    private static readonly string ExtensionRules = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "rules");
    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    // Analyses run a few at a time: each is CPU-bound and the suite analyses every golden more than once.
    private static readonly SemaphoreSlim Slots = new(Math.Max(1, Environment.ProcessorCount / 2));

    private static readonly ConcurrentDictionary<string, Lazy<Task<Analysis>>> Analyses = new(StringComparer.Ordinal);

    private static readonly Lazy<string> Root = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "uxc-us13-e2e");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        Directory.CreateDirectory(root);
        return root;
    });

    /// <summary>One element's reading: its semantic type and the winning rule (null when no rule won).</summary>
    private sealed record Reading(string Type, string? Rule, string? State);

    private sealed record Analysis(string Out, int Width, IReadOnlyList<(string Id, Box Bounds)> Elements, IReadOnlyDictionary<string, Reading> ByVom, JsonElement Candidates)
    {
        // The reading of the element drawn at `box` (in 1× source px; scaled to the analysed image), or null.
        public Reading? At(Box box, double scale = 1)
        {
            Box scaled = new((int)Math.Round(box.X * scale), (int)Math.Round(box.Y * scale), (int)Math.Round(box.Width * scale), (int)Math.Round(box.Height * scale));
            (string Id, Box Bounds)? best = Elements.Where(e => e.Bounds.IoU(scaled) >= 0.7).OrderByDescending(e => e.Bounds.IoU(scaled)).ThenBy(e => e.Id, StringComparer.Ordinal)
                .Select(e => ((string, Box)?)e).FirstOrDefault();
            return best is { } b ? ByVom.GetValueOrDefault(b.Id) ?? new Reading("(none)", null, null) : null;
        }
    }

    public static TheoryData<string> Goldens()
    {
        TheoryData<string> data = [];
        foreach (string dir in Directory.EnumerateDirectories(Synthetic).Where(d => File.Exists(Path.Combine(d, "mockup.png"))).Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileName(dir));
        }

        return data;
    }

    // `uxc analyze` of a mock-up with extra rule directories, cached by key.
    private static async Task<Analysis> Analyze(string key, string mockup, double scale = 1, params string[] rules)
    {
        return await Analyses.GetOrAdd(key, _ => new(async () =>
        {
            await Slots.WaitAsync();
            try
            {
                string output = Path.Combine(Root.Value, key.Replace('/', '-') + "-" + Guid.NewGuid().ToString("N"));
                StringWriter stdout = new(), stderr = new();
                string[] args = ["analyze", mockup, "--out", output, "--scale", scale.ToString(CultureInfo.InvariantCulture), .. rules.SelectMany(r => new[] { "--rules", r })];
                int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(args, stdout, stderr);
                Assert.True(exit == 0, $"{key}: analyze exit {exit}: {stderr}");
                return Load(output);
            }
            finally
            {
                Slots.Release();
            }
        })).Value;
    }

    private static Analysis Load(string output)
    {
        using JsonDocument vom = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "artifacts", "vom.json")));
        using JsonDocument explanations = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "artifacts", "explanations.json")));
        using JsonDocument candidates = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "artifacts", "candidates.json")));
        JsonElement payload = vom.RootElement.GetProperty("payload");
        List<(string, Box)> elements = [.. payload.GetProperty("elements").EnumerateArray().Where(e => e.GetProperty("parentId").ValueKind == JsonValueKind.String)
            .Select(e => (e.GetProperty("id").GetString()!, BoxOf(e.GetProperty("bounds"))))];
        Dictionary<string, Reading> byVom = new(StringComparer.Ordinal);
        foreach (JsonProperty entry in explanations.RootElement.GetProperty("payload").EnumerateObject())
        {
            JsonElement winner = entry.Value.GetProperty("winner");
            byVom[entry.Value.GetProperty("vomId").GetString()!] = new Reading(entry.Value.GetProperty("type").GetString()!,
                winner.ValueKind == JsonValueKind.Object ? winner.GetProperty("ruleId").GetString() : null,
                winner.ValueKind == JsonValueKind.Object ? winner.GetProperty("state").GetString() : null);
        }

        return new Analysis(output, payload.GetProperty("width").GetInt32(), elements, byVom, candidates.RootElement.GetProperty("payload").Clone());
    }

    private static Box BoxOf(JsonElement b) => new(b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32());

    private static string Mockup(string golden, string file = "mockup.png") => Path.Combine(Synthetic, golden, file);

    private static Task<Analysis> Baseline(string golden) => Analyze($"{golden}/base", Mockup(golden));

    // Every rule file under a directory, parsed (comments allowed) with its path.
    private static IEnumerable<(string Path, JsonObject Rule)> RuleFiles(string directory) =>
        Directory.EnumerateFiles(directory, "*.rule.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(p => (p, JsonNode.Parse(File.ReadAllText(p), documentOptions: Lenient)!.AsObject()));

    // ---- Scenario 1: weights and thresholds come from the rule files -------------------------------------------------------

    [Fact]
    public async Task Every_explained_weight_is_the_one_in_its_rule_file()
    {
        Dictionary<(string Rule, string Feature), double> weights = [];
        foreach ((_, JsonObject rule) in RuleFiles(BuiltInRules))
        {
            foreach (string list in (string[])["evidence", "counterEvidence"])
            {
                foreach (JsonNode? item in rule[list]?.AsArray() ?? [])
                {
                    weights[(rule["id"]!.GetValue<string>(), item!["feature"]!.GetValue<string>())] = item["weight"]!.GetValue<double>();
                }
            }
        }

        Analysis login = await Baseline("login-basic");
        using JsonDocument explanations = JsonDocument.Parse(File.ReadAllText(Path.Combine(login.Out, "artifacts", "explanations.json")));
        int checkedItems = 0;
        foreach (JsonProperty entry in explanations.RootElement.GetProperty("payload").EnumerateObject())
        {
            JsonElement winner = entry.Value.GetProperty("winner");
            if (winner.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string rule = winner.GetProperty("ruleId").GetString()!;
            foreach (JsonElement item in winner.GetProperty("evidence").EnumerateArray().Concat(winner.GetProperty("counterEvidence").EnumerateArray()))
            {
                Assert.Equal(weights[(rule, item.GetProperty("feature").GetString()!)], item.GetProperty("weight").GetDouble(), 10);
                checkedItems++;
            }
        }

        Assert.True(checkedItems > 20, $"only {checkedItems} evidence items were explained");
    }

    [Fact]
    public async Task A_changed_weight_in_a_copied_rule_changes_that_evidence_and_the_score()
    {
        // text-input's labelAbove weight raised by 0.05 and taken from another item, so the weights still sum to 1.
        string dir = Path.Combine(Root.Value, "rules-reweighted");
        Directory.CreateDirectory(dir);
        JsonObject rule = RuleFiles(BuiltInRules).Single(r => r.Rule["id"]!.GetValue<string>() == "text-input").Rule;
        JsonArray evidence = rule["evidence"]!.AsArray();
        JsonNode label = evidence.Single(e => e!["feature"]!.GetValue<string>() == "labelAbove")!;
        JsonNode donor = evidence.First(e => e!["feature"]!.GetValue<string>() != "labelAbove" && e["weight"]!.GetValue<double>() >= 0.1)!;
        double before = label["weight"]!.GetValue<double>();
        label["weight"] = Math.Round(before + 0.05, 4);
        donor["weight"] = Math.Round(donor["weight"]!.GetValue<double>() - 0.05, 4);
        rule["version"] = "9.9.8";
        File.WriteAllText(Path.Combine(dir, "text-input.rule.json"), rule.ToJsonString());

        Analysis baseline = await Baseline("login-basic");
        Analysis reweighted = await Analyze("login-basic/reweighted", Mockup("login-basic"), 1, dir);
        Box email = new(471, 347, 340, 38);
        string vom = baseline.Elements.Where(e => e.Bounds.IoU(email) >= 0.9).OrderByDescending(e => e.Bounds.IoU(email)).First().Id;

        JsonElement Item(Analysis a, string feature) => Winner(a, vom).GetProperty("evidence").EnumerateArray().Single(x => x.GetProperty("feature").GetString() == feature);
        Assert.Equal("9.9.8", Winner(reweighted, vom).GetProperty("ruleVersion").GetString());
        Assert.Equal(before + 0.05, Item(reweighted, "labelAbove").GetProperty("weight").GetDouble(), 6);
        Assert.Equal(Item(reweighted, "labelAbove").GetProperty("value").GetDouble() * (before + 0.05), Item(reweighted, "labelAbove").GetProperty("contribution").GetDouble(), 6);
        double expectedDelta = (Item(reweighted, "labelAbove").GetProperty("value").GetDouble() - Item(reweighted, donor["feature"]!.GetValue<string>()).GetProperty("value").GetDouble()) * 0.05;
        Assert.Equal(Winner(baseline, vom).GetProperty("score").GetDouble() + expectedDelta, Winner(reweighted, vom).GetProperty("score").GetDouble(), 3);
    }

    private static JsonElement Winner(Analysis a, string vom)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(a.Out, "artifacts", "explanations.json")));
        return doc.RootElement.GetProperty("payload").EnumerateObject().Single(p => p.Value.GetProperty("vomId").GetString() == vom).Value.GetProperty("winner").Clone();
    }

    // ---- Scenario 2: a new rule, no code change, nothing else affected ------------------------------------------------------

    [Fact]
    public async Task The_extension_rule_classifies_the_star_rating_with_no_code_change()
    {
        GoldenExpectation expected = GoldenExpectation.Load(Path.Combine(Synthetic, "star-rating"));
        Box rating = expected.Controls.Single(c => c.Id == "rating").Box;

        Reading without = (await Baseline("star-rating")).At(rating) ?? throw new Xunit.Sdk.XunitException("no element at the rating's box");
        Reading with = (await Analyze("star-rating/extended", Mockup("star-rating"), 1, ExtensionRules)).At(rating)!;

        Assert.NotEqual("star-rating", without.Rule);
        // The classification is the winning reading. A type the Semantic UI Model does not define (StarRating) is kept in
        // the model as Unknown and preserved visually, with its explanation naming the rule that recognised it.
        Assert.Equal(("star-rating", "Confirmed"), (with.Rule, with.State));
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task The_extension_rule_leaves_every_other_rules_output_identical(string golden)
    {
        Analysis baseline = await Baseline(golden);
        Analysis extended = await Analyze($"{golden}/extended", Mockup(golden), 1, ExtensionRules);

        // The same elements, and per element the same candidates from every other rule, byte for byte.
        Assert.Equal(baseline.Elements, extended.Elements);
        HashSet<string> wonByExtension = [.. extended.ByVom.Where(e => e.Value.Rule == "star-rating").Select(e => e.Key)];
        Assert.Equal(Others(baseline.Candidates, wonByExtension), Others(extended.Candidates, wonByExtension));

        // Every winner is the same, apart from where the new rule wins: the rating widget, which only star-rating and
        // unknown-widget (the same widget, there expected Unknown under the built-in rules) draw.
        string[] changed = [.. baseline.ByVom.Where(b => extended.ByVom.GetValueOrDefault(b.Key) is not { } e || (e.Rule != "star-rating" && e != b.Value))
            .Select(b => $"{b.Key}: {b.Value} → {extended.ByVom.GetValueOrDefault(b.Key)}")];
        Assert.True(changed.Length == 0, $"{golden}: " + string.Join("; ", changed));
        string[] won = [.. extended.ByVom.Where(e => e.Value.Rule == "star-rating").Select(e => e.Key)];
        if (golden is "star-rating" or "unknown-widget")
        {
            Box rating = GoldenExpectation.Load(Path.Combine(Synthetic, golden)).Controls.Single(c => c.Id == "rating").Box;
            Assert.Equal([extended.Elements.Where(e => e.Bounds.IoU(rating) >= 0.7).OrderByDescending(e => e.Bounds.IoU(rating)).First().Id], won);
        }
        else
        {
            Assert.Empty(won);
        }
    }

    // Each element's candidates, without the extension rule's, serialised.
    private static string Others(JsonElement candidates, IReadOnlySet<string> wonByExtension)
    {
        // byElement: each VOM id → its candidates, one per rule that produced one. Where the new rule wins, the other candidates'
        // decision reasons (ambiguousWith, nonInteractivePreferred: how they fared against the winner) change with the winner,
        // as the winner itself does; their scores and evidence must still be identical.
        JsonNode node = JsonNode.Parse(candidates.GetRawText())!;
        foreach ((string vom, JsonNode? value) in node["byElement"]!.AsObject())
        {
            JsonArray list = value!.AsArray();
            foreach (JsonNode? c in list.Where(c => c!["ruleId"]!.GetValue<string>() == "star-rating").ToList())
            {
                list.Remove(c);
            }

            if (wonByExtension.Contains(vom))
            {
                foreach (JsonNode? c in list)
                {
                    c!["reasons"] = new JsonArray();
                }
            }
        }

        return node.ToJsonString();
    }

    // ---- Scenario 3: resolution independence --------------------------------------------------------------------------------

    [Fact]
    public async Task The_same_controls_at_1x_and_2x_get_the_same_classifications()
    {
        GoldenExpectation expected = GoldenExpectation.Load(Path.Combine(Synthetic, "controls-gallery"));
        Analysis one = await Baseline("controls-gallery");
        Analysis two = await Analyze("controls-gallery/2x", Mockup("controls-gallery", "mockup@2x.png"), 2);
        double scale = two.Width / (double)one.Width;
        Assert.Equal(2, scale);

        string[] differ = [.. expected.Controls.Select(c => (c, One: one.At(c.Box), Two: two.At(c.Box, scale)))
            .Where(x => x.One is not null && x.Two is not null && (x.One.Type, x.One.Rule) != (x.Two.Type, x.Two.Rule))
            .Select(x => $"{x.c.Id}: 1× {x.One} vs 2× {x.Two}")];
        Assert.True(differ.Length == 0, string.Join("; ", differ));
        Assert.True(expected.Controls.Count(c => one.At(c.Box) is not null && two.At(c.Box, scale) is not null) >= expected.Controls.Count * 3 / 4,
            "most expected controls are found at both resolutions");
    }

    // ---- Scenario 4: absolute-px features are secondary evidence only --------------------------------------------------------

    // The secondaryOnly marker of T180: the extractors whose measurement is in absolute pixels.
    private static IReadOnlySet<string> SecondaryOnly()
    {
        PropertyInfo? marker = typeof(IFeatureExtractor).GetProperty("SecondaryOnly");
        Assert.True(marker is not null, "IFeatureExtractor has no SecondaryOnly marker yet (tasks.md T180)");
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (Type t in typeof(IFeatureExtractor).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false, IsPublic: true } && typeof(IFeatureExtractor).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null))
        {
            IFeatureExtractor extractor = (IFeatureExtractor)Activator.CreateInstance(t)!;
            if ((bool)marker!.GetValue(extractor)!)
            {
                names.Add(extractor.Name);
            }
        }

        Assert.NotEmpty(names);
        return names;
    }

    [Fact]
    public void No_rule_requires_an_absolute_px_feature_or_weighs_one_above_0_15()
    {
        IReadOnlySet<string> secondary = SecondaryOnly();
        List<string> misuse = [];
        foreach ((string path, JsonObject rule) in RuleFiles(BuiltInRules))
        {
            string id = rule["id"]!.GetValue<string>();
            misuse.AddRange((rule["requires"]?.AsArray() ?? []).Select(r => r!["feature"]!.GetValue<string>()).Where(secondary.Contains).Select(f => $"{id} requires {f}"));
            misuse.AddRange((rule["evidence"]?.AsArray() ?? []).Where(e => secondary.Contains(e!["feature"]!.GetValue<string>()) && e["weight"]!.GetValue<double>() > 0.15)
                .Select(e => $"{id} weighs {e!["feature"]} {e["weight"]}"));
        }

        Assert.True(misuse.Count == 0, string.Join("; ", misuse));
    }

    private static readonly Lazy<string> StrippedRules = new(() =>
    {
        IReadOnlySet<string> secondary = SecondaryOnly();
        string dir = Path.Combine(Root.Value, "rules-no-absolute-px");
        Directory.CreateDirectory(dir);
        foreach ((string path, JsonObject rule) in RuleFiles(BuiltInRules))
        {
            foreach (string list in (string[])["evidence", "counterEvidence"])
            {
                if (rule[list] is JsonArray items)
                {
                    foreach (JsonNode? item in items.Where(i => secondary.Contains(i!["feature"]!.GetValue<string>())).ToList())
                    {
                        items.Remove(item);
                    }
                }
            }

            if (rule["evidence"] is JsonArray { Count: > 0 })   // a rule left with no evidence keeps the built-in one
            {
                File.WriteAllText(Path.Combine(dir, Path.GetFileName(path)), rule.ToJsonString());
            }
        }

        return dir;
    });

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task Removing_the_absolute_px_features_changes_no_winner(string golden)
    {
        Analysis baseline = await Baseline(golden);
        Analysis stripped = await Analyze($"{golden}/no-absolute-px", Mockup(golden), 1, StrippedRules.Value);

        string[] changed = [.. baseline.ByVom.Where(b => stripped.ByVom.GetValueOrDefault(b.Key)?.Rule != b.Value.Rule)
            .Select(b => $"{b.Key}: {b.Value.Rule ?? "none"} → {stripped.ByVom.GetValueOrDefault(b.Key)?.Rule ?? "none"}")];
        Assert.True(changed.Length == 0, $"{golden}: " + string.Join("; ", changed));
    }

    // ---- Scenario 5: tolerance ranges ----------------------------------------------------------------------------------------

    [GeneratedRegex(@"(?<prop>width|height): (?<n>\d+)px;")]
    private static partial Regex Size();

    [Theory]
    [InlineData("login-basic", 1)]
    [InlineData("login-basic", -1)]
    [InlineData("form-card", 1)]
    [InlineData("form-card", -1)]
    public async Task Every_control_grown_or_shrunk_by_a_pixel_keeps_its_classification(string golden, int delta)
    {
        // Every element of the fixture one px wider and taller (or narrower and shorter), rendered with the pinned browser.
        string fixture = Path.Combine(Root.Value, $"{golden}-{(delta > 0 ? "grown" : "shrunk")}.html");
        File.WriteAllText(fixture, Size().Replace(File.ReadAllText(Path.Combine(Synthetic, golden, "fixture.html")),
            m => $"{m.Groups["prop"].Value}: {int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture) + delta}px;"));
        string png = Path.ChangeExtension(fixture, ".png");
        StringWriter stdout = new(), stderr = new();
        Assert.Equal(0, await new CliApp(CliApp.DefaultHandlers).RunAsync(["golden", "render", fixture, "--out", png], stdout, stderr));

        GoldenExpectation expected = GoldenExpectation.Load(Path.Combine(Synthetic, golden));
        Analysis baseline = await Baseline(golden);
        Analysis perturbed = await Analyze($"{golden}/{delta}", png);

        string[] differ = [.. expected.Controls.Select(c => (c, Base: baseline.At(c.Box), Moved: perturbed.At(c.Box)))
            .Where(x => x.Base is not null && (x.Moved is null || (x.Base.Type, x.Base.Rule) != (x.Moved.Type, x.Moved.Rule)))
            .Select(x => $"{x.c.Id}: {x.Base} → {x.Moved?.ToString() ?? "not found"}")];
        Assert.True(differ.Length == 0, $"{golden} {delta:+0;-0} px: " + string.Join("; ", differ));
    }
}
