using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Vom;
using static Uxc.Grammar.Features.Controls.ControlPixels;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Controls;

// Features of list boxes, measured row by row on the box's interior: each row's own dominant colour (so a highlighted row's
// white text is ink on blue) and the ink against it. The detector often splits list boxes and their highlighted rows into
// several regions, so the rows are found in pixels rather than VOM children.

/// <summary>A run of rows with ink: one line of text.</summary>
/// <param name="Top">First row.</param>
/// <param name="Bottom">Last row.</param>
/// <param name="Left">Leftmost ink column.</param>
internal readonly record struct TextRow(int Top, int Bottom, int Left)
{
    public double Center => (Top + Bottom) / 2.0;
}

/// <summary>Row analysis shared by the list features.</summary>
internal static class Rows
{
    public static Interior? Of(VomElement e, InferenceContext c, FeatureParameters p, out string why)
    {
        why = string.Empty;
        if (!Analysable(e, c) || IsText(e))
        {
            why = c.Pixels is null ? "no pixels" : IsText(e) ? "text, not a box" : "too large for a list interior";
            return null;
        }

        if (e.Bounds.Height < 2.5 * Scale(e, c, p) || e.Bounds.Width > 5 * e.Bounds.Height)
        {
            why = "too short or too wide for rows of options";
            return null;
        }

        Interior? inner = Inside(e, c, EdgeInset(e, c));
        why = inner is null ? "no interior" : string.Empty;
        return inner;
    }

    /// <summary>The text rows: runs of rows with ink (gaps of one CSS px bridged), each at least 0.4 scale units tall.</summary>
    public static List<TextRow> Text(Interior inner, InferenceContext c, double scale)
    {
        PixelMatrix m = c.Pixels!;
        Box r = inner.Region;
        int span = Math.Max(1, (int)Math.Round(r.Width * 0.85)), bridge = (int)Math.Ceiling(c.Vom.ScaleFactor);
        double minInk = Math.Max(2, 0.01 * span), minHeight = Math.Max(3 * c.Vom.ScaleFactor, 0.4 * scale);
        int[] ink = [.. Enumerable.Range(0, r.Height).Where(y => inner.RowInk[y] >= minInk)];
        List<TextRow> rows = [];
        for (int i = 0; i < ink.Length;)
        {
            int top = ink[i], bottom = top;
            while (++i < ink.Length && ink[i] - bottom <= bridge + 1)
            {
                bottom = ink[i];
            }

            if (bottom - top + 1 < minHeight)
            {
                continue;
            }

            int left = span;
            for (int y = top; y <= bottom; y++)
            {
                // Ink is looked for from the row's own colour on: whatever touches the interior's left edge first is not text,
                // which is inset from it, but a highlight band's rounded end (the interior colour and blends of it) or a
                // rounded corner's border arc in the top and bottom rows; pixels outside the shape are skipped too (T092).
                Color band = inner.RowBackground[y];
                int from = 0;
                while (from < left && Distance(At(m, r.X + from, r.Y + y), band) >= 6)
                {
                    from++;
                }

                for (int x = from; x < left; x++)
                {
                    if (inner.IsInside(r.X + x, r.Y + y) && Distance(At(m, r.X + x, r.Y + y), band) >= 20)
                    {
                        left = x;
                    }
                }
            }

            rows.Add(new TextRow(r.Y + top, r.Y + bottom, r.X + left));
        }

        return rows;
    }

    /// <summary>
    /// How far a highlight band's colour must be from the interior's (ΔE00). 15 until T092, which met a native multi-select's
    /// unfocused light grey (#CCC on white, ΔE00 about 11).
    /// </summary>
    public const double HighlightDeltaE = 8;

    /// <summary>
    /// Row bands whose own colour differs from the interior's (ΔE00 ≥ <see cref="HighlightDeltaE"/>) across at least 60 % of
    /// the row: highlights.
    /// </summary>
    public static List<(int Top, int Bottom)> Highlights(Interior inner, InferenceContext c, double scale)
    {
        PixelMatrix m = c.Pixels!;
        Box r = inner.Region;
        int span = Math.Max(1, (int)Math.Round(r.Width * 0.85));
        int edge = (int)Math.Ceiling(Math.Max(4 * c.Vom.ScaleFactor, 0.05 * r.Width));
        bool Highlighted(int y)
        {
            Color band = inner.RowBackground[y];
            if (Distance(band, inner.Background) < HighlightDeltaE)
            {
                return false;
            }

            int same = 0, first = -1;
            for (int x = 0; x < span; x++)
            {
                bool inBand = Distance(At(m, r.X + x, r.Y + y), band) < 6;
                same += inBand ? 1 : 0;
                first = first < 0 && inBand ? x : first;
            }

            // The band's colour fills the row but for its glyphs, from the box's left edge: a list's highlight runs edge to
            // edge, while a button inset in a card (login-basic's "Sign in") starts well inside it.
            return same >= 0.6 * span && first >= 0 && first <= edge;
        }

        List<(int, int)> bands = [];
        int yy = 0, minHeight = (int)Math.Ceiling(Math.Max(4 * c.Vom.ScaleFactor, 0.8 * scale));
        while (yy < r.Height)
        {
            if (!Highlighted(yy))
            {
                yy++;
                continue;
            }

            int top = yy;
            while (yy < r.Height && Highlighted(yy))
            {
                yy++;
            }

            if (yy - top >= minHeight)
            {
                bands.Add((r.Y + top, r.Y + yy - 1));
            }
        }

        return bands;
    }
}

