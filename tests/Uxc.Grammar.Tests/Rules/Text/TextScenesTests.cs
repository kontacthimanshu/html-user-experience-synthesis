using Uxc.Core.Geometry;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Primitives.Shapes;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Grammar.Tests.Rules.Text;

// The text-rule scenes themselves (tasks.md T183): every part a rule test looks up is detected as its own element at its box, at
// both scales and palettes, so a rule test fails on the rule and not on the drawing. Shapes (pills, bands) are found as
// non-text elements; bare words as any element covering their ink.
public sealed class TextScenesTests
{
    public static TheoryData<string, string, bool> Parts() => new()
    {
        { nameof(TextScenes.CardTags), "tag-1", true },
        { nameof(TextScenes.CardTags), "tag-2", true },
        { nameof(TextScenes.CardTags), "tag-3", true },
        { nameof(TextScenes.CardTags), "chip", true },
        { nameof(TextScenes.CardTags), "meta-pill", true },
        { nameof(TextScenes.CardTags), "heading", false },
        { nameof(TextScenes.StatusTable), "status-1", true },
        { nameof(TextScenes.StatusTable), "status-2", true },
        { nameof(TextScenes.StatusTable), "status-3", true },
        { nameof(TextScenes.FormFooter), "footer-primary", true },
        { nameof(TextScenes.FormFooter), "footer-secondary", true },
        { nameof(TextScenes.LonePill), "pill", true },
        { nameof(TextScenes.Eyebrow), "eyebrow", false },
        { nameof(TextScenes.Eyebrow), "heading", false },
        { nameof(TextScenes.Eyebrow), "caption", false },
        { nameof(TextScenes.Watermark), "watermark", false },
        { nameof(TextScenes.Watermark), "display", false },
    };

    private static Scene Draw(string scene, MatrixStyle style) => scene switch
    {
        nameof(TextScenes.CardTags) => TextScenes.CardTags(style),
        nameof(TextScenes.StatusTable) => TextScenes.StatusTable(style),
        nameof(TextScenes.FormFooter) => TextScenes.FormFooter(style),
        nameof(TextScenes.LonePill) => TextScenes.LonePill(style),
        nameof(TextScenes.Eyebrow) => TextScenes.Eyebrow(style),
        _ => TextScenes.Watermark(style),
    };

    [Theory]
    [MemberData(nameof(Parts))]
    public void Every_scene_part_is_detected_at_both_scales_and_palettes(string scene, string part, bool shape)
    {
        foreach (int scale in new[] { 1, 2 })
        {
            foreach (Palette palette in Enum.GetValues<Palette>())
            {
                MatrixStyle style = new(scale, Bordered: true, RadiusStyle.Small, palette, FillEqualsParent: false);
                Scene s = Draw(scene, style);
                Box box = s.Boxes[part];
                VomElement? best = s.Context.Vom.Elements.Where(e => e.ParentId is not null && (!shape || e.PrimitiveType != PrimitiveType.TextRegion))
                    .OrderByDescending(e => e.Bounds.IoU(box)).FirstOrDefault();
                Assert.True(best is not null && best.Bounds.IoU(box) >= (shape ? 0.7 : 0.5),
                    $"{scene}/{part} {style}: best element {best?.Id} {best?.PrimitiveType} {best?.Bounds} (IoU {best?.Bounds.IoU(box):0.##}) for {box}");
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_ribbon_band_is_detected_in_its_card_corner(int scale)
    {
        Scene s = TextScenes.Corners(new MatrixStyle(scale, Bordered: true, RadiusStyle.Small, Palette.BootstrapLike, FillEqualsParent: false));
        Box band = s.Boxes["ribbon"];

        // The band is a diagonal shape: its element's box covers the band's box (its corner triangle) in the card corner.
        VomElement? best = s.Context.Vom.Elements.Where(e => e.ParentId is not null && e.PrimitiveType != PrimitiveType.TextRegion)
            .OrderByDescending(e => e.Bounds.IoU(band)).FirstOrDefault();
        Assert.True(best is not null && best.Bounds.IoU(band) >= 0.6, $"best {best?.Id} {best?.PrimitiveType} {best?.Bounds} for {band}");
    }
}
