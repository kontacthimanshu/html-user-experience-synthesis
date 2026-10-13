using System.Diagnostics;
using Uxc.Core.Ids;
using Uxc.Text.Lines;

namespace Uxc.Text.Ocr;

/// <summary>The OCR stage's output: every text line's recognition, with what produced it.</summary>
/// <param name="Version">The recognizer's <see cref="ITextRecognizer.Version"/> (<c>versions.ocr</c>).</param>
/// <param name="TraineddataDigest">The training data digest (<c>versions.traineddata</c>), or <see langword="null"/>.</param>
/// <param name="Lines">One recognition per text line, in element id order.</param>
/// <param name="Duration">The stage's wall-clock time (stage <c>ocr</c>, measured separately for the R-019 budget).</param>
public sealed record OcrResult(string Version, string? TraineddataDigest, IReadOnlyList<RecognizedLine> Lines, TimeSpan Duration)
{
    private readonly Dictionary<ElementId, RecognizedLine> _byId = Lines.ToDictionary(l => l.ElementId);

    /// <summary>The recognition of text element <paramref name="id"/>.</summary>
    public RecognizedLine this[ElementId id] => _byId[id];
}

/// <summary>
/// The OCR stage (research R-009; tasks.md T067): recognises every detected text line in element id order, one at a
/// time, and accepts a line when its text is non-empty and its confidence reaches <c>ocr.lineAcceptance</c>.
/// </summary>
/// <remarks>
/// <b>Word spaces from geometry.</b> A recognizer can run two words together where the measured gap is plainly a word
/// space: Tesseract reads the tightly set bold caption "Sign in" as "Signin" at every scale. Where a recognised word's
/// consecutive characters lie on either side of a strong gap between the detector's words (at least
/// <see cref="StrongGapFactor"/> × x-height, wider than any letter gap), the word is split there. Weaker gaps are left
/// to the recognizer, which knows the language; recognised spaces are never removed.
/// </remarks>
public static class TextRecognition
{
    /// <summary>The stage name in the run manifest.</summary>
    public const string Stage = "ocr";

    /// <summary>The smallest gap, as a multiple of the x-height, that restores a word space the recognizer left out.</summary>
    public const double StrongGapFactor = 0.5;

    /// <summary>Recognises the lines of <paramref name="layout"/> with <paramref name="recognizer"/>.</summary>
    public static OcrResult Recognize(ITextRecognizer recognizer, TextLayout layout, double lineAcceptance)
    {
        ArgumentNullException.ThrowIfNull(recognizer);
        ArgumentNullException.ThrowIfNull(layout);
        if (!(lineAcceptance is > 0 and <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(lineAcceptance), lineAcceptance, "ocr.lineAcceptance must be in (0, 1].");
        }

        Stopwatch clock = Stopwatch.StartNew();
        List<RecognizedLine> lines = [];
        foreach (TextLineGeometry line in layout.Lines)
        {
            LineImage image = LineImage.Of(line);
            RecognizedText text = RestoreSpaces(recognizer.Recognize(image), line, image);
            lines.Add(new RecognizedLine(line.ElementId, text.Text, text.Confidence, text.Words,
                text.Text.Length > 0 && text.Confidence >= lineAcceptance));
        }

        return new OcrResult(recognizer.Version, recognizer.TraineddataDigest, lines, clock.Elapsed);
    }

    // Splits recognised words at the line's strong geometric word gaps (see remarks).
    private static RecognizedText RestoreSpaces(RecognizedText text, TextLineGeometry line, LineImage image)
    {
        double strong = StrongGapFactor * line.XHeight, tolerance = Math.Max(1, 0.15 * line.XHeight);
        List<(int Start, int End)> gaps = [];
        for (int i = 1; i < line.Words.Count; i++)
        {
            (int start, int end) = (line.Words[i - 1].Bounds.Right, line.Words[i].Bounds.X);
            if (end - start >= strong)
            {
                gaps.Add((start, end));
            }
        }

        if (gaps.Count == 0)
        {
            return text;
        }

        List<RecognizedWord> words = [];
        foreach (RecognizedWord word in text.Words)
        {
            int from = 0;
            for (int i = 1; i < word.Symbols.Count; i++)
            {
                double left = image.ToSourceX(word.Symbols[i - 1].Bounds.Right), right = image.ToSourceX(word.Symbols[i].Bounds.X);
                if (gaps.Any(g => left <= g.Start + tolerance && right >= g.End - tolerance))
                {
                    words.Add(Part(word, from, i));
                    from = i;
                }
            }

            words.Add(from == 0 ? word : Part(word, from, word.Symbols.Count));
        }

        return words.Count == text.Words.Count ? text : text with { Text = string.Join(' ', words.Select(w => w.Text)), Words = words };
    }

    private static RecognizedWord Part(RecognizedWord word, int from, int to)
    {
        RecognizedSymbol[] symbols = [.. word.Symbols.Skip(from).Take(to - from)];
        return word with { Text = string.Concat(symbols.Select(s => s.Text)), Symbols = symbols };
    }
}
