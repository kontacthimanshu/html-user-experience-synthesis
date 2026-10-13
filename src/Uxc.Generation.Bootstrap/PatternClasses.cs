using Uxc.Core.Ids;
using Uxc.Generation.Css;
using Uxc.Generation.Html;

namespace Uxc.Generation.Bootstrap;

/// <summary>
/// Gives the members of each pattern group their shared class (tasks.md T168; FR-150): an element whose semantic element is a
/// member carries <c>uxc-pattern-&lt;k&gt;</c> after its own classes, so <see cref="CssConsolidator"/> can move what the members
/// share into one rule for it.
/// </summary>
public static class PatternClasses
{
    /// <summary>The page with each member's element carrying its group's shared class.</summary>
    public static MappedPage Apply(MappedPage page, IReadOnlyDictionary<ElementId, string> shared)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(shared);
        Dictionary<string, string> byClass = page.Elements
            .Where(e => shared.ContainsKey(e.SemanticId))
            .GroupBy(e => e.ClassName, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => shared[g.First().SemanticId], StringComparer.Ordinal);
        return byClass.Count == 0 ? page : page with { Body = [.. page.Body.Select(n => Rewrite(n, byClass))] };
    }

    private static HtmlNode Rewrite(HtmlNode node, Dictionary<string, string> byClass)
    {
        if (node is not HtmlElement element)
        {
            return node;
        }

        IReadOnlyList<HtmlNode> children = element.Children.Count == 0 ? element.Children : [.. element.Children.Select(c => Rewrite(c, byClass))];
        string? classes = element.Attributes.FirstOrDefault(a => a.Name == "class")?.Value;
        string? match = classes?.Split(' ').FirstOrDefault(byClass.ContainsKey);
        IReadOnlyList<HtmlAttribute> attributes = match is null || classes!.Split(' ').Contains(byClass[match], StringComparer.Ordinal)
            ? element.Attributes
            : [.. element.Attributes.Select(a => a.Name == "class" ? new HtmlAttribute("class", $"{classes} {byClass[match]}") : a)];
        return ReferenceEquals(attributes, element.Attributes) && ReferenceEquals(children, element.Children)
            ? element
            : element.Rebuild(attributes, children);
    }
}
