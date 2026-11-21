using System.Globalization;
using System.Text.Json;
using Uxc.Cli.CommandLine;
using Uxc.Cli.Output;
using Uxc.Core.Errors;

namespace Uxc.Cli.Commands;

/// <summary>
/// <c>uxc explain &lt;run-dir&gt; (--element &lt;id&gt; | --at &lt;x&gt;,&lt;y&gt;) [--all-candidates] [--json]</c> (contracts/cli.md §5;
/// tasks.md T172; spec US12): prints one element's entry of the run's <c>explanations.json</c>. <c>--element</c> takes a
/// <c>sem:</c> id, the <c>vom:</c> id it was built from, or a <c>px:</c> source region that ends in it; <c>--at</c> takes the
/// top-most explained element at a point (the deepest in the VOM, then the smallest). With <c>--json</c> the entry itself is
/// printed. An unknown id or a point outside the image or on no explained element is an invalid request (exit 4).
/// </summary>
public sealed class ExplainCommand : ICommandHandler
{
    /// <inheritdoc />
    public Task<CommandResult> ExecuteAsync(ParsedCommand command, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(command);
        string run = command.Argument("run-dir")!;
        Dictionary<string, JsonElement> entries = Payload(run, "explanations.json").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.Ordinal);

        string sem = command.Value("at") is string at ? At(run, at, entries) : Resolve(command.Value("element")!, entries);
        JsonElement entry = entries[sem];
        return Task.FromResult(new CommandResult { Lines = Human(sem, entry, command.Flag("all-candidates")), RawJson = entry.GetRawText() });
    }

    /// <summary>The human report of <paramref name="entry"/> (the cli.md §5 layout).</summary>
    public static IReadOnlyList<string> Human(string sem, JsonElement entry, bool allCandidates)
    {
        string F(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);
        JsonElement winner = entry.GetProperty("winner");
        bool won = winner.ValueKind == JsonValueKind.Object;
        List<string> lines =
        [
            won
                ? $"{entry.GetProperty("vomId").GetString()}  →  {sem}  Classified as: {entry.GetProperty("type").GetString()}   Confidence: {F(winner.GetProperty("score").GetDouble())} ({winner.GetProperty("state").GetString()})"
                : $"{entry.GetProperty("vomId").GetString()}  →  {sem}  Classified as: {entry.GetProperty("type").GetString()}   Confidence: {F(0)} (Unknown)",
            won ? $"rule: {winner.GetProperty("ruleId").GetString()}@{winner.GetProperty("ruleVersion").GetString()}" : "rule: none (no rule produced a candidate)",
            "Evidence:",
        ];
        if (won)
        {
            lines.AddRange(winner.GetProperty("evidence").EnumerateArray().Select(e => Item('+', e)));
        }

        lines.Add("Counter-evidence:");
        if (won)
        {
            lines.AddRange(winner.GetProperty("counterEvidence").EnumerateArray().Select(e => Item('-', e)));
        }

        if (allCandidates)
        {
            JsonElement[] competing = [.. entry.GetProperty("competing").EnumerateArray()];
            lines.Add("Competing: " + (competing.Length == 0 ? "none" : string.Join(", ", competing.Select(c =>
                $"{c.GetProperty("type").GetString()} {F(c.GetProperty("score").GetDouble())} ({c.GetProperty("state").GetString()})"))));
        }

        string ledger = entry.GetProperty("ledger").GetString() ?? string.Empty;
        lines.Add("Ledger: " + (ledger.Length == 0 ? "none" : ledger));
        string[] overrides = [.. entry.GetProperty("overrides").EnumerateArray().Select(o => o.GetString()!)];
        if (overrides.Length > 0)
        {
            lines.Add("Overrides: " + string.Join(", ", overrides));
        }

        if (won && winner.TryGetProperty("propagatedFrom", out JsonElement from) && from.ValueKind == JsonValueKind.String)
        {
            lines.Add($"Propagated from: {from.GetString()} (FR-079)");
        }

        return lines;
    }

    // "  + 0.15 singleLineHeight      height 38px …": the contribution's magnitude, the feature and its measurement.
    private static string Item(char sign, JsonElement e)
    {
        string detail = e.GetProperty("detail").GetString() ?? string.Empty;
        string text = string.Create(CultureInfo.InvariantCulture, $"  {sign} {Math.Abs(e.GetProperty("contribution").GetDouble()):0.00} {e.GetProperty("feature").GetString()!.PadRight(20)} {detail}");
        return text.TrimEnd();
    }

    // A sem: id directly, a vom: id through its entry's vomId, a px: id through the entry whose source regions hold it.
    private static string Resolve(string id, Dictionary<string, JsonElement> entries)
    {
        string? sem = id switch
        {
            _ when id.StartsWith("sem:", StringComparison.Ordinal) => entries.ContainsKey(id) ? id : null,
            _ when id.StartsWith("vom:", StringComparison.Ordinal) => entries.Where(e => e.Value.GetProperty("vomId").GetString() == id).Select(e => e.Key).FirstOrDefault(),
            _ when id.StartsWith("px:", StringComparison.Ordinal) => entries
                .Where(e => e.Value.GetProperty("sourceRegions").EnumerateArray().Any(r => r.GetString() == id)).Select(e => e.Key).FirstOrDefault(),
            _ => throw new UxcRefusal(ExitCode.InvalidRequest, $"--element '{id}'", "an element id beginning px:, vom: or sem:", "pass an id from the run's artefacts, for example sem:00042"),
        };
        return sem ?? throw new UxcRefusal(ExitCode.InvalidRequest, $"no explained element '{id}' in this run",
            "the id of a control or drawn container in explanations.json", "list the run's ids in artifacts/explanations.json, or use --at x,y");
    }

    // The top-most explained element at a point: the deepest containing VOM element with an entry, then the smallest.
    private static string At(string run, string point, Dictionary<string, JsonElement> entries)
    {
        string[] parts = point.Split(',');
        if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int x) || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int y))
        {
            throw new UxcRefusal(ExitCode.InvalidRequest, $"--at '{point}'", "a point x,y in source pixels", "pass for example --at 120,48");
        }

        JsonElement vom = Payload(run, "vom.json");
        int width = vom.GetProperty("width").GetInt32(), height = vom.GetProperty("height").GetInt32();
        if (x >= width || y >= height)
        {
            throw new UxcRefusal(ExitCode.InvalidRequest, $"--at '{point}' lies outside the {width}×{height} image",
                $"a point with x < {width} and y < {height}", "pass a point inside the mock-up");
        }

        Dictionary<string, JsonElement> elements = vom.GetProperty("elements").EnumerateArray().ToDictionary(e => e.GetProperty("id").GetString()!, StringComparer.Ordinal);
        int Depth(JsonElement e) => e.GetProperty("parentId").GetString() is string p && elements.TryGetValue(p, out JsonElement parent) ? 1 + Depth(parent) : 0;
        Dictionary<string, string> semOf = entries.ToDictionary(e => e.Value.GetProperty("vomId").GetString()!, e => e.Key, StringComparer.Ordinal);

        string? sem = elements.Values
            .Where(e => semOf.ContainsKey(e.GetProperty("id").GetString()!) && Contains(e.GetProperty("bounds"), x, y))
            .OrderByDescending(Depth).ThenBy(e => Area(e.GetProperty("bounds"))).ThenBy(e => e.GetProperty("id").GetString(), StringComparer.Ordinal)
            .Select(e => semOf[e.GetProperty("id").GetString()!]).FirstOrDefault();
        return sem ?? throw new UxcRefusal(ExitCode.InvalidRequest, $"no explained element at --at '{point}'",
            "a point on a control or drawn container", "pick a point inside an element, or name one with --element");
    }

    private static bool Contains(JsonElement b, int x, int y)
    {
        double left = b.GetProperty("x").GetDouble(), top = b.GetProperty("y").GetDouble();
        return x >= left && y >= top && x < left + b.GetProperty("width").GetDouble() && y < top + b.GetProperty("height").GetDouble();
    }

    private static double Area(JsonElement b) => b.GetProperty("width").GetDouble() * b.GetProperty("height").GetDouble();

    private static JsonElement Payload(string run, string file)
    {
        string path = Path.Combine(run, "artifacts", file);
        if (!File.Exists(path))
        {
            throw new UxcRefusal(ExitCode.InvalidRequest, $"{run} has no artifacts/{file}", "the output directory of a `uxc generate --internals` run",
                "pass the --out directory of a `uxc generate` run written with --internals");
        }

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(path));
        return doc.RootElement.GetProperty("payload").Clone();
    }
}
