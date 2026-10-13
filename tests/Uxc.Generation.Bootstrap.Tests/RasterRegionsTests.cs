using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Generation.Css;
using Uxc.Generation.Html;

namespace Uxc.Generation.Bootstrap.Tests;

/// <summary><see cref="RasterRegions"/> (tasks.md T073): meaningful media crops become images in the mapped page.</summary>
public sealed class RasterRegionsTests
{
    private static readonly ElementId Photo = new(IdStage.Sem, 16);
    private static readonly ElementId Logo = new(IdStage.Sem, 2);

    private static MappedPage Page() => new(
        [new HtmlElement("main", [new("class", "uxc-page-0")],
        [
            new HtmlElement("div", [new("class", "pxr-visual-region uxc-unknown-16")], [new HtmlElement("div", [new("class", "pxr-visual-region uxc-unknown-17")])]),
            new HtmlElement("div", [new("class", "pxr-visual-region uxc-unknown-2")]),
        ])],
        null,
        [new StyleTarget(new ElementId(IdStage.Sem, 0), "uxc-page-0", "main"), new StyleTarget(Photo, "uxc-unknown-16", "div"),
            new StyleTarget(new ElementId(IdStage.Sem, 17), "uxc-unknown-17", "div"), new StyleTarget(Logo, "uxc-unknown-2", "div")]);

    private static RasterExport Export() => new(
        [
            new RasterAsset(Logo, new ElementId(IdStage.Vom, 2), "assets/regions/sem-00002.png", new Box(0, 0, 10, 10), RasterUsage.Background, "IconRegion is not representable in CSS", []),
            new RasterAsset(Photo, new ElementId(IdStage.Vom, 16), "assets/regions/sem-00016.png", new Box(0, 0, 100, 60), RasterUsage.Image, "ImageRegion is not representable in CSS", []),
        ],
        [],
        0.1);

    [Fact]
    public void A_meaningful_image_crop_replaces_its_element_with_an_img_keeping_its_classes()
    {
        MappedPage page = RasterRegions.Apply(Page(), Export());
        string html = string.Concat(page.Body.Select(HtmlEmitter.Fragment));

        Assert.Contains("<img src=\"assets/regions/sem-00016.png\" alt=\"Image\" data-uxc-alt=\"todo\" class=\"pxr-visual-region uxc-unknown-16\">", html, StringComparison.Ordinal);
        Assert.DoesNotContain("uxc-unknown-17", html, StringComparison.Ordinal);
        Assert.Equal("img", page.Elements.Single(e => e.SemanticId == Photo).Tag);
    }

    [Fact]
    public void A_background_crop_leaves_the_markup_alone()
    {
        string html = string.Concat(RasterRegions.Apply(Page(), Export()).Body.Select(HtmlEmitter.Fragment));

        Assert.Contains("<div class=\"pxr-visual-region uxc-unknown-2\"></div>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_image_crops_the_page_is_unchanged()
    {
        MappedPage page = Page();

        Assert.Same(page, RasterRegions.Apply(page, new RasterExport([], [], 0)));
    }
}
