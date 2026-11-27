using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Uxc.Web.Services;

/// <summary>One change the customer can make by hand to bring the page closer to the mock-up.</summary>
/// <param name="Title">What to change, naming the element (for example <c>Heading “Step 2 of 4” (.uxc-heading-15)</c>).</param>
/// <param name="Detail">How, and where it sits in the mock-up.</param>
public sealed record ManualFix(string Title, string Detail);

/// <summary>
/// Turns what uxc measured into hand fixes for a conversion bought below the guarantee: each difference still left in
/// <c>artifacts/validation-report.json</c> is pinned to the smallest element of <c>artifacts/source-map.json</c> whose box
/// holds it (so the fix can name a CSS selector in <c>styles/uxc.css</c>), parts of the mock-up missing from the page come
/// first, then fonts that could not be identified (from uxc's warnings), then the element fixes, largest area first.
/// </summary>
public static partial class ManualFixes
{
    /// <summary>The most fixes listed; the rest are summarised and left to the fidelity report.</summary>
    public const int MaxFixes = 20;

    private sealed record Box(int X, int Y, int W, int H)
    {
        public long Area => (long)W * H;

        public bool Contains(int x, int y) => x >= X && x < X + W && y >= Y && y < Y + H;

        public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{W} × {H} px at x {X}, y {Y}");
    }

    private sealed record Element(string Id, string Selector, string Tag, Box Box);

