using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uxc.Cli;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Generation.Css;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;
using Uxc.Testing;

namespace Uxc.Contract.Tests;

// The generated output against contracts/generated-output.md §1–§5 (tasks.md T131), on a spread of goldens compiled through
// the CLI: the document skeleton, CSP and generator meta; no inline style, script, on* handler or javascript: URL; uxc.css
// linked after Bootstrap; SRI attributes and vendored files matching vendor/manifest.json (§1); an element-mapping table per
// semantic type (§2); the layout mapping (§3); CSS conventions (§4); and accessibility (§5).
public sealed partial class GeneratedOutputContractTests
{
    private static readonly string Synthetic = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic");

    public static TheoryData<string> Goldens =>
        ["login-basic", "controls-gallery", "form-card", "data-table", "navigation-screen", "modal-dialog", "layout-mix", "responsive-two-column", "custom-designed-form"];

    private sealed record Output(string Directory, string Html, string Css, SemanticUiModel Model)
    {
        public IReadOnlyList<Tag> Tags { get; } = [.. OpeningTag().Matches(Html).Select(m => new Tag(m.Groups["tag"].Value, Attributes(m.Groups["attrs"].Value)))];
    }

    private sealed record Tag(string Name, IReadOnlyDictionary<string, string?> Attributes)
    {
        public string? this[string name] => Attributes.GetValueOrDefault(name);

        public IReadOnlyList<string> Classes => (this["class"] ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        public bool Has(string name) => Attributes.ContainsKey(name);
    }

    private static readonly ConcurrentDictionary<string, Lazy<Task<Output>>> Compiled = new(StringComparer.Ordinal);

