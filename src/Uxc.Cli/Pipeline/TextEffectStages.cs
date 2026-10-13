using Cssimg.Core.Pixels;
using Uxc.Core.Geometry;
using Uxc.Generation.Css;
using Uxc.Semantic.Model;
using Uxc.Text.Effects;
using Uxc.Text.Ocr;
using Uxc.Core.Colors;
using Uxc.Validation;

namespace Uxc.Cli.Pipeline;

/// <summary>
/// The two text-effect stages of the pipeline (tasks.md T189; FR-214, research R-021), in this order so generation never depends
/// on validation: the semantic model → <see cref="Detect"/> (TextEffectDetector, T188) → <see cref="TextEffectVerifier"/>
/// (one batched render) → <see cref="Apply"/> writes the settled sets into the model → generation reads only those sets.
/// </summary>
internal static class TextEffectStages
{
    /// <summary>
    /// The model with each control's detected effects: those of its largest text region (with a margin, so an underline or an
    /// overline is inside), or for a ribbon those of its band, whose text is rarely read as a line.
    /// </summary>
    public static SemanticUiModel Detect(SemanticUiModel model, Uxc.Vom.Vom vom, PixelMatrix matrix)
    {
        Dictionary<Uxc.Core.Ids.ElementId, Box> boxes = Boxes(vom);
        return model with
        {
            Controls = [.. model.Controls.Select(c => Region(c, model, boxes, matrix) is (Box region, _)
                ? c with { TextEffects = TextEffectDetector.Detect(matrix, region) }
                : c)],
        };
    }

