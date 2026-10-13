using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uxc.Core.Errors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Run;
using Uxc.Semantic.Model;

namespace Uxc.Semantic.Overrides;

/// <summary>
/// An overrides file was refused: unreadable, malformed, or breaking the schema <c>uxc/overrides@1</c>. The CLI maps this to exit
/// code 4 (contracts/cli.md §8); the message names the JSON path at fault.
/// </summary>
public sealed class OverridesRefusedException : UxcRefusal
{
    /// <summary>Creates a refusal for the overrides file <paramref name="source"/>.</summary>
    public OverridesRefusedException(string source, string found, string required, Exception? inner = null)
        : base(ExitCode.InvalidRequest, found, required, "correct the overrides file (contracts/overrides.md), or run without --overrides",
            $"Overrides '{source}' refused.", inner)
    {
        Source = source;
    }

    /// <summary>The file path or label of the refused overrides.</summary>
    public new string Source { get; }
}

/// <summary>
/// The strict reader of the overrides file (tasks.md T195; contracts/overrides.md "Reading"): exactly <c>schema</c> and
/// <c>overrides</c>; each entry exactly <c>target</c>, <c>kind</c>, <c>value</c> and optionally <c>anchor</c>, <c>author</c> and
/// <c>note</c>; every value of its kind's shape. JSON comments, trailing commas and duplicate keys are refused; so is anything
/// else, naming the JSON path (<c>overrides[0].value</c>). Reading resolves nothing: OverrideResolver (T196) finds the targets.
/// </summary>
public static partial class OverridesLoader
{
    /// <summary>The schema id of an overrides file.</summary>
    public const string SchemaId = "uxc/overrides@1";

    /// <summary>The breakpoint names a responsive override may name.</summary>
    public static readonly IReadOnlyList<string> Breakpoints = ["sm", "md", "lg", "xl", "xxl"];

    private static readonly (string Name, LayoutKind Kind)[] Layouts =
    [
        ("HorizontalLayout", LayoutKind.Horizontal), ("VerticalLayout", LayoutKind.Vertical), ("GridLayout", LayoutKind.Grid),
        ("FlowLayout", LayoutKind.Flow), ("AbsoluteOverlay", LayoutKind.AbsoluteOverlay),
    ];

    private static readonly (string Name, OverrideKind Kind)[] Kinds =
    [
        ("controlType", OverrideKind.ControlType), ("containerType", OverrideKind.ContainerType), ("layout", OverrideKind.Layout),
        ("text", OverrideKind.Text), ("responsive", OverrideKind.Responsive), ("confidenceDecision", OverrideKind.ConfidenceDecision),
    ];

    [GeneratedRegex("^vom:[0-9]{5}$")]
    private static partial Regex VomId();

    /// <summary>The name an overrides file uses for <paramref name="kind"/> (<c>controlType</c> for ControlType).</summary>
    public static string KindName(OverrideKind kind) => Kinds.FirstOrDefault(k => k.Kind == kind).Name ?? kind.ToString();

    /// <summary>The name an overrides file uses for <paramref name="kind"/> (<c>GridLayout</c> for Grid).</summary>
    public static string LayoutName(LayoutKind kind) => Layouts.FirstOrDefault(l => l.Kind == kind).Name ?? kind.ToString();

