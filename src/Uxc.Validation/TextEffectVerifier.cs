using System.Globalization;
using System.Net;
using System.Text;
using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Generation.Css;
using Uxc.Rendering;
using Uxc.Semantic.Model;
using Uxc.Text.Effects;

namespace Uxc.Validation;

/// <summary>One text region whose detected effects are to be verified.</summary>
/// <param name="SemanticId">The control the region belongs to.</param>
/// <param name="Region">The region in the source, device px.</param>
/// <param name="Text">The recognised text, or null when none was recognised.</param>
/// <param name="Style">The estimated typography.</param>
/// <param name="Effects">The detected effects.</param>
public sealed record TextEffectCandidate(ElementId SemanticId, Box Region, string? Text, TextStyle Style, TextEffectSet Effects);

/// <summary>The settled effects of one region: <see cref="TextEffect.CssReproducible"/> per effect and, when one fails, the reason.</summary>
/// <param name="SemanticId">The control.</param>
/// <param name="Effects">The effects, settled.</param>
/// <param name="CellError">The glyph-mask error (1 − agreement) of the region's cell against its source crop, ink-aligned, or null when not rendered.</param>
public sealed record TextEffectVerification(ElementId SemanticId, TextEffectSet Effects, double? CellError);

/// <summary>
/// Verifies detected text effects by rendering their candidate CSS (tasks.md T189; FR-214, research R-021): every region goes
/// into <b>one</b> page, each in an isolated fixed-size cell holding its text styled with
/// <see cref="TextEffectCss.Declarations"/>; the page is rendered once in the pinned browser and each cell compared with its
/// source crop.
/// </summary>
/// <remarks>
/// <para>An effect is reproducible when the detector finds it again in the rendered cell (the same lines; a rotation within 8°;
/// the same writing mode) and the cell's glyph-mask error against the source crop (1 − the error model's glyph agreement with a pixel
/// of slack, the two aligned on their ink) is at most <c>validation.textEffectMaxError</c>. Otherwise it is not, and the region carries a
/// <see cref="TextEffectSet.FallbackReason"/>, so generation raster-preserves it. Uppercase needs no rendering: the
/// recognised capitals are emitted as displayed (FR-217). A region without recognised text cannot be rendered as text.</para>
/// <para>The verifier reads only pixels and the model; it never feeds back into recognition, and generation reads only the
/// settled <see cref="TextEffectSet"/> (the T048 rule: no generator references rendering or validation).</para>
/// </remarks>
public sealed class TextEffectVerifier
{
    private const int Gap = 8;
    private const double RotationTolerance = 8;
    private readonly ValidationConfig _config;

    /// <summary>Creates a verifier with <paramref name="config"/>'s validation settings.</summary>
    public TextEffectVerifier(UxcConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _config = config.Validation;
    }

    /// <summary>Whether a set has an effect that needs rendering to be verified (anything but uppercase).</summary>
    public static bool NeedsRendering(TextEffectSet effects)
    {
        ArgumentNullException.ThrowIfNull(effects);
        return effects.All().Any(e => e is not UppercaseEffect);
    }

    /// <summary>
    /// Verifies <paramref name="candidates"/> against <paramref name="source"/>, writing the verification page (and the bundled
    /// fonts it uses, from <paramref name="vendorRoot"/>) into <paramref name="workDirectory"/>.
    /// </summary>
    /// <param name="renderer">The pinned-browser renderer.</param>
    /// <param name="source">The source matrix.</param>
    /// <param name="scale">Device px per CSS px of the source.</param>
    /// <param name="candidates">The regions to verify.</param>
    /// <param name="workDirectory">A scratch directory for the page.</param>
    /// <param name="vendorRoot">The vendor directory holding the bundled fonts.</param>
    /// <param name="cancellation">Cancellation.</param>
    public async Task<IReadOnlyList<TextEffectVerification>> VerifyAsync(
        PageRenderer renderer, PixelMatrix source, double scale, IReadOnlyList<TextEffectCandidate> candidates, string workDirectory, string vendorRoot,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);

