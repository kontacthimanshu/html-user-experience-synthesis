using System.Globalization;
using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Rendering;
using Uxc.Semantic.Model;
using Uxc.Testing;
using Uxc.Text.Effects;

namespace Uxc.Validation.Tests;

// TextEffectVerifier through the pinned browser (tasks.md T189; FR-214, research R-021). Sources are rendered in the same browser
// from styled spans in the bundled Inter face, the effects detected on them (TextEffectDetector, T188), and the verifier renders
// every candidate into one page of fixed-size cells: a faithful candidate is reproducible; a candidate whose rendering differs
// from its source (other words) is not and says why; a region without recognised text is not and is never rendered; uppercase
// alone needs no rendering.
[Trait("Story", "US15")]
public sealed class TextEffectVerifierTests(RendererFixture fixture) : IClassFixture<RendererFixture>
{
    private static readonly string Vendor = Path.Combine(TestPaths.RepositoryRoot, "vendor");
    private static readonly TextStyle Inter = new() { FontFamily = "Inter", FontSize = 24, FontWeight = 400, Color = new Color(0x21, 0x25, 0x29) };

    // A source of styled text: `css` on a 24 px Inter span at (40, 40) of a 480×120 page, rendered at scale `s`.
    private async Task<PixelMatrix> SourceAsync(string name, string text, string css, int s)
    {
        string dir = Path.Combine(fixture.Directory, "source-" + name + "-" + s.ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(Path.Combine(dir, "fonts", "inter"));
        File.Copy(Path.Combine(Vendor, "fonts", "inter", "inter-latin-400-normal.woff2"), Path.Combine(dir, "fonts", "inter", "inter-latin-400-normal.woff2"), overwrite: true);
        string page = Path.Combine(dir, "index.html");
        File.WriteAllText(page, $$"""
            <!doctype html><html><head><meta charset="utf-8"><style>
            @font-face{font-family:"uxc-inter";font-weight:400;src:url("fonts/inter/inter-latin-400-normal.woff2") format("woff2");}
            html,body{margin:0;padding:0;background:#fff;}
            span{position:absolute;left:40px;top:40px;white-space:nowrap;font-family:uxc-inter,sans-serif;font-size:24px;line-height:1.2;color:#212529;{{css}}}
            </style></head><body><span>{{text}}</span></body></html>
            """);
        return (await fixture.Renderer.RenderAsync(page, new Viewport(480, 120), s)).Matrix;
    }

    private static Box Region(int s) => new(30 * s, 30 * s, 260 * s, 50 * s);

    private TextEffectVerifier Verifier { get; } = new(UxcConfig.Default);

    private string Work(string name) => Path.Combine(fixture.Directory, "work-" + name);

    private static TextEffectCandidate Candidate(int id, PixelMatrix source, int s, string? text) =>
        new(new ElementId(IdStage.Sem, id), Region(s), text, Inter, TextEffectDetector.Detect(source, Region(s)));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Faithful_css_for_an_underline_and_a_shadow_is_reproducible(int s)
    {
        PixelMatrix underlined = await SourceAsync("underline", "Sale price", "text-decoration:underline;", s);
        PixelMatrix shadowed = await SourceAsync("shadow", "Sale price", "text-shadow:3px 3px 0 #a6a6a6;", s);
        TextEffectCandidate a = Candidate(1, underlined, s, "Sale price"), b = Candidate(2, shadowed, s, "Sale price");
        Assert.True(a.Effects.Decoration?.Underline, "the source underline must be detected first");
        Assert.NotEmpty(b.Effects.Shadows);

        // Two sources, so two calls; each settles its own region.
        TextEffectVerification ua = Assert.Single(await Verifier.VerifyAsync(fixture.Renderer, underlined, s, [a], Work("ok-u" + s), Vendor));
        TextEffectVerification ub = Assert.Single(await Verifier.VerifyAsync(fixture.Renderer, shadowed, s, [b], Work("ok-s" + s), Vendor));
        foreach (TextEffectVerification v in new[] { ua, ub })
        {
            Assert.True(v.Effects.FallbackReason is null, $"{v.SemanticId}: {v.Effects.FallbackReason} (cell error {v.CellError})");
            Assert.All(v.Effects.All(), e => Assert.True(e.CssReproducible));
        }
    }

    [Fact]
    public async Task A_rendering_that_differs_from_the_source_is_not_reproducible_and_says_why()
    {
        PixelMatrix source = await SourceAsync("differs", "Sale price", "text-decoration:underline;", 1);
        TextEffectVerification v = Assert.Single(await Verifier.VerifyAsync(fixture.Renderer, source, 1, [Candidate(3, source, 1, "Wrong words entirely")], Work("differs"), Vendor));

        Assert.False(v.Effects.Decoration!.CssReproducible);
        Assert.True(v.Effects.RasterPreserved);
        Assert.Contains("underline", v.Effects.FallbackReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_region_goes_into_one_page_and_each_is_settled()
    {
        PixelMatrix source = await SourceAsync("batch", "Sale price", "text-decoration:line-through;", 1);
        TextEffectCandidate[] candidates = [Candidate(4, source, 1, "Sale price"), Candidate(5, source, 1, "Sale price"), Candidate(6, source, 1, "Sale price")];
        string work = Work("batch");
        IReadOnlyList<TextEffectVerification> results = await Verifier.VerifyAsync(fixture.Renderer, source, 1, candidates, work, Vendor);

        Assert.Equal(candidates.Select(c => c.SemanticId), results.Select(r => r.SemanticId));
        Assert.Equal(["text-effects.html"], Directory.GetFiles(work, "*.html").Select(Path.GetFileName));
        Assert.Equal(3, File.ReadAllText(Path.Combine(work, "text-effects.html")).Split("class=\"cell ").Length - 1);
        Assert.True(File.Exists(Path.Combine(work, "fonts", "inter", "inter-latin-400-normal.woff2")), "the bundled face is copied beside the page");
    }

    [Fact]
    public async Task Unrecognised_text_is_not_reproducible_and_uppercase_alone_needs_no_rendering()
    {
        TextEffectSet underline = new() { Decoration = new() { Underline = true, Thickness = 2, Confidence = 0.9, CssReproducible = true } };
        TextEffectSet capitals = new() { Uppercase = new() { Confidence = 0.9, CssReproducible = true } };
        PixelMatrix blank = new Uxc.Testing.Builders.MatrixBuilder(100, 40, Uxc.Testing.Builders.MatrixBuilder.White).Build();
        string work = Work("norender");
        IReadOnlyList<TextEffectVerification> results = await Verifier.VerifyAsync(fixture.Renderer, blank, 1,
            [new(new ElementId(IdStage.Sem, 7), new Box(0, 0, 100, 40), null, Inter, underline), new(new ElementId(IdStage.Sem, 8), new Box(0, 0, 100, 40), "OK", Inter, capitals)],
            work, Vendor);

        Assert.False(results[0].Effects.Decoration!.CssReproducible);
        Assert.Contains("not recognised", results[0].Effects.FallbackReason, StringComparison.Ordinal);
        Assert.True(results[1].Effects.Uppercase!.CssReproducible);
        Assert.Null(results[1].Effects.FallbackReason);
        Assert.False(Directory.Exists(work), "nothing needed rendering, so no page is written");
    }
}
