using System.Globalization;
using Uxc.Core.Configuration;
using Uxc.Text.Lines;

namespace Uxc.Text.Fonts;

/// <summary>
/// The typography inferred for a text line or paragraph (FR-093): the vendored face it is set in, or the nearest one.
/// </summary>
/// <param name="Family">The CSS family: always one uxc ships (vendor/fonts), so the page never relies on host fonts.</param>
/// <param name="Weight">The CSS weight of the matched face.</param>
/// <param name="Size">The font size in px, from the measured glyph heights and the matched face's proportions.</param>
/// <param name="Italic">Whether the text is italic (slant is not measured yet: always false).</param>
/// <param name="LineHeight">The baseline pitch in px, for a paragraph of two or more lines; else null (the face's normal).</param>
/// <param name="LetterSpacing">Extra space between letters in px, when clearly present; else null (normal).</param>
/// <param name="Score">How closely the face matches the evidence, in [0, 1]: 1 is exact.</param>
/// <param name="Substitution">Why the face is a substitute, when no vendored face matches the evidence (FR-096); else null.</param>
/// <param name="Table">The matched face's reference metrics (its WOFF2 and digest).</param>
public sealed record FontMatch(
    string Family, int Weight, double Size, bool Italic, double? LineHeight, double? LetterSpacing, double Score, string? Substitution,
    FontMetricTable Table);

/// <summary>
/// Matches measured text lines to the bundled fonts (tasks.md T158; research R-009; FR-093, FR-096). The reference metrics are
/// the committed tables of <c>tools/Uxc.Tools.FontMetrics</c> (T157), restricted to the configured fallback families.
/// </summary>
/// <remarks>
/// <para>
/// <b>Evidence.</b> Each line gives three measures, all read from its glyph mask rather than from whole-pixel run lengths:
/// </para>
/// <list type="bullet">
/// <item><b>Size</b>: x-height plus cap height over the face's x-height plus cap height (cap height alone when the line has no
/// lowercase evidence, x-height = cap height). Each face hypothesis has its own size, so the ratios below are per em of it.</item>
/// <item><b>Stroke</b>: the median horizontal ink thickness (summed coverage) of the ink runs crossing the middle half of the
/// x-height, where nearly every run crosses a vertical stem — the evidence of weight, compared with the table's stem.</item>
/// <item><b>Word gap</b>: the line's median gap between words, less twice any letter spacing, compared with the face's space
/// advance plus <see cref="WordGapBearingEm"/> of side bearings. A monospaced face's 0.6 em space tells it from proportional ones.</item>
/// </list>
/// <para>
/// <b>Width</b> (when the line's text was recognised, T161): the face's advances for that text, less <see cref="InkBearingEm"/>,
/// give the size the line's ink width implies; its ratio to the heights' size scores the face's proportions (a wide face
/// for a narrow one is far off over a whole line, where the heights cannot tell them apart), and within
/// <see cref="MaxWidthRefinement"/> it replaces the heights' size, being measured over many more pixels.
/// </para>
/// <para>
/// <b>Score.</b> Each measure's distance from the face is divided by its tolerance (a share of the em plus a pixel part, for
/// quantisation at that size); the squared distances are averaged over measures and lines (χ²), and the score is
/// exp(−χ²/2). The match is the face with the least χ² plus <see cref="PreferencePenalty"/> per place in the fallback order,
/// which settles faces the evidence cannot tell apart (Inter and Roboto differ by less than a measure's tolerance) in favour
/// of the configured preference. x-height to cap-height ratios are not scored: the vendored faces all lie within 0.75 ± 0.01,
/// inside the quantisation of any UI-size line.
/// </para>
/// <para>
/// <b>Substitution.</b> Below <see cref="MinScore"/> no vendored face matches the letterforms: the nearest is used and the
/// reason recorded (FR-096). The family is then chosen by the family-level evidence (width, word gap) and the preference
/// alone, weighting the preference by <see cref="SubstitutionPreferencePenalty"/>, and the stroke chooses the weight within
/// it: a face bolder than any bundled one says nothing about its family.
/// Courier New at 18 px, for one, has a 0.055 em stroke and a 0.8 em word gap; JetBrains Mono 400 is nearest, at score ≈ 0.25.
/// </para>
/// <para>
/// <b>Letter spacing</b> is the median gap between glyph clusters within words less <see cref="LetterGapEm"/> of the size (the
/// normal side bearings), reported only from <see cref="MinLetterGaps"/> gaps and when at least max(<see cref="MinLetterSpacingPx"/>, <see cref="MinLetterSpacingEm"/> × size): bold display text has wider natural gaps than the bearing allowance.
/// </para>
/// </remarks>
public sealed class FontMatcher
{
    /// <summary>The score below which the match is recorded as a substitution.</summary>
    public const double MinScore = 0.5;

