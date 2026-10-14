using Uxc.Core.Ids;

namespace Uxc.Generation.Html;

/// <summary>
/// Gives every element of the generated page's body (the body included) an <c>id</c>, so each one can be addressed,
/// traced in <c>source-map.json</c> and renamed.
/// </summary>
/// <remarks>
/// An id already set (a form control's, which labels and ARIA relations point at) is kept. An element that renders a
/// semantic element gets that element's id (<c>sem-00029</c>), unless the id is already taken (a check box's wrapper,
/// whose input has it). Any other element is named after its nearest ancestor and its place there:
/// <c>sem-00036-div-2</c> for the second <c>div</c> child of <c>sem-00036</c>, <c>sem-00012-option-1</c>. The body is
/// <see cref="BodyId"/>; the vendored Bootstrap bundle's <c>script</c> has none. Ids depend only on the tree, so identical pages get identical ids.
/// </remarks>
public static class ElementIds
{
    /// <summary>The body's id.</summary>
    public const string BodyId = "uxc-body";

    /// <summary>
    /// <paramref name="document"/> with an id on every body element.
    /// </summary>
    /// <param name="document">The <c>&lt;html&gt;</c> element.</param>
    /// <param name="elementOfClass">The semantic element each per-element class renders.</param>
    /// <param name="idOf">The id of a semantic element, for example <c>sem-00012</c>.</param>
    public static HtmlElement Assign(HtmlElement document, IReadOnlyDictionary<string, ElementId> elementOfClass, Func<ElementId, string> idOf)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(elementOfClass);
        ArgumentNullException.ThrowIfNull(idOf);

        HashSet<string> used = new(StringComparer.Ordinal);
        Collect(document, used);
        return document.Rebuild(document.Attributes, [.. document.Children.Select(c => c is HtmlElement { Name: "body" } body ? Name(body, BodyId, elementOfClass, idOf, used) : c)]);
    }

    /// <summary>An element's id, or <see langword="null"/>.</summary>
    public static string? IdOf(HtmlElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.Attributes.FirstOrDefault(a => a.Name == "id")?.Value;
    }

    private static void Collect(HtmlElement element, HashSet<string> used)
    {
        if (IdOf(element) is string id)
        {
            used.Add(id);
        }

        foreach (HtmlElement child in element.Children.OfType<HtmlElement>())
        {
            Collect(child, used);
        }
    }

    // `fallback`: the id the element takes when it has none and renders no semantic element whose id is free.
    private static HtmlElement Name(HtmlElement element, string fallback, IReadOnlyDictionary<string, ElementId> elementOfClass, Func<ElementId, string> idOf, HashSet<string> used)
    {
        List<HtmlAttribute> attributes = [.. element.Attributes];
        string? id = IdOf(element);
        if (id is null)
        {
            string[] classes = element.Attributes.FirstOrDefault(a => a.Name == "class")?.Value?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
            id = classes.Where(elementOfClass.ContainsKey).Select(c => idOf(elementOfClass[c])).FirstOrDefault(c => !used.Contains(c)) ?? Free(fallback, used);
            used.Add(id);
            int at = attributes.FindIndex(a => a.Name == "class");
            attributes.Insert(at < 0 ? 0 : at + 1, new HtmlAttribute("id", id));
        }

        Dictionary<string, int> seen = new(StringComparer.Ordinal);
        List<HtmlNode> children = [];
        foreach (HtmlNode child in element.Children)
        {
            if (child is HtmlElement { Name: not "script" } e)   // the vendored bundle stays as the document builder made it
            {
                int n = seen[e.Name] = seen.GetValueOrDefault(e.Name) + 1;
                children.Add(Name(e, $"{id}-{e.Name}-{n}", elementOfClass, idOf, used));
            }
            else
            {
                children.Add(child);
            }
        }

        return element.Rebuild(attributes, children);
    }

    // The fallback, suffixed when an id already in the page has it.
    private static string Free(string id, HashSet<string> used)
    {
        string free = id;
        for (int n = 2; used.Contains(free); n++)
        {
            free = $"{id}-{n}";
        }

        return free;
    }
}
