using System.Globalization;
using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Generation.Css;
using Uxc.Primitives;
using Uxc.Rendering;
using Uxc.Semantic.Model;
using Uxc.Testing;
using Uxc.Text.Fonts;
using Uxc.Text.Lines;
using Uxc.Vom;

namespace Uxc.Validation.Tests;

// FontVerifier through the pinned browser: a source page of known faces and sizes, rendered from the bundled fonts, is measured
// as the pipeline measures it (TextLineDetector), and each line given a wrong estimate (Inter, sizes off). The verifier renders
// every plausible family at the sizes and weights around its estimate and keeps the best match: the drawn face and size come
// back, never worse than the estimate, and a line set in another style (a serif) keeps it on a sans page.
public sealed class FontVerifierTests(RendererFixture fixture) : IClassFixture<RendererFixture>
{
    private static readonly string Vendor = Path.Combine(TestPaths.RepositoryRoot, "vendor");
    private static readonly Color Ink = new(0x21, 0x25, 0x29);

    private static readonly (string Key, string Family, int Weight, int Size, int Top, string Text)[] Lines =
    [
        ("arimo", "Arimo", 700, 28, 30, "Create your account"),
        ("arimo", "Arimo", 400, 16, 90, "name@example.com"),
        ("arimo", "Arimo", 700, 14, 140, "Password"),
        ("source-serif-4", "Source Serif 4", 400, 20, 190, "Terms and conditions"),
        ("arimo", "Arimo", 700, 14, 230, "Email"),          // two labels in one text style
        ("arimo", "Arimo", 700, 14, 260, "Password"),
    ];

    private async Task<PixelMatrix> SourceAsync()
    {
        string dir = Path.Combine(fixture.Directory, "fonts-source");
        System.Text.StringBuilder faces = new(), spans = new();
        foreach ((string key, string family, int weight, int size, int top, string text) in Lines)
        {
            string file = $"{key}-latin-{weight.ToString(CultureInfo.InvariantCulture)}-normal.woff2";
            Directory.CreateDirectory(Path.Combine(dir, "fonts", key));
            File.Copy(Path.Combine(Vendor, "fonts", key, file), Path.Combine(dir, "fonts", key, file), overwrite: true);
            faces.Append(CultureInfo.InvariantCulture, $"@font-face{{font-family:\"{family}\";font-weight:{weight};src:url(\"fonts/{key}/{file}\") format(\"woff2\");}}\n");
            // Named as the stylesheet names it: Arimo stands for Arial (the system face first, the bundled twin after it).
            string named = key == "arimo" ? $"Arial, '{family}'" : $"'{family}'";
            spans.Append(CultureInfo.InvariantCulture,
                $"<span style=\"top:{top}px;font-family:{named};font-weight:{weight};font-size:{size}px\">{text}</span>\n");
        }

        string page = Path.Combine(dir, "index.html");
        File.WriteAllText(page, $$"""
            <!doctype html><html><head><meta charset="utf-8"><style>
            {{faces}}
            html,body{margin:0;padding:0;background:#fff;}
            span{position:absolute;left:40px;white-space:nowrap;line-height:1.2;color:#212529;}
            </style></head><body>{{spans}}</body></html>
            """);
        return (await fixture.Renderer.RenderAsync(page, new Viewport(640, 300), 1)).Matrix;
    }

    // The measured lines, each with its recognised text and a deliberately wrong estimate: Inter, 6 % large, regular.
    private static List<FontLine> Measured(PixelMatrix source)
    {
        PrimitiveDetection detection = new PrimitiveDetector(new SegmentationConfig()).Detect(source, new RegionLedger());
        Uxc.Vom.Vom vom = new VomBuilder().Build(detection, 1);
        TextLayout layout = new TextLineDetector().Detect(vom, detection, source);
        List<FontLine> lines = [];
        foreach ((_, _, _, int size, int top, string text) in Lines)
        {
            TextLineGeometry g = layout.Lines.Single(l => l.Bounds.Y >= top && l.Bounds.Y < top + size);
            int pad = Math.Max(2, (int)Math.Round(0.3 * g.Bounds.Height));
            Box region = new(g.Bounds.X - pad, g.Bounds.Y - pad, g.Bounds.Width + (2 * pad), g.Bounds.Height + (2 * pad));
            string? style = top >= 230 ? "Label|10|#212529" : null;
            lines.Add(new FontLine(g.ElementId, region, text, new TextStyle { FontFamily = "Inter", FontSize = Math.Round(size * 1.06, 1), FontWeight = 400, Color = Ink }, g, style));
        }

        return lines;
    }