    /// <summary>The χ² added per place a family stands after the first in the fallback order.</summary>
    public const double PreferencePenalty = 0.5;

    /// <summary>The χ² added to a family other than the page's (<see cref="PageFamily"/>): a line's own evidence must be decisive.</summary>
    public const double PageFamilyPenalty = 2.0;

    /// <summary>
    /// The χ² added per place in the fallback order when choosing a substitute's family: only decisive family-level evidence
    /// (a monospaced word gap) moves a substitution away from the preferred family into another style (a serif, a mono).
    /// </summary>
    public const double SubstitutionPreferencePenalty = 1.5;

    /// <summary>The side bearings around a word space, as a share of the em.</summary>
    public const double WordGapBearingEm = 0.02;

    /// <summary>The normal ink gap between letters, as a share of the em.</summary>
    public const double LetterGapEm = 0.04;

    /// <summary>The side bearings outside a line's ink (before its first and after its last glyph), as a share of the em.</summary>
    public const double InkBearingEm = 0.1;

    /// <summary>The fewest non-space characters whose width is evidence.</summary>
    public const int MinWidthCharacters = 3;

    /// <summary>The width tolerance: this share of the predicted width, plus 1 px over the line.</summary>
    public const double WidthToleranceShare = 0.03;

    /// <summary>How far the width's size may stray from the heights' size and still replace it.</summary>
    public const double MaxWidthRefinement = 0.08;

    /// <summary>The fewest gaps within words that letter spacing is estimated from.</summary>
    public const int MinLetterGaps = 3;

    /// <summary>The stroke tolerance: this share of the em plus <see cref="StrokeTolerancePx"/>.</summary>
    public const double StrokeToleranceEm = 0.006;

    /// <summary>The stroke tolerance's pixel part (a coverage edge's worth of quantisation).</summary>
    public const double StrokeTolerancePx = 0.15;

    /// <summary>The word-gap tolerance: this share of the em plus 1 px.</summary>
    public const double WordGapToleranceEm = 0.12;

    /// <summary>The least letter spacing reported, in px.</summary>
    public const double MinLetterSpacingPx = 1.5;

    /// <summary>The least letter spacing reported, as a share of the em.</summary>
    public const double MinLetterSpacingEm = 0.08;

    // Coverage (of 1) at or below which a mask pixel is background when tracing ink runs.
    private const double InkCoverage = 0.1;

    private readonly IReadOnlyList<FontMetricTable> _tables;

    private readonly Dictionary<string, int> _rank;

    /// <summary>A matcher over the embedded tables and the default fallback families.</summary>
    public FontMatcher()
        : this(FontMetricTable.Embedded(), new FontsConfig().Fallbacks)
    {
    }

    /// <summary>A matcher over the tables in <paramref name="metricsDirectory"/> and the default fallback families.</summary>
    public FontMatcher(string metricsDirectory)
        : this(FontMetricTable.Load(metricsDirectory), new FontsConfig().Fallbacks)
    {
    }

    /// <summary>A matcher over <paramref name="tables"/> of the <paramref name="fallbacks"/> families, in preference order.</summary>
    public FontMatcher(IReadOnlyList<FontMetricTable> tables, IReadOnlyList<string> fallbacks)
    {
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(fallbacks);
        _rank = fallbacks.Select((f, i) => (f, i)).DistinctBy(f => f.f, StringComparer.Ordinal).ToDictionary(f => f.f, f => f.i, StringComparer.Ordinal);
        _tables = [.. tables.Where(t => _rank.ContainsKey(t.Family))];
        if (_tables.Count == 0)
        {
            throw new ArgumentException($"no metric table for any fallback family ({string.Join(", ", fallbacks)})", nameof(tables));
        }
    }

