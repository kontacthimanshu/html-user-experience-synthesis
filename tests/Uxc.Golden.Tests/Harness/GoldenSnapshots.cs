using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Uxc.Core.Geometry;
using Uxc.Core.Serialization;

namespace Uxc.Golden.Tests.Harness;

/// <summary>A key primitive that must be found again: its type and box.</summary>
/// <param name="Type">The primitive type, for example <c>RoundedRectangle</c>.</param>
/// <param name="Box">Its box.</param>
public sealed record KeyPrimitive(string Type, Box Box);

/// <summary>
/// The blessed <c>expected-primitives.json</c> (tasks.md T047): primitive counts per type, which may drift by ±10 %,
/// and key boxes, each of which must be found again with its type at IoU ≥ 0.7.
/// </summary>
public sealed record PrimitiveSnapshot
{
    /// <summary>The file name in a golden directory.</summary>
    public const string FileName = "expected-primitives.json";

    /// <summary>The allowed relative drift of a count.</summary>
    public const double CountTolerance = 0.10;

    /// <summary>Primitive counts per type.</summary>
    public required IReadOnlyDictionary<string, int> Counts { get; init; }

    /// <summary>Key primitives, in (y, x) order.</summary>
    public IReadOnlyList<KeyPrimitive> KeyBoxes { get; init; } = [];

    /// <summary>A snapshot of <paramref name="primitives"/>, keeping as key boxes those of the <paramref name="keyTypes"/>.</summary>
    public static PrimitiveSnapshot Of(IEnumerable<KeyPrimitive> primitives, IReadOnlySet<string> keyTypes)
    {
        ArgumentNullException.ThrowIfNull(primitives);
        ArgumentNullException.ThrowIfNull(keyTypes);
        KeyPrimitive[] all = [.. primitives];
        return new PrimitiveSnapshot
        {
            Counts = all.GroupBy(p => p.Type).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count()),
            KeyBoxes = [.. all.Where(p => keyTypes.Contains(p.Type)).OrderBy(p => p.Box.Y).ThenBy(p => p.Box.X).ThenBy(p => p.Type, StringComparer.Ordinal)],
        };
    }

    /// <summary>
    /// The differences from <paramref name="current"/>: counts outside ±10 % (exact below ten: the tolerance never
    /// rounds up to a whole primitive), types appearing or disappearing, and key boxes not found again.
    /// </summary>
    public IReadOnlyList<string> Differences(PrimitiveSnapshot current)
    {
        ArgumentNullException.ThrowIfNull(current);
        List<string> differences = [];
        foreach (string type in Counts.Keys.Union(current.Counts.Keys).Order(StringComparer.Ordinal))
        {
            int expected = Counts.GetValueOrDefault(type), actual = current.Counts.GetValueOrDefault(type);
            if (Math.Abs(actual - expected) > CountTolerance * expected)
            {
                differences.Add(string.Create(CultureInfo.InvariantCulture, $"{type}: {actual} primitives, expected {expected} ±10 %"));
            }
        }

        foreach (KeyPrimitive key in KeyBoxes)
        {
            if (!current.KeyBoxes.Any(k => k.Type == key.Type && k.Box.IoU(key.Box) >= ExpectationMatcher.MinIoU))
            {
                differences.Add($"key {key.Type} at {key.Box} not found");
            }
        }

        return differences;
    }

    /// <summary>The canonical JSON written when blessing.</summary>
    public string ToJson() => CanonicalJson.Serialize(this);

    /// <summary>Reads a blessed snapshot strictly.</summary>
    public static PrimitiveSnapshot FromJson(string json) => CanonicalJson.Deserialize<PrimitiveSnapshot>(json);
}

/// <summary>
/// The normalised structural HTML snapshot of <c>expected.html</c> (tasks.md T047): one line per element, indented
/// by depth, with the tag, its classes (generated numbers stripped) and its <c>role</c>, <c>type</c> and
/// <c>aria-*</c> attributes. Text, ids, styles, assets and diagnostics hooks are left out, so the snapshot changes
/// only when the structure does.
/// </summary>
/// <remarks>
/// It reads the generator's own well-formed output, not arbitrary HTML: tags, attributes in single, double or no
/// quotes, void elements, comments, and raw <c>script</c>/<c>style</c> content. Only the <c>body</c> is kept when there
/// is one. References to ids (<c>for</c>, <c>aria-labelledby</c>, <c>aria-describedby</c>, <c>aria-controls</c>) keep
/// only that they point somewhere (<c>#ref</c>).
/// </remarks>
public static partial class HtmlSnapshot
{
    /// <summary>The file name in a golden directory.</summary>
    public const string FileName = "expected.html";