        List<TextEffectVerification> results = [];
        List<(TextEffectCandidate Candidate, Cell Cell)> cells = [];
        int top = Gap;
        foreach (TextEffectCandidate c in candidates.OrderBy(c => c.SemanticId))
        {
            if (!NeedsRendering(c.Effects))
            {
                results.Add(new(c.SemanticId, Settle(c.Effects, null, null), null));
            }
            else if (string.IsNullOrWhiteSpace(c.Text))
            {
                results.Add(new(c.SemanticId, Settle(c.Effects, null, "the text was not recognised, so its effects cannot be rendered as text"), null));
            }
            else
            {
                int width = (int)Math.Ceiling(c.Region.Width / scale), height = (int)Math.Ceiling(c.Region.Height / scale);
                cells.Add((c, new Cell(Gap, top, width, height)));
                top += height + Gap;
            }
        }

        if (cells.Count > 0)
        {
            Directory.CreateDirectory(workDirectory);
            string page = Path.Combine(workDirectory, "text-effects.html");
            await File.WriteAllTextAsync(page, Page(cells, source, scale, workDirectory, vendorRoot), new UTF8Encoding(false), cancellation).ConfigureAwait(false);
            int viewportWidth = cells.Max(x => x.Cell.Left + x.Cell.Width) + Gap;
            PageRender render = await renderer.RenderAsync(page, new Viewport(viewportWidth, top), scale, "text-effects", cancellation: cancellation).ConfigureAwait(false);
            foreach ((TextEffectCandidate c, Cell cell) in cells)
            {
                results.Add(Compare(c, cell, source, render.Matrix, scale));
            }
        }