    /// <summary>
    /// The fixes for the uxc output in <paramref name="outputDirectory"/>; <paramref name="uxcStdoutPath"/> is uxc's saved JSON
    /// output (for its font warnings), when there is one. Never throws on missing or unreadable files: it lists what it can.
    /// </summary>
    public static IReadOnlyList<ManualFix> Build(string outputDirectory, string? uxcStdoutPath)
    {
        string artifacts = Path.Combine(outputDirectory, "artifacts");
        List<Element> elements = ReadElements(Path.Combine(artifacts, "source-map.json"));
        Dictionary<string, string> texts = ReadTexts(Path.Combine(outputDirectory, "index.html"), elements);
        Box? page = elements.Where(e => e.Tag is "main" or "body").MaxBy(e => e.Box.Area)?.Box;

        List<(string Category, Box Box)> differences = [];
        using (JsonDocument? report = ReadJson(Path.Combine(artifacts, "validation-report.json")))
        {
            JsonElement payload = Payload(report);
            foreach (JsonElement d in Array(payload, "unresolvedDifferences"))
            {
                if (ReadBox(d) is Box b && d.TryGetProperty("category", out JsonElement c) && c.GetString() is string category)
                {
                    differences.Add((category, b));
                }
            }

            foreach (JsonElement g in Array(payload, "hardGateFailures"))
            {
                if (ReadBox(g) is Box b)
                {
                    differences.Add(("MissingRegion", b));
                }
            }
        }

        // The element that owns a region: the smallest one (below the page itself) containing the region's centre.
        Element? Owner(Box b) => elements
            .Where(e => e.Tag is not ("main" or "body") && (page is null || e.Box.Area < page.Area * 0.9) && e.Box.Contains(b.X + (b.W / 2), b.Y + (b.H / 2)))
            .MinBy(e => e.Box.Area);

        string Name(Element e)
        {
            string kind = e.Tag switch
            {
                "h1" or "h2" or "h3" or "h4" or "h5" or "h6" => "Heading",
                "p" => "Text",
                "a" => "Link",
                "button" => "Button",
                "input" or "select" or "textarea" => "Field",
                "label" => "Label",
                "img" or "svg" => "Image",
                "li" => "List item",
                "nav" => "Navigation",
                "table" or "tr" or "td" or "th" => "Table cell",
                _ => "Area",
            };
            return texts.TryGetValue(e.Id, out string? text)
                ? kind == "Area" ? $"Area starting with “{text}” ({e.Selector})" : $"{kind} “{text}” ({e.Selector})"
                : $"{kind} {e.Selector}";
        }

        List<(long Area, ManualFix Fix)> missing = [];
        List<(long Area, ManualFix Fix)> extra = [];
        Dictionary<string, (Element Element, HashSet<string> Categories, long Area)> byElement = new(StringComparer.Ordinal);
        List<(long Area, ManualFix Fix)> loose = [];
        HashSet<(string, Box)> seen = [];
        foreach ((string category, Box box) in differences)
        {
            if (!seen.Add((category, box)))
            {
                continue;
            }

            Element? owner = Owner(box);
            switch (category)
            {
                case "MissingRegion":
                    missing.Add((box.Area, new ManualFix(
                        "Add the part of the mock-up that is missing from the page",
                        $"Your mock-up has content at {box} that does not appear on the page{(owner is null ? string.Empty : $", inside or next to {Name(owner)}")}. "
                        + "Open html/input-mock-up.png at that spot, then add the matching element to index.html (or, for a picture, crop it from the mock-up into html/assets/ and add an <img>).")));
                    break;
                case "UnexpectedRegion":
                    extra.Add((box.Area, new ManualFix(
                        owner is null ? "Remove extra content the mock-up does not have" : $"Remove or hide extra content in {Name(owner)}",
                        $"The page draws something at {box} where the mock-up is empty. Delete it from index.html, or hide it with display:none in styles/uxc.css.")));
                    break;
                default:
                    if (owner is null)
                    {
                        loose.Add((box.Area, new ManualFix($"Adjust the area at {box}", Advice([category]) + ".")));
                    }
                    else if (byElement.TryGetValue(owner.Id, out var entry))
                    {
                        entry.Categories.Add(category);
                        byElement[owner.Id] = entry with { Area = Math.Max(entry.Area, box.Area) };
                    }
                    else
                    {
                        byElement[owner.Id] = (owner, [category], box.Area);
                    }

                    break;
            }
        }

        List<ManualFix> fixes = [.. missing.OrderByDescending(m => m.Area).Select(m => m.Fix)];
        HashSet<string> fontFixed = new(StringComparer.Ordinal);
        foreach ((string? id, ManualFix fix) in FontFixes(uxcStdoutPath, elements, Name))
        {
            fixes.Add(fix);
            if (id is not null)
            {
                fontFixed.Add(id);
            }
        }

        fixes.AddRange(byElement.Values
            .Select(v => (v.Area, Fix: new ManualFix(
                $"{Name(v.Element)}: {string.Join(", ", v.Categories.Order(StringComparer.Ordinal).Select(Short))}",
                $"In styles/uxc.css, {Advice(v.Categories)} for {v.Element.Selector}"
                + (fontFixed.Contains(v.Element.Id) ? " (after fixing its font, above)" : string.Empty)
                + $". In the mock-up it is {v.Element.Box}.")))
            .Concat(extra)
            .Concat(loose)
            .OrderByDescending(f => f.Area)
            .Select(f => f.Fix));

        if (fixes.Count > MaxFixes)
        {
            int more = fixes.Count - (MaxFixes - 1);
            fixes = [.. fixes.Take(MaxFixes - 1), new ManualFix(
                string.Create(CultureInfo.InvariantCulture, $"{more} smaller differences"),
                "They are listed, with their positions, in html/reports/validation-report.html (open it in a browser), next to a side-by-side view of your mock-up and the page.")];
        }

        return fixes;
    }

    /// <summary>The fixes as plain text (for the package's MANUAL-FIXES.txt and the email).</summary>
    public static string ToText(IReadOnlyList<ManualFix> fixes, string intro)
    {
        ArgumentNullException.ThrowIfNull(fixes);
        StringBuilder s = new();
        s.AppendLine(intro).AppendLine();
        for (int i = 0; i < fixes.Count; i++)
        {
            s.Append(CultureInfo.InvariantCulture, $"{i + 1}. {fixes[i].Title}").AppendLine();
            s.Append("   ").AppendLine(fixes[i].Detail).AppendLine();
        }

        s.AppendLine(Footer);
        return s.ToString();
    }

