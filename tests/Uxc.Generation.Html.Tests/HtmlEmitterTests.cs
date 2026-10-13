using System.Text.Json;
using Uxc.Testing;

namespace Uxc.Generation.Html.Tests;

/// <summary>
/// The typed HTML tree, <see cref="HtmlDocumentBuilder"/> and <see cref="HtmlEmitter"/> (tasks.md T070;
/// contracts/generated-output.md §1; FR-206).
/// </summary>
public sealed class HtmlEmitterTests
{
    private static VendoredAsset Vendored(string path)
    {
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "vendor", "manifest.json")));
        string integrity = manifest.RootElement.GetProperty("packages").EnumerateArray()
            .SelectMany(p => p.GetProperty("files").EnumerateArray())
            .Single(f => f.GetProperty("path").GetString() == path).GetProperty("sha384").GetString()!;
        return new VendoredAsset("vendor/" + path, integrity);
    }

    private static HtmlDocumentOptions Options(bool interactive = false, string? title = "Sign in") => new()
    {
        UxcVersion = "0.1.0",
        BootstrapVersion = "5.3.8",
        BootstrapCss = Vendored("bootstrap/bootstrap.min.css"),
        BootstrapBundle = Vendored("bootstrap/bootstrap.bundle.min.js"),
        Interactive = interactive,
        Title = title,
    };

    [Fact]
    public void The_skeleton_follows_the_output_contract()
    {
        string css = Vendored("bootstrap/bootstrap.min.css").Integrity.Replace("+", "&#x2B;", StringComparison.Ordinal);

        string html = HtmlEmitter.Document(HtmlDocumentBuilder.Build(Options(), [new HtmlElement("main", children: [new HtmlElement("h1", children: [new HtmlText("Sign in")])])]));

        Assert.Equal(
            "<!doctype html>\n" +
            "<html lang=\"en\">\n" +
            "  <head>\n" +
            "    <meta charset=\"utf-8\">\n" +
            "    <meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n" +
            "    <meta name=\"generator\" content=\"uxc 0.1.0; bootstrap 5.3.8\">\n" +
            "    <meta http-equiv=\"Content-Security-Policy\" content=\"default-src &#x27;self&#x27;; img-src &#x27;self&#x27; data:; style-src &#x27;self&#x27;; font-src &#x27;self&#x27;; script-src &#x27;self&#x27;\">\n" +
            $"    <link rel=\"stylesheet\" href=\"vendor/bootstrap/bootstrap.min.css\" integrity=\"{css}\">\n" +
            "    <link rel=\"stylesheet\" href=\"styles/uxc.css\">\n" +
            "    <title>Sign in</title>\n" +
            "  </head>\n" +
            "  <body class=\"uxc-page\">\n" +
            "    <main>\n" +
            "      <h1>Sign in</h1>\n" +
            "    </main>\n" +
            "  </body>\n" +
            "</html>\n",
            html);
    }

    [Fact]
    public void Page_styles_are_linked_after_bootstrap()
    {
        string html = HtmlEmitter.Document(HtmlDocumentBuilder.Build(Options(), []));

        Assert.True(html.IndexOf("vendor/bootstrap/bootstrap.min.css", StringComparison.Ordinal) < html.IndexOf("styles/uxc.css", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_a_heading_the_title_is_untitled_and_the_language_comes_from_the_options()
    {
        string html = HtmlEmitter.Document(HtmlDocumentBuilder.Build(Options(title: null) with { Lang = "de" }, []));

        Assert.Contains("<title>Untitled</title>", html, StringComparison.Ordinal);
        Assert.Contains("<html lang=\"de\">", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_an_interactive_page_links_the_integrity_pinned_bundle_last()
    {
        string plain = HtmlEmitter.Document(HtmlDocumentBuilder.Build(Options(), [new HtmlElement("main")]));
        string interactive = HtmlEmitter.Document(HtmlDocumentBuilder.Build(Options(interactive: true), [new HtmlElement("main")]));

        Assert.DoesNotContain("<script", plain, StringComparison.Ordinal);
        Assert.Single(interactive.Split("<script"), s => s.Contains("vendor/bootstrap/bootstrap.bundle.min.js", StringComparison.Ordinal));
        Assert.Contains("integrity=\"sha384-", interactive, StringComparison.Ordinal);
        Assert.True(interactive.IndexOf("<script", StringComparison.Ordinal) > interactive.IndexOf("</main>", StringComparison.Ordinal));
        Assert.Throws<ArgumentException>(() => HtmlDocumentBuilder.Build(Options(interactive: true) with { BootstrapBundle = null }, []));
    }

    [Fact]
    public void Text_and_attribute_values_are_always_encoded()
    {
        HtmlElement label = LabelElementPolicy.Label("a\"><script>alert(1)</script>", [new("class", "x & y")], [new HtmlText("<b>Name</b> & \"quotes\" 'single'")]);

        string html = HtmlEmitter.Fragment(label);

        Assert.Equal(
            "<label for=\"a&quot;&gt;&lt;script&gt;alert(1)&lt;/script&gt;\" class=\"x &amp; y\">&lt;b&gt;Name&lt;/b&gt; &amp; &quot;quotes&quot; &#x27;single&#x27;</label>\n",
            html);
        Assert.DoesNotContain("<script", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Non_ascii_text_is_written_as_character_references()
    {
        string html = HtmlEmitter.Fragment(new HtmlElement("p", children: [new HtmlText("Café – 日本")]));

        Assert.Equal("<p>Caf&#xE9; &#x2013; &#x65E5;&#x672C;</p>\n", html);
        Assert.All(html, c => Assert.True(c < 128));
    }

    [Theory]
    [InlineData("onclick")]
    [InlineData("onload")]
    [InlineData("style")]
    [InlineData("Class")]
    [InlineData("data x")]
    public void Event_handlers_inline_styles_and_malformed_attributes_are_refused(string name)
    {
        Assert.Throws<ArgumentException>(() => new HtmlElement("div", [new(name, "x")]));
    }

    [Theory]
    [InlineData("a", "href", "javascript:alert(1)")]
    [InlineData("a", "href", " JavaScript:alert(1)")]
    [InlineData("a", "href", "https://example.com/")]
    [InlineData("a", "href", "//example.com/")]
    [InlineData("img", "src", "http://example.com/a.png")]
    [InlineData("a", "href", "data:text/html,<script>")]
    [InlineData("img", "src", "data:text/html,hi")]
    public void Urls_with_a_scheme_are_refused(string element, string attribute, string url)
    {
        Assert.Throws<ArgumentException>(() => new HtmlElement(element, [new(attribute, url)]));
    }

    [Theory]
    [InlineData("a", "href", "#section")]
    [InlineData("a", "href", "other.html?x=1:2")]
    [InlineData("img", "src", "assets/regions/sem-00012.png")]
    [InlineData("img", "src", "data:image/png;base64,iVBORw0KGgo=")]
    public void Relative_urls_and_image_data_uris_are_allowed(string element, string attribute, string url)
    {
        HtmlElement node = new(element, [new(attribute, url), new("alt", "")]);

        Assert.Equal(url, node.Attributes[0].Value);
    }

    [Theory]
    [InlineData("script")]
    [InlineData("style")]
    [InlineData("iframe")]
    [InlineData("object")]
    [InlineData("embed")]
    [InlineData("custom-element")]
    public void Elements_outside_the_allow_list_are_refused(string name)
    {
        Assert.Throws<ArgumentException>(() => new HtmlElement(name));
    }

    [Fact]
    public void Void_elements_have_no_end_tag_and_no_children()
    {
        HtmlElement input = new("input", [new("class", "form-control"), new("id", "email"), new("disabled", null)]);

        Assert.Equal("<input class=\"form-control\" id=\"email\" disabled>\n", HtmlEmitter.Fragment(input));
        Assert.Throws<ArgumentException>(() => new HtmlElement("input", children: [new HtmlText("x")]));
    }

    [Fact]
    public void Duplicate_attributes_are_refused()
    {
        Assert.Throws<ArgumentException>(() => new HtmlElement("div", [new("class", "a"), new("class", "b")]));
    }

    [Fact]
    public void Nested_elements_are_indented_and_text_only_elements_stay_on_one_line()
    {
        HtmlElement form = new("form", children:
        [
            LabelElementPolicy.Label("name", [], [new HtmlText("Name")]),
            new HtmlElement("input", [new("id", "name"), new("class", "form-control")]),
            new HtmlElement("div"),
        ]);

        Assert.Equal(
            "<form>\n" +
            "  <label for=\"name\">Name</label>\n" +
            "  <input id=\"name\" class=\"form-control\">\n" +
            "  <div></div>\n" +
            "</form>\n",
            HtmlEmitter.Fragment(form));
    }

    [Fact]
    public void Emitting_is_deterministic()
    {
        HtmlElement page = HtmlDocumentBuilder.Build(Options(interactive: true), [new HtmlElement("p", children: [new HtmlText("x")])]);

        Assert.Equal(HtmlEmitter.Document(page), HtmlEmitter.Document(HtmlDocumentBuilder.Build(Options(interactive: true), [new HtmlElement("p", children: [new HtmlText("x")])])));
        Assert.DoesNotContain("\r", HtmlEmitter.Document(page), StringComparison.Ordinal);
    }

    [Fact]
    public void A_malformed_integrity_value_is_refused()
    {
        Assert.Throws<ArgumentException>(() => HtmlDocumentBuilder.Build(Options() with { BootstrapCss = new VendoredAsset("vendor/bootstrap/bootstrap.min.css", "sha256-abc") }, []));
    }
}
