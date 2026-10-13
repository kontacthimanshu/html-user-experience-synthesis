using TesseractOCR;
using TesseractOCR.Enums;
using TesseractOCR.Layout;
using Uxc.Core.Errors;
using Uxc.Core.Geometry;
using Uxc.Core.Run;
using Image = TesseractOCR.Pix.Image;

namespace Uxc.Text.Ocr;

/// <summary>
/// The default recognizer (research R-009; tasks.md T067): Tesseract through the <c>TesseractOCR</c> package, with the
/// pinned <c>tessdata_best</c> training data, one line at a time in single-line mode (PSM 7) and the LSTM engine.
/// </summary>
/// <remarks>
/// <para>
/// <b>Determinism.</b> One engine instance, used sequentially under a lock, with OpenMP limited to one thread before the
/// native libraries load (<see cref="OcrNatives"/>). The LSTM engine keeps no state between lines, and the adaptive
/// classifier is cleared before each line regardless. Confidences are rounded to 4 decimals. The engine version is
/// pinned across platforms as <c>engineVersion</c> in <c>tools/tessdata-version.json</c> and checked by
/// <c>OcrEngineVersionTests</c>.
/// </para>
/// <para>
/// <b>Confidence.</b> The line confidence is Tesseract's mean text confidence; each word carries its own. Both are
/// reported in [0, 1].
/// </para>
/// <para>
/// <b>Unavailable</b> training data or native libraries are refused with exit 5, naming <c>tools/fetch-tessdata.ps1</c>
/// or the packages to install, and <c>--ocr none</c> as the opt-out.
/// </para>
/// </remarks>
public sealed class TesseractRecognizer : ITextRecognizer
{
    /// <summary>The fetch script that downloads the pinned training data.</summary>
    public const string FetchScript = "tools/fetch-tessdata.ps1";

    private readonly Lock _gate = new();
    private readonly Engine _engine;

    /// <summary>Loads the engine with the training data at <paramref name="traineddataPath"/> (<c>ocr.traineddata</c>).</summary>
    /// <exception cref="UxcRefusal">Exit 5: the training data or the native libraries are unavailable, or OpenMP is multi-threaded.</exception>
    public TesseractRecognizer(string traineddataPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(traineddataPath);
        string path = Path.GetFullPath(traineddataPath);
        if (!File.Exists(path) || !path.EndsWith(".traineddata", StringComparison.Ordinal))
        {
            throw new UxcRefusal(ExitCode.EnvironmentUnavailable,
                $"no OCR training data at {path}",
                "the pinned tessdata_best 4.1.0 eng.traineddata (tools/tessdata-version.json), as a *.traineddata file",
                $"run {FetchScript} (pwsh {FetchScript}), set ocr.traineddata to the file's path, or pass --ocr none to compile without text recognition");
        }

        TraineddataDigest = Digest.OfFile(path);
        OcrNatives.Prepare();
        try
        {
            _engine = new Engine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path), EngineMode.LstmOnly, null, null, false, null);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException
            || e.GetType().Name is "LoadLibraryException" or "RuntimeBinderException")
        {
            throw new UxcRefusal(ExitCode.EnvironmentUnavailable,
                $"the native Tesseract libraries could not be loaded ({e.Message.Trim()})",
                OperatingSystem.IsWindows()
                    ? "tesseract55.dll and leptonica-1.85.0.dll from the TesseractOCR package, with the Visual C++ 2015–2022 runtime"
                    : "the Tesseract and Leptonica libraries pinned in tools/tessdata-version.json (linuxPackages)",
                "install them (see docs/dependencies.md), or pass --ocr none");
        }
        catch (Exception e) when (e.GetType().Name is "TesseractException")
        {
            throw new UxcRefusal(ExitCode.EnvironmentUnavailable,
                $"Tesseract could not load {path} ({e.Message.Trim()})",
                "the pinned tessdata_best 4.1.0 eng.traineddata (tools/tessdata-version.json)",
                $"run {FetchScript} to fetch and verify it, or pass --ocr none");
        }

        OcrNatives.AssertSingleThreaded();

        // A lossless image without a resolution: give it one, so Tesseract does not estimate it (and say so on stderr).
        _engine.SetVariable("user_defined_dpi", "300");
        _engine.SetVariable("debug_file", OperatingSystem.IsWindows() ? "NUL" : "/dev/null");
        EngineVersion = _engine.Version.Trim();
    }

    /// <summary>The native engine's version (<c>TessVersion()</c>), for example <c>5.5.0</c>.</summary>
    public string EngineVersion { get; }

    /// <inheritdoc />
    public string Version => $"tesseract {EngineVersion}";

    /// <inheritdoc />
    public string? TraineddataDigest { get; }

    /// <inheritdoc />
    public RecognizedText Recognize(LineImage line)
    {
        ArgumentNullException.ThrowIfNull(line);
        lock (_gate)
        {
            _engine.ClearAdaptiveClassifier();
            using Image image = ToPix(line);
            using Page page = _engine.Process(image, PageSegMode.SingleLine);
            List<RecognizedWord> words = [];
            foreach (Block block in page.Layout)
            {
                foreach (Paragraph paragraph in block.Paragraphs)
                {
                    foreach (TextLine textLine in paragraph.TextLines)
                    {
                        foreach (Word word in textLine.Words)
                        {
                            string text = word.Text?.Trim() ?? string.Empty;
                            if (text.Length > 0)
                            {
                                List<RecognizedSymbol> symbols = [];
                                foreach (Symbol symbol in word.Symbols)
                                {
                                    if (symbol.BoundingBox is Rect box && symbol.Text is { Length: > 0 } character)
                                    {
                                        symbols.Add(new RecognizedSymbol(character, new Box(box.X1, box.Y1, box.Width, box.Height)));
                                    }
                                }

                                words.Add(new RecognizedWord(text, Round(word.Confidence / 100), symbols));
                            }
                        }
                    }
                }
            }

            return words.Count == 0
                ? RecognizedText.None
                : new RecognizedText(string.Join(' ', words.Select(w => w.Text)), Round(page.MeanConfidence), words);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _engine.Dispose();

    // An 8-bit Leptonica image filled in memory. (Decoding an encoded image would go through a temporary file on Windows,
    // where Leptonica has no fmemopen, and print a notice for every line.) Leptonica packs pixels into 32-bit words with
    // the first pixel in the most significant byte, so each row is packed accordingly and copied word by word.
    private static Image ToPix(LineImage line)
    {
        Image image = Image.Create(line.Width, line.Height, 8);
        int wordsPerLine = (line.Width + 3) / 4;
        int[] row = new int[wordsPerLine];
        IntPtr data = image.GetData().PixData;
        ReadOnlySpan<byte> pixels = line.Pixels;
        for (int y = 0; y < line.Height; y++)
        {
            Array.Clear(row);
            for (int x = 0; x < line.Width; x++)
            {
                row[x >> 2] |= pixels[(y * line.Width) + x] << (8 * (3 - (x & 3)));
            }

            System.Runtime.InteropServices.Marshal.Copy(row, 0, data + (y * wordsPerLine * 4), wordsPerLine);
        }

        return image;
    }

    private static double Round(double confidence) => Math.Round(Math.Clamp(confidence, 0, 1), 4, MidpointRounding.AwayFromZero);
}
