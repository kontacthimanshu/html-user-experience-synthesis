using Uxc.Generation.Css;
using Uxc.Generation.Html;

namespace Uxc.Generation.Bootstrap;

/// <summary>
/// Puts raster crops into the mapped page (research R-016; tasks.md T073): an element whose crop is meaningful media
/// becomes an <c>&lt;img&gt;</c> of that crop, keeping its classes (so its rule still sizes and places it), with the
/// type placeholder alt text <c>Image</c> and <c>data-uxc-alt="todo"</c> for review (FR-138). Background crops need no
/// markup: their CSS rules reference them.
/// </summary>
public static class RasterRegions
{
    /// <summary>The alt text of a meaningful image without a recognised caption.</summary>
    public const string ImageAlt = "Image";

    /// <summary>The page with each image crop's element replaced by its <c>&lt;img&gt;</c>.</summary>
    public static MappedPage Apply(MappedPage page, RasterExport export)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(export);
        Dictionary<string, RasterAsset> images = [];
        Dictionary<Uxc.Core.Ids.ElementId, StyleTarget> targets = page.Elements.ToDictionary(e => e.SemanticId);
        foreach (RasterAsset asset in export.Assets.Where(a => a.Usage == RasterUsage.Image))
        {
            images[targets[asset.SemanticId].ClassName] = asset;
        }

        if (images.Count == 0)
        {
            return page;
        }

        HashSet<string> replaced = [];
        IReadOnlyList<HtmlNode> body = [.. page.Body.Select(n => Rewrite(n, images, replaced))];
        return page with
        {
            Body = body,
            Elements = [.. page.Elements.Select(e => replaced.Contains(e.ClassName) ? e with { Tag = "img", FrameworkClasses = [], Parts = [] } : e)],
        };
    }

    private static HtmlNode Rewrite(HtmlNode node, Dictionary<string, RasterAsset> images, HashSet<string> replaced)
    {
        if (node is not HtmlElement element)
        {
            return node;
        }

        string? classes = element.Attributes.FirstOrDefault(a => a.Name == "class")?.Value;
        string? match = classes?.Split(' ').FirstOrDefault(images.ContainsKey);
        if (match is not null)
        {
            replaced.Add(match);
            return new HtmlElement("img", [new("src", images[match].Path), new("alt", ImageAlt), new("data-uxc-alt", "todo"), new("class", classes!)]);
        }

        return element.Children.Count == 0
            ? element
            : element.Rebuild(element.Attributes, [.. element.Children.Select(c => Rewrite(c, images, replaced))]);
    }
}
