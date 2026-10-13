namespace Uxc.Generation.Html;

/// <summary>
/// The only code path allowed to create a <c>&lt;label&gt;</c> (tasks.md T191; FR-215, FR-216, research R-021): a label is
/// emitted only with a resolved <c>for</c>, the id of the generated form control it names. All other label-like text (an
/// unresolved label, an eyebrow above a heading, a section heading above a field) is emitted as non-form text.
/// </summary>
/// <remarks>
/// <see cref="HtmlElement"/>'s public constructor refuses <c>label</c>, so no generator can bypass this; and
/// <see cref="Unresolved"/> lists every label whose <c>for</c> names no form control in the finished page, which
/// <see cref="HtmlDocumentBuilder"/> refuses.
/// </remarks>
public static class LabelElementPolicy
{
    /// <summary>The elements a label may name.</summary>
    public static readonly IReadOnlySet<string> FormControls = new HashSet<string>(StringComparer.Ordinal) { "input", "select", "textarea", "button", "meter", "output", "progress" };

    /// <summary>A <c>&lt;label for="<paramref name="forId"/>"&gt;</c> with <paramref name="attributes"/> and <paramref name="children"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="forId"/> is empty, or the attributes carry their own <c>for</c>.</exception>
    public static HtmlElement Label(string forId, IReadOnlyList<HtmlAttribute> attributes, IReadOnlyList<HtmlNode> children)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(forId);
        ArgumentNullException.ThrowIfNull(attributes);
        ArgumentNullException.ThrowIfNull(children);
        if (attributes.Any(a => a.Name == "for"))
        {
            throw new ArgumentException("The label's 'for' is its resolved target, given once.", nameof(attributes));
        }

        return new HtmlElement("label", [new("for", forId), .. attributes], children, trusted: false, label: true);
    }

    /// <summary>The labels under <paramref name="nodes"/> whose <c>for</c> names no form control with that id among them.</summary>
    public static IReadOnlyList<string> Unresolved(IReadOnlyList<HtmlNode> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        List<HtmlElement> all = [];
        void Walk(HtmlNode node)
        {
            if (node is HtmlElement e)
            {
                all.Add(e);
                foreach (HtmlNode child in e.Children)
                {
                    Walk(child);
                }
            }
        }

        foreach (HtmlNode node in nodes)
        {
            Walk(node);
        }

        HashSet<string> controls = [.. all.Where(e => FormControls.Contains(e.Name)).Select(e => e.Attributes.FirstOrDefault(a => a.Name == "id")?.Value).OfType<string>()];
        return [.. all.Where(e => e.Name == "label").Select(e => e.Attributes.FirstOrDefault(a => a.Name == "for")?.Value ?? string.Empty).Where(id => !controls.Contains(id))];
    }
}
