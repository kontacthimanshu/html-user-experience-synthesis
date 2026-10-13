using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Vom;
using static Uxc.Grammar.Features.Controls.ControlPixels;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Controls;

// Features of input-like fields (select, password, search, number, textarea), measured on the field's interior pixels
// inside its border. A field is a box-like element wider than tall and at least 3.9 x-heights (2.8 on the inflated primitive
// x-height before FU-5: a tag measures about 3.4, a field 4.5 up) or 28 CSS px tall (taller than a toggle
// or a badge); other elements score 0.

/// <summary>Shared guard and interior for fields.</summary>
internal static class Field
{
    public static Interior? Of(VomElement e, InferenceContext c, double minAspect, out string why)
    {
        why = string.Empty;
        if (!Analysable(e, c))
        {
            why = c.Pixels is null ? "no pixels" : "too large for a field interior";
            return null;
        }

        if (IsText(e))
        {
            why = "text, not a field";
            return null;
        }

        double aspect = e.Bounds.Width / (double)e.Bounds.Height, tall = e.Bounds.Height / Scale(e, c, FeatureParameters.Empty);
        if (aspect < minAspect || (tall < 3.9 && CssPx(e.Bounds.Height, c) < 28))
        {
            why = $"aspect {F(aspect)}, {F(tall)} x-heights tall: not field-shaped";
            return null;
        }

        Interior? inner = Inside(e, c, EdgeInset(e, c));
        why = inner is null ? "no interior" : string.Empty;
        return inner;
    }

    /// <summary>Two blobs whose horizontal extents overlap by at least half the narrower.</summary>
    public static bool Stacked(Blob a, Blob b) =>
        Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X) >= 0.5 * Math.Min(a.Width, b.Width);
}

/// <summary>
/// <c>selectIndicatorRight</c>: a small single indicator (a chevron, arrow or triangle) in the right zone of a field (the last
/// quarter, at most 1.5 heights): at most 60 % of the interior tall, wider than tall (1.1–3.5), vertically centred within 20 %,
/// with no other mark directly above or below it (a spinner) and clear of text to its left (a gap of 30 % of the height).
/// </summary>
public sealed class SelectIndicatorRightFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "selectIndicatorRight";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (Field.Of(element, context, 1.5, out string why) is not Interior inner)
        {
            return new(0, why);
        }

        Box r = inner.Region;
        int zoneStart = r.Right - (int)Math.Min(0.25 * r.Width, 1.5 * element.Bounds.Height);
        double minArea = 3 * context.Vom.ScaleFactor * context.Vom.ScaleFactor;
        Blob[] zone = [.. inner.Blobs.Where(b => b.X >= zoneStart && b.Area >= minArea && !(b.Height >= 0.75 * r.Height && b.Width <= 3 * context.Vom.ScaleFactor))];
        if (zone.Length == 0)
        {
            return new(0, "no mark at the right");
        }

        Blob mark = zone.OrderByDescending(b => b.Area).ThenBy(b => b.X).First();
        if (zone.Any(b => b != mark && Field.Stacked(b, mark)))
        {
            return new(0, $"marks stacked at the right ({mark} and another): a spinner, not a select indicator");
        }

        double tall = mark.Height / (double)r.Height, aspect = mark.Width / (double)mark.Height;
        double off = Math.Abs(mark.CenterY - (r.Y + (r.Height / 2.0))) / r.Height;
        double gap = inner.Blobs.Where(b => b != mark && b.Right <= mark.X && b.Bottom > mark.Y && b.Y < mark.Bottom).Select(b => mark.X - b.Right).DefaultIfEmpty(int.MaxValue).Min();
        double value = Ramp(tall, 0.7, 0.6) * Math.Min(Ramp(aspect, 0.9, 1.1), Ramp(aspect, 4, 3.5)) * Ramp(off, 0.3, 0.2) * Ramp(gap / element.Bounds.Height, 0.15, 0.3);
        return new(value, $"mark {mark}: {F(tall)} of the height, aspect {F(aspect)}, centre offset {F(off)}, gap to its left {(gap == int.MaxValue ? "clear" : F(gap) + "px")}");
    }
}