    /// <summary>The faces this matcher chooses from.</summary>
    public IReadOnlyList<FontMetricTable> Faces => _tables;

    /// <summary>The typography of one line.</summary>
    public FontMatch Match(TextLineGeometry line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return Match([line]);
    }

    /// <summary>The typography of the lines of one paragraph (one face, one size): the match over all their evidence.</summary>
    public FontMatch Match(IReadOnlyList<TextLineGeometry> lines) => Match(lines, null);

    /// <summary>
    /// The typography of the lines of one paragraph, with each line's recognised text where OCR accepted it (null elsewhere):
    /// the text's width in each face is then evidence too, and refines the size (T161).
    /// </summary>
    public FontMatch Match(IReadOnlyList<TextLineGeometry> lines, IReadOnlyList<string?>? texts) => Match(lines, texts, null);

    /// <summary>
    /// The family most of a page's text is set in: per family, the sum over the lines of its best face's χ² (each line on its
    /// own, with its recognised text), plus <see cref="PreferencePenalty"/> per place in the fallback order once. A mock-up
    /// is usually set in one family, and one line's evidence is weak (a few pixels of height, a stroke a light caption on a
    /// coloured button blurs); the page's lines together tell faces apart that a line cannot. Null without measurable lines.
    /// </summary>
    public string? PageFamily(IReadOnlyList<TextLineGeometry> lines, IReadOnlyList<string?>? texts)
    {
        ArgumentNullException.ThrowIfNull(lines);
        Dictionary<string, double> totals = [];
        for (int i = 0; i < lines.Count; i++)
        {
            Evidence e = Measure(lines[i]) with { Text = texts is not null && i < texts.Count ? texts[i] : null };
            if (e.Cap <= 0 || e.Stroke <= 0)
            {
                continue;
            }

            int[] gaps = [.. e.LetterGaps.Order()];
            foreach (IGrouping<string, Fitted> family in _tables.Select(t => Fit(t, [e], gaps)).GroupBy(f => f.Table.Family))
            {
                totals[family.Key] = totals.GetValueOrDefault(family.Key) + family.Min(f => f.Chi);
            }
        }

        return totals.Count == 0 ? null : totals.OrderBy(t => t.Value + (PreferencePenalty * _rank[t.Key])).ThenBy(t => _rank[t.Key]).First().Key;
    }

