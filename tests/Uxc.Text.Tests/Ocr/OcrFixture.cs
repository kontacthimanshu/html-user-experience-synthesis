using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Ledger;
using Uxc.Ingestion;
using Uxc.Primitives;
using Uxc.Testing;
using Uxc.Text.Lines;
using Uxc.Text.Ocr;
using Uxc.Vom;

namespace Uxc.Text.Tests.Ocr;

/// <summary>
/// A fact that needs the native Tesseract libraries. It is skipped only where CI says they are not installed
/// (<c>UXC_OCR_NATIVES=unavailable</c>, the Linux leg before its packages are pinned); anywhere else a missing engine or
/// missing training data fails, naming the fix.
/// </summary>
public sealed class OcrFactAttribute : FactAttribute
{
    public OcrFactAttribute()
    {
        if (OcrFixture.NativesUnavailable)
        {
            Skip = OcrFixture.SkipReason;
        }
    }
}

/// <summary>The theory counterpart of <see cref="OcrFactAttribute"/>.</summary>
public sealed class OcrTheoryAttribute : TheoryAttribute
{
    public OcrTheoryAttribute()
    {
        if (OcrFixture.NativesUnavailable)
        {
            Skip = OcrFixture.SkipReason;
        }
    }
}

/// <summary>Shared OCR inputs: the pinned training data, one recognizer, and the golden mock-ups' text layouts.</summary>
public static class OcrFixture
{
    public const string Login = "synthetic/login-basic/mockup.png";
    public const string Desktop = "synthetic/desktop-mixed/mockup.png";
    public const string Projectmock = "curated/projectmock/mockup.png";

    public static readonly string[] Mockups = [Login, Desktop, Projectmock];

    public const string SkipReason = "the native Tesseract libraries are not installed on this runner (UXC_OCR_NATIVES=unavailable)";

    private static readonly ConcurrentDictionary<string, (Uxc.Vom.Vom Vom, TextLayout Layout)> Layouts = new();

    private static readonly Lazy<TesseractRecognizer> Shared = new(() => new TesseractRecognizer(Traineddata));

    public static bool NativesUnavailable => Environment.GetEnvironmentVariable("UXC_OCR_NATIVES") == "unavailable";

    public static string Traineddata => Path.Combine(TestPaths.RepositoryRoot, "tools", "tessdata", "eng.traineddata");

    /// <summary>One recognizer for the test run, used sequentially as production does.</summary>
    public static TesseractRecognizer Recognizer => Shared.Value;

    private static readonly Lock Gate = new();

    /// <summary>The pin file's value at <paramref name="property"/>.</summary>
    public static JsonElement Pin(string property)
    {
        using JsonDocument pin = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "tools", "tessdata-version.json")));
        return pin.RootElement.GetProperty(property).Clone();
    }

    public static (Uxc.Vom.Vom Vom, TextLayout Layout) Layout(string mockup) => Layouts.GetOrAdd(mockup, m =>
    {
        PixelMatrix matrix = new ImageIngestor().Ingest(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", m)).Matrix;
        PrimitiveDetection detection = new PrimitiveDetector(new SegmentationConfig()).Detect(matrix, new RegionLedger());
        Uxc.Vom.Vom vom = new VomBuilder().Build(detection, 1);
        return (vom, new TextLineDetector().Detect(vom, detection, matrix));
    });

    /// <summary>Recognises <paramref name="mockup"/> with the shared recognizer (one caller at a time).</summary>
    public static OcrResult Recognize(string mockup, ITextRecognizer? recognizer = null)
    {
        lock (Gate)
        {
            return TextRecognition.Recognize(recognizer ?? Recognizer, Layout(mockup).Layout, 0.80);
        }
    }

    /// <summary>Every line's text, confidence and word confidences: what must be byte-identical between runs.</summary>
    public static string Dump(OcrResult result) => string.Join("\n", result.Lines.Select(l => string.Create(CultureInfo.InvariantCulture,
        $"{l.ElementId}\t{l.Text}\t{l.Confidence:R}\t{l.Accepted}\t{string.Join(" ", l.Words.Select(w => $"{w.Text}:{w.Confidence:R}"))}")));

    /// <summary>The dump of all three mock-ups, as the second process prints it.</summary>
    public static string DumpAll(ITextRecognizer recognizer)
    {
        StringBuilder text = new();
        foreach (string mockup in Mockups)
        {
            text.Append("== ").Append(mockup).Append('\n').Append(Dump(Recognize(mockup, recognizer))).Append('\n');
        }

        return text.ToString();
    }
}