    private static readonly HashSet<string> Void = ["area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr"];

    private static readonly HashSet<string> IdReferences = ["for", "aria-labelledby", "aria-describedby", "aria-controls", "aria-owns"];

    /// <summary>The normalised snapshot of <paramref name="html"/>, ending with a newline.</summary>
    public static string Normalise(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        StringBuilder output = new();
        Stack<string> open = new();
        int bodyDepth = Body().IsMatch(html) ? -1 : 1;   // the depth printed at indent 0; -1: before <body>
        int i = 0;
        while (i < html.Length)
        {
            if (html.AsSpan(i).StartsWith("<!--", StringComparison.Ordinal))
            {
                int end = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                i = end < 0 ? html.Length : end + 3;
                continue;
            }

            if (html[i] != '<' || i + 1 >= html.Length || !(char.IsLetter(html[i + 1]) || html[i + 1] is '/' or '!'))
            {
                i++;
                continue;
            }

            Match tag = Tag().Match(html, i);
            if (!tag.Success)
            {
                throw new FormatException(string.Create(CultureInfo.InvariantCulture, $"Malformed tag at offset {i}."));
            }

            i += tag.Length;
            string name = tag.Groups["name"].Value.ToLowerInvariant();
            if (tag.Groups["bang"].Success)
            {
                continue;   // <!doctype>
            }

            if (tag.Groups["close"].Success)
            {
                while (open.Count > 0 && open.Pop() != name)
                {
                }

                if (name == "body")
                {
                    bodyDepth = -2;   // after </body>
                }

                continue;
            }

            if (name == "body" && bodyDepth == -1)
            {
                bodyDepth = open.Count + 1;
            }

            if (bodyDepth >= 0 && open.Count + 1 >= bodyDepth)
            {
                output.Append(' ', 2 * (open.Count + 1 - bodyDepth)).Append(Describe(name, tag.Groups["attrs"].Value)).Append('\n');
            }

            if (name is "script" or "style")
            {
                int end = html.IndexOf("</" + name, i, StringComparison.OrdinalIgnoreCase);
                i = end < 0 ? html.Length : html.IndexOf('>', end) + 1;
                continue;
            }

            if (!Void.Contains(name) && !tag.Groups["self"].Success)
            {
                open.Push(name);
            }
        }

        return output.ToString();
    }

    /// <summary>Whether two documents have the same structure.</summary>
    public static bool SameStructure(string expectedHtml, string actualHtml) => Normalise(expectedHtml) == Normalise(actualHtml);

    private static string Describe(string name, string attributes)
    {
        StringBuilder line = new(name);
        SortedDictionary<string, string> kept = new(StringComparer.Ordinal);
        foreach (Match a in Attribute().Matches(attributes))
        {
            string key = a.Groups["key"].Value.ToLowerInvariant();
            string value = a.Groups["dq"].Success ? a.Groups["dq"].Value : a.Groups["sq"].Success ? a.Groups["sq"].Value : a.Groups["bare"].Value;
            if (key == "class")
            {
                foreach (string c in value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(c => Generated().Replace(c, "$1")).Distinct().Order(StringComparer.Ordinal))
                {
                    line.Append('.').Append(c);
                }
            }
            else if (IdReferences.Contains(key))
            {
                kept[key] = "#ref";
            }
            else if (key is "role" or "type" || key.StartsWith("aria-", StringComparison.Ordinal))
            {
                kept[key] = value;
            }
        }

        foreach ((string key, string value) in kept)
        {
            line.Append(' ').Append(key).Append("=\"").Append(value).Append('"');
        }

        return line.ToString();
    }

    [GeneratedRegex(@"\G<(?:(?<bang>!)[^>]*|(?<close>/)(?<name>[a-zA-Z][a-zA-Z0-9-]*)\s*|(?<name>[a-zA-Z][a-zA-Z0-9-]*)(?<attrs>(?:\s+[^\s=/>]+(?:\s*=\s*(?:""[^""]*""|'[^']*'|[^\s>]+))?)*)\s*(?<self>/)?)>", RegexOptions.CultureInvariant)]
    private static partial Regex Tag();

