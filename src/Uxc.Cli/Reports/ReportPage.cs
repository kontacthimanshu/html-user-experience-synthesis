using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Uxc.Cli.Reports;

/// <summary>
/// One artifact rendered as a readable page (<see cref="ReportPages"/>): a <b>Report</b> tab laying its data out (headline
/// figures, fact cards, tables that turn into cards on a narrow screen, colour swatches, boxes as sizes, scores as
/// percentages, links to the renders and crops it names) and a <b>Field guide</b> tab describing every field the file holds,
/// in the words of <see cref="FieldGuide"/>. Static HTML: no script (the tabs are CSS), nothing fetched, so it opens from
/// <c>file://</c>; deterministic, so identical runs write identical pages.
/// </summary>
internal sealed partial class ReportPage
{
    /// <summary>The most rows a table shows; the rest are counted and left to the JSON file.</summary>
    public const int MaxRows = 300;

    /// <summary>The most rows a table nested in a cell shows.</summary>
    public const int MaxNestedRows = 25;

    // Values that are shares of 1, shown as percentages: scores and confidences, and the error model's components and weights.
    private static readonly HashSet<string> Shares = ["visualSimilarity", "threshold", "similarity", "score", "recognitionConfidence", "classificationConsistency", "error", "magnitude"];
    private static readonly HashSet<string> ShareParents = ["components", "weights"];

    // Fields left out of the page: a stage's wall time differs between identical runs, and the pages must not (FR-185).
    private static readonly HashSet<string> Volatile = ["durationMs"];

    private readonly FieldGuide _guide;
    private readonly string _file;
    private readonly string _outDirectory;
    private readonly IReadOnlyList<(string Slug, string Title)> _pages;
    private readonly Dictionary<(string? Parent, string Field), string?> _seen = [];
    private readonly List<(string? Parent, string Field)> _order = [];

    public ReportPage(FieldGuide guide, string file, string outDirectory, IReadOnlyList<(string Slug, string Title)> pages)
    {
        _guide = guide;
        _file = file;
        _outDirectory = outDirectory;
        _pages = pages;
    }

    /// <summary>The page for <paramref name="document"/>, the parsed artifact.</summary>
    public string Render(JsonElement document)
    {
        FileEntry entry = _guide.File(_file);
        StringBuilder report = new();
        JsonElement payload = document.ValueKind == JsonValueKind.Object && document.TryGetProperty("payload", out JsonElement p) ? p : document;

        Headline(payload, report);
        report.Append("<section class=\"block\"><h2>Contents</h2>");
        Value(null, "payload", payload, 0, report, top: true);
        report.Append("</section>");
        if (document.ValueKind == JsonValueKind.Object && document.TryGetProperty("payload", out _))
        {
            report.Append("<section class=\"block about\"><h2>About this file</h2><div class=\"facts\">");
            foreach (JsonProperty header in document.EnumerateObject().Where(h => h.Name != "payload"))
            {
                Fact(null, header.Name, header.Value, report);
            }

            report.Append("</div></section>");
        }

        // The source map page also has the Edit names tab (SourceMapEditor).
        bool editor = _file == SourceMapEditor.Artifact;
        string editRadio = editor ? "\n<input class=\"tab\" type=\"radio\" name=\"tab\" id=\"tab-edit\">" : string.Empty;
        string editLabel = editor ? "<label for=\"tab-edit\">Edit names</label>" : string.Empty;
        string editPanel = editor ? "\n" + SourceMapEditor.Panel : string.Empty;
        string body = $"""
            <input class="tab" type="radio" name="tab" id="tab-report" checked>
            <input class="tab" type="radio" name="tab" id="tab-guide">{editRadio}
            <nav class="tabs" aria-label="Views"><label for="tab-report">Report</label><label for="tab-guide">Field guide</label>{editLabel}</nav>
            <main class="panel panel-report">{report}</main>
            <main class="panel panel-guide">{Guide()}</main>{editPanel}
            """;
        return ReportPages.Document(entry.Title, entry.Summary, _file, body, _pages);
    }

    // ---- Headlines ------------------------------------------------------------------------------------------------------