/// <summary>
/// <c>resizeAffordance</c>: a resize grip in the bottom-right corner of a tall field: marks in a corner square of 1.4 local
/// scale units (6–18 CSS px) while the bottom-left and top-right corners of the same size stay clear (at most a quarter as
/// many marks). Fields under 2.5 scale units tall score 0.
/// </summary>
public sealed class ResizeAffordanceFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "resizeAffordance";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (Field.Of(element, context, 0.5, out string why) is not Interior inner)
        {
            return new(0, why);
        }

        double scale = Scale(element, context, parameters), s = context.Vom.ScaleFactor;
        if (element.Bounds.Height < 2.5 * scale)
        {
            return new(0, $"{F(element.Bounds.Height / scale)}× {Unit(parameters)} tall: too short for a grip");
        }

        Box r = inner.Region;
        int c = (int)Math.Round(Math.Clamp(1.4 * scale, 6 * s, 18 * s));
        int br = inner.MarksIn(new Box(r.Right - c, r.Bottom - c, c, c));
        int bl = inner.MarksIn(new Box(r.X, r.Bottom - c, c, c));
        int tr = inner.MarksIn(new Box(r.Right - c, r.Y, c, c));
        double value = Ramp(br, 2 * s, 4 * s) * Ramp(Math.Max(bl, tr) / (double)Math.Max(1, br), 0.5, 0.25) * Ramp(br / (double)(c * c), 0.7, 0.5);
        return new(value, $"corner {c}px: {br} marks bottom-right, {bl} bottom-left, {tr} top-right");
    }
}

/// <summary>
/// <c>placeholderLikeText</c>: the field's first inner text is low-contrast against the field (WCAG contrast 5 → 1 to 7.5 → 0;
/// below 1.5 it is not text at all), darker than a light field (a white caption on a filled button is not a hint), and starts
/// in the left 35 % of the field, as a placeholder hint does.
/// </summary>
public sealed class PlaceholderLikeTextFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "placeholderLikeText";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (Field.Of(element, context, 1.5, out string why) is not Interior inner)
        {
            return new(0, why);
        }

        VomElement? text = InnerText(element, context).OrderBy(t => t.Bounds.X).FirstOrDefault();
        if (text is null)
        {
            return new(0, "no text inside");
        }

        if (InkIn(text.Bounds, inner.Background, context) is not Color ink)
        {
            return new(0, "no ink in the text");
        }

        double ratio = ContrastRatio(ink, inner.Background), start = (text.Bounds.X - element.Bounds.X) / (double)element.Bounds.Width;
        // A hint is muted dark text on a light field: light text on a filled box (a button caption) is not one.
        bool hint = Luminance(inner.Background) >= 0.6 && Luminance(ink) < Luminance(inner.Background);
        double value = (hint ? 1 : 0) * Ramp(ratio, 7.5, 5) * Ramp(ratio, 1.5, 2.2) * Ramp(start, 0.45, 0.35);
        return new(value, $"{Name(text, context)} ink {ink} on {inner.Background}: contrast {F(ratio)}:1, starts at {F(start)} of the width{(hint ? string.Empty : ", not dark-on-light")}");
    }
}