    private static readonly Lazy<string> RunRoot = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "uxc-output-contract");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        return root;
    });

    private static async Task<Output> Compile(string golden) => await Compiled.GetOrAdd(golden, g => new(async () =>
    {
        string output = Path.Combine(RunRoot.Value, g + "-" + Guid.NewGuid().ToString("N"));
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Path.Combine(Synthetic, g, "mockup.png"), "--out", output, "--no-validate"], stdout, stderr);
        Assert.True(exit is 0 or 1, $"{g}: exit {exit}: {stderr}");
        return new Output(output, await File.ReadAllTextAsync(Path.Combine(output, "index.html")), await File.ReadAllTextAsync(Path.Combine(output, "styles", "uxc.css")),
            ArtifactSerializer.ReadFile(Artifacts.SemanticModel, Path.Combine(output, "artifacts")).Payload);
    })).Value;

    [GeneratedRegex("<(?<tag>[a-z][a-z0-9]*)(?<attrs>(?:\\s+[^\\s>=]+(?:=\"[^\"]*\")?)*)\\s*/?>")]
    private static partial Regex OpeningTag();

    [GeneratedRegex("(?<name>[^\\s>=]+)(?:=\"(?<value>[^\"]*)\")?")]
    private static partial Regex Attribute();

    private static Dictionary<string, string?> Attributes(string text) =>
        Attribute().Matches(text).GroupBy(m => m.Groups["name"].Value, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Groups["value"].Success ? WebUtility.HtmlDecode(g.First().Groups["value"].Value) : null, StringComparer.Ordinal);

    private static JsonElement Manifest => JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "vendor", "manifest.json"))).RootElement;

    private static string? Sri(string vendorPath) =>
        Manifest.GetProperty("packages").EnumerateArray().SelectMany(p => p.GetProperty("files").EnumerateArray())
            .Where(f => "vendor/" + f.GetProperty("path").GetString() == vendorPath).Select(f => f.GetProperty("sha384").GetString()).FirstOrDefault();

    // ---- §1 document skeleton -------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task The_document_has_the_contract_skeleton(string golden)
    {
        Output o = await Compile(golden);
        Tag Meta(string name) => o.Tags.Single(t => t.Name == "meta" && t["name"] == name);

        Assert.StartsWith("<!doctype html>\n<html lang=\"en\">", o.Html, StringComparison.Ordinal);
        Assert.Single(o.Tags, t => t.Name == "meta" && t["charset"] == "utf-8");
        Assert.Equal("width=device-width, initial-scale=1", Meta("viewport")["content"]);
        Assert.Matches("^uxc \\d+\\.\\d+\\.\\d+; bootstrap 5\\.3\\.8$", Meta("generator")["content"]!);
        Assert.Equal("default-src 'self'; img-src 'self' data:; style-src 'self'; font-src 'self'; script-src 'self'",
            o.Tags.Single(t => t.Name == "meta" && t["http-equiv"] == "Content-Security-Policy")["content"]);
        Assert.Single(o.Tags, t => t.Name == "body" && t.Classes.SequenceEqual(["uxc-page"]));
        Assert.Matches("<title>[^<]+</title>", o.Html);   // the most prominent heading, or "Untitled"
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task Bootstrap_is_linked_with_its_manifest_integrity_and_uxc_css_after_it(string golden)
    {
        Output o = await Compile(golden);
        Tag[] links = [.. o.Tags.Where(t => t.Name == "link" && t["rel"] == "stylesheet")];

        Assert.Equal(["vendor/bootstrap/bootstrap.min.css", "styles/uxc.css"], links.Select(l => l["href"]));   // uxc.css after Bootstrap (FR-147)
        Assert.Equal(Sri("vendor/bootstrap/bootstrap.min.css"), links[0]["integrity"]);
        Assert.False(links[1].Has("integrity"));
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task Every_referenced_vendored_file_is_copied_byte_for_byte(string golden)
    {
        Output o = await Compile(golden);
        foreach (Tag t in o.Tags.Where(t => (t["href"] ?? t["src"]) is string r && r.StartsWith("vendor/", StringComparison.Ordinal)))
        {
            string path = (t["href"] ?? t["src"])!;
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(o.Directory, path.Replace('/', Path.DirectorySeparatorChar)));
            Assert.Equal(Sri(path), "sha384-" + Convert.ToBase64String(SHA384.HashData(bytes)));
            Assert.Equal(Sri(path), t["integrity"]);
        }
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task There_is_no_inline_style_script_handler_or_javascript_url(string golden)
    {
        Output o = await Compile(golden);

        Assert.DoesNotContain(o.Tags, t => t.Has("style"));
        Assert.DoesNotContain(o.Tags, t => t.Name is "style" or "script");   // no script by default (no --interactive)
        Assert.DoesNotContain(o.Tags, t => t.Attributes.Keys.Any(k => k.StartsWith("on", StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain("javascript:", o.Html, StringComparison.OrdinalIgnoreCase);
    }

    // ---- §2 element mapping ---------------------------------------------------------------------------------------------

    // Each Confirmed control's generated element (found by its per-element class): its tag and what it must carry.
    private static readonly Dictionary<ControlType, Func<Tag, bool>> ControlMapping = new()
    {
        [ControlType.TextInput] = t => t.Name == "input" && t["type"] == "text" && t.Classes.Contains("form-control"),
        [ControlType.PasswordInput] = t => t.Name == "input" && t["type"] == "password" && t.Classes.Contains("form-control"),
        [ControlType.NumericInput] = t => t.Name == "input" && t["type"] == "number" && t.Classes.Contains("form-control"),
        [ControlType.SearchInput] = t => t.Name == "input" && t["type"] == "search" && t.Classes.Contains("form-control"),
        [ControlType.TextArea] = t => t.Name == "textarea" && t.Classes.Contains("form-control"),
        [ControlType.Button] = t => t.Name == "button" && t["type"] == "button" && t.Classes.Contains("btn"),
        [ControlType.Link] = t => t.Name == "a" && t["href"] == "#",
        [ControlType.Checkbox] = t => t.Name == "div" && t.Classes.Contains("form-check"),
        [ControlType.RadioButton] = t => t.Name == "div" && t.Classes.Contains("form-check"),
        [ControlType.Toggle] = t => t.Name == "div" && t.Classes.Contains("form-check") && t.Classes.Contains("form-switch"),
        [ControlType.Select] = t => t.Name == "select" && t.Classes.Contains("form-select") && !t.Has("multiple"),
        [ControlType.ListBox] = t => t.Name == "select" && t.Classes.Contains("form-select") && t.Has("size"),
        [ControlType.Slider] = t => t.Name == "input" && t["type"] == "range" && t.Classes.Contains("form-range"),
        [ControlType.ProgressBar] = t => t.Name == "div" && t["role"] == "progressbar" && t.Classes.Contains("progress"),
        [ControlType.Heading] = t => t.Name is "h1" or "h2" or "h3" or "h4" or "h5" or "h6",
        [ControlType.Paragraph] = t => t.Name == "p",
        [ControlType.Label] = t => (t.Name == "label" && t.Has("for") && t.Classes.Contains("form-label")) || t.Name is "p" or "span",
        [ControlType.Badge] = t => t.Name == "span" && t.Classes.Contains("badge"),
        [ControlType.Alert] = t => t.Name == "div" && t["role"] == "alert" && t.Classes.Contains("alert"),
        [ControlType.TooltipLike] = t => t.Name == "div" && t["role"] == "tooltip",
        [ControlType.Breadcrumb] = t => t.Name == "nav" && t["aria-label"] == "breadcrumb",
        [ControlType.Pagination] = t => t.Name == "nav" && t["aria-label"] == "Pagination",
        [ControlType.Unknown] = t => t.Name == "div" && t.Classes.Contains("pxr-visual-region"),
    };

    private static readonly Dictionary<ContainerType, Func<Tag, bool>> ContainerMapping = new()
    {
        [ContainerType.Form] = t => t.Name == "form" || (t.Name == "div" && t["role"] == "form"),
        [ContainerType.Fieldset] = t => t.Name == "fieldset",
        [ContainerType.Navbar] = t => t.Name == "nav" && t.Classes.Contains("navbar"),
        [ContainerType.Sidebar] = t => t.Name == "aside",
        [ContainerType.Toolbar] = t => t["role"] == "toolbar",
        [ContainerType.Table] = t => t.Name == "table" && t.Classes.Contains("table"),
        [ContainerType.List] = t => t.Name == "ul" && t.Classes.Contains("list-unstyled"),
        [ContainerType.Modal] = t => t["role"] == "dialog" && t["aria-modal"] == "true",
        [ContainerType.Dialog] = t => t["role"] == "dialog" && t["aria-modal"] == "true",
        [ContainerType.Tabs] = t => t.Name == "ul" && t["role"] == "tablist" && t.Classes.Contains("nav-tabs"),
        [ContainerType.Accordion] = t => t.Classes.Contains("accordion"),
        [ContainerType.Card] = t => t.Classes.Contains("card"),
        [ContainerType.Panel] = t => t.Classes.Contains("card"),
        [ContainerType.Page] = t => t.Name == "main",
        [ContainerType.FlexGroup] = t => t.Classes.Contains("d-flex") && t.Classes.Contains("flex-wrap"),
        [ContainerType.Unknown] = t => t.Classes.Contains("pxr-visual-region"),
    };

    // The class the mapper registers for a container type (BootstrapMapper): its structural name, else the type.
    private static string ContainerClass(SemanticContainer c) => StyleNames.ClassOf(c.Type switch
    {
        ContainerType.Page => "page",
        ContainerType.Row => "row",
        ContainerType.Column => "column",
        ContainerType.FlexGroup => "flexgroup",
        ContainerType.Unknown or ContainerType.Section or ContainerType.Grid => c.Type == ContainerType.Section ? "Section" : "region",
        _ => c.Type.ToString(),
    }, c.Id);

    private static Dictionary<string, Tag> ByClass(Output o) => o.Tags.SelectMany(t => t.Classes.Where(c => c.StartsWith("uxc-", StringComparison.Ordinal)).Select(c => (c, t)))
        .GroupBy(x => x.c).ToDictionary(g => g.Key, g => g.First().t, StringComparer.Ordinal);

    // Red on controls-gallery: the duplicated list boxes whose rows were not recognised are an empty <select> without size
    // (US2 detection gap; generation should still state the visible rows). Tracked with the US7 story tests.
    [Theory]
    [Trait("Story", "US7")]
    [MemberData(nameof(Goldens))]
    public async Task Every_semantic_element_has_its_mapped_element(string golden)
    {
        Output o = await Compile(golden);
        Dictionary<string, Tag> byClass = ByClass(o);
        List<string> wrong = [];

        foreach (SemanticControl c in o.Model.Controls.Where(c => c.Confidence.State == ConfidenceState.Confirmed || c.Type == ControlType.Unknown))
        {
            if (!byClass.TryGetValue(StyleNames.ClassOf(c.Type.ToString(), c.Id), out Tag? tag))
            {
                continue;   // rendered inside another structure (a tab's button, an accordion header) or hoisted into its control
            }

            if (ControlMapping.TryGetValue(c.Type, out Func<Tag, bool>? ok) && !ok(tag))
            {
                wrong.Add($"{c.Id} {c.Type} → <{tag.Name} {string.Join(' ', tag.Attributes.Select(a => $"{a.Key}={a.Value}"))}>");
            }
        }

        foreach (SemanticContainer c in o.Model.Containers)
        {
            if (byClass.TryGetValue(ContainerClass(c), out Tag? tag) && ContainerMapping.TryGetValue(c.Type, out Func<Tag, bool>? ok) && !ok(tag))
            {
                wrong.Add($"{c.Id} {c.Type} → <{tag.Name} class={tag["class"]}>");
            }
        }

        Assert.Empty(wrong);
    }

    // ---- §3 layout mapping ----------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task Horizontal_layouts_are_rows_of_responsive_columns(string golden)
    {
        Output o = await Compile(golden);
        foreach (LayoutNode node in o.Model.Layout.Where(n => n.Kind == LayoutKind.Horizontal && n.OrderedChildren.Count > 0))
        {
            SemanticContainer? container = o.Model.Containers.FirstOrDefault(c => c.Id == node.ContainerId);
            if (container is null || container.Type is ContainerType.Tabs or ContainerType.List or ContainerType.Table or ContainerType.Accordion or ContainerType.Card or ContainerType.Panel)
            {
                continue;   // structures with their own markup (§2)
            }

            if (!ByClass(o).TryGetValue(ContainerClass(container), out Tag? tag))
            {
                continue;   // rendered inside another structure (a tab's button) or without an element of its own
            }

            Assert.True(tag.Classes.Contains("row"), $"{golden}: {container.Id} ({container.Type}) has a horizontal layout but is no .row");
        }

        Assert.All(o.Tags.Where(t => t.Classes.Any(c => c.StartsWith("col-", StringComparison.Ordinal))),
            t => Assert.Contains(t.Classes, c => c == "col-12"));   // every column stacks below the breakpoint (R-013)
    }

    // ---- §4 CSS conventions ---------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task Css_rules_follow_the_conventions(string golden)
    {
        Output o = await Compile(golden);

        // Every rule ends with its source map; every class the page uses is Bootstrap's, uxc-<type>-<n> or pxr-visual-region.
        Assert.All(Rule().Matches(o.Css), m => Assert.Matches("^sem:\\d+( vom:\\d+)?( absolute: [a-z0-9 ,.()-]+)?$", m.Groups["map"].Value));
        // Bundled fonts (T161) are @font-face blocks, first, for a uxc-<key> family from a copied file under fonts/; no source map.
        MatchCollection faces = FontFace().Matches(o.Css);
        Assert.All(faces, f => Assert.Matches("^uxc-[a-z0-9-]+$", f.Groups["family"].Value));
        Assert.All(faces, f => Assert.Matches(@"^\.\./fonts/[a-z0-9-]+/[a-z0-9-]+\.woff2$", f.Groups["src"].Value));
        Assert.True(faces.Count == 0 || faces[^1].Index < o.Css.IndexOf(" */", StringComparison.Ordinal), "font faces come before the rules");
        Assert.Equal(Regex.Matches(o.Css, "\\{").Count - Regex.Matches(o.Css, "@media [^{]*\\{").Count - faces.Count, Rule().Matches(o.Css).Count);   // every rule, in or out of a media block

        // A media block holds only synthesised overrides below the home breakpoint: a max-width query (§4; T134).
        Assert.All(Regex.Matches(o.Css, "@media (?<q>[^{]*?)\\s*\\{").Select(m => m.Groups["q"].Value), q => Assert.Matches("^\\(max-width: \\d+(\\.\\d+)?px\\)$", q));
        Assert.All(o.Tags.SelectMany(t => t.Classes).Where(c => c.StartsWith("uxc-", StringComparison.Ordinal) && c != "uxc-page"),
            c => Assert.Matches("^uxc-([a-z]+-\\d+|btn-[a-z-]+)$", c));

        // Exact values: every px length on the 1/64 grid, every colour a full hex value.
        // (A media query's max-width is a breakpoint, home − 0.02px by contract, not a source length: it is left out.)
        string lengths = Regex.Replace(o.Css, "@media [^{]*\\{", "{");
        Assert.All(Regex.Matches(lengths, "(?<![\\w.-])(-?\\d+(?:\\.\\d+)?)px").Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)),
            v => Assert.Equal(Math.Round(v * 64), v * 64, 6));
        Assert.All(Regex.Matches(o.Css, "#[0-9A-Fa-f]+\\b").Select(m => m.Value), hex => Assert.Matches("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$", hex));
    }

    [GeneratedRegex(@"@font-face \{[^{}]*font-family: (?<family>[^;]+);[^{}]*src: url\(""(?<src>[^""]+)""\) format\(""woff2""\);\s*\}")]
    private static partial Regex FontFace();

    [GeneratedRegex("\\{[^{}]*\\}\\s*/\\*\\s*(?<map>[^*]+?)\\s*\\*/")]   // one rule's body: no braces inside (a media block's opening is no rule)
    private static partial Regex Rule();

    // Red: colour custom properties are not generated yet (FR-153; design-token consolidation). Tracked with the US7 story tests.
    [Theory]
    [Trait("Story", "US7")]
    [MemberData(nameof(Goldens))]
    public async Task A_colour_used_three_times_or_more_is_a_pxr_custom_property(string golden)
    {
        // FR-153: colours used ≥ 3 times become --pxr-<role>-<n> custom properties on :root.
        Output o = await Compile(golden);
        string[] repeated = [.. Regex.Matches(o.Css, "#[0-9A-Fa-f]{6}\\b").GroupBy(m => m.Value.ToUpperInvariant()).Where(g => g.Count() >= 3).Select(g => g.Key)];

        Assert.All(repeated, colour => Assert.Matches($":root\\s*\\{{[^}}]*--pxr-[a-z]+-\\d+:\\s*{colour}", o.Css));
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task Every_stylesheet_url_resolves_to_a_file_of_the_output(string golden)
    {
        // A url() resolves against the stylesheet (styles/uxc.css), not the page: a crop referenced as assets/… from there never
        // loads (T142 found every background crop invisible since T073).
        Output o = await Compile(golden);
        string styles = Path.Combine(o.Directory, "styles");
        string[] missing = [.. Regex.Matches(o.Css, "url\\(\"(?<u>[^\"]+)\"\\)").Select(m => m.Groups["u"].Value).Distinct(StringComparer.Ordinal)
            .Where(u => !File.Exists(Path.GetFullPath(Path.Combine(styles, u.Replace('/', Path.DirectorySeparatorChar)))))];

        Assert.True(missing.Length == 0, $"{golden}: uxc.css references files that do not exist: {string.Join(", ", missing)}");
    }

    // ---- §5 accessibility -----------------------------------------------------------------------------------------------

    // Every body element has a unique id, every ARIA reference names one of them, landmarks and groups have names, and every
    // button, link and tab has an accessible name (its text, an aria-label, or a placeholder marked for review).
    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task Ids_are_unique_aria_references_resolve_and_landmarks_buttons_and_tabs_have_names(string golden)
    {
        Output o = await Compile(golden);
        string body = o.Html[o.Html.IndexOf("<body", StringComparison.Ordinal)..];
        Tag[] tags = [.. OpeningTag().Matches(body).Select(m => new Tag(m.Groups["tag"].Value, Attributes(m.Groups["attrs"].Value))).Where(t => t.Name != "script")];
        string[] ids = [.. tags.Select(t => t["id"] ?? string.Empty)];
        HashSet<string> known = new(ids, StringComparer.Ordinal);

        Assert.DoesNotContain(string.Empty, ids);
        Assert.Equal(ids.Length, known.Count);
        Assert.All(tags, t =>
        {
            foreach (string attribute in new[] { "for", "aria-labelledby", "aria-describedby", "aria-controls" })
            {
                foreach (string reference in (t[attribute] ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    Assert.True(known.Contains(reference), $"{golden}: <{t.Name} id={t["id"]}> {attribute}={reference} names no element");
                }
            }
        });
        Assert.All(tags.Where(t => t.Name is "nav" or "aside" || t["role"] is "dialog" or "toolbar"), t =>
            Assert.True(t.Has("aria-label") || t.Has("aria-labelledby"), $"{golden}: <{t.Name} id={t["id"]}> has no name"));
        Assert.All(tags.Where(t => t.Name is "button" or "a" || t["role"] == "tab"), t =>
            Assert.True(t.Has("aria-label") || t.Has("aria-labelledby") || ElementText(body, t.Name, t["id"]!).Length > 0, $"{golden}: <{t.Name} id={t["id"]}> has no accessible name"));
        Assert.All(tags.Where(t => t.Has(AriaRelationsReview)), t => Assert.Equal("todo", t[AriaRelationsReview]));
    }

    private const string AriaRelationsReview = "data-uxc-aria";

    // The text inside the element with the id, up to its end tag (buttons, links and tabs do not nest their own kind).
    private static string ElementText(string html, string name, string id)
    {
        Match m = Regex.Match(html, $"id=\"{Regex.Escape(id)}\"[^>]*>(?<inner>.*?)</{name}>", RegexOptions.Singleline);
        return WebUtility.HtmlDecode(Regex.Replace(m.Groups["inner"].Value, "<[^>]*>", string.Empty)).Trim();
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task Labels_name_generated_form_controls_and_generic_regions_have_no_affordances(string golden)
    {
        Output o = await Compile(golden);
        Dictionary<string, Tag> byId = o.Tags.Where(t => t["id"] is not null).GroupBy(t => t["id"]!).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        Assert.All(o.Tags.Where(t => t.Name == "label"), label =>
        {
            Assert.True(label["for"] is string f && byId.TryGetValue(f, out Tag? target) && target.Name is "input" or "select" or "textarea",
                $"{golden}: <label for={label["for"]}> resolves to no generated form control");
        });
        Assert.DoesNotContain(o.Tags, t => t.Classes.Contains("pxr-visual-region") && (t.Has("tabindex") || t.Has("role") || t.Has("href")));

        // Non-interactive styled text never receives a tab stop, an interactive role or an href (FR-210).
        HashSet<string> styled = [.. o.Model.Controls.Where(c => SemanticTypeFacts.NonInteractiveText.Contains(c.Type)).Select(c => "-" + c.Id.Ordinal.ToString(CultureInfo.InvariantCulture))];
        Assert.DoesNotContain(o.Tags, t => t.Classes.Any(k => k.StartsWith("uxc-", StringComparison.Ordinal) && styled.Any(s => k.EndsWith(s, StringComparison.Ordinal)))
            && (t.Has("tabindex") || t.Has("href") || t["role"] is "button" or "link" or "tab"));
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task Every_image_has_an_alt_and_meaningful_media_a_non_empty_one(string golden)
    {
        Output o = await Compile(golden);
        Assert.All(o.Tags.Where(t => t.Name == "img"), img =>
        {
            Assert.True(img.Has("alt"), $"{golden}: <img src={img["src"]}> has no alt");
            if (img.Has("data-uxc-alt"))
            {
                Assert.False(string.IsNullOrEmpty(img["alt"]), $"{golden}: meaningful <img src={img["src"]}> has an empty alt");
            }
        });
    }
}