    /// <summary>
    /// The typography of the lines of one paragraph, with each line's recognised text, on a page set mostly in
    /// <paramref name="pageFamily"/>: another family costs <see cref="PageFamilyPenalty"/>, so a line leaves the page's family
    /// only on decisive evidence of its own (a monospaced word gap, a serif's proportions).
    /// </summary>
    public FontMatch Match(IReadOnlyList<TextLineGeometry> lines, IReadOnlyList<string?>? texts, string? pageFamily)
    {
        ArgumentNullException.ThrowIfNull(lines);
        Evidence[] evidence = [.. lines.Select((l, i) => Measure(l) with { Text = texts is not null && i < texts.Count ? texts[i] : null }).Where(e => e.Cap > 0 && e.Stroke > 0)];
        double? lineHeight = LineHeight(lines);
        if (evidence.Length == 0)
        {
            FontMetricTable fallback = _tables.OrderBy(t => _rank[t.Family]).ThenBy(t => Math.Abs(t.Weight - 400)).First();
            double size = lines.Count == 0 ? 0 : Math.Round(lines.Average(l => l.Bounds.Height), 1);
            return new FontMatch(fallback.Family, fallback.Weight, size, false, lineHeight, null, 0, "too little ink to measure the face", fallback);
        }

        int[] letterGaps = [.. evidence.SelectMany(e => e.LetterGaps).Order()];
        Fitted[] fits = [.. _tables.Select(t => Fit(t, evidence, letterGaps))];
        Fitted best = fits
            .OrderBy(f => f.Chi + (PreferencePenalty * _rank[f.Table.Family]) + (pageFamily is not null && f.Table.Family != pageFamily ? PageFamilyPenalty : 0))
            .ThenBy(f => f.Table.Weight)
            .First();

        double score = Math.Exp(-best.Chi / 2);
        if (score < MinScore)
        {
            // No face matches, so the stroke cannot tell families apart (a heavier face than any bundled one pulls towards
            // whichever is heaviest): the family comes from the family-level evidence (width, word gap) and the preference,
            // and the stroke chooses the weight within it.
            string family = fits.GroupBy(f => f.Table.Family)
                .OrderBy(g => g.Min(f => f.FamilyChi) + (SubstitutionPreferencePenalty * _rank[g.Key]) + (pageFamily is not null && g.Key != pageFamily ? PageFamilyPenalty : 0))
                .First().Key;
            best = fits.Where(f => f.Table.Family == family).OrderBy(f => f.Chi).ThenBy(f => f.Table.Weight).First();
            score = Math.Exp(-best.Chi / 2);
        }

        string? substitution = score >= MinScore ? null : string.Create(CultureInfo.InvariantCulture,
            $"no vendored face matches the measured letterforms (stroke {best.StrokeEm:0.000} em{(best.GapEm is double g ? $", word space {g:0.00} em" : string.Empty)}); nearest is {best.Table.Family} {best.Table.Weight} (stroke {best.Table.StrokeWeight:0.000} em, space {best.Table.SpaceAdvance:0.00} em), score {score:0.00}");
        return new FontMatch(best.Table.Family, best.Table.Weight, Math.Round(best.Size, 1), false, lineHeight,
            best.Spacing is double s ? Math.Round(s, 1) : null, score, substitution, best.Table);
    }

    // One face's fit: mean χ² over every measure of every line (and over the family-level ones: width, word gap), the size,
    // letter spacing, and the measured stroke and word gap in this face's em.
    private sealed record Fitted(FontMetricTable Table, double Chi, double FamilyChi, double Size, double? Spacing, double StrokeEm, double? GapEm);

    private static Fitted Fit(FontMetricTable t, Evidence[] evidence, int[] letterGaps)
    {
        double[] sizes = [.. evidence.Select(e => e.CapsOnly ? e.Cap / t.CapHeight : (e.X + e.Cap) / (t.XHeight + t.CapHeight))];

        // Width: a recognised line's ink spans its characters' advances less the outer side bearings. The size that width
        // implies, against the size the heights imply, says how well the face's proportions fit; within MaxWidthRefinement
        // it is also the more precise size (a width spans many pixels, a height a few).
        double? heightSpacing = Spacing(letterGaps, sizes.Average());
        double?[] widthRatios = new double?[evidence.Length];
        double[] widthTolerances = new double[evidence.Length];
        for (int i = 0; i < evidence.Length; i++)
        {
            if (evidence[i].Text is string text && text.Count(c => !char.IsWhiteSpace(c)) >= MinWidthCharacters)
            {
                double ems = text.Sum(c => t.Advances.TryGetValue(c, out double a) ? a : t.MeanLetterAdvance) - InkBearingEm;
                double fromWidth = (evidence[i].InkWidth - ((text.Length - 1) * (heightSpacing ?? 0))) / ems;
                widthRatios[i] = fromWidth / sizes[i];

                // The ratio's tolerance: the width's own, and the heights' quantisation (half a pixel on each of x and cap).
                double heights = evidence[i].CapsOnly ? evidence[i].Cap : evidence[i].X + evidence[i].Cap;
                widthTolerances[i] = Math.Sqrt(Square(WidthToleranceShare + (1 / evidence[i].InkWidth)) + Square(0.7 / Math.Max(1, heights)));
                if (Math.Abs(widthRatios[i]!.Value - 1) <= MaxWidthRefinement)
                {
                    sizes[i] = fromWidth;
                }
            }
        }

        double size = sizes.Average();
        double? spacing = Spacing(letterGaps, size);

        double chi = 0, strokeEm = 0, familyChi = 0;
        int measures = 0, familyMeasures = 0;
        List<double> gapsEm = [];
        for (int i = 0; i < evidence.Length; i++)
        {
            Evidence e = evidence[i];
            double s = sizes[i];
            double stroke = e.Stroke / s;
            strokeEm += stroke / evidence.Length;
            chi += Square((stroke - t.StrokeWeight) / (StrokeToleranceEm + (StrokeTolerancePx / s)));
            measures++;
            if (widthRatios[i] is double ratio)
            {
                double w = Square((ratio - 1) / widthTolerances[i]);
                (chi, familyChi) = (chi + w, familyChi + w);
                (measures, familyMeasures) = (measures + 1, familyMeasures + 1);
            }

            if (e.WordGap is double gap)
            {
                double em = Math.Max(0, gap - (2 * (spacing ?? 0))) / s;
                gapsEm.Add(em);
                double g = Square((em - (t.SpaceAdvance + WordGapBearingEm)) / (WordGapToleranceEm + (1 / s)));
                (chi, familyChi) = (chi + g, familyChi + g);
                (measures, familyMeasures) = (measures + 1, familyMeasures + 1);
            }
        }

        return new Fitted(t, chi / measures, familyMeasures == 0 ? 0 : familyChi / familyMeasures, size, spacing, strokeEm, gapsEm.Count == 0 ? null : gapsEm.Average());
    }

