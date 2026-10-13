using Uxc.Core.Geometry;
using Uxc.Core.Ids;

namespace Uxc.Text.Ocr;

/// <summary>
/// A text recognizer (research R-009): turns one text line's image into text. Implementations are pluggable behind
/// <c>ocr.engine</c>: <see cref="TesseractRecognizer"/> (the default) and <see cref="NoOcrRecognizer"/> (the explicit
/// opt-out). Recognition only attaches content to detected lines; it never changes geometry (FR-094).
/// </summary>
/// <remarks>
/// A recognizer is used sequentially, one line at a time, by one thread: that is part of the determinism contract,
/// so implementations need not be thread-safe.
/// </remarks>
public interface ITextRecognizer : IDisposable
{
    /// <summary>The engine and its version, for the run manifest's <c>versions.ocr</c> (for example <c>tesseract 5.5.0</c>, or <c>none</c>).</summary>
    string Version { get; }

    /// <summary>The digest of the training data, for <c>versions.traineddata</c>; <see langword="null"/> without OCR.</summary>
    string? TraineddataDigest { get; }

    /// <summary>Recognises the text of one line image.</summary>
    RecognizedText Recognize(LineImage line);
}

/// <summary>A recognised character and its box in the line image.</summary>
public sealed record RecognizedSymbol(string Text, Box Bounds);

/// <summary>A recognised word, its confidence in [0, 1], and its characters (empty when the recognizer reports none).</summary>
public sealed record RecognizedWord(string Text, double Confidence, IReadOnlyList<RecognizedSymbol> Symbols);

/// <summary>A recogniser's reading of one line: its text (words joined by single spaces), confidence in [0, 1] and words.</summary>
public sealed record RecognizedText(string Text, double Confidence, IReadOnlyList<RecognizedWord> Words)
{
    /// <summary>Nothing recognised.</summary>
    public static RecognizedText None { get; } = new(string.Empty, 0, []);
}

/// <summary>
/// The recognition of one VOM text line. <see cref="Accepted"/> lines are emitted as real text; the others are preserved
/// visually and reported (FR-095).
/// </summary>
/// <param name="ElementId">The VOM text element.</param>
/// <param name="Text">The recognised text (empty when nothing was recognised).</param>
/// <param name="Confidence">The line confidence in [0, 1].</param>
/// <param name="Words">The recognised words.</param>
/// <param name="Accepted">True when the text is non-empty and <see cref="Confidence"/> ≥ <c>ocr.lineAcceptance</c>.</param>
public sealed record RecognizedLine(ElementId ElementId, string Text, double Confidence, IReadOnlyList<RecognizedWord> Words, bool Accepted);

/// <summary>
/// The <c>--ocr none</c> recognizer: recognises nothing, so every line is preserved as a raster and the run reports
/// "text not recognised" (research R-009).
/// </summary>
public sealed class NoOcrRecognizer : ITextRecognizer
{
    /// <inheritdoc />
    public string Version => "none";

    /// <inheritdoc />
    public string? TraineddataDigest => null;

    /// <inheritdoc />
    public RecognizedText Recognize(LineImage line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return RecognizedText.None;
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }
}