    [Fact]
    public async Task The_drawn_face_and_size_come_back_from_a_wrong_estimate_and_never_worse()
    {
        PixelMatrix source = await SourceAsync();
        List<FontLine> lines = Measured(source);

        IReadOnlyList<FontChoice> chosen = await new FontVerifier(UxcConfig.Default).VerifyAsync(fixture.Renderer, source, 1, lines, Path.Combine(fixture.Directory, "fonts-work"), Vendor);

        Assert.Equal(lines.Count, chosen.Count);
        for (int i = 0; i < Lines.Length; i++)
        {
            FontChoice c = chosen.Single(x => x.VomId == lines[i].VomId);
            string what = $"{Lines[i].Text}: {c.Family} {c.Size}px {c.Weight} (error {c.Error:0.###}, estimate {c.EstimateError:0.###})";
            Assert.True(Lines[i].Family == c.Family, what + " | " + string.Join("; ", chosen.Select(x => $"{x.Family} {x.Size} {x.Weight} {x.Error:0.###}/{x.EstimateError:0.###}")));
            Assert.True(Math.Abs(c.Size - Lines[i].Size) <= 0.5, what);
            Assert.True(c.Error <= c.EstimateError, what);
        }
    }

    [Fact]
    public async Task Lines_of_one_text_style_get_one_typography_the_drawn_one()
    {
        PixelMatrix source = await SourceAsync();
        List<FontLine> lines = Measured(source);

        IReadOnlyList<FontChoice> chosen = await new FontVerifier(UxcConfig.Default).VerifyAsync(fixture.Renderer, source, 1, lines, Path.Combine(fixture.Directory, "fonts-style"), Vendor);
        FontChoice[] labels = [.. chosen.Where(c => lines.Single(l => l.VomId == c.VomId).StyleKey is not null)];

        Assert.Equal(2, labels.Length);
        Assert.Single(labels.Select(c => (c.Family, c.Size, c.Weight)).Distinct());
        Assert.Equal(("Arimo", 14.0), (labels[0].Family, labels[0].Size));
        Assert.Contains(labels[0].Weight, new[] { 600, 700 });   // Arial has no semibold: 600 and 700 both draw its bold, alike
    }

    // A line set in an installed face no bundled one matches (Courier New), with a wrong estimate (Inter, 15 px).
    private async Task<(PixelMatrix Source, FontLine Line)> CourierAsync()
    {
        string dir = Path.Combine(fixture.Directory, "fonts-courier");
        Directory.CreateDirectory(dir);
        string page = Path.Combine(dir, "index.html");
        File.WriteAllText(page, """
            <!doctype html><html><head><meta charset="utf-8"><style>
            html,body{margin:0;padding:0;background:#fff;}
            span{position:absolute;left:40px;top:40px;white-space:nowrap;line-height:1.2;color:#212529;font:400 18px 'Courier New', monospace;}
            </style></head><body><span>Typewriter specimen</span></body></html>
            """);
        PixelMatrix source = (await fixture.Renderer.RenderAsync(page, new Viewport(480, 120), 1)).Matrix;
        PrimitiveDetection detection = new PrimitiveDetector(new SegmentationConfig()).Detect(source, new RegionLedger());
        TextLayout layout = new TextLineDetector().Detect(new VomBuilder().Build(detection, 1), detection, source);
        TextLineGeometry g = layout.Lines.OrderByDescending(l => l.Bounds.Width).First();
        Box region = new(g.Bounds.X - 4, g.Bounds.Y - 4, g.Bounds.Width + 8, g.Bounds.Height + 8);
        return (source, new FontLine(g.ElementId, region, "Typewriter specimen", new TextStyle { FontFamily = "Inter", FontSize = 15, FontWeight = 400, Color = Ink }, g));
    }

    private static UxcConfig WithSystemFaces(params string[] faces) => UxcConfig.Default with { Fonts = UxcConfig.Default.Fonts with { SystemFaces = faces } };

    [Fact]
    public async Task An_installed_face_identifies_what_no_bundled_one_does_and_keeps_the_bundled_best_as_fallback()
    {
        (PixelMatrix source, FontLine line) = await CourierAsync();

        FontChoice c = Assert.Single(await new FontVerifier(WithSystemFaces("Courier New", "No Such Face Anywhere")).VerifyAsync(
            fixture.Renderer, source, 1, [line], Path.Combine(fixture.Directory, "fonts-installed"), Vendor));

        if (c.Note is string note && note.Contains("not tried: Courier New", StringComparison.Ordinal))
        {
            return;   // a machine without Courier New: the graceful path, covered below
        }

        Assert.True(c.Family == "Courier New", $"{c.Family} {c.Size} {c.Weight} {c.Error:0.###}: {c.Note}");
        Assert.True(Math.Abs(c.Size - 18) <= 0.5, $"{c.Size}");
        Assert.Equal(400, c.Weight);
        Assert.NotNull(c.FallbackFamily);   // the bundled best, drawn where Courier New is not installed
        Assert.Null(c.Note);
    }