    /// <summary>
    /// The model with the lettering of each rotated control read (T215; a corner ribbon): a control with a detected rotation and no
    /// recognised text has its region turned upright by that angle. The band of its own fill is found in the upright image, and
    /// its letters are read there, as dark ink on white. The line images handed to OCR are horizontal, and rotated lettering
    /// otherwise stays unread, so its effects could only be raster-preserved. Text below the acceptance confidence is left out.
    /// A read control also gets its band (<see cref="RotatedBand"/>, on the rotation) and the lettering's typography (a
    /// <see cref="TextContent"/> on its own VOM element: colour, size from the cap height, weight from the stroke), so the band
    /// can be verified and emitted as CSS.
    /// </summary>
    public static SemanticUiModel ReadRotated(SemanticUiModel model, PixelMatrix matrix, double scale, ITextRecognizer recognizer, double acceptance)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(recognizer);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);
        List<SemanticControl> controls = [];
        List<TextContent> texts = [.. model.TextContent];
        foreach (SemanticControl c in model.Controls)
        {
            if (c.TextEffects.Rotation is { Degrees: not 0 } rotation && string.IsNullOrWhiteSpace(c.Text) && c.SourceGeometry is Box box
                && Upright(matrix, box, rotation.Degrees) is Lettering l && recognizer.Recognize(l.Image) is { Text.Length: > 0 } read && read.Confidence >= acceptance)
            {
                controls.Add(c with { Text = read.Text, TextRecognized = true, TextEffects = c.TextEffects with { Rotation = rotation with { Band = l.Band } } });
                texts.Add(new TextContent
                {
                    SemanticId = c.Id,
                    VomId = c.VomId,
                    Text = read.Text,
                    RecognitionConfidence = read.Confidence,
                    Style = new TextStyle
                    {
                        FontSize = Math.Round(l.CapHeight / CapHeightEm / scale, 1),
                        FontWeight = l.Stroke / l.CapHeight >= BoldStroke ? 700 : 400,
                        LineHeight = Math.Round(l.Band.Thickness / scale, 1),
                        Color = l.Ink,
                        Alignment = Alignment.Center,
                    },
                });
            }
            else
            {
                controls.Add(c);
            }
        }

        return model with { Controls = controls, TextContent = [.. texts.OrderBy(t => t.VomId)] };
    }

    // Cap height per em (Arial's; the lettering of a band is capitals) and the bold stroke as a share of the cap height.
    private const double CapHeightEm = 0.716;
    private const double BoldStroke = 0.17;

    // The upright lettering of a rotated band: the image handed to OCR, the band, the letters' colour, cap height and stroke (device px).
    private sealed record Lettering(LineImage Image, RotatedBand Band, Color Ink, double CapHeight, double Stroke);

    // The region turned upright (by −degrees) and cropped to the rows of its band: the band's fill as white, everything else in
    // it (the letters) as ink by its distance from that fill. Null when no band or no lettering is found.
    private static Lettering? Upright(PixelMatrix matrix, Box box, double degrees)
    {
        double t = degrees * Math.PI / 180, cos = Math.Cos(t), sin = Math.Sin(t);
        int size = (int)Math.Ceiling(Math.Sqrt((double)(box.Width * box.Width) + (box.Height * box.Height)));
        double cx = box.X + (box.Width / 2.0), cy = box.Y + (box.Height / 2.0), half = size / 2.0;
        Color?[] upright = new Color?[size * size];
        Dictionary<Color, int> counts = [];
        for (int v = 0; v < size; v++)
        {
            for (int u = 0; u < size; u++)
            {
                double du = u - half, dv = v - half;
                int x = (int)Math.Round(cx + (du * cos) - (dv * sin)), y = (int)Math.Round(cy + (du * sin) + (dv * cos));
                if (x < box.X || y < box.Y || x >= box.Right || y >= box.Bottom || x >= matrix.Width || y >= matrix.Height)
                {
                    continue;
                }

                Rgba p = matrix.GetRow(y)[x];
                Color c = new(p.R, p.G, p.B);
                upright[(v * size) + u] = c;
                counts[c] = counts.GetValueOrDefault(c) + 1;
            }
        }

        if (counts.Count == 0)
        {
            return null;
        }

        // The band: the commonest strongly coloured fill (not the near-white page around a ribbon), and the rows where it covers
        // at least half the width.
        Color band = counts.OrderByDescending(k => k.Value).ThenBy(k => k.Key.ToHex(), StringComparer.Ordinal)
            .Select(k => k.Key).FirstOrDefault(k => k.ToLab().L < 90, counts.OrderByDescending(k => k.Value).First().Key);
        int[] rows = [.. Enumerable.Range(0, size).Where(v => Enumerable.Range(0, size).Count(u => upright[(v * size) + u] is Color c && DeltaE.Ciede2000(c, band) <= 10) >= 0.5 * size)];
        if (rows.Length < 6)
        {
            return null;
        }

        int top = rows.Min(), bottom = rows.Max(), height = bottom - top + 1;
        Color[] inks = [.. Enumerable.Range(top, height).SelectMany(v => Enumerable.Range(0, size).Select(u => upright[(v * size) + u]))
            .OfType<Color>().Where(c => DeltaE.Ciede2000(c, band) > 25)];
        if (inks.Length == 0)
        {
            return null;
        }

        // Ink: off the band's fill, kept only with at least two inked neighbours (the band's anti-aliased edges leave isolated
        // specks), and cropped to the columns the letters span.
        double full = inks.Max(c => DeltaE.Ciede2000(c, band));
        bool Inked(int u, int v) => v >= top && v <= bottom && u >= 0 && u < size && upright[(v * size) + u] is Color c && DeltaE.Ciede2000(c, band) > 10;
        bool Kept(int u, int v) => Inked(u, v)
            && (from dv in new[] { -1, 0, 1 } from du in new[] { -1, 0, 1 } where (du, dv) != (0, 0) && Inked(u + du, v + dv) select 1).Count() >= 2;
        int[] columns = [.. Enumerable.Range(0, size).Where(u => Enumerable.Range(top, height).Any(v => Kept(u, v)))];
        if (columns.Length == 0)
        {
            return null;
        }

        int left = columns.Min(), width = columns.Max() - left + 1;
        int pad = 6, k = 3, w = (width + (2 * pad)) * k, h = (height + (2 * pad)) * k;
        byte[] grey = new byte[w * h];
        Array.Fill(grey, (byte)255);
        for (int v = top; v <= bottom; v++)
        {
            for (int u = left; u < left + width; u++)
            {
                if (!Kept(u, v) || upright[(v * size) + u] is not Color c)
                {
                    continue;
                }

                byte g = (byte)Math.Round(255 * (1 - Math.Clamp(DeltaE.Ciede2000(c, band) / full, 0, 1)));
                for (int yy = 0; yy < k; yy++)
                {
                    for (int xx = 0; xx < k; xx++)
                    {
                        grey[(((v - top + pad) * k) + yy) * w + ((u - left + pad) * k) + xx] = g;
                    }
                }
            }
        }

        // The band: the columns where its fill or its letters cover at least half its rows; its centre turned back into the source.
        bool OnBand(int u, int v) => upright[(v * size) + u] is Color c && (DeltaE.Ciede2000(c, band) <= 10 || Kept(u, v));
        int[] spans = [.. Enumerable.Range(0, size).Where(u => Enumerable.Range(top, height).Count(v => OnBand(u, v)) >= 0.5 * height)];
        double bu = ((spans.Min() + spans.Max() + 1) / 2.0) - half, bv = ((top + bottom + 1) / 2.0) - half;
        double length = spans.Max() - spans.Min() + 1;
        double sx = cx + (bu * cos) - (bv * sin), sy = cy + (bu * sin) + (bv * cos);
        RotatedBand bandBox = new()
        {
            Length = length,
            Thickness = height,
            ShiftX = Math.Round(sx - box.X - (length / 2), 1),
            ShiftY = Math.Round(sy - box.Y - (height / 2.0), 1),
            Fill = band,
        };

        // The letters: their colour (the inked pixels farthest from the fill), cap height (the rows of core-strength ink, at least
        // 0.8 of the strongest: at 45° every edge is half-strength) and stroke (the median horizontal run).
        Color[] strong = [.. Enumerable.Range(top, height).SelectMany(v => Enumerable.Range(left, width).Where(u => Kept(u, v)).Select(u => upright[(v * size) + u]!.Value))
            .Where(c => DeltaE.Ciede2000(c, band) >= 0.75 * full)];
        Color ink = new((byte)Math.Round(strong.Average(c => c.R)), (byte)Math.Round(strong.Average(c => c.G)), (byte)Math.Round(strong.Average(c => c.B)));
        int[] letterRows = [.. Enumerable.Range(top, height).Where(v => Enumerable.Range(left, width).Any(u => Kept(u, v)))];
        int[] capRows = [.. letterRows.Where(v => Enumerable.Range(left, width).Any(u => Kept(u, v) && DeltaE.Ciede2000(upright[(v * size) + u]!.Value, band) >= 0.8 * full))];
        List<int> runs = [];
        foreach (int v in letterRows)
        {
            int run = 0;
            for (int u = left; u <= left + width; u++)
            {
                if (u < left + width && Kept(u, v))
                {
                    run++;
                }
                else if (run > 0)
                {
                    runs.Add(run);
                    run = 0;
                }
            }
        }

        runs.Sort();
        return new Lettering(new LineImage(w, h, grey, k, box.X, box.Y), bandBox, ink, capRows.Max() - capRows.Min() + 1, runs[runs.Count / 2]);
    }

    /// <summary>The regions whose effects need verification: every control with an effect other than uppercase.</summary>
    public static IReadOnlyList<TextEffectCandidate> Candidates(SemanticUiModel model, Uxc.Vom.Vom vom, PixelMatrix matrix)
    {
        Dictionary<Uxc.Core.Ids.ElementId, Box> boxes = Boxes(vom);
        return [.. model.Controls
            .Where(c => c.TextEffects.All().Any())
            .Select(c => Region(c, model, boxes, matrix) is (Box region, var text)
                ? new TextEffectCandidate(c.Id, region, text?.Text ?? c.Text, text?.Style ?? new TextStyle(), c.TextEffects)
                : null)
            .OfType<TextEffectCandidate>()];
    }

    /// <summary>The model with the verified sets in place of the detected ones.</summary>
    public static SemanticUiModel Apply(SemanticUiModel model, IReadOnlyList<TextEffectVerification> verified)
    {
        Dictionary<Uxc.Core.Ids.ElementId, TextEffectSet> settled = verified.ToDictionary(v => v.SemanticId, v => v.Effects);
        return model with { Controls = [.. model.Controls.Select(c => settled.TryGetValue(c.Id, out TextEffectSet? s) ? c with { TextEffects = s } : c)] };
    }

    /// <summary>
    /// The model with the effects of every control the raster plan crops whole marked not reproducible (its pixels show them,
    /// and CSS over the crop would apply them twice), with that reason unless the verifier gave one.
    /// </summary>
    public static SemanticUiModel MarkCropped(SemanticUiModel model, RasterExport raster)
    {
        HashSet<Uxc.Core.Ids.ElementId> cropped = [.. model.Controls.Where(c => raster.Assets.Any(a => a.SemanticId == c.Id && a.VomId == c.VomId)).Select(c => c.Id)];
        static T? Off<T>(T? e) where T : TextEffect => e is null ? null : e with { CssReproducible = false };
        return model with
        {
            Controls = [.. model.Controls.Select(c => !cropped.Contains(c.Id) || !c.TextEffects.All().Any(e => e is not UppercaseEffect) ? c : c with
            {
                TextEffects = c.TextEffects with
                {
                    Decoration = Off(c.TextEffects.Decoration),
                    Shadows = [.. c.TextEffects.Shadows.Select(e => e with { CssReproducible = false })],
                    Stroke = Off(c.TextEffects.Stroke),
                    GradientFill = Off(c.TextEffects.GradientFill),
                    Rotation = Off(c.TextEffects.Rotation),
                    WritingMode = Off(c.TextEffects.WritingMode),
                    FallbackReason = c.TextEffects.FallbackReason ?? "the region is preserved as a raster crop",
                },
            })],
        };
    }

    /// <summary>The report entries: one per effect that could not be reproduced in CSS, so its region is raster-preserved (SC-027).</summary>
    public static IReadOnlyList<TextEffectFallback> Fallbacks(SemanticUiModel model) =>
        [.. model.Controls.OrderBy(c => c.Id)
            .SelectMany(c => c.TextEffects.All().Where(e => !e.CssReproducible)
                .Select(e => new TextEffectFallback(c.Id, TextEffectVerifier.Name(e), c.TextEffects.FallbackReason ?? "not reproducible in CSS")))];

    /// <summary>Whether the model has an effect that needs a render to be verified.</summary>
    public static bool AnyToVerify(SemanticUiModel model) => model.Controls.Any(c => TextEffectVerifier.NeedsRendering(c.TextEffects));

    private static Dictionary<Uxc.Core.Ids.ElementId, Box> Boxes(Uxc.Vom.Vom vom) => vom.Elements.ToDictionary(e => e.Id, e => e.Bounds);

    // The control's effect region in the source and the text drawn there.
    private static (Box Region, TextContent? Text)? Region(SemanticControl control, SemanticUiModel model, Dictionary<Uxc.Core.Ids.ElementId, Box> boxes, PixelMatrix matrix)
    {
        Box page = new(0, 0, matrix.Width, matrix.Height);
        if (control.Type == ControlType.Ribbon)
        {
            return control.SourceGeometry?.Intersect(page) is Box band ? (band, model.TextContent.FirstOrDefault(t => t.SemanticId == control.Id)) : null;
        }

        TextContent? largest = model.TextContent.Where(t => t.SemanticId == control.Id && boxes.ContainsKey(t.VomId))
            .OrderByDescending(t => boxes[t.VomId].Area).ThenBy(t => t.VomId).FirstOrDefault();
        if (largest is null)
        {
            return null;
        }

        Box b = boxes[largest.VomId];
        int pad = Math.Max(2, (int)Math.Round(0.3 * b.Height));
        return new Box(b.X - pad, b.Y - pad, b.Width + (2 * pad), b.Height + (2 * pad)).Intersect(page) is Box r ? (r, largest) : null;
    }
}
