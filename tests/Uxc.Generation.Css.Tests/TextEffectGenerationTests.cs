using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Semantic.Model;
using Uxc.Text.Effects;

namespace Uxc.Generation.Css.Tests;

/// <summary>
/// Text effects in the generated output (tasks.md T190; FR-214, FR-217, SC-027; contracts/generated-output.md §4), on the login
/// golden with effects set on its controls: a reproducible set is written into the control's rule as the verifier rendered it
/// (<see cref="TextEffectCss"/>); a raster-preserved set writes no effect CSS, its text goes transparent and
/// <see cref="RasterRegionExporter"/> crops each of its lines with the detection margin, recording why, in place of the plain
/// unrecognised-text crop; uppercase alone changes nothing (the recognised capitals are emitted as displayed).
/// </summary>
public sealed class TextEffectGenerationTests
{
    private static readonly Color Grey = new(0xA6, 0xA6, 0xA6);

    private sealed record Setup(CssGeneratorTests.Run Run, SemanticUiModel Model, SemanticControl Styled, SemanticControl Preserved, SemanticControl Capitals);

    private static readonly Lazy<Setup> Effects = new(() =>
    {
        CssGeneratorTests.Run run = CssGeneratorTests.Login.Value;
        SemanticControl[] withText = [.. run.Model.Controls.Where(c => run.Model.TextContent.Any(t => t.SemanticId == c.Id)).OrderBy(c => c.Id)];
        SemanticControl styled = withText[0], preserved = withText[1], capitals = withText[2];
        TextEffectSet reproducible = new()
        {
            Decoration = new() { Underline = true, Thickness = 1, Confidence = 1, CssReproducible = true },
            Shadows = [new() { Dx = 2, Dy = 2, Color = Grey, Confidence = 1, CssReproducible = true }],
        };
        TextEffectSet failed = new()
        {
            Shadows = [new() { Dx = 3, Dy = 3, Color = Grey, Confidence = 1, CssReproducible = false }],
            FallbackReason = "shadow: no shadow in the rendering",
        };
        TextEffectSet upper = new() { Uppercase = new() { Confidence = 1, CssReproducible = true } };
        SemanticUiModel model = run.Model with
        {
            Controls = [.. run.Model.Controls.Select(c => c.Id == styled.Id ? c with { TextEffects = reproducible }
                : c.Id == preserved.Id ? c with { TextEffects = failed }
                : c.Id == capitals.Id ? c with { TextEffects = upper } : c)],
        };
        return new Setup(run, model, styled, preserved, capitals);
    });

    private static CssStylesheet Css(SemanticUiModel model) =>
        new CssGenerator().Generate(new CssInputs(model, CssGeneratorTests.Login.Value.Vom, CssGeneratorTests.Targets(model), CssGeneratorTests.Login.Value.Lines));

    private static Dictionary<string, string> RuleOf(CssStylesheet css, SemanticUiModel model, SemanticControl control)
    {
        string cls = CssGeneratorTests.Targets(model).Single(t => t.SemanticId == control.Id).ClassName;
        return css.Rules.Where(r => r.Selector == "." + cls).SelectMany(r => r.Declarations).GroupBy(d => d.Property).ToDictionary(g => g.Key, g => g.Last().Value);
    }

    [Fact]
    public void A_reproducible_set_is_written_as_the_verifier_rendered_it()
    {
        Setup s = Effects.Value;
        Dictionary<string, string> rule = RuleOf(Css(s.Model), s.Model, s.Styled);

        Assert.Equal("underline", rule["text-decoration-line"]);
        Assert.Equal("1px", rule["text-decoration-thickness"]);
        Assert.Equal("2px 2px 0 #A6A6A6", rule["text-shadow"]);
        Assert.NotEqual("transparent", rule.GetValueOrDefault("color"));
    }

    [Fact]
    public void A_raster_preserved_set_writes_no_effect_css_and_its_text_goes_transparent()
    {
        Setup s = Effects.Value;
        Dictionary<string, string> rule = RuleOf(Css(s.Model), s.Model, s.Preserved);

        Assert.Equal("transparent", rule["color"]);
        Assert.False(rule.ContainsKey("text-shadow"));
    }

    [Fact]
    public void Uppercase_alone_changes_nothing()
    {
        Setup s = Effects.Value;
        Assert.Equal(RuleOf(Css(s.Run.Model), s.Run.Model, s.Capitals), RuleOf(Css(s.Model), s.Model, s.Capitals));
        Assert.DoesNotContain("text-transform", Css(s.Model).Emit(), StringComparison.Ordinal);   // FR-217: emitted as displayed
    }

    [Fact]
    public void A_raster_preserved_region_is_cropped_with_its_margin_and_the_reason_recorded()
    {
        Setup s = Effects.Value;
        CssGeneratorTests.Run run = s.Run;
        RasterExport export = new RasterRegionExporter().Export(new RasterInputs(s.Model, run.Vom, run.Matrix, CssGeneratorTests.Targets(s.Model)));

        foreach (TextContent line in s.Model.TextContent.Where(t => t.SemanticId == s.Preserved.Id))
        {
            RasterAsset asset = Assert.Single(export.Assets, a => a.VomId == line.VomId);   // replaces the plain unrecognised-text crop
            Box b = run.Vom[line.VomId].Bounds;
            int pad = Math.Max(2, (int)Math.Round(0.3 * b.Height));
            Assert.Equal(new Box(b.X - pad, b.Y - pad, b.Width + (2 * pad), b.Height + (2 * pad)), asset.Source);
            Assert.Equal(RasterUsage.Background, asset.Usage);
            Assert.Equal("text effect not reproducible in CSS: shadow: no shadow in the rendering", asset.Reason);
        }

        // The other lines keep their plain crops (the login golden is compiled without OCR).
        Assert.All(s.Model.TextContent.Where(t => t.SemanticId != s.Preserved.Id),
            t => Assert.Equal("text not recognised", Assert.Single(export.Assets, a => a.VomId == t.VomId).Reason));
    }
}
