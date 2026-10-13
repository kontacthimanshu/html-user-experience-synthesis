using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Vom;
using static Uxc.Grammar.Features.Controls.ControlPixels;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Controls;

// Features of range controls (slider, progress bar), measured on the horizontal track through the element's centre row.
// The track is scanned across element boundaries, because the detector splits a slider's track at its thumb and a
// progress bar's at its fill edge.

/// <summary>Shared guard for range features.</summary>
internal static class TrackShape
{
    public static Track? Of(VomElement e, InferenceContext c, FeatureParameters p, out string why)
    {
        why = string.Empty;
        if (!Analysable(e, c) || IsText(e))
        {
            why = c.Pixels is null ? "no pixels" : IsText(e) ? "text, not a track" : "too large for a track";
            return null;
        }

        if (e.Bounds.Height > 2.6 * Scale(e, c, p) || e.Bounds.Width < 2 * e.Bounds.Height)
        {
            why = $"{e.Bounds.Width}×{e.Bounds.Height}px: not track-shaped";
            return null;
        }

        Track? t = TrackOf(e, c);
        why = t is null ? "no track through the centre row" : string.Empty;
        return t;
    }

    /// <summary>
    /// The track's fill: two colour segments (ΔE00 ≥ 15 apart, each at least 5 % of it, the thumb skipped), the first
    /// filled up to <c>Share</c> of the track's length; null with the segment count in <paramref name="why"/> otherwise.
    /// </summary>
    public static (Color Filled, Color Remainder, double Share)? Fill(Track t, PixelMatrix m, out string why)
    {
        (int Left, int Right, int Top, int Bottom)? thumb = Bulge(t, m);
        int margin = (int)Math.Ceiling(t.Thickness / 2.0);
        List<(Color Colour, int Length)> runs = [];
        for (int x = t.Left + margin; x <= t.Right - margin; x++)
        {
            if (thumb is var (l, r, _, _) && x >= l - 1 && x <= r + 1)
            {
                continue;
            }

            Color k = At(m, x, t.Row);
            if (runs.Count > 0 && Distance(runs[^1].Colour, k) < 15)
            {
                runs[^1] = (runs[^1].Colour, runs[^1].Length + 1);
            }
            else
            {
                runs.Add((k, 1));
            }
        }

        int total = runs.Sum(r => r.Length);
        (Color Colour, int Length)[] parts = [.. runs.Where(r => r.Length >= 0.05 * total)];
        if (parts.Length != 2 || Distance(parts[0].Colour, parts[1].Colour) < 15)
        {
            why = $"{parts.Length} colour segments along the track";
            return null;
        }

        // The share is where the fill ends along the whole track: the ends skipped above (its rounded caps) count too.
        why = string.Empty;
        return (parts[0].Colour, parts[1].Colour, Math.Clamp((margin + parts[0].Length) / (double)t.Length, 0, 1));
    }

    /// <summary>Where the thumb's centre sits along the track (0 at its left end, 1 at its right), or null with no thumb.</summary>
    public static double? ThumbPosition(Track t, PixelMatrix m) =>
        Bulge(t, m) is (int l, int r, _, _) && t.Length > 1 ? Math.Clamp((((l + r) / 2.0) - t.Left) / (t.Length - 1), 0, 1) : null;

    /// <summary>How much thicker than the track a column must be to belong to a thumb (1.8 until T091).</summary>
    public const double BulgeRatio = 1.5;

