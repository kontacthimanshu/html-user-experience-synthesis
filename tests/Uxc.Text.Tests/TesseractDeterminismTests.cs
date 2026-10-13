using Uxc.Text.Ocr;
using Uxc.Text.Tests.Ocr;

namespace Uxc.Text.Tests;

/// <summary>
/// Tesseract determinism (tasks.md T067; research R-009): the same line images give byte-identical text and confidences
/// when recognised twice by one engine, by a second engine in the same process, and by a fresh process.
/// </summary>
public sealed class TesseractDeterminismTests
{
    [OcrFact]
    public void Recognising_the_same_lines_twice_in_one_process_is_byte_identical()
    {
        string first = OcrFixture.DumpAll(OcrFixture.Recognizer), second = OcrFixture.DumpAll(OcrFixture.Recognizer);
        using TesseractRecognizer another = new(OcrFixture.Traineddata);

        AssertSame(first, second);
        AssertSame(first, OcrFixture.DumpAll(another));
    }

    [OcrFact]
    public void A_second_process_recognises_the_same_lines_byte_identically()
    {
        string here = OcrFixture.DumpAll(OcrFixture.Recognizer);

        SecondProcess.Result there = SecondProcess.Run("ocr-dump");

        Assert.True(there.Exit == 0, $"exit {there.Exit}: {there.Stderr}");
        AssertSame(here, there.Stdout);
    }

    // Equal text, or a failure naming the first line that differs.
    private static void AssertSame(string expected, string actual)
    {
        string[] a = expected.Split('\n'), b = actual.Split('\n');
        int common = Math.Min(a.Length, b.Length);
        int i = Enumerable.Range(0, common).FirstOrDefault(i => a[i] != b[i], common);
        Assert.True(expected == actual, i < common
            ? $"line {i + 1} differs:\n  first:  {a[i]}\n  second: {b[i]}"
            : $"{a.Length} lines first, {b.Length} second");
    }
}