/// <summary>
/// <c>maskedDots</c>: a masked value (password masking) in any mask character and of any length: a run of at least four
/// copies of one glyph inside a field. The marks' cores (<see cref="Interior.CoreBlobs"/>, so LCD colour fringes never join
/// neighbours) are grouped into glyph cells by column overlap (a glyph may have several parts); a run is consecutive cells
/// of the same size (within 1 device px per scale unit or 15 %), top and shape (core-pixel overlap ≥ 0.75 at the best
/// 1 px shift), at most 0.6 of the field's height (text-sized). Bullets, discs, asterisks, squares or a designer's own glyph
/// all qualify; ordinary text does not repeat one glyph. The longest run scores: four copies 0.5, five or more 1; evenly
/// spaced (a gap that jumps by more than 1.5 device px per scale unit or half the previous gap, a word space, ends a run;
/// pitch variation ≤ 0.15 → 1, 0.3 → 0); at the field's start or end, not centred (starting in the left 35 % or
/// ending in the right 35 % → 1, 45 % → 0). A run that OCR reads as letters or digits ("0000") is a value, not a mask: 0.
/// </summary>
public sealed class MaskedDotsFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "maskedDots";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (Field.Of(element, context, 1.5, out string why) is not Interior inner)
        {
            return new(0, why);
        }

        (Box[] cells, List<Box> best) = Run(element, context, inner);
        if (best.Count < 4)
        {
            return new(0, $"{best.Count} repeated glyph{(best.Count == 1 ? string.Empty : "s")} among {cells.Length} marks");
        }

        Box first = best[0], last = best[^1];
        if (ReadAsText(element, Extent(best), context) is string read)
        {
            return new(0, $"{best.Count} repeated glyphs read as text \"{read}\": a value, not a mask");
        }

        double[] pitches = [.. best.Zip(best.Skip(1), (a, b) => (b.X + (b.Width / 2.0)) - (a.X + (a.Width / 2.0)))];
        double mean = pitches.Average(), cv = Math.Sqrt(pitches.Average(g => (g - mean) * (g - mean))) / mean;
        double start = (first.X - element.Bounds.X) / (double)element.Bounds.Width, end = (element.Bounds.Right - last.Right) / (double)element.Bounds.Width;
        double value = Ramp(best.Count, 3, 5) * Ramp(cv, 0.3, 0.15) * Math.Max(Ramp(start, 0.45, 0.35), Ramp(end, 0.45, 0.35));
        return new(value, $"{best.Count} repeated glyphs ({first.Width}×{first.Height}px), pitch variation {F(cv)}, first at {F(start)} of the width");
    }

    /// <summary>
    /// The masked value of a field, when it shows one: the number of mask characters, the box they span and their ink
    /// (the commonest colour of their cores), so that generation draws the mask as the field's own rather than as crops.
    /// </summary>
    public static MaskRun? Mask(VomElement field, InferenceContext context)
    {
        if (context.Pixels is null || Field.Of(field, context, 1.5, out _) is not Interior inner)
        {
            return null;
        }

        List<Box> best = Run(field, context, inner).Best;
        if (best.Count < 4 || ReadAsText(field, Extent(best), context) is not null)
        {
            return null;
        }

        Dictionary<Color, int> inks = [];
        foreach (Box cell in best)
        {
            for (int y = cell.Y; y < cell.Bottom; y++)
            {
                for (int x = cell.X; x < cell.Right; x++)
                {
                    if (inner.IsCore(x, y))
                    {
                        Color k = At(context.Pixels, x, y);
                        inks[k] = inks.GetValueOrDefault(k) + 1;
                    }
                }
            }
        }

        Color ink = inks.OrderByDescending(k => k.Value).ThenBy(k => k.Key.R).ThenBy(k => k.Key.G).ThenBy(k => k.Key.B).First().Key;
        double pitch = ((best[^1].X + (best[^1].Width / 2.0)) - (best[0].X + (best[0].Width / 2.0))) / (best.Count - 1);
        return new MaskRun(best.Count, Extent(best), ink, pitch);
    }

    private static Box Extent(List<Box> run)
    {
        int top = run.Min(c => c.Y), bottom = run.Max(c => c.Bottom);
        return new(run[0].X, top, run[^1].Right - run[0].X, bottom - top);
    }

    // The glyph cells and the longest run of copies among them.
    private static (Box[] Cells, List<Box> Best) Run(VomElement element, InferenceContext context, Interior inner)
    {
        double h = element.Bounds.Height, s = context.Vom.ScaleFactor;
        Box[] cells = Cells([.. inner.CoreBlobs.Where(b => b.Area >= 2 * s * s && b.Height <= 0.6 * h)]);
        List<Box> best = [], run = [];
        foreach (Box cell in cells)
        {
            if (run.Count > 0 && !Copy(inner, run[^1], cell, s))
            {
                run = [];
            }
            else if (run.Count > 1 && Math.Abs((cell.X - run[^1].Right) - (run[^1].X - run[^2].Right)) > Math.Max(1.5 * s, 0.5 * (run[^1].X - run[^2].Right)))
            {
                run = [run[^1]];   // the gap jumps (a word space): a mask keeps one rhythm
            }

            run.Add(cell);
            best = run.Count > best.Count ? [.. run] : best;
        }

        return (cells, best);
    }

    // Glyph cells: core blobs merged while their columns overlap, left to right.
    private static Box[] Cells(Blob[] blobs)
    {
        List<Box> cells = [];
        foreach (Blob b in blobs.OrderBy(b => b.X))
        {
            Box box = new(b.X, b.Y, b.Width, b.Height);
            if (cells.Count > 0 && b.X < cells[^1].Right)
            {
                Box c = cells[^1];
                int top = Math.Min(c.Y, b.Y), right = Math.Max(c.Right, b.Right), bottom = Math.Max(c.Bottom, b.Bottom);
                cells[^1] = new(c.X, top, right - c.X, bottom - top);
            }
            else
            {
                cells.Add(box);
            }
        }

        return [.. cells];
    }

    // Whether two cells are copies of one glyph: same size and top within tolerance, and the same core pixels.
    private static bool Copy(Interior inner, Box a, Box b, double s)
    {
        bool Near(int p, int q) => Math.Abs(p - q) <= Math.Max(s, 0.15 * Math.Max(p, q));
        if (!Near(a.Width, b.Width) || !Near(a.Height, b.Height) || Math.Abs(a.Y - b.Y) > Math.Max(s, 0.15 * Math.Max(a.Height, b.Height)))
        {
            return false;
        }

        int w = Math.Max(a.Width, b.Width), h = Math.Max(a.Height, b.Height);
        double overlap = 0;
        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int both = 0, either = 0;
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        bool p = x < a.Width && y < a.Height && inner.IsCore(a.X + x, a.Y + y);
                        int bx = x + dx, by = y + dy;
                        bool q = bx >= 0 && by >= 0 && bx < b.Width && by < b.Height && inner.IsCore(b.X + bx, b.Y + by);
                        both += p && q ? 1 : 0;
                        either += p || q ? 1 : 0;
                    }
                }

                overlap = Math.Max(overlap, either == 0 ? 0 : both / (double)either);
            }
        }

        return overlap >= 0.75;
    }

    // The OCR text of a text line inside the field over the run, when it holds a letter or digit.
    private static string? ReadAsText(VomElement field, Box span, InferenceContext context) =>
        context.TextLines.Where(t => field.Bounds.Contains(t.Bounds) && t.Bounds.Intersect(span) is not null)
            .Select(t => context.RecognizedText(t.Id)).FirstOrDefault(t => t is not null && t.Any(char.IsLetterOrDigit));
}