    /// <summary>Reads and validates the overrides file at <paramref name="path"/>.</summary>
    /// <exception cref="OverridesRefusedException">The file is unreadable or breaks the schema (exit 4).</exception>
    public static OverrideSet Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new OverridesRefusedException(path, "the file could not be read: " + e.Message, "a readable overrides file", e);
        }

        return Parse(bytes, path);
    }

    /// <summary>Reads and validates overrides JSON; <paramref name="source"/> names it in errors.</summary>
    /// <exception cref="OverridesRefusedException">The document breaks the schema (exit 4).</exception>
    public static OverrideSet Parse(string json, string source) => Parse(Encoding.UTF8.GetBytes(json ?? throw new ArgumentNullException(nameof(json))), source);

    private static OverrideSet Parse(byte[] bytes, string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Disallow, AllowTrailingCommas = false });
        }
        catch (JsonException e)
        {
            throw new OverridesRefusedException(source, $"invalid JSON at line {e.LineNumber + 1}: {e.Message.TrimEnd('.')}", $"a JSON object of the schema {SchemaId}", e);
        }

        using (doc)
        {
            Reader r = new(source);
            JsonElement root = doc.RootElement;
            r.Exactly(root, string.Empty, required: ["schema", "overrides"], optional: []);
            if (root.GetProperty("schema") is not { ValueKind: JsonValueKind.String } schema || schema.GetString() != SchemaId)
            {
                r.Refuse("schema", root.GetProperty("schema"), $"'{SchemaId}'");
            }

            JsonElement list = root.GetProperty("overrides");
            if (list.ValueKind != JsonValueKind.Array)
            {
                r.Refuse("overrides", list, "an array of overrides (possibly empty)");
            }

            List<ManualOverride> overrides = [];
            int i = 0;
            foreach (JsonElement entry in list.EnumerateArray())
            {
                overrides.Add(r.Entry(entry, i++));
            }

            return new OverrideSet(overrides, Digest.Of(bytes));
        }
    }

    // The validating reader of one document: every refusal names its JSON path.
    private sealed class Reader(string source)
    {
        public void Refuse(string path, JsonElement found, string required) =>
            throw new OverridesRefusedException(source, $"{path} = {Show(found)}", required);

        private void Missing(string path) => throw new OverridesRefusedException(source, $"{path} is missing", "every required property (contracts/overrides.md)");

        private static string Show(JsonElement e)
        {
            string text = e.GetRawText();
            return text.Length > 60 ? text[..60] + "…" : text;
        }

        private static string At(string parent, string name) => parent.Length == 0 ? name : $"{parent}.{name}";

        // `element` is an object with every required property, no other than the optional ones, and no key twice.
        public void Exactly(JsonElement element, string path, string[] required, string[] optional)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                Refuse(path.Length == 0 ? "document" : path, element, "a JSON object");
            }

            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (JsonProperty p in element.EnumerateObject())
            {
                if (!seen.Add(p.Name))
                {
                    throw new OverridesRefusedException(source, $"{At(path, p.Name)} appears twice", "each property once");
                }

                if (!required.Contains(p.Name, StringComparer.Ordinal) && !optional.Contains(p.Name, StringComparer.Ordinal))
                {
                    throw new OverridesRefusedException(source, $"{At(path, p.Name)} is not a property of {SchemaId}",
                        $"only {string.Join(", ", required.Concat(optional))}");
                }
            }

            foreach (string name in required.Where(n => !seen.Contains(n)))
            {
                Missing(At(path, name));
            }
        }

        public ManualOverride Entry(JsonElement entry, int index)
        {
            string path = $"overrides[{index}]";
            Exactly(entry, path, required: ["target", "kind", "value"], optional: ["anchor", "author", "note"]);

            JsonElement target = entry.GetProperty("target");
            if (target.ValueKind != JsonValueKind.String || !VomId().IsMatch(target.GetString()!))
            {
                Refuse($"{path}.target", target, "a VOM id, vom:NNNNN");
            }

            JsonElement kindElement = entry.GetProperty("kind");
            (string Name, OverrideKind Kind) kind = kindElement.ValueKind == JsonValueKind.String
                ? Kinds.FirstOrDefault(k => k.Name == kindElement.GetString())
                : default;
            if (kind.Name is null)
            {
                Refuse($"{path}.kind", kindElement, "one of " + string.Join(", ", Kinds.Select(k => k.Name)));
            }

            Box? anchor = entry.TryGetProperty("anchor", out JsonElement a) ? Anchor(a, $"{path}.anchor") : null;
            OverrideValue value = Value(kind.Kind, entry.GetProperty("value"), $"{path}.value");
            return new ManualOverride(index, ElementId.Parse(target.GetString()!), anchor, value,
                Text(entry, "author", path), Text(entry, "note", path));
        }

        private string? Text(JsonElement entry, string name, string path)
        {
            if (!entry.TryGetProperty(name, out JsonElement e))
            {
                return null;
            }

            if (e.ValueKind != JsonValueKind.String)
            {
                Refuse($"{path}.{name}", e, "a string");
            }

            return e.GetString();
        }

        private Box Anchor(JsonElement a, string path)
        {
            Exactly(a, path, required: ["x", "y", "width", "height"], optional: []);
            int Int(string name, int min)
            {
                JsonElement v = a.GetProperty(name);
                if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int n) || n < min)
                {
                    Refuse(path, a, $"a box of whole px: x and y ≥ 0, width and height ≥ 1 ({name} is not)");
                }

                return v.GetInt32();
            }

            return new Box(Int("x", 0), Int("y", 0), Int("width", 1), Int("height", 1));
        }

        private OverrideValue Value(OverrideKind kind, JsonElement v, string path)
        {
            switch (kind)
            {
                case OverrideKind.ControlType:
                    return new ControlTypeOverride(Name<ControlType>(v, path, "a control type of the Semantic UI Model"));

                case OverrideKind.ContainerType:
                    return new ContainerTypeOverride(Name<ContainerType>(v, path, "a container type of the Semantic UI Model"));

                case OverrideKind.Layout:
                {
                    if (v.ValueKind != JsonValueKind.Object)
                    {
                        Refuse(path, v, "{ kind, columns?, rows?, gap? }");
                    }

                    Exactly(v, path, required: ["kind"], optional: ["columns", "rows", "gap"]);
                    JsonElement k = v.GetProperty("kind");
                    (string Name, LayoutKind Kind) layout = k.ValueKind == JsonValueKind.String ? Layouts.FirstOrDefault(l => l.Name == k.GetString()) : default;
                    if (layout.Name is null)
                    {
                        Refuse(path, v, "a layout kind: " + string.Join(", ", Layouts.Select(l => l.Name)));
                    }

                    int? Count(string name)
                    {
                        if (!v.TryGetProperty(name, out JsonElement c))
                        {
                            return null;
                        }

                        if (c.ValueKind != JsonValueKind.Number || !c.TryGetInt32(out int n) || n < 1)
                        {
                            Refuse(path, v, $"{name} a whole number ≥ 1");
                        }

                        return c.GetInt32();
                    }

                    double? gap = null;
                    if (v.TryGetProperty("gap", out JsonElement g))
                    {
                        if (g.ValueKind != JsonValueKind.Number || g.GetDouble() < 0 || !double.IsFinite(g.GetDouble()))
                        {
                            Refuse(path, v, "gap a number ≥ 0 (px)");
                        }

                        gap = g.GetDouble();
                    }

                    return new LayoutOverride(layout.Kind, Count("columns"), Count("rows"), gap);
                }

                case OverrideKind.Text:
                    if (v.ValueKind != JsonValueKind.String)
                    {
                        Refuse(path, v, "a string: the corrected text");
                    }

                    return new TextOverride(v.GetString()!);

                case OverrideKind.Responsive:
                {
                    if (v.ValueKind != JsonValueKind.Object)
                    {
                        Refuse(path, v, "{ stackBelow?, spans? }");
                    }

                    Exactly(v, path, required: [], optional: ["stackBelow", "spans"]);
                    string? stackBelow = null;
                    if (v.TryGetProperty("stackBelow", out JsonElement s))
                    {
                        if (s.ValueKind != JsonValueKind.String || !Breakpoints.Contains(s.GetString()!, StringComparer.Ordinal))
                        {
                            Refuse(path, v, "stackBelow a breakpoint name: " + string.Join(", ", Breakpoints));
                        }

                        stackBelow = s.GetString();
                    }

                    List<int>? spans = null;
                    if (v.TryGetProperty("spans", out JsonElement list))
                    {
                        if (list.ValueKind != JsonValueKind.Array)
                        {
                            Refuse(path, v, "spans a list of column spans (1–12)");
                        }

                        spans = [];
                        foreach (JsonElement span in list.EnumerateArray())
                        {
                            if (span.ValueKind != JsonValueKind.Number || !span.TryGetInt32(out int n) || n is < 1 or > 12)
                            {
                                Refuse(path, v, "spans a list of column spans (1–12)");
                            }

                            spans.Add(span.GetInt32());
                        }
                    }

                    if (stackBelow is null && spans is null)
                    {
                        Refuse(path, v, "stackBelow, spans or both");
                    }

                    return new ResponsiveOverride(stackBelow, spans);
                }

                default:
                    return v.ValueKind == JsonValueKind.String && v.GetString() is "keepGeneric" or "acceptProbable"
                        ? new ConfidenceDecisionOverride(v.GetString() == "keepGeneric" ? ConfidenceDecision.KeepGeneric : ConfidenceDecision.AcceptProbable)
                        : throw new OverridesRefusedException(source, $"{path} = {Show(v)}", "keepGeneric or acceptProbable");
            }
        }

        // An enum member by its exact name: not a number, not another case.
        private T Name<T>(JsonElement v, string path, string what)
            where T : struct, Enum
        {
            string? name = v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            if (name is null || name.Length == 0 || !char.IsLetter(name[0]) || !Enum.TryParse(name, ignoreCase: false, out T value) || !Enum.IsDefined(value))
            {
                Refuse(path, v, what);
                return default;
            }

            return value;
        }
    }
}
