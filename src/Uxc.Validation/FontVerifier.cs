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
using Uxc.Rendering.Cdp;
using Uxc.Semantic.Model;
using Uxc.Text.Effects;
using Uxc.Text.Fonts;
using Uxc.Text.Lines;

namespace Uxc.Validation;

/// <summary>One recognised text line whose typography is to be verified.</summary>
/// <param name="VomId">The line's element.</param>
/// <param name="Region">The line's box in the source, padded so its ink lies inside, device px.</param>
/// <param name="Text">The recognised text.</param>
/// <param name="Style">The estimated typography (FontMatcher).</param>
/// <param name="Geometry">The line's measured typography, from which each family's estimate is made.</param>
/// <param name="StyleKey">
/// Lines sharing a key are drawn in one text style (a form's labels: the same role, size and colour) and get one typography,
/// chosen by their summed error; null for a line on its own.
/// </param>
public sealed record FontLine(ElementId VomId, Box Region, string Text, TextStyle Style, TextLineGeometry Geometry, string? StyleKey = null);

/// <summary>The typography a line's rendering matched best.</summary>
/// <param name="VomId">The line's element.</param>
/// <param name="Family">The family.</param>
/// <param name="Size">The font size, CSS px.</param>
/// <param name="Weight">The weight.</param>
/// <param name="Error">The chosen rendering's glyph error against the source (0 identical, 1 nothing in common).</param>
/// <param name="EstimateError">The glyph error of the estimate it replaces.</param>
/// <param name="FallbackFamily">When <paramref name="Family"/> is an installed face: the bundled family drawn where it is not installed.</param>
/// <param name="Note">Why the face is uncertain (not identified: set in the closest bundled face), for the run report; null when identified.</param>
public sealed record FontChoice(ElementId VomId, string Family, double Size, int Weight, double Error, double EstimateError, string? FallbackFamily = null, string? Note = null)
{
    /// <summary>The letter spacing it is drawn with (px), for a letter-spaced line; null otherwise.</summary>
    public double? LetterSpacing { get; init; }

    /// <summary>
    /// Where the line's text origin lies in the source (device px): its ink's start less the chosen face's own side bearing
    /// there, as the verification render shows it. A field's value is inset to it, so its letters land where the source's do
    /// whatever its first glyph: an "A" reaches back to its origin, an "E" starts a pixel past it.
    /// </summary>
    public double? OriginX { get; init; }
}

/// <summary>
/// Verifies the estimated typography of recognised text by rendering it (FR-093; research R-009): the measured evidence of a
/// few pixels of height, stroke and width barely tells faces apart at UI sizes (Arial from Inter), nor sizes a pixel apart.
/// Every line's candidates go into <b>one</b> page, each in its own cell on the line's background; the page is rendered once in
/// the pinned browser and each cell compared with the line's source crop by its coverage error (ink-aligned at the best of
/// ±2 px).
/// </summary>
/// <remarks>
/// <para><b>Candidates.</b> Per line, each configured family whose estimate fits some line's measures within
/// <see cref="PlausibleChi"/> of that line's best (a serif or a monospace is not tried on a page of sans lines), at the family's estimated size
/// and the whole pixel sizes around it within <see cref="SizeSpan"/>, and at its estimated weight and the bundled weights next
/// to it. The estimate itself is always a candidate, so a choice is never worse than it.</para>
/// <para><b>Choice.</b> The page's family is the one whose best candidates sum to the least error over the page's lines (a
/// mock-up is usually set in one family, and the lines together tell faces apart that one line cannot). Each line then takes
/// its least-error candidate in the page's family, or in another whose error is at most <see cref="OtherFamilyRatio"/> of
/// that (a serif heading on a sans page). Lines drawn in one text style (<see cref="FontLine.StyleKey"/>: a form's labels)
/// are each rendered with all the style's candidates and take the one with the least summed error: one label's few pixels
/// cannot tell 14 px bold from 14.3 px semibold, a style's labels together can. The error is the coverage error (GlyphError.Coverage): each pixel's ink share, so
/// anti-aliasing tells weights and sizes apart that a binary mask does not.</para>
/// <para>The verifier reads pixels and the model only; generation reads the chosen styles (the T048 rule).</para>
/// </remarks>
public sealed class FontVerifier
{
    /// <summary>A family is tried on a line when its estimate's χ² is within this of the best family's.</summary>
    public const double PlausibleChi = 4;

    /// <summary>Whole pixel sizes are tried within this share of a family's estimated size.</summary>
    public const double SizeSpan = 0.08;

    /// <summary>
    /// A line leaves the page's family only for one whose error is at most this share of the page family's: small text is
    /// rasterised differently by the source's renderer (hinting snaps stems), which costs every web face alike, while a serif
    /// or a monospace on a sans page errs several times more.
    /// </summary>
    public const double OtherFamilyRatio = 0.5;

    /// <summary>
    /// A line whose best match errs more than this is not identified: the face that drew it is none of the bundled ones (the
    /// right face errs about 0.1–0.35, small text most; another style 0.5 and more). The installed faces are tried next.
    /// </summary>
    public const double IdentifiedError = 0.4;

    /// <summary>The text an installed face is detected with: drawn in it, it differs from the generic family's drawing.</summary>
    public const string Probe = "Hamburgefonstiv 0123";