    [Fact]
    public async Task A_face_neither_bundled_nor_listed_falls_back_to_the_closest_bundled_one_and_says_what_was_tried()
    {
        (PixelMatrix source, FontLine line) = await CourierAsync();

        FontChoice c = Assert.Single(await new FontVerifier(WithSystemFaces("No Such Face Anywhere")).VerifyAsync(
            fixture.Renderer, source, 1, [line], Path.Combine(fixture.Directory, "fonts-unidentified"), Vendor));

        Assert.Null(c.FallbackFamily);
        Assert.Contains(c.Family, UxcConfig.Default.Fonts.Fallbacks);   // drawn in the closest bundled face
        Assert.NotNull(c.Note);
        Assert.Contains("could not be identified", c.Note, StringComparison.Ordinal);
        Assert.Contains("not installed on this machine, so not tried: No Such Face Anywhere", c.Note, StringComparison.Ordinal);
        Assert.Contains("fonts.systemFaces", c.Note, StringComparison.Ordinal);
        Assert.Contains("styles/uxc.css", c.Note, StringComparison.Ordinal);
    }

    // Letter-spaced capitals (Inter 600, 14 px, 3 px apart), estimated a pixel large, a weight light and spaced to suit: the
    // spacing is fitted to each candidate size, so the drawn size, weight and spacing come back together.
    [Fact]
    public async Task A_letter_spaced_line_gets_its_size_weight_and_spacing_back()
    {
        string dir = Path.Combine(fixture.Directory, "fonts-spaced");
        Directory.CreateDirectory(Path.Combine(dir, "fonts", "inter"));
        File.Copy(Path.Combine(Vendor, "fonts", "inter", "inter-latin-600-normal.woff2"), Path.Combine(dir, "fonts", "inter", "inter-latin-600-normal.woff2"), overwrite: true);
        string page = Path.Combine(dir, "index.html");
        File.WriteAllText(page, """
            <!doctype html><html><head><meta charset="utf-8"><style>
            @font-face{font-family:"Inter";font-weight:600;src:url("fonts/inter/inter-latin-600-normal.woff2") format("woff2");}
            html,body{margin:0;padding:0;background:#fff;}
            span{position:absolute;left:40px;top:40px;white-space:nowrap;line-height:20px;color:#212529;font:600 14px Inter;letter-spacing:3px;}
            </style></head><body><span>LETTER SPACED CAPITALS</span></body></html>
            """);
        PixelMatrix source = (await fixture.Renderer.RenderAsync(page, new Viewport(480, 100), 1)).Matrix;
        PrimitiveDetection detection = new PrimitiveDetector(new SegmentationConfig()).Detect(source, new RegionLedger());
        TextLayout layout = new TextLineDetector().Detect(new VomBuilder().Build(detection, 1), detection, source);
        TextLineGeometry g = layout.Lines.OrderByDescending(l => l.Bounds.Width).First();
        Box region = new(g.Bounds.X - 4, g.Bounds.Y - 4, g.Bounds.Width + 8, g.Bounds.Height + 8);
        FontLine line = new(g.ElementId, region, "LETTER SPACED CAPITALS",
            new TextStyle { FontFamily = "Inter", FontSize = 15, FontWeight = 500, LetterSpacing = 2.4, Color = Ink }, g);

        FontChoice c = Assert.Single(await new FontVerifier(UxcConfig.Default).VerifyAsync(fixture.Renderer, source, 1, [line], Path.Combine(fixture.Directory, "fonts-spaced-work"), Vendor));

        string what = $"{c.Family} {c.Size}px {c.Weight} spacing {c.LetterSpacing} (error {c.Error:0.###})";
        Assert.True(c.Family == "Inter" && c.Size == 14 && c.Weight == 600, what);
        Assert.True(c.LetterSpacing is double ls && Math.Abs(ls - 3) <= 0.05, what);
    }