/// <summary>
/// <c>optionRowsStacked</c>: three or more lines of text stacked inside a box at a regular pitch (variation ≤ 0.2 → 1,
/// 0.4 → 0) and left-aligned (spread of their left edges ≤ 0.5 scale units → 1, 1 → 0), as list options are. Two lines
/// (a textarea's) score 0.
/// </summary>
public sealed class OptionRowsStackedFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "optionRowsStacked";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (Rows.Of(element, context, parameters, out string why) is not Interior inner)
        {
            return new(0, why);
        }

        double scale = Scale(element, context, parameters);
        List<TextRow> rows = Rows.Text(inner, context, scale);
        if (rows.Count < 3)
        {
            return new(0, $"{rows.Count} text rows");
        }

        double[] pitch = [.. rows.Zip(rows.Skip(1), (a, b) => b.Center - a.Center)];
        double mean = pitch.Average(), cv = Math.Sqrt(pitch.Average(p => (p - mean) * (p - mean))) / mean;
        double spread = (rows.Max(r => r.Left) - rows.Min(r => r.Left)) / scale;
        double value = Ramp(rows.Count, 2, 3) * Ramp(cv, 0.4, 0.2) * Ramp(spread, 1, 0.5);
        return new(value, $"{rows.Count} text rows, pitch {F(mean)}px (variation {F(cv)}), left edges at {string.Join("/", rows.Select(r => r.Left))}, within {F(spread)}× {Unit(parameters)}");
    }
}

/// <summary>
/// <c>rowSelectionHighlight</c>: the number of text rows lying on a highlight band (a full-width row colour, from the box's
/// left edge, that differs
/// from the box's own, by ΔE00 ≥ 8). Scores 1 from the <c>minRows</c> param on (default 1), 0 below; the count is in the detail. With
/// <c>minRows</c> 2 it tells a multi-selection.
/// </summary>
public sealed class RowSelectionHighlightFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "rowSelectionHighlight";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (Rows.Of(element, context, parameters, out string why) is not Interior inner)
        {
            return new(0, why);
        }

        double scale = Scale(element, context, parameters);
        List<(int Top, int Bottom)> bands = Rows.Highlights(inner, context, scale);
        int highlighted = Rows.Text(inner, context, scale).Count(r => bands.Any(b => r.Center >= b.Top && r.Center <= b.Bottom));
        double min = parameters.GetDouble("minRows", 1);
        return new(highlighted >= min ? 1 : 0, $"{highlighted} highlighted rows in {bands.Count} bands (minRows {F(min)})");
    }
}

/// <summary>
/// <c>scrollbarAffordance</c>: a scrollbar thumb at the right edge of a box: a mark in the right 15 % that is narrow (≤ 10 %
/// of the width and ≤ 1.5 scale units), at least 2.5 times as tall as wide and at least 20 % of the height, scores 1; with no
/// thumb (the content fits), a pair of small end arrows, one in the top and one in the bottom quarter of the right edge,
/// scores 0.75 (T092).
/// </summary>
public sealed class ScrollbarAffordanceFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "scrollbarAffordance";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (Rows.Of(element, context, parameters, out string why) is not Interior inner)
        {
            return new(0, why);
        }

        Box r = inner.Region;
        double scale = Scale(element, context, parameters);
        Blob? thumb = inner.Blobs.Where(b => b.X >= r.Right - (0.15 * r.Width) && b.Width <= Math.Min(0.1 * r.Width, 1.5 * scale)
                && b.Height >= 2.5 * b.Width && b.Height >= 0.2 * r.Height)
            .OrderByDescending(b => b.Height).Cast<Blob?>().FirstOrDefault();
        if (thumb is Blob t)
        {
            return new(1, $"thumb {t} at the right edge");
        }

        // Content that fits shows no thumb, only the scrollbar's end arrows: two small marks at the right edge, one in its top
        // quarter and one in its bottom quarter, one above the other (a spinner's arrows sit together at the middle).
        Blob[] right = [.. inner.Blobs.Where(b => b.Right > r.Right - (0.15 * r.Width)).Take(4)];
        Blob[] small = [.. right.Where(b => b.Width <= 1.5 * scale && b.Height <= 1.5 * scale)];
        Blob? up = small.Where(b => b.Bottom <= r.Y + (0.25 * r.Height)).Cast<Blob?>().FirstOrDefault();
        Blob? down = small.Where(b => b.Y >= r.Bottom - (0.25 * r.Height)).Cast<Blob?>().FirstOrDefault();
        if (up is Blob u && down is Blob d && Field.Stacked(u, d))
        {
            return new(0.75, $"scroll arrows {u} and {d} at the ends of the right edge, no thumb");
        }

        return new(0, $"no thumb at the right edge{(right.Length == 0 ? string.Empty : "; marks there: " + string.Join(", ", right))}");
    }
}
