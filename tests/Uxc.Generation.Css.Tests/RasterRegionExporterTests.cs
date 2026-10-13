using Cssimg.Core.Pixels;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Semantic.Model;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Generation.Css.Tests;

/// <summary>
/// <see cref="RasterRegionExporter"/> (tasks.md T073; research R-016): on the login golden compiled with
/// <c>--ocr none</c>, every text line must be preserved as exact source pixels.
/// </summary>
public sealed class RasterRegionExporterTests
{
    private static readonly Lazy<RasterExport> Export = new(() => Run(CssGeneratorTests.Login.Value));

    private static RasterExport Run(CssGeneratorTests.Run run) =>
        new RasterRegionExporter().Export(new RasterInputs(run.Model, run.Vom, run.Matrix, CssGeneratorTests.Targets(run.Model)));

    [Fact]
    public void Without_ocr_every_text_line_is_cropped_onto_the_element_that_owns_it()
    {
        CssGeneratorTests.Run run = CssGeneratorTests.Login.Value;

        Assert.All(run.Model.TextContent, t =>
        {
            RasterAsset asset = Assert.Single(Export.Value.Assets, a => a.VomId == t.VomId);
            Assert.Equal(t.SemanticId, asset.SemanticId);
            Assert.Equal(RasterUsage.Background, asset.Usage);
            Assert.Equal(run.Vom[t.VomId].Bounds, asset.Source);
            Assert.Equal($"assets/regions/{t.SemanticId.ToString().Replace(':', '-')}-{t.VomId.ToString().Replace(':', '-')}.png", asset.Path);
            Assert.Equal("text not recognised", asset.Reason);
        });
    }

    [Fact]
    public void A_crop_is_the_exact_source_pixels()
    {
        CssGeneratorTests.Run run = CssGeneratorTests.Login.Value;

        Assert.All(Export.Value.Assets, asset =>
        {
            using Image<Rgba32> png = Image.Load<Rgba32>(asset.Png);
            Assert.Equal((asset.Source.Width, asset.Source.Height), (png.Width, png.Height));
            for (int y = 0; y < png.Height; y++)
            {
                for (int x = 0; x < png.Width; x++)
                {
                    Rgba source = run.Matrix[asset.Source.X + x, asset.Source.Y + y];
                    Assert.Equal(new Rgba32(source.R, source.G, source.B, source.A), png[x, y]);
                }
            }
        });
    }

    [Fact]
    public void The_text_area_counts_toward_the_raster_fallback_ratio()
    {
        CssGeneratorTests.Run run = CssGeneratorTests.Login.Value;
        HashSet<(int, int)> pixels = [];
        foreach (RasterAsset a in Export.Value.Assets)
        {
            for (int y = a.Source.Y; y < a.Source.Bottom; y++)
            {
                for (int x = a.Source.X; x < a.Source.Right; x++)
                {
                    pixels.Add((x, y));
                }
            }
        }

        double expected = Math.Round(pixels.Count / (double)(run.Vom.Width * run.Vom.Height), 4, MidpointRounding.AwayFromZero);
        Assert.Equal(expected, Export.Value.AreaRatio);
        Assert.True(Export.Value.AreaRatio > 0);
        Assert.True(run.Model.TextContent.Sum(t => run.Vom[t.VomId].Bounds.Area) / (double)(run.Vom.Width * run.Vom.Height) <= Export.Value.AreaRatio + 0.0001);
    }

    [Fact]
    public void A_field_shows_its_unrecognised_value_as_a_background_at_the_values_position()
    {
        // The email placeholder sits 13 px in and 12 px down inside its input.
        CssGeneratorTests.Run run = CssGeneratorTests.Login.Value;
        SemanticControl field = run.Model.Controls.Single(c => c.Type == ControlType.TextInput && run.Vom[c.VomId].Bounds.IoU(new Box(471, 347, 340, 38)) >= 0.9);
        CssRule rule = Assert.Single(Export.Value.Rules, r => r.Selector == "." + StyleNames.ClassOf("TextInput", field.Id));
        Dictionary<string, string> d = rule.Declarations.ToDictionary(x => x.Property, x => x.Value);
        Box value = Export.Value.Assets.Single(a => a.SemanticId == field.Id).Source;
        Box box = run.Vom[field.VomId].Bounds;

        Assert.StartsWith("url(\"../assets/regions/sem-", d["background-image"], StringComparison.Ordinal);
        Assert.Equal("no-repeat", d["background-repeat"]);
        Assert.Equal("border-box", d["background-origin"]);
        Assert.Equal($"{Css.Px(value.X - box.X)} {Css.Px(value.Y - box.Y)}", d["background-position"]);
        Assert.Equal($"{Css.Px(value.Width)} {Css.Px(value.Height)}", d["background-size"]);
        Assert.StartsWith(field.Id.ToString(), rule.SourceMap, StringComparison.Ordinal);
    }