/// <summary>A field's masked value: how many mask characters, the box they span (device px), their ink and pitch.</summary>
/// <param name="Count">The number of mask characters.</param>
/// <param name="Extent">The box from the first character's left to the last's right, device px.</param>
/// <param name="Ink">The characters' colour.</param>
/// <param name="Pitch">The mean distance between neighbouring characters' centres, device px.</param>
public sealed record MaskRun(int Count, Box Extent, Color Ink, double Pitch);

/// <summary>
/// <c>magnifierIconLeft</c> (its lens must be enclosed: the unmarked pixels inside it never reach the mark's box edge): a magnifier at the left of a field: the leftmost mark starts in the left 25 %, is about square
/// (≥ 0.75), 25–75 % of the interior tall, and encloses background (a ring: from a point near its upper-left centre, marks lie
/// in all four directions within its size).
/// </summary>
public sealed class MagnifierIconLeftFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "magnifierIconLeft";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (Field.Of(element, context, 1.5, out string why) is not Interior inner)
        {
            return new(0, why);
        }

        double s = context.Vom.ScaleFactor;
        Blob? first = inner.Blobs.Where(b => b.Area >= 6 * s * s).OrderBy(b => b.X).ThenBy(b => b.Y).Cast<Blob?>().FirstOrDefault();
        if (first is not Blob icon)
        {
            return new(0, "no mark inside");
        }

        Box r = inner.Region;
        double left = (icon.X - r.X) / (double)r.Width, tall = icon.Height / (double)r.Height;
        int cx = icon.X + (int)Math.Round(0.38 * icon.Width), cy = icon.Y + (int)Math.Round(0.38 * icon.Height);
        bool ring = !inner.IsMark(cx, cy) && Enclosed(inner, icon, cx, cy);
        double value = Ramp(left, 0.35, 0.25) * Ramp(icon.Squareness, 0.6, 0.75) * Math.Min(Ramp(tall, 0.15, 0.25), Ramp(tall, 0.85, 0.75)) * (ring ? 1 : 0);
        return new(value, $"leftmost mark {icon} at {F(left)} of the width, squareness {F(icon.Squareness)}, {F(tall)} of the height, {(ring ? "a ring" : "no enclosed hole")}");
    }

    // Whether the unmarked pixels reached from (x, y) stay inside the mark's box: a lens is closed all round, while a
    // letter's counters open to a side ("E", "C"; T104 found a capital E taken for a magnifier).
    private static bool Enclosed(Interior inner, Blob icon, int x, int y)
    {
        HashSet<(int, int)> seen = [(x, y)];
        Queue<(int X, int Y)> queue = new([(x, y)]);
        while (queue.TryDequeue(out (int X, int Y) p))
        {
            if (p.X <= icon.X || p.Y <= icon.Y || p.X >= icon.Right - 1 || p.Y >= icon.Bottom - 1)
            {
                return false;
            }

            foreach ((int dx, int dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                (int, int) n = (p.X + dx, p.Y + dy);
                if (!inner.IsMark(n.Item1, n.Item2) && seen.Add(n))
                {
                    queue.Enqueue(n);
                }
            }
        }

        return true;
    }
}

