using System.Globalization;
using System.Text.Json.Nodes;
using Uxc.Cli.CommandLine;
using Uxc.Cli.Output;
using Uxc.Cli.Pipeline;
using Uxc.Core.Errors;
using Uxc.Grammar.Rules;

namespace Uxc.Cli.Commands;

/// <summary>
/// <c>uxc rules list [--rules &lt;dir&gt;]...</c> and <c>uxc rules validate &lt;dir|file&gt;...</c> (contracts/cli.md §6;
/// tasks.md T178; spec US13).
/// </summary>
/// <remarks>
/// <para>
/// <b>list</b> loads the built-in rules and each <c>--rules</c> directory in order, as a compile does, and prints every
/// effective rule once by id: id, version, target, kind and the directory it came from, then a count. A later directory
/// overriding an id is a warning naming both files. <c>--json</c> adds each file and the rule-set digest.
/// </para>
/// <para>
/// <b>validate</b> reads every <c>*.rule.json</c> under the given directories and the given files, and checks them with
/// <see cref="RuleValidator"/> against the feature-extractor registry. Every problem is collected — structural ones
/// (unknown property, wrong type, malformed JSON) and validator ones (file, rule, field) — and reported together, one per
/// line, as an invalid request (exit 4). Each argument counts as its own rule directory, so duplicate ids are errors only
/// within one. Weight sums below 1 are warnings.
/// </para>
/// </remarks>
public sealed class RulesCommand : ICommandHandler
{
    private readonly bool _validate;
    private readonly Func<UxcHome> _home;

    private RulesCommand(bool validate, Func<UxcHome>? home)
    {
        _validate = validate;
        _home = home ?? UxcHome.Locate;
    }

    /// <summary><c>uxc rules list</c>; <paramref name="home"/> locates the built-in rules (default: the installation).</summary>
    public static RulesCommand List(Func<UxcHome>? home = null) => new(validate: false, home);

    /// <summary><c>uxc rules validate</c>.</summary>
    public static RulesCommand Validate() => new(validate: true, home: null);

    /// <inheritdoc />
    public Task<CommandResult> ExecuteAsync(ParsedCommand command, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(command);
        return Task.FromResult(_validate ? ValidatePaths(command.Arguments("path")) : ListRules(command.Values("rules")));
    }

    private CommandResult ListRules(IReadOnlyList<string> extra)
    {
        string[] directories = [_home().Rules, .. extra];
        RuleSet set = new RuleLoader().Load(directories);
        string DirectoryOf(LoadedRule r) => Path.GetFullPath(directories[r.DirectoryIndex]).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        static string Kind(GrammarRule r) => r.Kind.ToString().ToLowerInvariant();

        List<string> lines = [.. set.Rules.Select(r => $"{r.Rule.Id}  {r.Rule.Version}  {r.Rule.Target}  {Kind(r.Rule)}  {DirectoryOf(r)}")];
        lines.Add(string.Create(CultureInfo.InvariantCulture,
            $"{set.Rules.Count} {(set.Rules.Count == 1 ? "rule" : "rules")} from {directories.Length} {(directories.Length == 1 ? "directory" : "directories")}."));
        JsonObject data = new()
        {
            ["rules"] = new JsonArray([.. set.Rules.Select(r => (JsonNode)new JsonObject
            {
                ["id"] = r.Rule.Id,
                ["version"] = r.Rule.Version,
                ["target"] = r.Rule.Target,
                ["kind"] = Kind(r.Rule),
                ["directory"] = DirectoryOf(r),
                ["file"] = r.Path,
            })]),
            ["digest"] = set.Digest,
        };
        return new CommandResult { Lines = lines, Data = data, Warnings = [.. set.Warnings.Select(w => w.Message)] };
    }

    private static CommandResult ValidatePaths(IReadOnlyList<string> paths)
    {
        // Each argument: a directory (searched recursively) or a single *.rule.json file.
        List<(string File, int Index)> files = [];
        for (int i = 0; i < paths.Count; i++)
        {
            string path = paths[i];
            if (Directory.Exists(path))
            {
                string root = Path.GetFullPath(path);
                files.AddRange(Directory.EnumerateFiles(root, "*" + RuleLoader.Suffix, SearchOption.AllDirectories)
                    .OrderBy(f => Path.GetRelativePath(root, f).Replace('\\', '/'), StringComparer.Ordinal).Select(f => (f, i)));
            }
            else if (File.Exists(path) && path.EndsWith(RuleLoader.Suffix, StringComparison.OrdinalIgnoreCase))
            {
                files.Add((Path.GetFullPath(path), i));
            }
            else
            {
                throw new UxcRefusal(ExitCode.InvalidRequest,
                    File.Exists(path) ? $"'{path}' is not a rule file (*{RuleLoader.Suffix})" : $"'{path}' does not exist",
                    $"rule directories or *{RuleLoader.Suffix} files", "pass a rules directory such as rules/, or a rule file");
            }
        }

        // Structural problems first (the file cannot be read as a rule), then the validator's.
        List<string> errors = [];
        List<LoadedRule> loaded = [];
        foreach ((string file, int index) in files)
        {
            try
            {
                loaded.Add(new LoadedRule(RuleLoader.Read(file), file, index));
            }
            catch (RuleRefusedException e)
            {
                errors.Add(e.Message);
            }
        }

        RuleSet set = new(loaded, loaded, [], string.Empty);
        RuleValidator validator = RuleValidator.For(CompilePipeline.BuiltInFeatures());
        errors.AddRange(validator.Validate(set).Select(e => e.ToString()));
        if (errors.Count > 0)
        {
            throw new UxcRefusal(ExitCode.InvalidRequest,
                string.Create(CultureInfo.InvariantCulture, $"{errors.Count} rule {(errors.Count == 1 ? "error" : "errors")}:\n") + string.Join("\n", errors) + "\n",
                "rules satisfying rules/grammar-rule.schema.json, 0 < probable < confirmed ≤ 1, weights in [0, 1] summing to at most 1, registered feature names and unique ids",
                "correct each listed field and validate again");
        }

        return new CommandResult
        {
            Lines = [string.Create(CultureInfo.InvariantCulture,
                $"Valid: {files.Count} rule {(files.Count == 1 ? "file" : "files")} in {paths.Count} {(paths.Count == 1 ? "path" : "paths")}.")],
            Data = new JsonObject { ["files"] = files.Count, ["paths"] = paths.Count, ["valid"] = true },
            Warnings = [.. validator.Warnings(set).Select(w => w.Message)],
        };
    }
}