    /// <summary>
    /// The thumb on the track, if any: the widest run of columns where the track is at least <see cref="BulgeRatio"/> times its thickness,
    /// widened to the thumb's outer silhouette (per column, the topmost to bottommost non-background pixel within three
    /// thicknesses of the track), so that a thumb drawn as a ring is measured whole.
    /// </summary>
    public static (int Left, int Right, int Top, int Bottom)? Bulge(Track t, PixelMatrix m)
    {
        (int Left, int Right)? core = null;
        for (int x = t.Left; x <= t.Right;)
        {
            if (t.Extent(x) < BulgeRatio * t.Thickness)
            {
                x++;
                continue;
            }

            int start = x;
            while (x <= t.Right && t.Extent(x) >= BulgeRatio * t.Thickness)
            {
                x++;
            }

            if (core is not (int l, int r) || x - 1 - start > r - l)
            {
                core = (start, x - 1);
            }
        }

        if (core is not (int left, int right))
        {
            return null;
        }

        int reach = 3 * t.Thickness;
        (int Top, int Bottom)? Silhouette(int x)
        {
            int top = -1, bottom = -1;
            for (int y = Math.Max(0, t.Row - reach); y <= Math.Min(m.Height - 1, t.Row + reach); y++)
            {
                if (Distance(At(m, x, y), t.Background) >= TrackDeltaE)
                {
                    top = top < 0 ? y : top;
                    bottom = y;
                }
            }

            return top < 0 ? null : (top, bottom);
        }

        bool Thumb(int x) => x >= 0 && x < m.Width && Silhouette(x) is (int a, int b) && b - a + 1 > t.Thickness + 1;
        while (Thumb(left - 1))
        {
            left--;
        }

        while (Thumb(right + 1))
        {
            right++;
        }

        int thumbTop = int.MaxValue, thumbBottom = int.MinValue;
        for (int x = left; x <= right; x++)
        {
            if (Silhouette(x) is (int a, int b))
            {
                (thumbTop, thumbBottom) = (Math.Min(thumbTop, a), Math.Max(thumbBottom, b));
            }
        }

        return (left, right, thumbTop, thumbBottom);
    }
}

/// <summary>
/// <c>longThinTrack</c>: a long, thin horizontal track: length ÷ thickness 5 → 0 to 10 → 1, and the thickness at most 1.6 local
/// scale units (2.5 → 0), and evenly thick along most of it (60 % of its columns within 20 % of the thickness → 1, 40 % → 0).
/// A thumb on the track does not count against it; a caption inside a pill does.
/// </summary>
public sealed class LongThinTrackFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "longThinTrack";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (TrackShape.Of(element, context, parameters, out string why) is not Track t)
        {
            return new(0, why);
        }

        double scale = Scale(element, context, parameters), ratio = t.Length / (double)t.Thickness;

        // A track is evenly thick along most of its length (a thumb is short); a caption in a pill breaks that.
        double tolerance = Math.Max(1, 0.2 * t.Thickness);
        double even = Enumerable.Range(t.Left, t.Length).Count(x => Math.Abs(t.Extent(x) - t.Thickness) <= tolerance) / (double)t.Length;
        double value = Ramp(ratio, 5, 10) * Ramp(t.Thickness / scale, 2.5, 1.6) * Ramp(even, 0.4, 0.6);
        return new(value, $"track {t.Length}px long, {t.Thickness}px thick (ratio {F(ratio)}, {F(t.Thickness / scale)}× {Unit(parameters)}), even along {F(even)} of it");
    }
}

/// <summary>
/// <c>thumbOnTrack</c>: a thumb on the track: columns where it is at least 1.5 times its thickness, forming a roughly square
/// bulge (squareness 0.6 → 0 to 0.85 → 1) whose height is 1.4 → 0 to 1.8 → 1 times the thickness (a thumb barely wider
/// than its track, 10 px on 6, still counts, partly; T091). A round thumb (its corners show the surrounding
/// colour) scores 1, a square marker 0.6.
/// </summary>
public sealed class ThumbOnTrackFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "thumbOnTrack";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (TrackShape.Of(element, context, parameters, out string why) is not Track t)
        {
            return new(0, why);
        }

        if (TrackShape.Bulge(t, context.Pixels!) is not (int left, int right, int top, int bottom))
        {
            return new(0, $"track {t.Length}×{t.Thickness}px with no thumb");
        }

        PixelMatrix m = context.Pixels!;
        int w = right - left + 1, h = bottom - top + 1;
        double squareness = Math.Min(w, h) / (double)Math.Max(w, h);
        bool round = Distance(At(m, left, top), t.Background) < TrackDeltaE && Distance(At(m, right, top), t.Background) < TrackDeltaE;
        double value = Ramp(squareness, 0.6, 0.85) * Ramp(h / (double)t.Thickness, 1.4, 1.8) * (round ? 1 : 0.6);
        return new(value, $"thumb {w}×{h}px on a {t.Thickness}px track, squareness {F(squareness)}, {(round ? "round" : "square")}");
    }
}

