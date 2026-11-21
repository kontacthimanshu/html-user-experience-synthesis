using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Uxc.Cli;
using Uxc.Core.Errors;
using Uxc.Testing;

namespace Uxc.Contract.Tests;

// `uxc rules list` and `uxc rules validate` against contracts/cli.md §6 (tasks.md T177), written first for T178:
//
//   list      every effective rule once, sorted by id, as "<id>  <version>  <target>  <kind>  <directory>", then a count line;
//             a later --rules directory overrides the same id (the later rule listed, a warning on stderr naming both
//             files); --json lists { id, version, target, kind, directory, file } and the rule-set digest.
//   validate  directories and single files; exit 0 with "Valid: N rule file(s)" when valid (weight-sum warnings on stderr),
//             else exit 4 with every error on stderr naming its file, rule and field (structural errors: the file and the
//             JSON path), and nothing on stdout.
//
// Carries the trait Story=US13 (all pass since T178); run the rest with --filter "Story!=US13".
[Trait("Story", "US13")]
public sealed partial class RulesCommandContractTests : IDisposable
{
    private static readonly string BuiltIn = Path.Combine(TestPaths.RepositoryRoot, "rules");
    private static readonly string Extension = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "rules");
    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-rules-contract-" + Guid.NewGuid().ToString("N"));

    public RulesCommandContractTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static async Task<(int Exit, string Out, string Err)> Run(params string[] args)
    {
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["rules", .. args], stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    private static string[] Lines(string text) => [.. text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0)];

    private static string[] BuiltInIds() => [.. Directory.EnumerateFiles(BuiltIn, "*.rule.json", SearchOption.AllDirectories)
        .Select(f => Path.GetFileName(f)[..^".rule.json".Length]).Order(StringComparer.Ordinal)];

    private static JsonObject TextInput() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(BuiltIn, "controls", "text-input.rule.json")), documentOptions: Lenient)!.AsObject();

    // A rule written to <dir>/<file> (directories created).
    private static string Write(string dir, string file, JsonNode rule)
    {
        string path = Path.Combine(dir, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, rule.ToJsonString());
        return path;
    }

    // ---- rules list -------------------------------------------------------------------------------------------------------

    [GeneratedRegex(@"^(?<id>[a-z][a-z0-9-]*)  (?<version>\d+\.\d+\.\d+)  (?<target>[A-Za-z]+)  (?<kind>control|container|text|media)  (?<dir>\S.*)$")]
    private static partial Regex ListLine();

    [Fact]
    public async Task List_shows_every_built_in_rule_once_sorted_by_id_with_its_version_target_kind_and_directory()
    {
        (int exit, string stdout, string stderr) = await Run("list");
        Assert.True(exit == 0, stderr);

        string[] lines = Lines(stdout);
        Match[] rows = [.. lines.Select(l => ListLine().Match(l)).Where(m => m.Success)];
        Assert.Equal(BuiltInIds(), rows.Select(m => m.Groups["id"].Value));
        Assert.All(rows, m => Assert.Equal(Path.GetFullPath(BuiltIn).TrimEnd(Path.DirectorySeparatorChar), m.Groups["dir"].Value.TrimEnd(Path.DirectorySeparatorChar)));

        Match textInput = rows.Single(m => m.Groups["id"].Value == "text-input");
        Assert.Equal(("TextInput", "control", TextInput()["version"]!.GetValue<string>()), (textInput.Groups["target"].Value, textInput.Groups["kind"].Value, textInput.Groups["version"].Value));
        Assert.Equal(("Card", "container"), (rows.Single(m => m.Groups["id"].Value == "card").Groups["target"].Value, rows.Single(m => m.Groups["id"].Value == "card").Groups["kind"].Value));
        Assert.Matches(@"^\d+ rules? from 1 director(y|ies)\.$", lines[^1]);
    }

    [Fact]
    public async Task A_later_directory_adds_rules_and_overrides_the_same_id_with_a_warning()
    {
        JsonObject copy = TextInput();
        copy["version"] = "9.9.9";
        string overriding = Write(Path.Combine(_root, "extra"), "text-input.rule.json", copy);

        (int exit, string stdout, string stderr) = await Run("list", "--rules", Extension, "--rules", Path.Combine(_root, "extra"));
        Assert.True(exit == 0, stderr);

        Match[] rows = [.. Lines(stdout).Select(l => ListLine().Match(l)).Where(m => m.Success)];
        Assert.Equal(BuiltInIds().Append("star-rating").Order(StringComparer.Ordinal), rows.Select(m => m.Groups["id"].Value));
        Match textInput = rows.Single(m => m.Groups["id"].Value == "text-input");
        Assert.Equal("9.9.9", textInput.Groups["version"].Value);
        Assert.Equal(Path.GetFullPath(Path.Combine(_root, "extra")), textInput.Groups["dir"].Value.TrimEnd(Path.DirectorySeparatorChar));
        Assert.Equal(Path.GetFullPath(Extension), rows.Single(m => m.Groups["id"].Value == "star-rating").Groups["dir"].Value.TrimEnd(Path.DirectorySeparatorChar));

        // The override is a warning on stderr naming the rule and both files.
        string warning = Lines(stderr).Single(l => l.Contains("text-input", StringComparison.Ordinal));
        Assert.StartsWith("uxc: warning:", warning, StringComparison.Ordinal);
        Assert.Contains(overriding, warning, StringComparison.Ordinal);
        Assert.Contains(Path.Combine("controls", "text-input.rule.json"), warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_json_reports_each_rule_and_the_rule_set_digest()
    {
        (int exit, string stdout, string stderr) = await Run("list", "--rules", Extension, "--json");
        Assert.True(exit == 0, stderr);

        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.Equal(("rules list", "accepted"), (doc.RootElement.GetProperty("command").GetString(), doc.RootElement.GetProperty("status").GetString()));
        JsonElement data = doc.RootElement.GetProperty("data");
        JsonElement[] rules = [.. data.GetProperty("rules").EnumerateArray()];
        Assert.Equal(BuiltInIds().Append("star-rating").Order(StringComparer.Ordinal), rules.Select(r => r.GetProperty("id").GetString()));
        JsonElement star = rules.Single(r => r.GetProperty("id").GetString() == "star-rating");
        Assert.Equal(("1.0.0", "StarRating", "control"), (star.GetProperty("version").GetString(), star.GetProperty("target").GetString(), star.GetProperty("kind").GetString()));
        Assert.Equal(Path.GetFullPath(Path.Combine(Extension, "star-rating.rule.json")), star.GetProperty("file").GetString());
        Assert.Equal(Path.GetFullPath(Extension), star.GetProperty("directory").GetString()!.TrimEnd(Path.DirectorySeparatorChar));
        Assert.Matches("^sha256:[0-9a-f]{64}$", data.GetProperty("digest").GetString()!);
    }

    [Fact]
    public async Task The_listed_digest_is_the_one_a_run_records()
    {
        // T179: the rule-set digest `rules list` reports is run-manifest.json's digests.rules for the same rules.
        (_, string json, _) = await Run("list", "--rules", Extension, "--json");
        using JsonDocument listed = JsonDocument.Parse(json);
        string output = Path.Combine(_root, "analyzed");
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(
            ["analyze", Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "star-rating", "mockup.png"), "--out", output, "--rules", Extension], stdout, stderr);
        Assert.True(exit == 0, stderr.ToString());
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "artifacts", "run-manifest.json")));

        Assert.Equal(listed.RootElement.GetProperty("data").GetProperty("digest").GetString(),
            manifest.RootElement.GetProperty("payload").GetProperty("digests").GetProperty("rules").GetString());
    }

    [Fact]
    public async Task A_missing_rule_directory_is_an_invalid_request()
    {
        string missing = Path.Combine(_root, "nope");
        (int exit, string stdout, string stderr) = await Run("list", "--rules", missing);

        Assert.Equal((int)ExitCode.InvalidRequest, exit);
        Assert.Empty(stdout);
        Assert.Contains(missing, stderr, StringComparison.Ordinal);
    }

    // ---- rules validate ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Valid_directories_and_files_exit_0()
    {
        foreach (string[] paths in new[] { new[] { BuiltIn }, [Extension], [Path.Combine(Extension, "star-rating.rule.json")], [BuiltIn, Extension] })
        {
            (int exit, string stdout, string stderr) = await Run(["validate", .. paths]);
            Assert.True(exit == 0, $"{string.Join(' ', paths)}: {stderr}");
            Assert.Matches(@"^Valid: \d+ rule files?", Lines(stdout)[^1]);
        }

        (_, string all, _) = await Run("validate", BuiltIn);
        Assert.Contains($"Valid: {BuiltInIds().Length} rule files", all, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_weight_sum_below_one_is_a_warning_not_an_error()
    {
        JsonObject rule = TextInput();
        JsonNode first = rule["evidence"]![0]!;
        first["weight"] = Math.Round(first["weight"]!.GetValue<double>() - 0.05, 4);
        string path = Write(_root, "text-input.rule.json", rule);

        (int exit, string stdout, string stderr) = await Run("validate", path);

        Assert.Equal(0, exit);
        Assert.Contains("uxc: warning:", stderr, StringComparison.Ordinal);
        Assert.Contains("text-input", stderr, StringComparison.Ordinal);
        Assert.StartsWith("Valid: 1 rule file", Lines(stdout)[^1], StringComparison.Ordinal);
    }

    // Each validator error: a mutation of text-input, the field it must name.
    public static TheoryData<string, string> Errors() => new()
    {
        { "unknown-feature", "evidence[0].feature" },
        { "weight-out-of-range", "evidence[0].weight" },
        { "thresholds-out-of-order", "thresholds" },
        { "confirmed-above-one", "thresholds.confirmed" },
        { "margin-too-large", "thresholds.ambiguityMargin" },
        { "bad-version", "version" },
        { "blank-target", "target" },
        { "empty-applies-to", "appliesTo" },
        { "weights-above-one", "evidence" },
        { "bad-min", "requires[0].min" },
        { "file-name-mismatch", "id" },
        { "bad-id", "id" },
    };

    private static (string File, JsonObject Rule) Mutate(string name)
    {
        JsonObject r = TextInput();
        JsonNode e0 = r["evidence"]![0]!;
        string file = "text-input.rule.json";
        switch (name)
        {
            case "unknown-feature": e0["feature"] = "noSuchFeature"; break;
            case "weight-out-of-range": e0["weight"] = 1.5; break;
            case "thresholds-out-of-order": r["thresholds"]!["probable"] = 0.9; r["thresholds"]!["confirmed"] = 0.8; break;
            case "confirmed-above-one": r["thresholds"]!["confirmed"] = 1.2; break;
            case "margin-too-large": r["thresholds"]!["ambiguityMargin"] = 0.7; break;
            case "bad-version": r["version"] = "1.2"; break;
            case "blank-target": r["target"] = " "; break;
            case "empty-applies-to": r["appliesTo"] = new JsonArray(); break;
            case "weights-above-one": e0["weight"] = 0.9; break;
            case "bad-min": r["requires"] = new JsonArray(new JsonObject { ["feature"] = "rectangleLike", ["min"] = 2 }); break;
            case "file-name-mismatch": file = "text-field.rule.json"; break;
            case "bad-id": r["id"] = "Text_Input"; file = "Text_Input.rule.json"; break;
            default: throw new ArgumentOutOfRangeException(nameof(name), name, null);
        }

        return (file, r);
    }

    [Theory]
    [MemberData(nameof(Errors))]
    public async Task Each_validator_error_exits_4_naming_the_file_rule_and_field(string mutation, string field)
    {
        (string file, JsonObject rule) = Mutate(mutation);
        string path = Write(Path.Combine(_root, mutation), file, rule);

        (int exit, string stdout, string stderr) = await Run("validate", Path.Combine(_root, mutation));

        Assert.Equal((int)ExitCode.InvalidRequest, exit);
        Assert.Empty(stdout);
        string line = Lines(stderr).FirstOrDefault(l => l.Contains(path, StringComparison.Ordinal) && l.Contains(field, StringComparison.Ordinal))
            ?? throw new Xunit.Sdk.XunitException($"no stderr line names {path} and {field}:\n{stderr}");
        Assert.Contains($"'{rule["id"]!.GetValue<string>()}'", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_duplicate_id_in_one_directory_is_an_error_naming_both_files()
    {
        string first = Write(Path.Combine(_root, "dup"), Path.Combine("a", "text-input.rule.json"), TextInput());
        string second = Write(Path.Combine(_root, "dup"), Path.Combine("b", "text-input.rule.json"), TextInput());

        (int exit, _, string stderr) = await Run("validate", Path.Combine(_root, "dup"));

        Assert.Equal((int)ExitCode.InvalidRequest, exit);
        string line = Lines(stderr).Single(l => l.Contains("duplicate id", StringComparison.Ordinal));
        Assert.Contains(second, line, StringComparison.Ordinal);
        Assert.Contains(first, line, StringComparison.Ordinal);
        Assert.Contains("id", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_error_is_listed_not_just_the_first()
    {
        // Seven broken rules in one directory: each error is on stderr, one per line.
        string dir = Path.Combine(_root, "many");
        string[] mutations = ["unknown-feature", "weight-out-of-range", "thresholds-out-of-order", "bad-version", "blank-target", "empty-applies-to", "bad-min"];
        List<string> paths = [];
        foreach (string m in mutations)
        {
            (string file, JsonObject rule) = Mutate(m);
            paths.Add(Write(Path.Combine(dir, m), file, rule));
        }

        (int exit, _, string stderr) = await Run("validate", dir);

        Assert.Equal((int)ExitCode.InvalidRequest, exit);
        Assert.All(paths, p => Assert.Contains(Lines(stderr), l => l.Contains(p, StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("unknown-property", "{ \"id\": \"text-input\", \"colour\": \"red\" }", "colour")]
    [InlineData("malformed", "{ \"id\": \"text-input\", ", "text-input.rule.json")]
    [InlineData("wrong-type", "{ \"id\": \"text-input\", \"version\": 1 }", "version")]
    public async Task A_structurally_invalid_file_exits_4_naming_the_file_and_where(string name, string json, string where)
    {
        string path = Path.Combine(_root, name, "text-input.rule.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);

        (int exit, string stdout, string stderr) = await Run("validate", path);

        Assert.Equal((int)ExitCode.InvalidRequest, exit);
        Assert.Empty(stdout);
        Assert.Contains(path, stderr, StringComparison.Ordinal);
        Assert.Contains(where, stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_path_or_a_non_rule_file_is_an_invalid_request()
    {
        string missing = Path.Combine(_root, "missing.rule.json");
        string other = Path.Combine(_root, "notes.txt");
        File.WriteAllText(other, "not a rule");

        foreach (string path in new[] { missing, other })
        {
            (int exit, string stdout, string stderr) = await Run("validate", path);
            Assert.Equal((int)ExitCode.InvalidRequest, exit);
            Assert.Empty(stdout);
            Assert.Contains(path, stderr, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Compile_refuses_an_invalid_extra_rule_as_validate_reports_it()
    {
        // The same check runs when rules are loaded for a compile: exit 4 naming the file and field, before any output.
        (string file, JsonObject rule) = Mutate("unknown-feature");
        string path = Write(Path.Combine(_root, "compile-rules"), file, rule);
        string output = Path.Combine(_root, "compiled");
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(
            ["generate", "--internals", Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic", "mockup.png"), "--out", output, "--no-validate", "--rules", Path.Combine(_root, "compile-rules")],
            stdout, stderr);

        Assert.Equal((int)ExitCode.InvalidRequest, exit);
        Assert.Contains(path, stderr.ToString(), StringComparison.Ordinal);
        Assert.Contains("evidence[0].feature", stderr.ToString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(output));
    }

    [Fact]
    public async Task Validate_json_reports_one_object_with_the_errors()
    {
        (string file, JsonObject rule) = Mutate("unknown-feature");
        string path = Write(Path.Combine(_root, "json"), file, rule);

        (int exit, string stdout, _) = await Run("validate", Path.Combine(_root, "json"), "--json");

        Assert.Equal((int)ExitCode.InvalidRequest, exit);
        using JsonDocument doc = JsonDocument.Parse(stdout);
        Assert.Equal("error", doc.RootElement.GetProperty("status").GetString());
        string message = doc.RootElement.GetProperty("error").GetProperty("message").GetString()!;
        Assert.Contains(path, message, StringComparison.Ordinal);
        Assert.Contains("evidence[0].feature", message, StringComparison.Ordinal);
    }
}