    // The generated line height puts the baseline where it was measured, in whole pixels as the browser lays it out: bundled
    // faces at the sizes mock-ups use, each line asked for a baseline a few pixels below its ascent.
    [Fact]
    public async Task The_generated_line_height_puts_the_baseline_exactly_where_asked()
    {
        (string Key, string Family, int Weight)[] faces = [("inter", "Inter", 400), ("inter", "Inter", 600), ("inter", "Inter", 700), ("arimo", "Arimo", 400), ("arimo", "Arimo", 700)];
        int[] sizes = [12, 13, 14, 15, 16, 18, 20, 24, 28, 32, 40];
        string dir = Path.Combine(fixture.Directory, "baselines");
        System.Text.StringBuilder css = new(), body = new();
        List<(string What, int Top, int Expected)> rows = [];
        int top = 10;
        foreach ((string key, string family, int weight) in faces)
        {
            string file = $"{key}-latin-{weight.ToString(CultureInfo.InvariantCulture)}-normal.woff2";
            Directory.CreateDirectory(Path.Combine(dir, "fonts", key));
            File.Copy(Path.Combine(Vendor, "fonts", key, file), Path.Combine(dir, "fonts", key, file), overwrite: true);
            css.Append(CultureInfo.InvariantCulture, $"@font-face{{font-family:\"t-{key}\";font-weight:{weight};src:url(\"fonts/{key}/{file}\") format(\"woff2\");}}\n");
            FontMetricTable face = BundledFonts.Table(family, weight)!;
            foreach (int size in sizes)
            {
                int baseline = (int)Math.Ceiling(face.Ascent * size) + 2;
                double lineHeight = CssGenerator.BaselineLineHeight(face, size, baseline);
                body.Append(CultureInfo.InvariantCulture,
                    $"<div style=\"top:{top}px;font:{weight} {size}px t-{key};line-height:{Css.Px(lineHeight)};height:{Css.Px(lineHeight)}\">HxH</div>\n");
                rows.Add(($"{family} {weight} {size}px", top, top + baseline));
                top += (int)Math.Ceiling(lineHeight) + 6;
            }
        }

        string page = Path.Combine(dir, "index.html");
        File.WriteAllText(page, $$"""
            <!doctype html><html><head><meta charset="utf-8"><style>
            {{css}}
            html,body{margin:0;padding:0;background:#fff;}
            div{position:absolute;left:10px;white-space:nowrap;color:#000;}
            </style></head><body>{{body}}</body></html>
            """);
        PixelMatrix render = (await fixture.Renderer.RenderAsync(page, new Viewport(200, top + 10), 1)).Matrix;

        List<string> wrong = [];
        foreach ((string what, int rowTop, int expected) in rows)
        {
            // The baseline: the exclusive bottom of the capitals' ink (H has no descender and no overshoot).
            int bottom = rowTop;
            for (int y = rowTop; y < Math.Min(render.Height, expected + 8); y++)
            {
                ReadOnlySpan<Rgba> row = render.GetRow(y);
                for (int x = 10; x < 120; x++)
                {
                    if (row[x].R < 128)
                    {
                        bottom = y + 1;
                        break;
                    }
                }
            }

            if (bottom != expected)
            {
                wrong.Add($"{what}: baseline {bottom - rowTop}, asked {expected - rowTop}");
            }
        }

        Assert.Empty(wrong);
    }

    [Fact]
    public async Task Without_lines_nothing_is_rendered()
    {
        PixelMatrix source = await SourceAsync();
        Assert.Empty(await new FontVerifier(UxcConfig.Default).VerifyAsync(fixture.Renderer, source, 1, [], Path.Combine(fixture.Directory, "fonts-none"), Vendor));
        Assert.False(File.Exists(Path.Combine(fixture.Directory, "fonts-none", "fonts.html")));
    }

    // Where letters start (the text origin's evidence): past the faint column a diagonal stroke's anti-aliasing (or a sub-pixel
    // fringe) spills before them, at the first pixel half as far from the background as the darkest ink.
    [Fact]
    public void Ink_starts_at_the_first_half_contrast_column_not_at_a_faint_fringe()
    {
        Testing.Builders.MatrixBuilder b = new(40, 20, Testing.Builders.MatrixBuilder.White);
        b.Fill(10, 5, 1, 10, Testing.Builders.MatrixBuilder.Hex("#E3FFFF"))    // a pale cyan fringe column
            .Fill(11, 5, 1, 10, Testing.Builders.MatrixBuilder.Hex("#C0C0C0"))  // a light anti-aliased edge
            .Fill(12, 5, 6, 10, Testing.Builders.MatrixBuilder.Hex("#212529")); // the stroke
        PixelMatrix m = b.Build();

        Assert.Equal(12, FontVerifier.InkLeft(m, new Box(5, 2, 30, 16)));
        Assert.Null(FontVerifier.InkLeft(new Testing.Builders.MatrixBuilder(40, 20, Testing.Builders.MatrixBuilder.White).Build(), new Box(5, 2, 30, 16)));
        Assert.Null(FontVerifier.InkLeft(m, new Box(30, 2, 30, 16)));   // off the matrix
    }
}
