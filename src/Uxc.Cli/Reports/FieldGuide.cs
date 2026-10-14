using System.Globalization;
using System.Text.Json;

namespace Uxc.Cli.Reports;

/// <summary>A field's friendly name and plain-English description, for the report pages.</summary>
/// <param name="Label">The friendly name.</param>
/// <param name="Description">What it means; null when the guide has no entry (the name is then derived from the field's).</param>
public sealed record FieldEntry(string Label, string? Description);

/// <summary>A report file's friendly title and one-paragraph summary.</summary>
/// <param name="Title">The page title, for example "Fidelity report".</param>
/// <param name="Summary">What the file records and why it matters.</param>
public sealed record FileEntry(string Title, string Summary);

/// <summary>
/// The report pages' vocabulary (<c>Reports/field-guide.json</c>, embedded): each artifact's title and summary, and each field's
/// friendly name and description. A field's entry is looked up most specific first: <c>file:parent.field</c>, <c>file:field</c>,
/// <c>parent.field</c>, then <c>field</c> (the parent is the property holding it; an id-keyed map is transparent), so a name
/// meaning different things in different places (<c>text</c> in the error components and on a control) gets its own wording.
/// </summary>
public sealed partial class FieldGuide
{
    private readonly Dictionary<string, FileEntry> _files;
    private readonly Dictionary<string, FieldEntry> _fields;

    private FieldGuide(Dictionary<string, FileEntry> files, Dictionary<string, FieldEntry> fields)
    {
        _files = files;
        _fields = fields;
    }

    /// <summary>The guide embedded in the CLI.</summary>
    public static FieldGuide Default { get; } = Load();

    /// <summary>The file's title and summary, or a title derived from its name.</summary>
    public FileEntry File(string fileName) =>
        _files.TryGetValue(fileName, out FileEntry? entry) ? entry : new FileEntry(Humanize(Path.GetFileNameWithoutExtension(fileName)), string.Empty);

    /// <summary>The entry for <paramref name="field"/> under <paramref name="parent"/> in <paramref name="fileName"/>.</summary>
    public FieldEntry Field(string fileName, string? parent, string field) =>
        (parent is null ? null : Find($"{fileName}:{parent}.{field}")) ?? Find($"{fileName}:{field}")
        ?? (parent is null ? null : Find($"{parent}.{field}")) ?? Find(field)
        ?? new FieldEntry(Humanize(field), null);

    /// <summary>Whether the guide describes <paramref name="field"/> under <paramref name="parent"/> in <paramref name="fileName"/>.</summary>
    public bool Describes(string fileName, string? parent, string field) => Field(fileName, parent, field).Description is not null;

    private FieldEntry? Find(string key) => _fields.GetValueOrDefault(key);

    /// <summary>A camel- or Pascal-case name in words, capitalised: <c>missingRegion</c> → "Missing region", <c>HTMLNode</c> keeps "HTML".</summary>
    public static string Humanize(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string[] words = Words().Split(name).Where(w => w.Length > 0).ToArray();
        return string.Join(' ', words.Select((w, i) => i == 0 ? char.ToUpperInvariant(w[0]) + w[1..]
            : w.Length > 1 && w.All(char.IsUpper) ? w : w.ToLowerInvariant()));
    }

    [System.Text.RegularExpressions.GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])|[-_ ]+")]
    private static partial System.Text.RegularExpressions.Regex Words();

    private static FieldGuide Load()
    {
        using Stream stream = typeof(FieldGuide).Assembly.GetManifestResourceStream("Uxc.Cli.Reports.field-guide.json")
            ?? throw new InvalidOperationException("The embedded report field guide is missing.");
        using JsonDocument doc = JsonDocument.Parse(stream);
        Dictionary<string, FileEntry> files = new(StringComparer.Ordinal);
        foreach (JsonProperty f in doc.RootElement.GetProperty("files").EnumerateObject())
        {
            files[f.Name] = new FileEntry(f.Value.GetProperty("title").GetString()!, f.Value.GetProperty("summary").GetString()!);
        }

        Dictionary<string, FieldEntry> fields = new(StringComparer.Ordinal);
        foreach (JsonProperty f in doc.RootElement.GetProperty("fields").EnumerateObject())
        {
            fields[f.Name] = new FieldEntry(f.Value.GetProperty("label").GetString()!, f.Value.GetProperty("description").GetString()!);
        }

        return new FieldGuide(files, fields);
    }

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{_files.Count} files, {_fields.Count} fields");
}