    [GeneratedRegex(@"(?<key>[^\s=/>]+)(?:\s*=\s*(?:""(?<dq>[^""]*)""|'(?<sq>[^']*)'|(?<bare>[^\s>]+)))?", RegexOptions.CultureInvariant)]
    private static partial Regex Attribute();

    // uxc-<semanticType>-<n>: the consolidated-style class keeps its type, not its number (contracts/generated-output.md).
    [GeneratedRegex(@"^(uxc-[a-z][a-z0-9-]*?)-[0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex Generated();

    [GeneratedRegex(@"<body[\s>]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Body();
}

/// <summary>The outcome of comparing a render with its platform snapshot.</summary>
public enum SnapshotOutcome
{
    /// <summary>Similar enough and no hard-gate failure.</summary>
    Passed,

    /// <summary>Below the snapshot similarity or with a hard-gate failure.</summary>
    Failed,

    /// <summary>No snapshot for this platform: not compared, and never a pass.</summary>
    Skipped,
}

/// <summary>What the validation error model says about a render against a snapshot (the anti-aliasing floor already applied).</summary>
/// <param name="Similarity">Visual similarity in [0, 1].</param>
/// <param name="HardGateFailures">Unmatched meaningful regions.</param>
public sealed record RenderScore(double Similarity, IReadOnlyList<string> HardGateFailures);

/// <summary>A render-snapshot comparison result, with the notice reported for it.</summary>
/// <param name="Outcome">The outcome.</param>
/// <param name="Platform">The platform compared.</param>
/// <param name="Notice">What happened, for the test log; explicit for a skip.</param>
public sealed record SnapshotResult(SnapshotOutcome Outcome, string Platform, string Notice);

/// <summary>
/// Render snapshots, one per CI platform (<c>expected-render.&lt;platform&gt;.png</c>; tasks.md T047). A render is
/// compared only with its own platform's snapshot, because Chrome's font rasterisation differs between operating
/// systems.
/// </summary>
public static class RenderSnapshot
{
    /// <summary>The CI platforms.</summary>
    public static IReadOnlyList<string> Platforms { get; } = ["linux-x64", "win-x64"];

    /// <summary>The current platform, or null when it is not a CI platform.</summary>
    public static string? CurrentPlatform =>
        RuntimeInformation.OSArchitecture != Architecture.X64 ? null
        : OperatingSystem.IsWindows() ? "win-x64"
        : OperatingSystem.IsLinux() ? "linux-x64"
        : null;

    /// <summary>The snapshot file name for <paramref name="platform"/>.</summary>
    public static string FileName(string platform)
    {
        if (!Platforms.Contains(platform))
        {
            throw new ArgumentException($"'{platform}' is not a CI platform ({string.Join(", ", Platforms)}).", nameof(platform));
        }

        return $"expected-render.{platform}.png";
    }

    /// <summary>
    /// Compares the current render with <paramref name="platform"/>'s snapshot in <paramref name="goldenDirectory"/>
    /// using <paramref name="compare"/> (the validation error model, given the snapshot path). Passes when the
    /// similarity reaches <see cref="GoldenMetrics.SnapshotSimilarity"/> and there are no hard-gate failures; a missing
    /// snapshot is <see cref="SnapshotOutcome.Skipped"/> with an explicit notice and <paramref name="compare"/> is not called.
    /// </summary>
    public static SnapshotResult Compare(string goldenDirectory, string platform, GoldenMetrics metrics, Func<string, RenderScore> compare)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        ArgumentNullException.ThrowIfNull(compare);
        string path = Path.Combine(goldenDirectory, FileName(platform));
        if (!File.Exists(path))
        {
            return new(SnapshotOutcome.Skipped, platform,
                $"SKIPPED (not a pass): no {Path.GetFileName(path)} in {goldenDirectory}; bless it on {platform} with UXC_GOLDEN_BLESS=1 after review.");
        }

        RenderScore score = compare(path);
        bool similar = score.Similarity >= metrics.SnapshotSimilarity;
        string verdict = string.Create(CultureInfo.InvariantCulture, $"similarity {score.Similarity:0.####} vs snapshotSimilarity {metrics.SnapshotSimilarity:0.####}");
        return similar && score.HardGateFailures.Count == 0
            ? new(SnapshotOutcome.Passed, platform, $"passed: {verdict}")
            : new(SnapshotOutcome.Failed, platform, $"failed: {verdict}" + (score.HardGateFailures.Count == 0 ? string.Empty : "; hard gate: " + string.Join(", ", score.HardGateFailures)));
    }
}