        return [.. results.OrderBy(r => r.SemanticId)];
    }

    private sealed record Cell(int Left, int Top, int Width, int Height)
    {
        public Box Device(double scale) =>
            new((int)Math.Round(Left * scale), (int)Math.Round(Top * scale), (int)Math.Round(Width * scale), (int)Math.Round(Height * scale));
    }

    private static string Page(IReadOnlyList<(TextEffectCandidate Candidate, Cell Cell)> cells, PixelMatrix source, double scale, string work, string vendorRoot)
    {
        StringBuilder css = new();
        foreach ((string family, int weight, string path) in Fonts(cells.Select(c => c.Candidate.Style), work, vendorRoot))
        {
            css.Append(CultureInfo.InvariantCulture, $"@font-face{{font-family:\"{family}\";font-weight:{weight};src:url(\"{path}\") format(\"woff2\");}}\n");
        }

        css.Append("html,body{margin:0;padding:0;background:#fff;}\n.cell{position:absolute;overflow:hidden;display:flex;align-items:center;justify-content:center;}\n");
        css.Append(".cell>span{white-space:nowrap;display:inline-block;line-height:1.2;}\n");
        StringBuilder body = new();
        int i = 0;
        foreach ((TextEffectCandidate c, Cell cell) in cells)
        {
            Color background = TextEffectDetector.Background(source, c.Region) ?? new Color(255, 255, 255);
            css.Append(CultureInfo.InvariantCulture, $".c{i}{{left:{cell.Left}px;top:{cell.Top}px;width:{cell.Width}px;height:{cell.Height}px;background:{background.ToHex()};}}\n");
            css.Append(CultureInfo.InvariantCulture, $".c{i}>span{{{Declarations(c, scale)}}}\n");
            body.Append(CultureInfo.InvariantCulture, $"<div class=\"cell c{i}\"><span>{WebUtility.HtmlEncode(c.Text)}</span></div>\n");
            i++;
        }

        return $"<!doctype html>\n<html><head><meta charset=\"utf-8\"><style>\n{css}</style></head><body>\n{body}</body></html>\n";
    }

    // The span's typography, then the candidate effect CSS.
    private static string Declarations(TextEffectCandidate c, double scale)
    {
        List<CssDeclaration> d = [];
        TextStyle s = c.Style;
        if (c.Effects.Rotation?.Band is not null)
        {
            // A band is drawn from the region's top-left corner and moved onto the band (T215), as the stylesheet places it.
            d.AddRange([new("position", "absolute"), new("left", "0"), new("top", "0")]);
        }

        if (BundledFonts.FamilyValue(s) is string value)
        {
            d.Add(new("font-family", value));
        }

        d.Add(new("font-size", Css.Px(s.FontSize ?? Math.Max(8, c.Region.Height / scale * 0.6))));
        d.Add(new("font-weight", (s.FontWeight ?? 400).ToString(CultureInfo.InvariantCulture)));
        if (s.Italic)
        {
            d.Add(new("font-style", "italic"));
        }

        if (s.LetterSpacing is double spacing)
        {
            d.Add(new("letter-spacing", Css.Px(spacing)));
        }

        d.Add(new("color", Css.Colour(s.Color ?? new Color(0x21, 0x25, 0x29))));
        d.AddRange(TextEffectCss.Declarations(c.Effects, scale, s.Color));   // later declarations win: a gradient's transparent colour
        return string.Concat(d.Select(x => $"{x.Property}:{x.Value};"));
    }

    // The bundled faces the styles name, copied beside the page.
    private static IEnumerable<(string Family, int Weight, string Path)> Fonts(IEnumerable<TextStyle> styles, string work, string vendorRoot)
    {
        foreach (CssFontFace face in BundledFonts.Faces(styles))
        {
            string from = Path.Combine(vendorRoot, face.Path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(from))
            {
                continue;   // without the file the cell falls back to the generic family, and the comparison says so
            }

            string to = Path.Combine(work, face.Path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, to, overwrite: true);
            yield return (face.Family, face.Weight, face.Path);
        }
    }

    private TextEffectVerification Compare(TextEffectCandidate c, Cell cell, PixelMatrix source, PixelMatrix render, double scale)
    {
        Box rendered = cell.Device(scale);
        TextEffectSet found = TextEffectDetector.Detect(render, rendered);
        double error = GlyphError.Aligned(source, c.Region, render, rendered);
        string? reason = null;
        if (error > _config.TextEffectMaxError)
        {
            reason = string.Create(CultureInfo.InvariantCulture,
                $"the CSS rendering differs from the source (glyph error {error:0.###} > {_config.TextEffectMaxError:0.###})");
        }

        string? Missing(TextEffect effect) => effect switch
        {
            DecorationEffect d when found.Decoration is not { } r || (d.Underline && !r.Underline) || (d.LineThrough && !r.LineThrough) || (d.Overline && !r.Overline)
                => "the rendered decoration does not match",
            TextShadowEffect when found.Shadows.Count == 0 => "no shadow in the rendering",
            StrokeEffect when found.Stroke is null => "no outline in the rendering",
            GradientFillEffect when found.GradientFill is null => "no gradient in the rendering",
            RotationEffect r when found.Rotation is not { } fr || Math.Abs(fr.Degrees - r.Degrees) > RotationTolerance => "the rendered rotation differs",
            WritingModeEffect w when found.WritingMode?.Mode != w.Mode => "the rendered writing mode differs",
            _ => null,
        };

        Dictionary<TextEffect, string> failed = [];
        foreach (TextEffect effect in c.Effects.All().Where(e => e is not UppercaseEffect))
        {
            if ((reason ?? Missing(effect)) is string why)
            {
                failed[effect] = why;
            }
        }

        string? fallback = failed.Count == 0 ? null : string.Join("; ", failed.Select(f => $"{Name(f.Key)}: {f.Value}").Distinct(StringComparer.Ordinal));
        return new(c.SemanticId, Settle(c.Effects, failed.Keys.ToHashSet(), fallback), error);
    }

    /// <summary>The effect's name as the run report records it (contracts/run-artifacts.md §4).</summary>
    public static string Name(TextEffect effect) => effect switch
    {
        UppercaseEffect => "uppercase",
        DecorationEffect d => string.Join('+', new[] { (d.Underline, "underline"), (d.LineThrough, "line-through"), (d.Overline, "overline") }.Where(x => x.Item1).Select(x => x.Item2)),
        TextShadowEffect => "shadow",
        StrokeEffect => "stroke",
        GradientFillEffect => "gradientFill",
        RotationEffect => "rotation",
        WritingModeEffect => "writingMode",
        _ => effect.GetType().Name,
    };

    // The set with CssReproducible settled: false for the failed effects (all but uppercase when `failed` is null and a reason is given).
    private static TextEffectSet Settle(TextEffectSet set, IReadOnlySet<TextEffect>? failed, string? reason)
    {
        bool Ok(TextEffect e) => e is UppercaseEffect || (failed is null ? reason is null : !failed.Contains(e));
        T? S<T>(T? e) where T : TextEffect => e is null ? null : e with { CssReproducible = Ok(e) };
        return set with
        {
            Uppercase = S(set.Uppercase),
            Decoration = S(set.Decoration),
            Shadows = [.. set.Shadows.Select(s => s with { CssReproducible = Ok(s) })],
            Stroke = S(set.Stroke),
            GradientFill = S(set.GradientFill),
            Rotation = S(set.Rotation),
            WritingMode = S(set.WritingMode),
            FallbackReason = reason,
        };
    }
}