/// <summary>
/// <c>numericSpinner</c>: an up/down spinner at the right of a field: in the last 15 % (at most 1.2 heights), two marks
/// stacked one above the centre and one below, close together (a gap of at most 1.5 arrow heights: a scrollbar's arrows at
/// the two ends of a list are not a spinner), each at most 45 % of the interior tall; a full-height separator line is
/// ignored. The upper mark widening downwards and the lower narrowing (an up and a down arrow) scores 1, otherwise 0.6.
/// </summary>
public sealed class NumericSpinnerFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "numericSpinner";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (Field.Of(element, context, 1.5, out string why) is not Interior inner)
        {
            return new(0, why);
        }

        Box r = inner.Region;
        double s = context.Vom.ScaleFactor, middle = r.Y + (r.Height / 2.0);
        int zoneStart = r.Right - (int)Math.Min(0.15 * r.Width, 1.2 * element.Bounds.Height);
        Blob[] zone = [.. inner.Blobs.Where(b => b.X >= zoneStart && b.Area >= 3 * s * s && b.Height <= 0.45 * r.Height)];
        Blob? up = zone.Where(b => b.CenterY < middle).OrderByDescending(b => b.Area).Cast<Blob?>().FirstOrDefault();
        Blob? down = zone.Where(b => b.CenterY > middle).OrderByDescending(b => b.Area).Cast<Blob?>().FirstOrDefault();
        if (up is not Blob u || down is not Blob d || !Field.Stacked(u, d) || d.Y - u.Bottom > (1.5 * Math.Max(u.Height, d.Height)) + (2 * s))
        {
            return new(0, $"{zone.Length} small marks at the right, not an up/down pair");
        }

        bool arrows = inner.RowWidth(u, u.Y) < inner.RowWidth(u, u.Bottom - 1) && inner.RowWidth(d, d.Y) > inner.RowWidth(d, d.Bottom - 1);
        return new(arrows ? 1 : 0.6, $"stacked marks {u} and {d}{(arrows ? ", pointing up and down" : string.Empty)}");
    }
}