    [Fact]
    public void Export_bytes_are_deterministic_and_the_rules_emit()
    {
        RasterExport again = Run(CssGeneratorTests.Login.Value);

        Assert.Equal(Export.Value.Assets.Select(a => (a.Path, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(a.Png)))),
            again.Assets.Select(a => (a.Path, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(a.Png)))));
        Assert.Contains("background-image: url(\"../assets/regions/", new CssStylesheet(again.Rules).Emit(), StringComparison.Ordinal);
    }

    [Fact]
    public void Shapes_css_can_draw_are_never_cropped()
    {
        // A page of plain rounded boxes: nothing pictorial, no text.
        MatrixStyle style = MatrixStyle.Default;
        PixelMatrix matrix = MatrixBuilder.For(style, 300, 200).Box(style, 20, 20, 120, 40).Box(style, 20, 80, 200, 40).Build();
        Uxc.Vom.Vom vom = new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(matrix, new RegionLedger()), 1);
        Confidence sure = new(1, ConfidenceState.Confirmed);
        ElementId Sem(VomElement e) => e.Id.WithStage(IdStage.Sem);
        VomElement[] boxes = [.. vom.Elements.Where(e => e.Id != vom.Root.Id)];
        SemanticContainer page = new() { Id = Sem(vom.Root), VomId = vom.Root.Id, Type = ContainerType.Page, ChildIds = [.. boxes.Select(Sem)], Confidence = sure };
        SemanticUiModel model = new()
        {
            Id = "m", MockupId = "x", Page = page, Containers = [page],
            Controls = [.. boxes.Select(b => new SemanticControl { Id = Sem(b), VomId = b.Id, Type = ControlType.Unknown, Confidence = sure })],
        };

        RasterExport export = new RasterRegionExporter().Export(new RasterInputs(model, vom, matrix, CssGeneratorTests.Targets(model)));

        Assert.All(boxes, b => Assert.DoesNotContain(b.PrimitiveType, new[] { PrimitiveType.ImageRegion, PrimitiveType.IconRegion }));
        Assert.Empty(export.Assets);
        Assert.Empty(export.Rules);
        Assert.Equal(0, export.AreaRatio);
    }

    [Theory]
    [InlineData("../secret.png")]
    [InlineData("assets/regions/a.png?x")]
    [InlineData("assets/regions/A.png")]
    [InlineData("javascript:alert(1)")]
    [InlineData("assets/regions/a\").png")]
    public void Only_crop_paths_can_become_urls(string path)
    {
        Assert.Throws<ArgumentException>(() => Css.AssetUrl(path));
    }

    [Theory]
    [InlineData("url(\"https://example.com/x.png\")")]
    [InlineData("url(assets/regions/a.png)")]
    [InlineData("url(\"assets/regions/a.png\")")]   // resolved against styles/, it would never load (T142)
    [InlineData("url(\"../../assets/regions/a.png\")")]
    [InlineData("url(\"../assets/regions/a.png\") , url(\"x.png\")")]
    [InlineData("\"quoted\"")]
    public void Declarations_refuse_any_other_url_or_quote(string value)
    {
        Assert.Throws<ArgumentException>(() => new CssDeclaration("background-image", value));
    }

    [Fact]
    public void Declarations_accept_crop_urls()
    {
        CssDeclaration d = new("background-image", $"{Css.AssetUrl("assets/regions/sem-00009-vom-00010.png")}, {Css.AssetUrl("assets/regions/sem-00009.png")}");

        Assert.Equal("url(\"../assets/regions/sem-00009-vom-00010.png\"), url(\"../assets/regions/sem-00009.png\")", d.Value);
    }
}