    /// <summary>The fixes as an HTML ordered list (for the email).</summary>
    public static string ToHtml(IReadOnlyList<ManualFix> fixes)
    {
        ArgumentNullException.ThrowIfNull(fixes);
        StringBuilder s = new("<ol>");
        foreach (ManualFix f in fixes)
        {
            s.Append("<li><strong>").Append(WebUtility.HtmlEncode(f.Title)).Append("</strong><br>").Append(WebUtility.HtmlEncode(f.Detail)).Append("</li>");
        }

        return s.Append("</ol>").ToString();
    }

    /// <summary>How to check the result after fixing.</summary>
    public const string Footer =
        "Positions are in pixels from the top-left corner of your mock-up. Every element has the class named here, so each fix is "
        + "one rule in styles/uxc.css. To check your changes, serve the html folder (python -m http.server -d html), open "
        + "http://localhost:8000 next to html/input-mock-up.png at the same width, and compare.";

    private static string Short(string category) => category switch
    {
        "Text" => "text",
        "Size" => "size",
        "Position" => "position",
        "Color" => "colour",
        "Boundary" => "border or corners",
        _ => category.ToLowerInvariant(),
    };

    private static string Advice(IEnumerable<string> categories)
    {
        List<string> parts = [];
        foreach (string c in categories.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            parts.Add(c switch
            {
                "Text" => "check the wording, spacing and line breaks against the mock-up (and its font-size, font-weight, letter-spacing)",
                "Size" => "match its width, height or font-size",
                "Position" => "move it into place with margin, padding or gap",
                "Color" => "match its color and background-color (pick them from the mock-up)",
                "Boundary" => "match its border width and colour and its border-radius",
                _ => "compare it with the mock-up",
            });
        }

        return parts.Count == 0 ? "compare it with the mock-up" : string.Join("; ", parts);
    }

    // "font substitution: "Step 2 of 4…" (sem:00015) is set in Roboto 700: …" and "installed font: "…" (sem:00011) is set in Calibri 400, installed on this machine; …"
    [GeneratedRegex("""^(?<kind>font substitution|installed font): "(?<text>[^"]*)" \(sem:(?<id>\d+)\) is set in (?<face>.+?) (?<weight>\d{3})\b""", RegexOptions.CultureInvariant)]
    private static partial Regex FontWarning();