    /// <summary>Another weight than the estimate's is taken only at an error at most this share of the estimate weight's.</summary>
    public const double OtherWeightRatio = 0.9;

    /// <summary>
    /// A size between whole pixels (an estimate's) is taken only when it errs at least this much less than the whole sizes:
    /// mock-ups are set in whole pixel sizes, and hinting draws a size and one a tenth of a pixel off in the same glyphs, which
    /// then differ only by sub-pixel placement (an error of a few hundredths), while the line sits a pixel apart.
    /// </summary>
    public const double FractionalSizeError = 0.06;

    /// <summary>
    /// A line of a text style takes its own best match instead of the style's only at an error under this share of the style's
    /// on it: the style's lines agree within a few hundredths, while a line of another weight errs several times more.
    /// </summary>
    public const double StyleLeaveRatio = 0.5;

    /// <summary>The widest the verification page grows before starting a new row of cells, CSS px.</summary>
    public const int PageWidth = 1600;

    private const int Gap = 8;
    private readonly IReadOnlyList<string> _families;
    private readonly IReadOnlyList<string> _systemFaces;
    private readonly IReadOnlyList<FontMetricTable> _tables;

    /// <summary>Creates a verifier over <paramref name="config"/>'s fallback families.</summary>
    public FontVerifier(UxcConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _tables = FontMetricTable.Embedded();
        _families = [.. config.Fonts.Fallbacks.Where(f => _tables.Any(t => t.Family == f) && BundledFonts.FamilyValue(f) is not null)];
        _systemFaces = [.. config.Fonts.SystemFaces.Where(f => !_tables.Any(t => t.Family == f)).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Verifies <paramref name="lines"/> against <paramref name="source"/>, writing the verification page (and the bundled fonts
    /// it uses, from <paramref name="vendorRoot"/>) into <paramref name="workDirectory"/>.
    /// </summary>
    public async Task<IReadOnlyList<FontChoice>> VerifyAsync(
        PageRenderer renderer, PixelMatrix source, double scale, IReadOnlyList<FontLine> lines, string workDirectory, string vendorRoot,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);

        // Every line tries every family plausible on any line, so the page's family is compared over all of them, and every
        // candidate of any line in its style, so the style's lines are compared on the same candidates.
        Dictionary<FontLine, (string Family, FontMatch Match)[]> estimates = lines.ToDictionary(l => l, Estimates);
        HashSet<string> plausible = [.. estimates.Values.SelectMany(Plausible)];
        Dictionary<FontLine, Candidate[]> own = lines.ToDictionary(l => l, l => Candidates(l, [.. estimates[l].Where(e => plausible.Contains(e.Family))]).ToArray());
        Sheets layout = new();
        List<Cell> cells = [];
        foreach (FontLine line in lines.OrderBy(l => l.VomId))
        {
            int width = (int)Math.Ceiling((line.Region.Width / scale * 1.3) + Gap), height = (int)Math.Ceiling((line.Region.Height / scale * 1.6) + Gap);
            Candidate[] styled = [.. lines.Where(l => l == line || (line.StyleKey is not null && l.StyleKey == line.StyleKey))
                .SelectMany(l => own[l]).Select(c => c with { Estimate = false })
                .Concat(own[line].Where(c => c.Estimate))
                .GroupBy(c => (c.Family, c.Size, c.Weight, c.Spacing)).Select(g => g.OrderByDescending(c => c.Estimate).First())
                .OrderBy(c => c.Family, StringComparer.Ordinal).ThenBy(c => c.Size).ThenBy(c => c.Weight)];
            foreach (Candidate candidate in styled)
            {
                foreach (double phase in Phases(line))
                {
                    (int sheet, int left, int top) = layout.Place(width, height);
                    cells.Add(new Cell(line, candidate with { Phase = phase }, sheet, left, top, width, height));
                }
            }
        }

        if (cells.Count == 0)
        {
            return [];
        }

        Directory.CreateDirectory(workDirectory);
        (Cell Cell, double Error, double? Origin)[] measured = await ScoreAsync(renderer, source, scale, cells, "fonts", workDirectory,
            sheet => Page(sheet, source, workDirectory, vendorRoot), cancellation).ConfigureAwait(false);
        IReadOnlyList<FontChoice> chosen = WithOrigins(Choose([.. measured.Select(m => (m.Cell, m.Error))]), measured);
        HashSet<ElementId> poor = [.. chosen.Where(c => c.Error > IdentifiedError).Select(c => c.VomId)];
        FontLine[] unidentified = [.. lines.Where(l => poor.Contains(l.VomId)).OrderBy(l => l.VomId)];
        return unidentified.Length == 0 || _systemFaces.Count == 0
            ? chosen
            : await InstalledAsync(renderer, source, scale, chosen, unidentified, workDirectory, cancellation).ConfigureAwait(false);
    }

    /// <summary>The tallest a verification sheet grows before the next one starts, CSS px: each sheet is one render.</summary>
    public const int SheetHeight = 4000;

    /// <summary>The most text styles a page's unidentified lines are tried in installed faces for, largest text first.</summary>
    public const int MaxInstalledStyles = 12;

    // Cells laid out left to right, top to bottom, PageWidth wide, on sheets at most SheetHeight tall.
    private sealed class Sheets
    {
        private int _x = Gap, _y = Gap, _row, _sheet;

        public (int Sheet, int Left, int Top) Place(int width, int height)
        {
            if (_x + width > PageWidth && _x > Gap)
            {
                (_x, _y, _row) = (Gap, _y + _row + Gap, 0);
            }

            if (_y + height > SheetHeight && _y > Gap)
            {
                (_sheet, _x, _y, _row) = (_sheet + 1, Gap, Gap, 0);
            }

            (int, int, int) at = (_sheet, _x, _y);
            _x += width + Gap;
            _row = Math.Max(_row, height);
            return at;
        }
    }

    // Renders each sheet of cells (its page written by `page`) and scores every cell against its line's source crop.
    private static async Task<(Cell Cell, double Error, double? Origin)[]> ScoreAsync(
        PageRenderer renderer, PixelMatrix source, double scale, IReadOnlyList<Cell> cells, string name, string workDirectory,
        Func<IReadOnlyList<Cell>, string> page, CancellationToken cancellation)
    {
        List<(Cell, double, double?)> scored = [];
        foreach (IGrouping<int, Cell> sheet in cells.GroupBy(c => c.Sheet).OrderBy(g => g.Key))
        {
            Cell[] these = [.. sheet];
            string file = Path.Combine(workDirectory, string.Create(CultureInfo.InvariantCulture, $"{name}-{sheet.Key}.html"));
            await File.WriteAllTextAsync(file, page(these), new UTF8Encoding(false), cancellation).ConfigureAwait(false);
            Viewport viewport = new(these.Max(c => c.Left + c.Width) + Gap, these.Max(c => c.Top + c.Height) + Gap);
            PageRender render = await renderer.RenderAsync(file, viewport, scale, string.Create(CultureInfo.InvariantCulture, $"{name}-{sheet.Key}"), cancellation: cancellation).ConfigureAwait(false);
            scored.AddRange(these.Select(c => (c, GlyphError.Coverage(source, c.Line.Region, render.Matrix, c.Device(scale)), Origin(source, render.Matrix, c, scale))));
        }

        return [.. scored];
    }

    // The source's text origin for a candidate (device px): the source line's ink start less the candidate's side bearing, the
    // render's ink start less the span's origin (the cell's padding and phase). Both ink starts are read alike (InkLeft).
    private static double? Origin(PixelMatrix source, PixelMatrix render, Cell cell, double scale)
    {
        Box line = cell.Line.Region;
        Box around = new(line.X - 2, line.Y - 2, line.Width + 4, line.Height + 4);
        return InkLeft(source, around) is int sourceInk && InkLeft(render, cell.Device(scale)) is int renderInk
            ? sourceInk - (renderInk - ((cell.Left + CellPadding + cell.Candidate.Phase) * scale))
            : null;
    }

    /// <summary>The verification cell's padding around its text (CSS px).</summary>
    public const int CellPadding = 4;

    /// <summary>
    /// The first column of <paramref name="box"/> holding a pixel at least half as far from the background (the commonest
    /// colour of the box's edge) as its farthest pixel: where letters start, past the faint anti-aliased or sub-pixel column
    /// a diagonal stroke spills before them. Null for a box off the matrix or without contrast.
    /// </summary>
    public static int? InkLeft(PixelMatrix matrix, Box box)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if (box.X < 0 || box.Y < 0 || box.Right > matrix.Width || box.Bottom > matrix.Height || box.Width < 3 || box.Height < 3)
        {
            return null;
        }

        Dictionary<int, int> edge = [];
        void Count(int x, int y)
        {
            Rgba p = matrix[x, y];
            int key = (p.R << 16) | (p.G << 8) | p.B;
            edge[key] = edge.GetValueOrDefault(key) + 1;
        }

        for (int x = box.X; x < box.Right; x++)
        {
            Count(x, box.Y);
            Count(x, box.Bottom - 1);
        }

        for (int y = box.Y + 1; y < box.Bottom - 1; y++)
        {
            Count(box.X, y);
            Count(box.Right - 1, y);
        }

        int bg = edge.OrderByDescending(e => e.Value).ThenBy(e => e.Key).First().Key;
        int Distance(Rgba p) => ((p.R - (bg >> 16)) * (p.R - (bg >> 16))) + ((p.G - ((bg >> 8) & 0xFF)) * (p.G - ((bg >> 8) & 0xFF))) + ((p.B - (bg & 0xFF)) * (p.B - (bg & 0xFF)));
        int farthest = 0;
        for (int y = box.Y; y < box.Bottom; y++)
        {
            for (int x = box.X; x < box.Right; x++)
            {
                farthest = Math.Max(farthest, Distance(matrix[x, y]));
            }
        }

        if (farthest < 24 * 24)
        {
            return null;
        }

        for (int x = box.X; x < box.Right; x++)
        {
            for (int y = box.Y; y < box.Bottom; y++)
            {
                if (4 * Distance(matrix[x, y]) >= farthest)
                {
                    return x;
                }
            }
        }

        return null;
    }

    // The installed faces tried on the lines no bundled face identified. First a probe page tells which listed faces are
    // installed: the probe text in a face with a monospace and with a serif fallback, beside the bare generic families (a face
    // is installed when either of its drawings differs from the generic's). Then each unidentified text style (its lines
    // together; at most MaxInstalledStyles, largest text first) tries every installed face coarsely, at 85, 100, 115 and 130 %
    // of the bundled choice's size (no metrics for an installed face: capitals run from about 0.57 em, Courier New, to 0.73 em,
    // Inter), regular and bold, and its two best faces finely, at the whole sizes within three pixels of their best size,
    // regular and bold (between the coarse sizes a face's best weight can differ). A style's lines share one candidate (least mean error). An installed face that matches within
    // IdentifiedError, better than the bundled choice, names the line's face, the bundled choice its fallback; otherwise the
    // bundled choice stands, with a note of what was tried.
    private async Task<IReadOnlyList<FontChoice>> InstalledAsync(
        PageRenderer renderer, PixelMatrix source, double scale, IReadOnlyList<FontChoice> chosen, FontLine[] unidentified, string workDirectory,
        CancellationToken cancellation)
    {
        Dictionary<ElementId, FontChoice> byLine = chosen.ToDictionary(c => c.VomId);
        HashSet<string> installed = await InstalledFacesAsync(renderer, scale, workDirectory, cancellation).ConfigureAwait(false);
        string[] missing = [.. _systemFaces.Where(f => !installed.Contains(f))];

        IGrouping<string, FontLine>[] styles = [.. unidentified.GroupBy(l => l.StyleKey ?? l.VomId.ToString())
            .OrderByDescending(g => g.Max(l => l.Region.Height)).ThenBy(g => g.Key, StringComparer.Ordinal)];
        IGrouping<string, FontLine>[] tried = [.. styles.Take(MaxInstalledStyles)];
        foreach (FontLine line in styles.Skip(MaxInstalledStyles).SelectMany(g => g))
        {
            FontChoice b = byLine[line.VomId];
            byLine[line.VomId] = b with { Note = Unidentified(b, null, [], [], $"more than {MaxInstalledStyles} text styles on the page are not identified: installed fonts were tried on the largest") };
        }

        Dictionary<string, (Candidate Candidate, double Error)?> best = [];
        if (installed.Count > 0 && tried.Length > 0)
        {
            // Coarse: every installed face at four sizes, regular and bold.
            List<Cell> coarse = [];
            Sheets layout = new();
            foreach (FontLine line in tried.SelectMany(g => g))
            {
                double size = byLine[line.VomId].Size;
                foreach (string face in installed.Order(StringComparer.Ordinal))
                {
                    foreach (double s in new[] { 0.85, 1.0, 1.15, 1.3 }.Select(f => Math.Round(f * size)).Distinct())
                    {
                        foreach (int weight in new[] { 400, 700 })
                        {
                            Place(coarse, layout, line, new Candidate(face, s, weight, false), scale);
                        }
                    }
                }
            }

            (Cell Cell, double Error)[] scored = [.. (await ScoreAsync(renderer, source, scale, coarse, "installed-fonts", workDirectory,
                sheet => InstalledPage(sheet, source), cancellation).ConfigureAwait(false)).Select(m => (m.Cell, m.Error))];

            // Fine: each style's two best faces, at whole sizes within two pixels of their best, at their best weight.
            List<Cell> fine = [];
            layout = new();
            foreach (IGrouping<string, FontLine> style in tried)
            {
                foreach ((Candidate c, _) in Ranked(scored, style).GroupBy(r => r.Candidate.Family).Select(g => g.First()).Take(2))
                {
                    foreach (FontLine line in style)
                    {
                        foreach (double s in Enumerable.Range((int)c.Size - 3, 7).Select(v => (double)v).Where(v => v >= 6))
                        {
                            foreach (int weight in new[] { 400, 700 }.Where(w => s != c.Size || w != c.Weight))
                            {
                                Place(fine, layout, line, c with { Size = s, Weight = weight }, scale);
                            }
                        }
                    }
                }
            }

            scored = [.. scored, .. (await ScoreAsync(renderer, source, scale, fine, "installed-fonts-fine", workDirectory,
                sheet => InstalledPage(sheet, source), cancellation).ConfigureAwait(false)).Select(m => (m.Cell, m.Error))];
            foreach (IGrouping<string, FontLine> style in tried)
            {
                best[style.Key] = Ranked(scored, style).Cast<(Candidate, double)?>().FirstOrDefault();
            }

            foreach (IGrouping<string, FontLine> style in tried)
            {
                double bundledError = style.Average(l => byLine[l.VomId].Error);
                foreach (FontLine line in style)
                {
                    FontChoice b = byLine[line.VomId];
                    if (best[style.Key] is { } m && m.Error <= IdentifiedError && m.Error < bundledError)
                    {
                        double error = scored.First(s => s.Cell.Line.VomId == line.VomId && s.Cell.Candidate == m.Candidate).Error;
                        byLine[line.VomId] = new FontChoice(line.VomId, m.Candidate.Family, m.Candidate.Size, m.Candidate.Weight, error, b.EstimateError, b.Family);
                    }
                    else
                    {
                        byLine[line.VomId] = b with { Note = Unidentified(b, best[style.Key], installed, missing, null) };
                    }
                }
            }
        }
        else
        {
            foreach (FontLine line in tried.SelectMany(g => g))
            {
                FontChoice b = byLine[line.VomId];
                byLine[line.VomId] = b with { Note = Unidentified(b, null, installed, missing, null) };
            }
        }

        return [.. byLine.Values.OrderBy(c => c.VomId)];
    }

    // A style's candidates rendered for every one of its lines, by mean error.
    private static IEnumerable<(Candidate Candidate, double Error)> Ranked((Cell Cell, double Error)[] scored, IGrouping<string, FontLine> style)
    {
        HashSet<ElementId> members = [.. style.Select(l => l.VomId)];
        return scored.Where(s => members.Contains(s.Cell.Line.VomId))
            .GroupBy(s => (s.Cell.Candidate.Family, s.Cell.Candidate.Size, s.Cell.Candidate.Weight))
            .Where(g => g.Count() == members.Count)
            .Select(g => (g.First().Cell.Candidate, g.Sum(s => s.Error) / members.Count))
            .OrderBy(g => g.Item2).ThenBy(g => g.Candidate.Family, StringComparer.Ordinal).ThenBy(g => g.Candidate.Size).ThenBy(g => g.Candidate.Weight);
    }

    private static void Place(List<Cell> cells, Sheets layout, FontLine line, Candidate candidate, double scale)
    {
        int width = (int)Math.Ceiling((line.Region.Width / scale * 1.4) + Gap), height = (int)Math.Ceiling((line.Region.Height / scale * 1.6) + Gap);
        (int sheet, int left, int top) = layout.Place(width, height);
        cells.Add(new Cell(line, candidate, sheet, left, top, width, height));
    }

    // Which listed faces are installed: one small probe page.
    private async Task<HashSet<string>> InstalledFacesAsync(PageRenderer renderer, double scale, string workDirectory, CancellationToken cancellation)
    {
        List<(string Face, string Generic, int Left, int Top)> probes = [];
        Sheets layout = new();
        foreach (string face in _systemFaces.Prepend(string.Empty))   // "" is the bare generic family
        {
            foreach (string generic in new[] { "monospace", "serif" })
            {
                (_, int left, int top) = layout.Place(ProbeWidth, ProbeHeight);
                probes.Add((face, generic, left, top));
            }
        }

        StringBuilder css = new("html,body{margin:0;padding:0;background:#fff;}\n.cell{position:absolute;overflow:hidden;display:flex;align-items:center;justify-content:center;}\n");
        StringBuilder body = new();
        for (int i = 0; i < probes.Count; i++)
        {
            (string face, string generic, int left, int top) = probes[i];
            string family = face.Length == 0 ? generic : $"{face}, {generic}";
            css.Append(CultureInfo.InvariantCulture, $".c{i}{{left:{left}px;top:{top}px;width:{ProbeWidth}px;height:{ProbeHeight}px;background:#fff;}}\n.c{i}>span{{white-space:nowrap;font-family:{family};font-size:20px;color:#000;}}\n");
            body.Append(CultureInfo.InvariantCulture, $"<div class=\"cell c{i}\"><span>{Probe}</span></div>\n");
        }

        string page = Path.Combine(workDirectory, "installed-probe.html");
        await File.WriteAllTextAsync(page, $"<!doctype html>\n<html><head><meta charset=\"utf-8\"><style>\n{css}</style></head><body>\n{body}</body></html>\n", new UTF8Encoding(false), cancellation).ConfigureAwait(false);
        Viewport viewport = new(probes.Max(p => p.Left + ProbeWidth) + Gap, probes.Max(p => p.Top + ProbeHeight) + Gap);
        PageRender render = await renderer.RenderAsync(page, viewport, scale, "installed-probe", cancellation: cancellation).ConfigureAwait(false);

        bool Same((string Face, string Generic, int Left, int Top) a, (string Face, string Generic, int Left, int Top) b)
        {
            int w = (int)Math.Round(ProbeWidth * scale), h = (int)Math.Round(ProbeHeight * scale);
            int ax = (int)Math.Round(a.Left * scale), ay = (int)Math.Round(a.Top * scale), bx = (int)Math.Round(b.Left * scale), by = (int)Math.Round(b.Top * scale);
            for (int j = 0; j < h; j++)
            {
                for (int i = 0; i < w; i++)
                {
                    if (render.Matrix[ax + i, ay + j] != render.Matrix[bx + i, by + j])
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        return [.. _systemFaces.Where(f => probes.Where(p => p.Face == f).Any(p => !Same(p, probes.First(b => b.Face.Length == 0 && b.Generic == p.Generic))))];
    }

    // The run report's account of a face not identified: what was tried, what is missing, and what the user can do.
    private static string Unidentified(FontChoice bundled, (Candidate Candidate, double Error)? installedBest, HashSet<string> installed, string[] missing, string? untried)
    {
        StringBuilder note = new();
        note.Append(CultureInfo.InvariantCulture, $"the font could not be identified: the closest bundled face, {bundled.Family} {bundled.Size:0.#}px {bundled.Weight}, differs (glyph error {bundled.Error:0.00})");
        if (untried is not null)
        {
            note.Append("; ").Append(untried);
        }

        if (installed.Count > 0)
        {
            note.Append(CultureInfo.InvariantCulture, $"; none of the installed fonts tried ({string.Join(", ", installed.Order(StringComparer.Ordinal))}) matches either");
            if (installedBest is { } m)
            {
                note.Append(CultureInfo.InvariantCulture, $" (closest {m.Candidate.Family}, error {m.Error:0.00})");
            }
        }

        if (missing.Length > 0)
        {
            note.Append(CultureInfo.InvariantCulture, $"; not installed on this machine, so not tried: {string.Join(", ", missing)}");
        }

        note.Append(". It is drawn in the closest bundled face: install the mock-up's font and add its name to fonts.systemFaces, or correct its font-family in styles/uxc.css");
        return note.ToString();
    }

    private const int ProbeWidth = 260, ProbeHeight = 32;

    private static string InstalledPage(IReadOnlyList<Cell> cells, PixelMatrix source)
    {
        StringBuilder css = new("html,body{margin:0;padding:0;background:#fff;}\n.cell{position:absolute;overflow:hidden;box-sizing:border-box;padding:4px;}\n");
        css.Append(".cell>span{white-space:nowrap;display:inline-block;line-height:1.2;}\n");
        StringBuilder body = new();
        int i = 0;
        foreach (Cell cell in cells)
        {
            Color background = TextEffectDetector.Background(source, cell.Line.Region) ?? new Color(255, 255, 255);
            Color ink = cell.Line.Style.Color ?? new Color(0x21, 0x25, 0x29);
            string spacing = cell.Line.Style.LetterSpacing is double ls ? $"letter-spacing:{Css.Px(ls)};" : string.Empty;
            css.Append(CultureInfo.InvariantCulture,
                $".c{i}{{left:{cell.Left}px;top:{cell.Top}px;width:{cell.Width}px;height:{cell.Height}px;background:{background.ToHex()};}}\n");
            css.Append(CultureInfo.InvariantCulture,
                $".c{i}>span{{font-family:{cell.Candidate.Family}, monospace;font-size:{Css.Px(cell.Candidate.Size)};font-weight:{cell.Candidate.Weight};color:{ink.ToHex()};{spacing}}}\n");
            body.Append(CultureInfo.InvariantCulture, $"<div class=\"cell c{i}\"><span>{WebUtility.HtmlEncode(cell.Line.Text)}</span></div>\n");
            i++;
        }

        return $"<!doctype html>\n<html><head><meta charset=\"utf-8\"><style>\n{css}</style></head><body>\n{body}</body></html>\n";
    }

    // Spacing: the letter spacing it is drawn with (px), when the line is letter-spaced: each size and face its own, the one that
    // spans the measured ink width.
    // Phase: how far right of a whole pixel its text starts (px).
    private sealed record Candidate(string Family, double Size, int Weight, bool Estimate, double? Spacing = null, double Phase = 0);

    /// <summary>
    /// The sub-pixel starts a line's candidates are drawn at: a start-aligned line starts on a whole pixel, as mock-up text set
    /// from a whole-pixel edge does; a centred or end-aligned one wherever its box's centre or end puts it, so at each quarter
    /// pixel the browser positions glyphs to. Its generated box centres it alike, at the same fraction.
    /// </summary>
    private static double[] Phases(FontLine line) => line.Style.Alignment == Alignment.Start ? [0] : [0, 0.25, 0.5, 0.75];

    private sealed record Cell(FontLine Line, Candidate Candidate, int Sheet, int Left, int Top, int Width, int Height)
    {
        public Box Device(double scale) =>
            new((int)Math.Round(Left * scale), (int)Math.Round(Top * scale), (int)Math.Round(Width * scale), (int)Math.Round(Height * scale));
    }

    // Each family's estimate for the line: its best weight and size by the measured evidence.
    private (string Family, FontMatch Match)[] Estimates(FontLine line) =>
        [.. _families.Select(f => (f, new FontMatcher(_tables, [f]).Match([line.Geometry], [line.Text])))];

    // The families whose estimate fits the line's measures within PlausibleChi of the best.
    private static IEnumerable<string> Plausible((string Family, FontMatch Match)[] estimates)
    {
        static double Chi(FontMatch m) => -2 * Math.Log(Math.Max(m.Score, 1e-12));
        double best = estimates.Min(e => Chi(e.Match));
        return estimates.Where(e => Chi(e.Match) <= best + PlausibleChi).Select(e => e.Family);
    }

    // The line's candidates: the estimate, and each given family's estimate, the whole sizes around it and the weights next to it.
    private IEnumerable<Candidate> Candidates(FontLine line, (string Family, FontMatch Match)[] estimates)
    {
        HashSet<Candidate> seen = [];
        if (line.Style.FontFamily is string family && line.Style.FontSize is double size && _families.Contains(family))
        {
            Candidate estimate = new(family, size, line.Style.FontWeight ?? 400, true, line.Style.LetterSpacing);
            seen.Add(estimate);
            yield return estimate;
        }

        foreach ((string f, FontMatch m) in estimates)
        {
            double[] sizes = [m.Size, .. Enumerable.Range((int)Math.Floor(m.Size * (1 - SizeSpan)), 3 + (int)Math.Ceiling(2 * SizeSpan * m.Size))
                .Select(s => (double)s).Where(s => Math.Abs(s - m.Size) <= SizeSpan * m.Size)];
            int[] weights = [.. _tables.Where(t => t.Family == f && Math.Abs(t.Weight - m.Weight) <= 100).Select(t => t.Weight).Order()];
            foreach (double s in sizes.Distinct())
            {
                foreach (int w in weights)
                {
                    foreach (double? spacing in Spacings(line, f, w, s))
                    {
                        Candidate c = new(f, Math.Round(s, 2), w, false, spacing);
                        if (seen.Add(c) && !seen.Contains(c with { Estimate = true, Spacing = line.Style.LetterSpacing }))
                        {
                            yield return c;
                        }
                    }
                }
            }
        }
    }

    // A letter-spaced line's spacings in `family` at `weight` and `size`: what spans its measured ink width beyond the face's
    // advances for its text (less the outer side bearings), shared by its gaps (CSS spaces every character, the spaces too), to a
    // twentieth of a pixel, and the whole and half pixel nearest it: a width measured to the pixel leaves the spacing a few
    // hundredths out, which over a line's gaps drifts its end by a pixel, while designers space by whole and half pixels. Only
    // null (normal spacing) when the line is not letter-spaced.
    private IEnumerable<double?> Spacings(FontLine line, string family, int weight, double size)
    {
        if (line.Style.LetterSpacing is not double estimate)
        {
            return [null];
        }

        if (_tables.FirstOrDefault(t => t.Family == family && t.Weight == weight) is not FontMetricTable t || line.Text.Length < 2)
        {
            return [estimate];
        }

        double ems = line.Text.Sum(c => t.Advances.TryGetValue(c, out double a) ? a : t.MeanLetterAdvance) - FontMatcher.InkBearingEm;
        double fitted = Math.Max(0, Math.Round(((line.Geometry.Bounds.Width - (ems * size)) / (line.Text.Length - 1)) * 20) / 20);
        return new double[] { fitted, Math.Round(fitted), Math.Round(fitted * 2) / 2 }.Distinct().Select(v => (double?)v);
    }

    private static bool Same(Candidate a, Candidate b) => (a.Family, a.Size, a.Weight) == (b.Family, b.Size, b.Weight);

    // Each choice's text origin, from the cell that drew its line in the chosen typography (the least error among its spacings
    // and phases).
    private static IReadOnlyList<FontChoice> WithOrigins(IReadOnlyList<FontChoice> chosen, (Cell Cell, double Error, double? Origin)[] measured) =>
        [.. chosen.Select(c => measured
            .Where(m => m.Cell.Line.VomId == c.VomId && m.Cell.Candidate.Family == c.Family && m.Cell.Candidate.Size == c.Size && m.Cell.Candidate.Weight == c.Weight
                && m.Cell.Candidate.Spacing == c.LetterSpacing)
            .OrderBy(m => m.Error).ThenBy(m => m.Cell.Candidate.Phase).Select(m => m.Origin).FirstOrDefault() is double origin
            ? c with { OriginX = origin } : c)];

    private static IReadOnlyList<FontChoice> Choose((Cell Cell, double Error)[] scored)
    {
        // A letter-spaced line's typography is drawn at its best spacing: of the spacings tried, the least error.
        scored = [.. scored.GroupBy(s => (s.Cell.Line.VomId, s.Cell.Candidate.Family, s.Cell.Candidate.Size, s.Cell.Candidate.Weight))
            .Select(g => g.OrderBy(s => s.Error).ThenBy(s => s.Cell.Candidate.Spacing).First() is var b && g.Any(s => s.Cell.Candidate.Estimate)
                ? (b.Cell with { Candidate = b.Cell.Candidate with { Estimate = true } }, b.Error) : b)];
        IGrouping<ElementId, (Cell Cell, double Error)>[] byLine = [.. scored.GroupBy(s => s.Cell.Line.VomId).OrderBy(g => g.Key)];
        string? pageFamily = byLine
            .SelectMany(g => g.GroupBy(s => s.Cell.Candidate.Family).Select(f => (Family: f.Key, Error: f.Min(s => s.Error))))
            .GroupBy(f => f.Family)
            .Where(f => f.Count() == byLine.Length)   // a family tried on every line
            .OrderBy(f => f.Sum(e => e.Error)).ThenBy(f => f.Key, StringComparer.Ordinal)
            .Select(f => f.Key).FirstOrDefault();

        // The estimate's weight stands unless another beats it clearly: a weight apart, two renders differ by a fraction of a
        // pixel's coverage, less than the source's sub-pixel placement does.
        // Nor does a size between whole pixels unless it beats them clearly.
        static double Ranked((Cell Cell, double Error) s) =>
            (s.Cell.Candidate.Weight == (s.Cell.Line.Style.FontWeight ?? 400) ? s.Error : s.Error / OtherWeightRatio)
            + (s.Cell.Candidate.Size == Math.Round(s.Cell.Candidate.Size) ? 0 : FractionalSizeError);
        static (Cell Cell, double Error)? Best(IEnumerable<(Cell Cell, double Error)> scored) => scored
            .OrderBy(Ranked).ThenBy(s => s.Cell.Candidate.Estimate ? 0 : 1).ThenBy(s => s.Cell.Candidate.Family, StringComparer.Ordinal)
            .ThenBy(s => s.Cell.Candidate.Size).ThenBy(s => s.Cell.Candidate.Weight).Cast<(Cell, double)?>().FirstOrDefault();

        // A style's lines (or a line on its own) take one typography: the candidate whose errors, summed over them, are least.
        List<FontChoice> choices = [];
        foreach (IGrouping<string, IGrouping<ElementId, (Cell Cell, double Error)>> style in byLine.GroupBy(l => l.First().Cell.Line.StyleKey ?? l.Key.ToString()))
        {
            (Cell Cell, double Error)[] summed = [.. style.SelectMany(l => l)
                .GroupBy(s => (s.Cell.Candidate.Family, s.Cell.Candidate.Size, s.Cell.Candidate.Weight))
                .Where(g => g.Count() == style.Count())   // rendered for every line of the style
                .Select(g => (g.First().Cell with { Candidate = g.First().Cell.Candidate with { Estimate = g.Any(s => s.Cell.Candidate.Estimate) } }, g.Sum(s => s.Error)))];
            (Cell Cell, double Error)? home = Best(summed.Where(s => s.Cell.Candidate.Family == pageFamily)), away = Best(summed.Where(s => s.Cell.Candidate.Family != pageFamily));
            Candidate shared = (home is not { } h ? away!.Value : away is { } o && o.Error < OtherFamilyRatio * h.Error ? o : h).Cell.Candidate;
            foreach (IGrouping<ElementId, (Cell Cell, double Error)> line in style)
            {
                // A line leaves its style only for its own best match at under StyleLeaveRatio of the style's error on it: its
                // key (cap height, stroke to half a pixel, colour) also joins a semibold line to a bold one beside it.
                Candidate chosen = shared;
                if (style.Count() > 1 && Best(line.Where(s => s.Cell.Candidate.Family == shared.Family)) is { } mine
                    && mine.Error < StyleLeaveRatio * line.First(s => Same(s.Cell.Candidate, shared)).Error)
                {
                    chosen = mine.Cell.Candidate;
                }

                double estimate = line.Where(s => s.Cell.Candidate.Estimate).Select(s => s.Error).DefaultIfEmpty(1).First();
                (Cell Cell, double Error) own = line.First(s => Same(s.Cell.Candidate, chosen));
                choices.Add(new FontChoice(line.Key, chosen.Family, chosen.Size, chosen.Weight, own.Error, estimate) { LetterSpacing = own.Cell.Candidate.Spacing });
            }
        }

        return [.. choices.OrderBy(c => c.VomId)];
    }

    private static string Page(IReadOnlyList<Cell> cells, PixelMatrix source, string work, string vendorRoot)
    {
        StringBuilder css = new();
        IEnumerable<TextStyle> styles = cells.Select(c => new TextStyle { FontFamily = c.Candidate.Family, FontWeight = c.Candidate.Weight });
        foreach (CssFontFace face in BundledFonts.Faces(styles))
        {
            string from = Path.Combine(vendorRoot, face.Path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(from))
            {
                continue;   // without the file the cell falls back to the generic family, and its error says so
            }

            string to = Path.Combine(work, face.Path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, to, overwrite: true);
            css.Append(CultureInfo.InvariantCulture, $"@font-face{{font-family:\"{face.Family}\";font-weight:{face.Weight};src:url(\"{face.Path}\") format(\"woff2\");}}\n");
        }

        css.Append("html,body{margin:0;padding:0;background:#fff;}\n.cell{position:absolute;overflow:hidden;box-sizing:border-box;padding:4px;}\n");
        css.Append(".cell>span{white-space:nowrap;display:inline-block;line-height:1.2;}\n");
        StringBuilder body = new();
        int i = 0;
        foreach (Cell cell in cells)
        {
            Color background = TextEffectDetector.Background(source, cell.Line.Region) ?? new Color(255, 255, 255);
            Color ink = cell.Line.Style.Color ?? new Color(0x21, 0x25, 0x29);
            string family = BundledFonts.FamilyValue(cell.Candidate.Family) ?? "sans-serif";
            string spacing = (cell.Candidate.Spacing ?? cell.Line.Style.LetterSpacing) is double ls ? $"letter-spacing:{Css.Px(ls)};" : string.Empty;
            spacing += cell.Candidate.Phase > 0 ? $"margin-left:{Css.Px(cell.Candidate.Phase)};" : string.Empty;
            css.Append(CultureInfo.InvariantCulture,
                $".c{i}{{left:{cell.Left}px;top:{cell.Top}px;width:{cell.Width}px;height:{cell.Height}px;background:{background.ToHex()};}}\n");
            css.Append(CultureInfo.InvariantCulture,
                $".c{i}>span{{font-family:{family};font-size:{Css.Px(cell.Candidate.Size)};font-weight:{cell.Candidate.Weight};color:{ink.ToHex()};{spacing}}}\n");
            body.Append(CultureInfo.InvariantCulture, $"<div class=\"cell c{i}\"><span>{WebUtility.HtmlEncode(cell.Line.Text)}</span></div>\n");
            i++;
        }

        return $"<!doctype html>\n<html><head><meta charset=\"utf-8\"><style>\n{css}</style></head><body>\n{body}</body></html>\n";
    }
}
