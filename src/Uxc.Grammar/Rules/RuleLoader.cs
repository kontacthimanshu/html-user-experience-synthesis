using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Uxc.Core.Errors;
using Uxc.Core.Run;

namespace Uxc.Grammar.Rules;

/// <summary>A rule file that could not be read as a rule (exit 4): it names the file and the offending field.</summary>
public sealed class RuleRefusedException : UxcRefusal
{
    /// <summary>Creates the refusal for <paramref name="path"/>.</summary>
    public RuleRefusedException(string path, string found, string required, string instead, Exception? inner = null)
        : base(ExitCode.InvalidRequest, found, required, instead, $"Rule file '{path}' refused.", inner)
    {
        File = path;
    }

    /// <summary>The refused file or directory.</summary>
    public string File { get; }
}

/// <summary>A rule and where it came from.</summary>
/// <param name="Rule">The rule.</param>
/// <param name="Path">The full path of the file it was read from.</param>
/// <param name="DirectoryIndex">The position of its directory in the load order (0 = built-in).</param>
public sealed record LoadedRule(GrammarRule Rule, string Path, int DirectoryIndex);

/// <summary>A reported but non-fatal finding while loading, such as an override.</summary>
/// <param name="RuleId">The rule concerned.</param>
/// <param name="Message">What happened.</param>
public sealed record RuleWarning(string RuleId, string Message);

/// <summary>The effective rule set.</summary>
/// <param name="Rules">The effective rules (one per id, the last loaded wins), ordered by id ordinal.</param>
/// <param name="Loaded">Every rule file read, in load order (for validation of duplicates).</param>
/// <param name="Warnings">Overrides and other findings, in load order.</param>
/// <param name="Digest">The canonical digest of the effective rules (<see cref="RuleSetDigest"/>; recorded in the run manifest).</param>
public sealed record RuleSet(IReadOnlyList<LoadedRule> Rules, IReadOnlyList<LoadedRule> Loaded, IReadOnlyList<RuleWarning> Warnings, string Digest);

/// <summary>
/// Loads <c>*.rule.json</c> files from ordered directories (research R-007; contracts/cli.md <c>--rules</c>; tasks.md T039).
/// </summary>
/// <remarks>
/// <para>
/// Each directory is searched recursively for <c>*.rule.json</c>, in ordinal order of the relative path, so loading
/// is deterministic; other files (the schema, vocabularies, READMEs) are ignored. Comments and trailing commas are
/// allowed. Unknown properties at any depth, wrong types, unknown enum values and missing required fields refuse
/// the file with exit 4, naming the file and the JSON path. Semantic checks (threshold order, weights, feature
/// names, duplicate ids, schema patterns and ranges) belong to <c>RuleValidator</c> (T040).
/// </para>
/// <para>
/// A rule whose id was already loaded from an earlier directory replaces it, with a warning naming both files.
/// The rule set's digest (<see cref="RuleSetDigest"/>) covers each effective rule's parsed content, not its location,
/// comments or formatting.
/// </para>
/// </remarks>
public sealed class RuleLoader
{
    /// <summary>The rule file suffix.</summary>
    public const string Suffix = ".rule.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) },
    };

    /// <summary>Loads the rule directories in order (built-in first, then each <c>--rules</c> directory).</summary>
    /// <exception cref="RuleRefusedException">A directory is missing or a rule file is structurally invalid.</exception>
    public RuleSet Load(IReadOnlyList<string> directories)
    {
        ArgumentNullException.ThrowIfNull(directories);

        List<LoadedRule> loaded = [];
        List<RuleWarning> warnings = [];
        Dictionary<string, LoadedRule> effective = new(StringComparer.Ordinal);
        for (int d = 0; d < directories.Count; d++)
        {
            string directory = directories[d];
            if (!Directory.Exists(directory))
            {
                throw new RuleRefusedException(directory, $"the rule directory '{directory}' does not exist",
                    "an existing directory of *.rule.json files", "check the --rules path");
            }

            string root = Path.GetFullPath(directory);
            string[] files = [.. Directory.EnumerateFiles(root, "*" + Suffix, SearchOption.AllDirectories)
                .OrderBy(f => Path.GetRelativePath(root, f).Replace('\\', '/'), StringComparer.Ordinal)];
            foreach (string file in files)
            {
                LoadedRule rule = new(Read(file), file, d);
                loaded.Add(rule);
                if (effective.TryGetValue(rule.Rule.Id, out LoadedRule? earlier) && earlier.DirectoryIndex < d)
                {
                    warnings.Add(new RuleWarning(rule.Rule.Id,
                        $"Rule '{rule.Rule.Id}' from '{earlier.Path}' is overridden by '{rule.Path}' (a later rule directory)."));
                }

                effective[rule.Rule.Id] = rule;
            }
        }

        LoadedRule[] rules = [.. effective.Values.OrderBy(r => r.Rule.Id, StringComparer.Ordinal)];
        return new RuleSet(rules, loaded, warnings, RuleSetDigest.Of(rules.Select(r => r.Rule)));
    }

    /// <summary>Reads one rule file.</summary>
    /// <exception cref="RuleRefusedException">The file is unreadable or structurally invalid.</exception>
    public static GrammarRule Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new RuleRefusedException(path, "the file could not be read: " + e.Message, "a readable rule file", "check the file", e);
        }

        try
        {
            return JsonSerializer.Deserialize<GrammarRule>(json, Options)
                ?? throw new RuleRefusedException(path, "the document is 'null'", "a rule object", "write the rule as a JSON object");
        }
        catch (JsonException e)
        {
            string at = string.IsNullOrEmpty(e.Path) ? string.Empty : $" at {e.Path}";
            throw new RuleRefusedException(path, $"invalid rule JSON{at}: {e.Message.TrimEnd('.')}",
                "a rule matching rules/grammar-rule.schema.json (known properties only, required fields present, documented types and values)",
                "correct the reported field; run 'uxc rules validate' to check a rule directory", e);
        }
    }
}