    private void Headline(JsonElement payload, StringBuilder html)
    {
        if (payload.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        switch (_file)
        {
            case "validation-report.json":
                Fidelity(payload, html);
                break;
            case "ledger.json" when payload.TryGetProperty("counts", out JsonElement counts):
                html.Append("<section class=\"hero\"><div class=\"verdict ").Append(payload.TryGetProperty("complete", out JsonElement c) && c.ValueKind == JsonValueKind.True ? "ok\">Every region accounted for" : "bad\">Accounting incomplete").Append("</div><div class=\"stats\">");
                foreach (JsonProperty count in counts.EnumerateObject())
                {
                    Stat(_guide.Field(_file, "counts", count.Name).Label, Number(count.Value), html);
                }

                html.Append("</div></section>");
                break;
            case "run-manifest.json" when payload.TryGetProperty("versions", out JsonElement versions):
                html.Append("<section class=\"hero\"><div class=\"stats\">");
                foreach (JsonProperty v in versions.EnumerateObject().Where(v => v.Value.ValueKind == JsonValueKind.String))
                {
                    Stat(_guide.Field(_file, "versions", v.Name).Label, Short(v.Value.GetString()!), html);
                }

                html.Append("</div></section>");
                break;
        }
    }

    // The fidelity report's headline: the score against the pass mark, the verdict, the error components as bars, and the
    // mock-up beside the browser's render of the page.
    private void Fidelity(JsonElement payload, StringBuilder html)
    {
        double score = payload.TryGetProperty("visualSimilarity", out JsonElement s) && s.ValueKind == JsonValueKind.Number ? s.GetDouble() : 0;
        double threshold = payload.TryGetProperty("threshold", out JsonElement t) && t.ValueKind == JsonValueKind.Number ? t.GetDouble() : 0;
        bool passed = payload.TryGetProperty("passed", out JsonElement ok) && ok.ValueKind == JsonValueKind.True;
        bool validated = !payload.TryGetProperty("validated", out JsonElement v) || v.ValueKind == JsonValueKind.True;
        int gates = payload.TryGetProperty("hardGateFailures", out JsonElement g) && g.ValueKind == JsonValueKind.Array ? g.GetArrayLength() : 0;
        int open = payload.TryGetProperty("unresolvedDifferences", out JsonElement d) && d.ValueKind == JsonValueKind.Array ? d.GetArrayLength() : 0;

        html.Append("<section class=\"hero\"><div class=\"ring\" style=\"--p:").Append(Invariant(Math.Round(score * 100, 2))).Append("\"><div><strong>")
            .Append(Percent(score)).Append("</strong><span>visual match</span></div></div><div class=\"hero-text\"><div class=\"verdict ")
            .Append(!validated ? "warn\">Not validated" : passed ? "ok\">Passed" : "bad\">Not passed").Append("</div><p>Pass mark <strong>")
            .Append(Percent(threshold)).Append("</strong>. ").Append(Esc(Plural(gates, "region", "regions"))).Append(" of the mock-up missing from the page; ")
            .Append(Esc(Plural(open, "difference", "differences"))).Append(" left unresolved.</p></div>");
        if (payload.TryGetProperty("components", out JsonElement components) && components.ValueKind == JsonValueKind.Object)
        {
            html.Append("<div class=\"bars\"><h3>Where the differences are</h3>");
            foreach (JsonProperty c in components.EnumerateObject().Where(c => c.Value.ValueKind == JsonValueKind.Number))
            {
                double share = c.Value.GetDouble();
                html.Append("<div class=\"bar\"><span class=\"bar-label\">").Append(Esc(_guide.Field(_file, "components", c.Name).Label))
                    .Append("</span><span class=\"bar-track\"><span class=\"bar-fill\" style=\"width:").Append(Invariant(Math.Round(Math.Clamp(share, 0, 1) * 100, 2)))
                    .Append("%\"></span></span><span class=\"bar-value\">").Append(Percent(share)).Append("</span></div>");
            }

            html.Append("</div>");
        }

        html.Append("</section>");
        string? mockup = Directory.Exists(_outDirectory)
            ? Directory.EnumerateFiles(_outDirectory, "input-mock-up.*").Select(Path.GetFileName).Order(StringComparer.Ordinal).FirstOrDefault()
            : null;
        string render = Path.Combine(_outDirectory, "artifacts", "render", "page-at-source-width.png");
        if (mockup is not null || File.Exists(render))
        {
            html.Append("<section class=\"block\"><h2>Mock-up and page side by side</h2><div class=\"compare\">");
            if (mockup is not null)
            {
                html.Append("<figure><a href=\"../").Append(Esc(mockup)).Append("\"><img src=\"../").Append(Esc(mockup)).Append("\" alt=\"The mock-up\"></a><figcaption>Your mock-up</figcaption></figure>");
            }

            if (File.Exists(render))
            {
                html.Append("<figure><a href=\"../artifacts/render/page-at-source-width.png\"><img src=\"../artifacts/render/page-at-source-width.png\" alt=\"The generated page as the browser drew it\"></a><figcaption>The generated page, as the browser drew it</figcaption></figure>");
            }

            html.Append("</div></section>");
        }
    }

    private static void Stat(string label, string value, StringBuilder html) =>
        html.Append("<div class=\"stat\"><strong>").Append(value).Append("</strong><span>").Append(Esc(label)).Append("</span></div>");

    // ---- Generic rendering ----------------------------------------------------------------------------------------------

    private void Value(string? parent, string key, JsonElement value, int depth, StringBuilder html, bool top = false)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object when IsIdMap(value) && value.EnumerateObject().All(e => e.Value.ValueKind == JsonValueKind.Array):
                // Each id holds a list (an element's candidates): a row per entry, its id first.
                Table(key, [.. value.EnumerateObject().SelectMany(e => e.Value.EnumerateArray().Select(row => ((string?)e.Name, row)))], depth, MaxRows, html, idColumn: true);
                break;
            case JsonValueKind.Object when IsIdMap(value):
                Table(key, [.. value.EnumerateObject().Select(e => ((string?)e.Name, e.Value))], depth, MaxRows, html, idColumn: true);
                break;
            case JsonValueKind.Object:
                if (Compact(key, value) is string compact)
                {
                    html.Append("<p>").Append(compact).Append("</p>");
                    break;
                }

                html.Append("<div class=\"facts\">");
                List<JsonProperty> nested = [];
                foreach (JsonProperty p in value.EnumerateObject().Where(p => !Volatile.Contains(p.Name)))
                {
                    if (IsScalar(p.Value) || Compact(p.Name, p.Value) is not null || (p.Value.ValueKind == JsonValueKind.Array && p.Value.GetArrayLength() == 0))
                    {
                        Fact(top ? null : key, p.Name, p.Value, html);
                    }
                    else
                    {
                        nested.Add(p);
                    }
                }

                html.Append("</div>");
                foreach (JsonProperty p in nested)
                {
                    FieldEntry entry = Note(top ? null : key, p.Name, p.Value);
                    html.Append(depth == 0 ? "<section class=\"sub\"><h3" : "<details class=\"sub\"><summary").Append(" title=\"").Append(Esc(entry.Description ?? string.Empty)).Append("\">")
                        .Append(Esc(entry.Label)).Append(Count(p.Value)).Append(depth == 0 ? "</h3>" : "</summary>");
                    if (entry.Description is not null && depth == 0)
                    {
                        html.Append("<p class=\"hint\">").Append(Esc(entry.Description)).Append("</p>");
                    }

                    Value(top ? null : key, p.Name, p.Value, depth + 1, html);
                    html.Append(depth == 0 ? "</section>" : "</details>");
                }

                break;
            case JsonValueKind.Array when value.GetArrayLength() == 0:
                html.Append("<p class=\"none\">None</p>");
                break;
            case JsonValueKind.Array when value.EnumerateArray().All(IsScalar):
                Chips(key, value, 100, html);
                break;
            case JsonValueKind.Array:
                Table(key, [.. value.EnumerateArray().Select(e => ((string?)null, e))], depth, MaxRows, html, idColumn: false);
                break;
            default:
                html.Append("<p>").Append(Scalar(parent, key, value)).Append("</p>");
                break;
        }
    }

    private void Fact(string? parent, string key, JsonElement value, StringBuilder html)
    {
        if (Volatile.Contains(key))
        {
            return;
        }

        FieldEntry entry = Note(parent, key, value);
        html.Append("<div class=\"fact\" title=\"").Append(Esc(entry.Description ?? string.Empty)).Append("\"><span class=\"fact-label\">").Append(Esc(entry.Label))
            .Append("</span><span class=\"fact-value\">").Append(Cell(parent, key, value, 1)).Append("</span></div>");
    }

    private void Chips(string key, JsonElement array, int max, StringBuilder html)
    {
        html.Append("<div class=\"chips\">");
        foreach (JsonElement item in array.EnumerateArray().Take(max))
        {
            html.Append("<span class=\"chip\">").Append(Scalar(key, key, item)).Append("</span>");
        }

        if (array.GetArrayLength() > max)
        {
            html.Append("<span class=\"chip more\">and ").Append(Invariant(array.GetArrayLength() - max)).Append(" more</span>");
        }

        html.Append("</div>");
    }

    // A table of objects: a column per field (in order of first appearance), the row's id first for an id-keyed map. On a
    // narrow screen each row becomes a card of label–value lines (data-label).
    private void Table(string key, IReadOnlyList<(string? Id, JsonElement Row)> rows, int depth, int max, StringBuilder html, bool idColumn)
    {
        if (rows.Count == 0)
        {
            html.Append("<p class=\"none\">None</p>");
            return;
        }

        if (rows.Any(r => r.Row.ValueKind != JsonValueKind.Object))
        {
            html.Append("<div class=\"chips\">");
            foreach ((string? id, JsonElement row) in rows.Take(max))
            {
                html.Append("<span class=\"chip\">").Append(id is null ? string.Empty : $"<code>{Esc(id)}</code> ").Append(Cell(key, key, row, depth + 1)).Append("</span>");
            }

            html.Append("</div>");
            return;
        }

        // The id column only says something when the rows do not name their id themselves (a candidate names its element).
        idColumn = idColumn && !rows.All(r => r.Row.EnumerateObject().Any(p => p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() == r.Id));
        List<string> columns = [];
        foreach ((_, JsonElement row) in rows.Take(Math.Min(rows.Count, max)))
        {
            foreach (JsonProperty p in row.EnumerateObject().Where(p => !Volatile.Contains(p.Name) && !columns.Contains(p.Name)))
            {
                columns.Add(p.Name);
            }
        }

        // What identifies a row first; a column empty in every row shown says nothing and goes.
        columns = [.. columns.Where(c => rows.Take(max).Any(r => r.Row.TryGetProperty(c, out JsonElement v) && !IsEmpty(v)))
            .OrderBy(c => Array.IndexOf(Leading, c) is int i && i >= 0 ? i : Leading.Length)];

        html.Append("<div class=\"table-wrap\"><table><thead><tr>");
        if (idColumn)
        {
            html.Append("<th>Element</th>");
        }

        foreach (string c in columns)
        {
            FieldEntry entry = _guide.Field(_file, key, c);
            html.Append("<th title=\"").Append(Esc(entry.Description ?? string.Empty)).Append("\">").Append(Esc(entry.Label)).Append("</th>");
        }

        html.Append("</tr></thead><tbody>");
        foreach ((string? id, JsonElement row) in rows.Take(max))
        {
            html.Append("<tr>");
            if (idColumn)
            {
                html.Append("<td data-label=\"Element\"><code class=\"id\">").Append(Esc(id ?? string.Empty)).Append("</code></td>");
            }

            foreach (string c in columns)
            {
                FieldEntry entry = _guide.Field(_file, key, c);
                html.Append("<td data-label=\"").Append(Esc(entry.Label)).Append("\">");
                if (row.TryGetProperty(c, out JsonElement cell))
                {
                    Note(key, c, cell);
                    html.Append(Cell(key, c, cell, depth + 1));
                }

                html.Append("</td>");
            }

            html.Append("</tr>");
        }

        html.Append("</tbody></table></div>");
        if (rows.Count > max)
        {
            html.Append("<p class=\"hint\">Showing the first ").Append(Invariant(max)).Append(" of ").Append(Invariant(rows.Count))
                .Append(" rows. The full list is in <a href=\"../artifacts/").Append(Esc(_file)).Append("\">").Append(Esc(_file)).Append("</a>.</p>");
        }
    }

    // A value inside a table cell or fact card: a scalar formatted; a known shape (a box, sides, corners, a confidence) in
    // words; a list counted and, near the top, expandable; any other object as short label–value lines.
    private string Cell(string? parent, string key, JsonElement value, int depth)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                if (Compact(key, value) is string compact)
                {
                    foreach (JsonProperty p in value.EnumerateObject())
                    {
                        Note(key, p.Name, p.Value);
                    }

                    return compact;
                }

                if (IsEmpty(value))
                {
                    return "<span class=\"none\">—</span>";
                }

                StringBuilder lines = new("<span class=\"kv\">");
                foreach (JsonProperty p in value.EnumerateObject().Where(p => !Volatile.Contains(p.Name) && !IsEmpty(p.Value)))
                {
                    FieldEntry entry = Note(key, p.Name, p.Value);
                    lines.Append("<span><em>").Append(Esc(entry.Label)).Append("</em> ").Append(Cell(key, p.Name, p.Value, depth + 1)).Append("</span>");
                }

                return lines.Append("</span>").ToString();
            case JsonValueKind.Array when value.GetArrayLength() == 0:
                return "<span class=\"none\">None</span>";
            case JsonValueKind.Array when value.EnumerateArray().All(IsScalar):
                {
                    StringBuilder chips = new();
                    Chips(key, value, 12, chips);
                    return chips.ToString();
                }

            case JsonValueKind.Array when depth <= 2:
                {
                    StringBuilder nested = new("<details><summary>");
                    nested.Append(Esc(Plural(value.GetArrayLength(), "item", "items"))).Append("</summary>");
                    Table(key, [.. value.EnumerateArray().Select(e => ((string?)null, e))], depth + 1, MaxNestedRows, nested, idColumn: false);
                    return nested.Append("</details>").ToString();
                }

            case JsonValueKind.Array:
                return Esc(Plural(value.GetArrayLength(), "item", "items"));
            default:
                return Scalar(parent, key, value);
        }
    }

    // The shapes said in words: a box, four sides, four corners, a confidence, a colour stop.
    private string? Compact(string key, JsonElement o)
    {
        if (o.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string[] names = [.. o.EnumerateObject().Select(p => p.Name)];
        double N(string n) => o.GetProperty(n).ValueKind == JsonValueKind.Number ? o.GetProperty(n).GetDouble() : 0;
        bool Has(params string[] want) => want.All(names.Contains) && names.Length == want.Length && want.All(n => o.GetProperty(n).ValueKind == JsonValueKind.Number);
        if (Has("height", "width", "x", "y"))
        {
            return Esc(string.Create(CultureInfo.InvariantCulture, $"{Invariant(N("width"))} × {Invariant(N("height"))} at ({Invariant(N("x"))}, {Invariant(N("y"))})"));
        }

        if (Has("bottom", "left", "right", "top"))
        {
            return Esc($"top {Invariant(N("top"))}, right {Invariant(N("right"))}, bottom {Invariant(N("bottom"))}, left {Invariant(N("left"))}");
        }

        if (Has("bottomLeft", "bottomRight", "topLeft", "topRight"))
        {
            double[] r = [N("topLeft"), N("topRight"), N("bottomRight"), N("bottomLeft")];
            return Esc(r.Distinct().Count() == 1 ? $"{Invariant(r[0])} px all round" : $"{Invariant(r[0])} / {Invariant(r[1])} / {Invariant(r[2])} / {Invariant(r[3])} px");
        }

        if (names.Order(StringComparer.Ordinal).SequenceEqual(["score", "source", "state"], StringComparer.Ordinal))
        {
            return $"{Percent(N("score"))} · {Esc(Words(o.GetProperty("state").GetString() ?? string.Empty))}";
        }

        return null;
    }

    private string Scalar(string? parent, string key, JsonElement v)
    {
        switch (v.ValueKind)
        {
            case JsonValueKind.True:
                return "<span class=\"pill yes\">Yes</span>";
            case JsonValueKind.False:
                return "<span class=\"pill no\">No</span>";
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return "<span class=\"none\">—</span>";
            case JsonValueKind.Number:
                return Shares.Contains(key) || (parent is not null && ShareParents.Contains(parent)) ? Percent(v.GetDouble()) : Number(v);
            default:
                string s = v.GetString() ?? string.Empty;
                if (Colour().IsMatch(s))
                {
                    return $"<span class=\"swatch\" style=\"background:{s}\"></span><code>{Esc(s)}</code>";
                }

                if (s.StartsWith("sha256:", StringComparison.Ordinal))
                {
                    return $"<code title=\"{Esc(s)}\">{Esc(Short(s))}</code>";
                }

                if (Id().IsMatch(s))
                {
                    return $"<code class=\"id\">{Esc(s)}</code>";
                }

                if ((s.StartsWith("artifacts/", StringComparison.Ordinal) || s.StartsWith("assets/", StringComparison.Ordinal)) && !s.Contains("..", StringComparison.Ordinal)
                    && File.Exists(Path.Combine(_outDirectory, s.Replace('/', Path.DirectorySeparatorChar))))
                {
                    return $"<a href=\"../{Esc(s)}\">{Esc(s)}</a>";
                }

                return Esc(Enum().IsMatch(s) ? Words(s) : s);
        }
    }

    // ---- Field guide ----------------------------------------------------------------------------------------------------

    private FieldEntry Note(string? parent, string field, JsonElement value)
    {
        if (!_seen.ContainsKey((parent, field)))
        {
            _seen[(parent, field)] = null;
            _order.Add((parent, field));
        }

        if (_seen[(parent, field)] is null && IsScalar(value) && value.ValueKind != JsonValueKind.Null)
        {
            _seen[(parent, field)] = Plain(value);
        }

        return _guide.Field(_file, parent, field);
    }

    private string Guide()
    {
        StringBuilder html = new("<section class=\"block\"><h2>Every field in this file</h2><p class=\"hint\">What each field on the Report tab means. The technical name is the one in the JSON file.</p><div class=\"table-wrap\"><table class=\"guide\"><thead><tr><th>Field</th><th>Technical name</th><th>Found in</th><th>What it means</th><th>Example</th></tr></thead><tbody>");
        foreach ((string? parent, string field) in _order.OrderBy(f => _guide.Field(_file, f.Parent, f.Field).Label, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.Field, StringComparer.Ordinal).ThenBy(f => f.Parent ?? string.Empty, StringComparer.Ordinal))
        {
            FieldEntry entry = _guide.Field(_file, parent, field);
            string where = parent is null ? "the file" : _guide.Field(_file, null, parent).Label;
            html.Append("<tr><td data-label=\"Field\"><strong>").Append(Esc(entry.Label)).Append("</strong></td><td data-label=\"Technical name\"><code>").Append(Esc(field))
                .Append("</code></td><td data-label=\"Found in\">").Append(Esc(where)).Append("</td><td data-label=\"What it means\">").Append(Esc(entry.Description ?? "Not described yet."))
                .Append("</td><td data-label=\"Example\">").Append(_seen[(parent, field)] is string example ? $"<code>{Esc(example)}</code>" : "<span class=\"none\">—</span>").Append("</td></tr>");
        }

        return html.Append("</tbody></table></div></section>").ToString();
    }

    // ---- Helpers --------------------------------------------------------------------------------------------------------

    // Columns shown first when present: what a row is.
    private static readonly string[] Leading = ["id", "elementId", "regionId", "name", "type", "candidateType", "kind", "category", "text", "label"];

    // Null, an empty list, or an object of nothing but those: shown as nothing.
    private static bool IsEmpty(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => true,
        JsonValueKind.Array => v.GetArrayLength() == 0,
        JsonValueKind.Object => v.EnumerateObject().All(p => IsEmpty(p.Value)),
        JsonValueKind.String => v.GetString()!.Length == 0,
        _ => false,
    };

    private static bool IsScalar(JsonElement v) => v.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array);

    // An object keyed by element ids (vom:00012, sem:00012): one row per id.
    private static bool IsIdMap(JsonElement o) => o.EnumerateObject().Any() && o.EnumerateObject().All(p => Id().IsMatch(p.Name));

    private static string Count(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Array => $" <span class=\"count\">{Invariant(v.GetArrayLength())}</span>",
        JsonValueKind.Object when IsIdMap(v) => $" <span class=\"count\">{Invariant(v.EnumerateObject().Count())}</span>",
        _ => string.Empty,
    };

    private static string Number(JsonElement v) => v.TryGetInt64(out long whole) ? whole.ToString("N0", CultureInfo.InvariantCulture) : Invariant(Math.Round(v.GetDouble(), 4));

    private static string Percent(double share) => Esc(Invariant(Math.Round(share * 100, 2)) + " %");

    private static string Plain(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => Short(v.GetString()!),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => v.GetRawText(),
    };

    private static string Short(string s) =>
        s.StartsWith("sha256:", StringComparison.Ordinal) && s.Length > 20 ? s[..15] + "…" + s[^4..] : s.Length > 80 ? s[..77] + "…" : s;

    private static string Plural(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n.ToString(CultureInfo.InvariantCulture)} {many}";

    private static string Words(string s) => FieldGuide.Humanize(s);

    internal static string Invariant(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    internal static string Esc(string s) => WebUtility.HtmlEncode(s);

    [GeneratedRegex("^#[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?$")]
    private static partial Regex Colour();

    [GeneratedRegex("^[a-z]+:[0-9]+$")]
    private static partial Regex Id();

    // A value of an enumeration written in Pascal case (SuppressedBackground, TextInput): said in words.
    [GeneratedRegex("^[A-Z][a-z]+([A-Z][a-z]+)+$")]
    private static partial Regex Enum();
}
