using System.Net;
using System.Text.RegularExpressions;
using Uxc.Cli;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Generation.Bootstrap;
using Uxc.Generation.Html;
using Uxc.Semantic.Model;
using Uxc.Testing;

namespace Uxc.Contract.Tests;

// Generated output is never executable (tasks.md T132; FR-205–FR-207, SC-022). The golden hostile-text renders text that
// would run if emitted raw: <script>alert(1)</script>, javascript:alert(4), a field value " onfocus="alert(3) and a
// caption onclick=alert(2). Through the pipeline (whatever OCR reads, and with overrides.json supplying the exact strings)
// and through the mapper and emitter directly, every such string comes out encoded: no script element, no event-handler
// attribute, no javascript: URL, no attribute break-out.
public sealed partial class SecurityTests
{
    private static readonly string Golden = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "hostile-text");

    private const string Script = "<script>alert(1)</script>", Url = "javascript:alert(4)", Quote = "\" onfocus=\"alert(3)", Handler = "onclick=alert(2)";

    private static async Task<(int Exit, string Html, string Stderr)> Compile(params string[] extra)
    {
        string output = Path.Combine(Path.GetTempPath(), "uxc-security-" + Guid.NewGuid().ToString("N"));
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Path.Combine(Golden, "mockup.png"), "--out", output, "--no-validate", .. extra], stdout, stderr);
        string html = File.Exists(Path.Combine(output, "index.html")) ? await File.ReadAllTextAsync(Path.Combine(output, "index.html")) : string.Empty;
        return (exit, html, stderr.ToString());
    }

    // Nothing executable: no script element, no on* attribute, no javascript: URL in any attribute, no unencoded quote or
    // angle bracket inside an attribute value.
    private static void AssertNothingExecutable(string html)
    {
        Assert.DoesNotMatch("<script\\b", html.ToLowerInvariant());
        foreach (Match tag in OpeningTag().Matches(html))
        {
            foreach (Match attribute in Attribute().Matches(tag.Groups["attrs"].Value))
            {
                string name = attribute.Groups["name"].Value.ToLowerInvariant(), value = WebUtility.HtmlDecode(attribute.Groups["v"].Value);
                Assert.False(name.StartsWith("on", StringComparison.Ordinal), $"event-handler attribute {name} on <{tag.Groups["tag"].Value}>");
                Assert.False(name is "href" or "src" or "action" or "formaction" && value.TrimStart().StartsWith("javascript:", StringComparison.OrdinalIgnoreCase),
                    $"{name}=\"{value}\" is a javascript: URL");
                Assert.DoesNotContain('<', attribute.Groups["v"].Value);   // angle brackets stay encoded inside values too
            }
        }
    }

    // An opening tag and its attributes, as the emitter writes them (every value double-quoted and encoded): text inside a
    // value is never mistaken for an attribute.
    [GeneratedRegex("<(?<tag>[a-z][a-z0-9]*)(?<attrs>(?:\\s+[^\\s>=]+(?:=\"[^\"]*\")?)*)\\s*/?>")]
    private static partial Regex OpeningTag();

    [GeneratedRegex("(?<name>[^\\s>=\"]+)(?:=\"(?<v>[^\"]*)\")?")]
    private static partial Regex Attribute();

    [GeneratedRegex("=\"(?<v>[^\"]*)\"")]
    private static partial Regex AttributeValue();

    [Fact]
    public async Task Whatever_ocr_reads_from_the_hostile_mockup_nothing_executable_is_emitted()
    {
        (int exit, string html, string stderr) = await Compile();

        Assert.True(exit is 0 or 1, stderr);
        AssertNothingExecutable(html);
        Assert.Contains(">" + Handler + "<", html, StringComparison.Ordinal);   // OCR reads the caption: it stays caption text
    }

    // Red until the overrides loader lands (tasks.md T197, US14): `--overrides` is refused today.
    [Fact]
    [Trait("Story", "US14")]
    public async Task Hostile_text_supplied_by_overrides_is_emitted_encoded()
    {
        (int exit, string html, string stderr) = await Compile("--overrides", Path.Combine(Golden, "overrides.json"));

        Assert.True(exit is 0 or 1, $"exit {exit}: {stderr}");
        AssertNothingExecutable(html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html, StringComparison.Ordinal);
        Assert.Contains("value=\"&quot; onfocus=&quot;alert(3)\"", html, StringComparison.Ordinal);
        Assert.Contains(">javascript:alert(4)<", html, StringComparison.Ordinal);   // text, never a URL
        Assert.Contains(">" + Handler + "<", html, StringComparison.Ordinal);
    }

    // ---- the mapper and emitter, directly ----------------------------------------------------------------------------------

    private static readonly Confidence Sure = new(0.95, ConfidenceState.Confirmed);

    private static SemanticControl Control(int n, ControlType type, string text, ElementId? labelFor = null) => new()
    {
        Id = new ElementId(IdStage.Sem, n), VomId = new ElementId(IdStage.Vom, n), Type = type, Text = text, TextRecognized = true, LabelFor = labelFor, Confidence = Sure,
    };

    private static string Generate(params SemanticControl[] controls)
    {
        SemanticContainer page = new() { Id = new ElementId(IdStage.Sem, 0), Type = ContainerType.Page, ChildIds = [.. controls.Select(c => c.Id)], Confidence = Sure };
        MappedPage mapped = new BootstrapMapper().Map(new SemanticUiModel
        {
            Id = "model", MockupId = "sha256:" + new string('0', 64), Page = page, Controls = controls, Containers = [page], Layout = [],
        });
        return HtmlEmitter.Document(HtmlDocumentBuilder.Build(new HtmlDocumentOptions
        {
            UxcVersion = "0.1.0",
            BootstrapVersion = "5.3.8",
            BootstrapCss = new VendoredAsset("vendor/bootstrap/bootstrap.min.css", "sha384-abc"),
            Title = mapped.Title,
        }, mapped.Body));
    }

    public static TheoryData<ControlType> TextBearing =>
        [ControlType.Heading, ControlType.Paragraph, ControlType.Label, ControlType.Button, ControlType.Link, ControlType.Badge, ControlType.TextArea,
         ControlType.Alert, ControlType.TooltipLike, ControlType.Breadcrumb, ControlType.Pagination, ControlType.Unknown, ControlType.Select, ControlType.ListBox];

    [Theory]
    [MemberData(nameof(TextBearing))]
    public void Hostile_text_in_any_control_is_emitted_as_text(ControlType type)
    {
        string html = Generate(Control(1, type, Script + "\n" + Handler + " " + Url + " " + Quote));

        AssertNothingExecutable(html);
        Assert.Contains(type is ControlType.Breadcrumb or ControlType.Pagination ? "&lt;script" : "&lt;script&gt;alert(1)&lt;/script&gt;", html, StringComparison.Ordinal);   // crumbs and pages split at / and >
    }

    [Theory]
    [InlineData(ControlType.TextInput)]
    [InlineData(ControlType.SearchInput)]
    [InlineData(ControlType.NumericInput)]
    public void A_hostile_value_cannot_break_out_of_its_attribute(ControlType type)
    {
        string html = Generate(Control(1, type, Quote + Script));

        AssertNothingExecutable(html);
        Assert.Contains("value=\"&quot; onfocus=&quot;alert(3)&lt;script&gt;alert(1)&lt;/script&gt;\"", html, StringComparison.Ordinal);
        Assert.Equal(Quote + Script, WebUtility.HtmlDecode(AttributeValue().Matches(html).Select(m => m.Groups["v"].Value).Single(v => v.Contains("onfocus", StringComparison.Ordinal))));
    }

    [Fact]
    public void A_hostile_heading_is_an_encoded_title()
    {
        string html = Generate(Control(1, ControlType.Heading, Script));

        Assert.Contains("<title>&lt;script&gt;alert(1)&lt;/script&gt;</title>", html, StringComparison.Ordinal);
        AssertNothingExecutable(html);
    }
}
