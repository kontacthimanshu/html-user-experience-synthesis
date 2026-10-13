namespace Uxc.Generation.Html;

/// <summary>A vendored file referenced by the page: its path under the output and its Subresource-Integrity value.</summary>
/// <param name="Path">The output-relative path, for example <c>vendor/bootstrap/bootstrap.min.css</c>.</param>
/// <param name="Integrity">The <c>sha384-…</c> value from <c>vendor/manifest.json</c>, emitted verbatim.</param>
public sealed record VendoredAsset(string Path, string Integrity)
{
    /// <summary>Checks the path and integrity value.</summary>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Path);
        if (!Integrity.StartsWith("sha384-", StringComparison.Ordinal) || Integrity.Length <= "sha384-".Length)
        {
            throw new ArgumentException($"The integrity of {Path} must be a sha384- Subresource-Integrity value, not '{Integrity}'.", nameof(Integrity));
        }
    }
}

/// <summary>What the document skeleton is built from (contracts/generated-output.md §1).</summary>
public sealed record HtmlDocumentOptions
{
    /// <summary>The uxc version, for the generator meta.</summary>
    public required string UxcVersion { get; init; }

    /// <summary>The Bootstrap release, for the generator meta.</summary>
    public required string BootstrapVersion { get; init; }

    /// <summary>The vendored Bootstrap stylesheet.</summary>
    public required VendoredAsset BootstrapCss { get; init; }

    /// <summary>The vendored Bootstrap Icons stylesheet, linked when an icon is drawn by its glyph (tasks.md T160); else none.</summary>
    public VendoredAsset? BootstrapIconsCss { get; init; }

    /// <summary>The vendored Bootstrap script bundle, linked only when <see cref="Interactive"/>.</summary>
    public VendoredAsset? BootstrapBundle { get; init; }

    /// <summary>
    /// Whether the page links the Bootstrap bundle: <c>--interactive</c> was given and the model needs it (a component
    /// whose behaviour is Bootstrap's). Requires <see cref="BootstrapBundle"/>.
    /// </summary>
    public bool Interactive { get; init; }

    /// <summary>The document language (config; default <c>en</c>).</summary>
    public string Lang { get; init; } = "en";

    /// <summary>The title: the most prominent heading's text, or <see langword="null"/> for <c>Untitled</c>.</summary>
    public string? Title { get; init; }
}

/// <summary>
/// Builds the generated page's document skeleton (contracts/generated-output.md §1; tasks.md T070) around the body
/// content produced by the mapper.
/// </summary>
/// <remarks>
/// The head carries, in order: the charset, the viewport, the generator meta (<c>uxc &lt;version&gt;; bootstrap
/// &lt;version&gt;</c>), the Content-Security-Policy (no inline script or style may run), the Bootstrap stylesheet with
/// its integrity, <c>styles/uxc.css</c> after it so PXR-derived rules override framework defaults (FR-147), and the
/// title. The body has the class <c>uxc-page</c>. The Bootstrap bundle is the only script there can ever be: an
/// external, integrity-pinned file, appended last when the page is interactive.
/// </remarks>
public static class HtmlDocumentBuilder
{
    /// <summary>The Content-Security-Policy of every generated page.</summary>
    public const string ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; style-src 'self'; font-src 'self'; script-src 'self'";

    /// <summary>The page stylesheet, linked after Bootstrap.</summary>
    public const string StylesheetPath = "styles/uxc.css";

    /// <summary>The body class of every generated page.</summary>
    public const string BodyClass = "uxc-page";

    /// <summary>The title when the page has no heading.</summary>
    public const string UntitledTitle = "Untitled";

    /// <summary>The <c>&lt;html&gt;</c> element of a page whose body holds <paramref name="body"/>.</summary>
    public static HtmlElement Build(HtmlDocumentOptions options, IReadOnlyList<HtmlNode> body)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(body);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.UxcVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.BootstrapVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Lang);
        options.BootstrapCss.Validate();
        if (options.Interactive && options.BootstrapBundle is null)
        {
            throw new ArgumentException("An interactive page needs the Bootstrap bundle.", nameof(options));
        }

        options.BootstrapBundle?.Validate();
        options.BootstrapIconsCss?.Validate();
        string title = string.IsNullOrWhiteSpace(options.Title) ? UntitledTitle : options.Title.Trim();
        if (LabelElementPolicy.Unresolved(body) is { Count: > 0 } unresolved)
        {
            throw new ArgumentException($"A <label> must name a generated form control (FR-215); unresolved: {string.Join(", ", unresolved)}.", nameof(body));
        }

        List<HtmlNode> meta =
        [
            new HtmlElement("meta", [new("charset", "utf-8")]),
            new HtmlElement("meta", [new("name", "viewport"), new("content", "width=device-width, initial-scale=1")]),
            new HtmlElement("meta", [new("name", "generator"), new("content", $"uxc {options.UxcVersion}; bootstrap {options.BootstrapVersion}")]),
            new HtmlElement("meta", [new("http-equiv", "Content-Security-Policy"), new("content", ContentSecurityPolicy)]),
            new HtmlElement("link", [new("rel", "stylesheet"), new("href", options.BootstrapCss.Path), new("integrity", options.BootstrapCss.Integrity)]),
        ];
        if (options.BootstrapIconsCss is VendoredAsset icons)
        {
            meta.Add(new HtmlElement("link", [new("rel", "stylesheet"), new("href", icons.Path), new("integrity", icons.Integrity)]));
        }

        meta.Add(new HtmlElement("link", [new("rel", "stylesheet"), new("href", StylesheetPath)]));
        meta.Add(new HtmlElement("title", children: [new HtmlText(title)]));
        HtmlElement head = new("head", children: meta);

        List<HtmlNode> content = [.. body];
        if (options.Interactive)
        {
            HtmlElement script = new("script", [new("src", options.BootstrapBundle!.Path), new("integrity", options.BootstrapBundle.Integrity)], [], trusted: true);
            content.Add(script);
        }

        return new HtmlElement("html", [new("lang", options.Lang)],
        [
            head,
            new HtmlElement("body", [new("class", BodyClass)], content),
        ]);
    }
}