    private static double Square(double v) => v * v;

    // Letter spacing from the median gap within words, at `size`; null when not clearly present.
    private static double? Spacing(int[] letterGaps, double size)
    {
        if (letterGaps.Length < MinLetterGaps)
        {
            return null;
        }

        double extra = letterGaps[letterGaps.Length / 2] - (LetterGapEm * size);
        return extra >= Math.Max(MinLetterSpacingPx, MinLetterSpacingEm * size) ? extra : null;
    }

    // The baseline pitch of a paragraph: the median difference between successive baselines.
    private static double? LineHeight(IReadOnlyList<TextLineGeometry> lines)
    {
        int[] baselines = [.. lines.Select(l => l.Baseline).Order()];
        if (baselines.Length < 2)
        {
            return null;
        }

        int[] pitches = [.. baselines.Zip(baselines.Skip(1), (a, b) => b - a).Order()];
        return pitches[pitches.Length / 2];
    }

    private sealed record Evidence(bool CapsOnly, double X, double Cap, double Stroke, double? WordGap, IReadOnlyList<int> LetterGaps, double InkWidth)
    {
        public string? Text { get; init; }
    }

    // A line's measures: heights, the median stem thickness across the middle half of the x-height, gaps.
    private static Evidence Measure(TextLineGeometry line)
    {
        bool capsOnly = line.XHeight >= line.CapHeight - 0.5;
        double x = capsOnly ? line.CapHeight : line.XHeight;
        InkMask mask = line.Mask;
        int top = Math.Max((int)Math.Round(line.Baseline - (0.75 * x)), mask.Bounds.Y);
        int bottom = Math.Min((int)Math.Round(line.Baseline - (0.25 * x)), mask.Bounds.Bottom - 1);
        List<double> runs = [];
        for (int y = top; y <= bottom; y++)
        {
            double run = 0;
            for (int c = 0; c <= mask.Width; c++)
            {
                double coverage = c < mask.Width ? mask[c, y - mask.Bounds.Y] / 255.0 : 0;
                if (coverage > InkCoverage)
                {
                    run += coverage;
                }
                else if (run > 0)
                {
                    runs.Add(run);
                    run = 0;
                }
            }
        }

        runs.Sort();
        double stroke = runs.Count == 0 ? 0 : runs[runs.Count / 2];
        int[] letterGaps = [.. line.Words.SelectMany(w => w.Glyphs.Take(w.Glyphs.Count - 1).Select(g => g.Advance - g.Bounds.Width))];
        return new Evidence(capsOnly, line.XHeight, line.CapHeight, stroke, line.Words.Count > 1 ? line.WordSpacing : null, letterGaps, line.Bounds.Width);
    }
}