    // One fix per text whose font could not be identified (with its element id), then one fix for all texts set in fonts
    // that only some computers have (no id: the text is right, only other visitors' fallback differs).
    private static IEnumerable<(string? Id, ManualFix Fix)> FontFixes(string? stdoutPath, List<Element> elements, Func<Element, string> name)
    {
        using JsonDocument? stdout = stdoutPath is null ? null : ReadJson(stdoutPath);
        if (stdout is null || !stdout.RootElement.TryGetProperty("warnings", out JsonElement warnings) || warnings.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        SortedSet<string> installedFaces = new(StringComparer.Ordinal);
        List<string> installedSelectors = [];
        foreach (JsonElement w in warnings.EnumerateArray())
        {
            Match m = w.ValueKind == JsonValueKind.String ? FontWarning().Match(w.GetString()!) : Match.Empty;
            if (!m.Success)
            {
                continue;
            }

            string id = "sem-" + m.Groups["id"].Value;
            Element? e = elements.FirstOrDefault(x => x.Id == id);
            string what = e is null ? $"“{m.Groups["text"].Value}”" : name(e);
            string face = $"{m.Groups["face"].Value} {m.Groups["weight"].Value}";
            if (m.Groups["kind"].Value != "font substitution")
            {
                installedFaces.Add(m.Groups["face"].Value);
                if (e is not null)
                {
                    installedSelectors.Add(e.Selector);
                }

                continue;
            }

            yield return (id, new ManualFix(
                $"Set the font of {what}",
                $"Your mock-up's font for this text could not be identified, so the page draws it in {face}. In styles/uxc.css, set font-family for {e?.Selector ?? "this element"} "
                + "to the font you designed with (add it with @font-face if visitors may not have it installed), and adjust font-size or font-weight if the text still runs longer or shorter."));
        }

        if (installedFaces.Count > 0)
        {
            string faces = string.Join(", ", installedFaces);
            string selectors = installedSelectors.Count == 0 ? string.Empty
                : " (" + string.Join(", ", installedSelectors.Distinct(StringComparer.Ordinal).Take(8)) + (installedSelectors.Distinct(StringComparer.Ordinal).Count() > 8 ? ", …" : string.Empty) + ")";
            yield return (null, new ManualFix(
                $"Make the fonts {faces} look the same for every visitor",
                $"Some text{selectors} is set in {faces}, which come with Windows or Office but are not on every computer; visitors without them see a fallback font. "
                + "Check that these are the fonts you designed with, then serve them as web fonts (@font-face, if your licence allows) or pick web fonts in styles/uxc.css."));
        }
    }

    private static List<Element> ReadElements(string path)
    {
        using JsonDocument? doc = ReadJson(path);
        List<Element> list = [];
        foreach (JsonElement e in Array(Payload(doc), "entries"))
        {
            if (ReadBox(e) is Box b && Str(e, "id") is string id && Str(e, "selector") is string selector && Str(e, "tag") is string tag)
            {
                list.Add(new Element(id, selector, tag, b));
            }
        }

        return list;
    }

    // The first words of each element's text, read from the generated page by its class (every element carries one).
    private static Dictionary<string, string> ReadTexts(string indexPath, List<Element> elements)
    {
        Dictionary<string, string> texts = new(StringComparer.Ordinal);
        string html;
        try
        {
            html = File.ReadAllText(indexPath);
        }
        catch (IOException)
        {
            return texts;
        }
        catch (UnauthorizedAccessException)
        {
            return texts;
        }

        foreach (Element e in elements.Where(e => e.Selector.StartsWith('.')))
        {
            Match m = Regex.Match(html, "class=\"(?:[^\"]*\\s)?" + Regex.Escape(e.Selector[1..]) + "(?:\\s[^\"]*)?\"[^>]*>(?<body>.{0,600}?)</" + Regex.Escape(e.Tag) + ">",
                RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            if (!m.Success)
            {
                continue;
            }

            string text = WebUtility.HtmlDecode(Regex.Replace(m.Groups["body"].Value, "<[^>]*>", " ")).Trim();
            text = Regex.Replace(text, @"\s+", " ");
            if (text.Length > 0)
            {
                texts[e.Id] = text.Length <= 40 ? text : text[..39].TrimEnd() + "…";
            }
        }

        return texts;
    }

    private static Box? ReadBox(JsonElement e) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty("region", out JsonElement r) && r.ValueKind == JsonValueKind.Object
        && r.TryGetProperty("x", out JsonElement x) && r.TryGetProperty("y", out JsonElement y)
        && r.TryGetProperty("width", out JsonElement w) && r.TryGetProperty("height", out JsonElement h)
        && x.TryGetInt32(out int xi) && y.TryGetInt32(out int yi) && w.TryGetInt32(out int wi) && h.TryGetInt32(out int hi) && wi > 0 && hi > 0
            ? new Box(xi, yi, wi, hi)
            : null;

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static JsonElement Payload(JsonDocument? doc) =>
        doc is null ? default
        : doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("payload", out JsonElement p) ? p
        : doc.RootElement;

    private static IEnumerable<JsonElement> Array(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];

    private static JsonDocument? ReadJson(string path)
    {
        try
        {
            return File.Exists(path) ? JsonDocument.Parse(File.ReadAllBytes(path)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