/// <summary>
/// <c>filledProgressPortion</c>: the track is in two colours, a filled part and the rest (ΔE00 ≥ 15 between them), changing
/// once, each at least 5 % of its length; the thumb, if any, is skipped. The fill share is in the detail.
/// </summary>
public sealed class FilledProgressPortionFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "filledProgressPortion";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (TrackShape.Of(element, context, parameters, out string why) is not Track t)
        {
            return new(0, why);
        }

        if (TrackShape.Fill(t, context.Pixels!, out string segments) is not (Color filled, Color rest, double share))
        {
            return new(0, segments);
        }

        return new(1, $"filled {filled} for {F(share)} of the track, then {rest}");
    }
}

/// <summary>
/// <c>underlinedText</c>: a line under the element's text: a pixel row from just inside its bottom to 0.6 local scale units
/// below it whose longest run of ink spans at least 85 % of the element's width, thin (at most 2 CSS px or a quarter scale
/// unit) with no full row above it (not the bottom of a filled box), in a colour close to the text's own
/// (ΔE00 ≤ 25 scores 1, otherwise 0.5).
/// </summary>
public sealed class UnderlinedTextFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "underlinedText";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (context.Pixels is not PixelMatrix m || !Analysable(element, context))
        {
            return new(0, context.Pixels is null ? "no pixels" : "too large for text");
        }

        double scale = Scale(element, context, parameters), s = context.Vom.ScaleFactor;
        if (element.Bounds.Height > 4 * scale || element.Bounds.Width < 1.5 * element.Bounds.Height)
        {
            return new(0, "not shaped like a line of text");
        }

        Color bg = Around(element, context);
        int from = element.Bounds.Bottom - (int)Math.Ceiling(Math.Max(2 * s, 0.3 * scale)), to = element.Bounds.Bottom + (int)Math.Ceiling((0.6 * scale) + (2 * s));
        (int Length, int Mid) LongestRun(int y)
        {
            int best = 0, run = 0, mid = -1;
            for (int x = element.Bounds.X; x < element.Bounds.Right && y >= 0 && y < m.Height; x++)
            {
                run = Distance(At(m, x, y), bg) >= MarkDeltaE ? run + 1 : 0;
                if (run > best)
                {
                    (best, mid) = (run, x - (run / 2));
                }
            }

            return (best, mid);
        }

        double full = 0.85 * element.Bounds.Width, maxThickness = Math.Max(2 * s, 0.25 * scale);
        for (int y = Math.Max(element.Bounds.Y, from); y <= to && y < m.Height; y++)
        {
            (int best, int mid) = LongestRun(y);
            if (best < full)
            {
                continue;
            }

            // A line, not the bottom of a filled box: thin, with no full row directly above it.
            int thickness = 1;
            while (LongestRun(y + thickness).Length >= full)
            {
                thickness++;
            }

            if (thickness > maxThickness || LongestRun(y - 1).Length >= 0.5 * element.Bounds.Width)
            {
                return new(0, $"row {y}: a full {thickness}px band, not a thin line under text");
            }

            Color line = At(m, mid, y);
            Color? ink = InkIn(element.Bounds, bg, context);
            double d = ink is Color k ? Distance(k, line) : 0;
            return new(d <= 25 ? 1 : 0.5, $"row {y}: a {best}px × {thickness}px line under {element.Bounds.Width}px of text, colour {line} (ΔE00 {F(d)} to the ink)");
        }

        return new(0, "no line under the text");
    }
}
