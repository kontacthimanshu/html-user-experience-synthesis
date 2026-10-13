using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace Uxc.Generation.Html;

/// <summary>
/// A node of the typed HTML tree (tasks.md T070). Generated pages are built only from these nodes and serialised only
/// by <see cref="HtmlEmitter"/>, which encodes every text and attribute value: no string concatenation of markup
/// anywhere (FR-206).
/// </summary>
public abstract record HtmlNode;

/// <summary>Text content; encoded on output.</summary>
/// <param name="Value">The raw text.</param>
public sealed record HtmlText(string Value) : HtmlNode;

/// <summary>An attribute: a name and a value (encoded on output), or a boolean attribute when the value is <see langword="null"/>.</summary>
public sealed record HtmlAttribute(string Name, string? Value);

/// <summary>
/// An element. The constructor enforces the output contract (contracts/generated-output.md §1):
/// <list type="bullet">
/// <item>only known element names; never <c>script</c>, <c>style</c>, <c>iframe</c>, <c>object</c> or <c>embed</c>
/// (the vendored Bootstrap bundle is added by <see cref="HtmlDocumentBuilder"/> alone);</item>
/// <item>attribute names are lower-case HTML names; never <c>on*</c> event handlers and never <c>style</c>;</item>
/// <item>URL attributes are relative paths, fragments, or (for images) <c>data:image/</c> URIs: never a
/// <c>javascript:</c> or other scheme;</item>
/// <item>void elements have no children.</item>
/// </list>
/// </summary>
public sealed partial record HtmlElement : HtmlNode
{
    /// <summary>Elements that never have content or an end tag.</summary>
    public static FrozenSet<string> VoidElements { get; } = new[] { "meta", "link", "input", "img", "br", "hr", "source", "col", "wbr" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The element names a generated page may contain.</summary>
    public static FrozenSet<string> AllowedElements { get; } = new[]
    {
        "html", "head", "body", "title", "meta", "link",
        "main", "header", "footer", "nav", "aside", "section", "article", "div", "span", "p",
        "h1", "h2", "h3", "h4", "h5", "h6", "label", "input", "textarea", "select", "option", "optgroup", "button", "a", "img",
        "form", "fieldset", "legend", "ul", "ol", "li", "dl", "dt", "dd", "table", "caption", "thead", "tbody", "tfoot", "tr", "th", "td",
        "col", "colgroup", "figure", "figcaption", "picture", "source", "small", "strong", "em", "b", "i", "s", "u", "mark", "abbr",
        "br", "hr", "wbr", "progress", "meter", "output", "details", "summary", "dialog", "svg", "use",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> UrlAttributes = new[] { "href", "src", "action", "formaction", "poster", "srcset" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Creates an element after checking it against the output contract.</summary>
    /// <exception cref="ArgumentException">The element, an attribute or a URL breaks the contract.</exception>
    public HtmlElement(string name, IReadOnlyList<HtmlAttribute>? attributes = null, IReadOnlyList<HtmlNode>? children = null)
        : this(name, attributes ?? [], children ?? [], trusted: false)
    {
    }

    // The document builder's own elements (the vendored, integrity-pinned script) skip the allow-list only.
    internal HtmlElement(string name, IReadOnlyList<HtmlAttribute> attributes, IReadOnlyList<HtmlNode> children, bool trusted)
        : this(name, attributes, children, trusted, label: false)
    {
    }

    // `label`: created by LabelElementPolicy, the only code path allowed to create <label> (FR-215, tasks.md T191).
    internal HtmlElement(string name, IReadOnlyList<HtmlAttribute> attributes, IReadOnlyList<HtmlNode> children, bool trusted, bool label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(attributes);
        ArgumentNullException.ThrowIfNull(children);
        if (!trusted && !AllowedElements.Contains(name))
        {
            throw new ArgumentException($"<{name}> is not an element a generated page may contain.", nameof(name));
        }

        if (name == "label" && !label)
        {
            throw new ArgumentException("A <label> is created only by LabelElementPolicy, with a resolved 'for' (FR-215).", nameof(name));
        }

        if (VoidElements.Contains(name) && children.Count > 0)
        {
            throw new ArgumentException($"<{name}> is a void element and cannot have children.", nameof(children));
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (HtmlAttribute attribute in attributes)
        {
            Check(name, attribute);
            if (!seen.Add(attribute.Name))
            {
                throw new ArgumentException($"<{name}> has the attribute '{attribute.Name}' twice.", nameof(attributes));
            }
        }

        Name = name;
        Attributes = attributes;
        Children = children;
    }

    /// <summary>
    /// This element with other <paramref name="attributes"/> and <paramref name="children"/>, checked like any element. A rebuilt
    /// <c>&lt;label&gt;</c> (made by <see cref="LabelElementPolicy"/>) must keep the same resolved <c>for</c>.
    /// </summary>
    /// <exception cref="ArgumentException">An attribute breaks the contract, or a label's <c>for</c> changed.</exception>
    public HtmlElement Rebuild(IReadOnlyList<HtmlAttribute> attributes, IReadOnlyList<HtmlNode> children)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        ArgumentNullException.ThrowIfNull(children);
        bool label = Name == "label";
        if (label && attributes.FirstOrDefault(a => a.Name == "for")?.Value != Attributes.FirstOrDefault(a => a.Name == "for")?.Value)
        {
            throw new ArgumentException("A rebuilt <label> keeps the 'for' LabelElementPolicy resolved (FR-215).", nameof(attributes));
        }

        return new HtmlElement(Name, attributes, children, trusted: false, label: label);
    }

    /// <summary>The element name.</summary>
    public string Name { get; }

    /// <summary>Attributes, in output order.</summary>
    public IReadOnlyList<HtmlAttribute> Attributes { get; }

    /// <summary>Child nodes, in order.</summary>
    public IReadOnlyList<HtmlNode> Children { get; }

    /// <summary>True for an element with no end tag.</summary>
    public bool IsVoid => VoidElements.Contains(Name);

    private static void Check(string element, HtmlAttribute attribute)
    {
        string name = attribute.Name;
        if (!AttributeName().IsMatch(name))
        {
            throw new ArgumentException($"'{name}' is not a valid attribute name (lower-case letters, digits and - only).", nameof(attribute));
        }

        if (name.StartsWith("on", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Event-handler attributes are never generated: '{name}' on <{element}>.", nameof(attribute));
        }

        if (name == "style")
        {
            throw new ArgumentException($"Inline styles are never generated (all presentation lives in styles/uxc.css): style on <{element}>.", nameof(attribute));
        }

        if (UrlAttributes.Contains(name) && attribute.Value is string url && !SafeUrl(element, url))
        {
            throw new ArgumentException($"{name}=\"{url}\" on <{element}> is not a relative path, a fragment or an image data URI.", nameof(attribute));
        }
    }

    // A relative path or fragment; or, on images and sources, an image data URI. No scheme otherwise.
    private static bool SafeUrl(string element, string url)
    {
        string trimmed = url.Trim();
        if (trimmed.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
        {
            return element is "img" or "source";
        }

        int colon = trimmed.IndexOf(':', StringComparison.Ordinal);
        int boundary = trimmed.IndexOfAny(['/', '?', '#']);
        bool hasScheme = colon >= 0 && (boundary < 0 || colon < boundary);
        return !hasScheme && !trimmed.StartsWith("//", StringComparison.Ordinal) && !trimmed.Any(char.IsControl);
    }

    [GeneratedRegex("^[a-z][a-z0-9-]*$")]
    private static partial Regex AttributeName();
}
