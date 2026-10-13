using Uxc.Core.Errors;
using Uxc.Core.Geometry;
using Uxc.Text.Lines;
using Uxc.Text.Ocr;
using static Uxc.Text.Tests.Ocr.OcrFixture;

namespace Uxc.Text.Tests.Ocr;

/// <summary>
/// <see cref="TesseractRecognizer"/> and the OCR stage (tasks.md T067) on the golden mock-ups: browser-rendered Arial
/// at known sizes and colours (synthetic) and a real export with sub-pixel rendering (curated).
/// </summary>
public sealed class TesseractRecognizerTests
{
    public static TheoryData<string, int, int, string> Texts => new()
    {
        { Login, 471, 265, "Sign in" },
        { Login, 471, 327, "Email" },
        { Login, 484, 359, "name@example.com" },
        { Login, 471, 409, "Password" },
        { Login, 616, 522, "Sign in" },
        { Desktop, 40, 23, "Acme Studio" },
        { Desktop, 74, 137, "Profile" },
        { Desktop, 971, 137, "Cover photo" },
        { Desktop, 73, 197, "First name" },
        { Desktop, 461, 197, "Last name" },
        { Desktop, 475, 229, "Lovelace" },
        { Desktop, 73, 285, "Email" },
        { Desktop, 86, 317, "ada@example.com" },
        { Desktop, 971, 485, "Shown at the top of your public profile." },
        { Desktop, 596, 608, "Cancel" },
        { Desktop, 704, 608, "Save changes" },
        { Desktop, 995, 608, "Replace photo" },
        { Projectmock, 10, 10, "Create Project" },
        { Projectmock, 11, 60, "Name" },
        { Projectmock, 11, 178, "Business purpose" },
        { Projectmock, 10, 365, "Currency" },
        { Projectmock, 11, 483, "Environments" },
        { Projectmock, 563, 483, "Default regions" },
        { Projectmock, 32, 537, "Development" },
        { Projectmock, 31, 571, "Test" },
        { Projectmock, 32, 605, "Staging" },
        { Projectmock, 32, 637, "Production" },
        { Projectmock, 10, 695, "Select one or more deployment environments." },
        { Projectmock, 11, 741, "Resource group" },
        { Projectmock, 29, 794, "rg-air-workload-centralindia" },
        { Projectmock, 874, 874, "Create and Select" },
    };

    [OcrTheory]
    [MemberData(nameof(Texts))]
    public void Golden_text_is_recognised_exactly_and_accepted(string mockup, int x, int y, string expected)
    {
        RecognizedLine line = Line(mockup, x, y);

        Assert.True(line.Text == expected, $"recognised \"{line.Text}\" ({line.Confidence}), expected exactly \"{expected}\"");
        Assert.True(line.Accepted, $"\"{line.Text}\" has confidence {line.Confidence}, below the 0.80 acceptance");
        Assert.Equal(expected.Split(' ').Length, line.Words.Count);
        Assert.All(line.Words, w => Assert.InRange(w.Confidence, 0, 1));
    }

    [OcrFact]
    public void A_space_the_engine_runs_together_is_restored_at_a_strong_measured_gap()
    {
        // Tesseract reads the 600-weight button caption as "Signin" at every scale; the detector measures a gap of over
        // half an x-height between its words, wider than any letter gap.
        TextLineGeometry geometry = Geometry(Login, 616, 522);
        RecognizedText raw = Recognizer.Recognize(LineImage.Of(geometry));

        Assert.Equal("Signin", raw.Text);
        Assert.Equal("Sign in", Line(Login, 616, 522).Text);
    }

    [OcrFact]
    public void A_period_split_off_by_sub_pixel_rendering_is_still_read()
    {
        // The caption's final period lies beside the line's bounds, as two single-pixel colour regions: the mask reaches
        // it while the line's own bounds stay as detected.
        TextLineGeometry caption = Geometry(Desktop, 971, 485);

        Assert.True(caption.Mask.Bounds.Right > caption.Bounds.Right, $"mask {caption.Mask.Bounds}, line {caption.Bounds}");
        Assert.EndsWith(".", Line(Desktop, 971, 485).Text, StringComparison.Ordinal);
    }

    [OcrFact]
    public void A_line_below_the_acceptance_confidence_is_kept_but_not_accepted()
    {
        // The curated mock-up's all-capitals value "USD": Tesseract is unsure of it, so it is preserved as a raster and
        // reported (FR-095), never emitted as doubtful text.
        RecognizedLine usd = Line(Projectmock, 29, 419);

        Assert.InRange(usd.Confidence, 0, 0.7999);
        Assert.False(usd.Accepted);
    }

    [OcrFact]
    public void Acceptance_follows_the_configured_threshold()
    {
        TextLayout layout = Layout(Login).Layout;
        OcrResult strict = TextRecognition.Recognize(Recognizer, layout, 1.0), lenient = TextRecognition.Recognize(Recognizer, layout, 0.01);

        Assert.All(strict.Lines, l => Assert.Equal(l.Confidence >= 1.0 && l.Text.Length > 0, l.Accepted));
        Assert.All(lenient.Lines.Where(l => l.Text.Length > 0), l => Assert.True(l.Accepted));
    }

    [OcrFact]
    public void The_result_names_the_engine_version_and_the_pinned_training_data()
    {
        OcrResult result = Recognize(Login);

        Assert.Equal($"tesseract {Recognizer.EngineVersion}", result.Version);
        Assert.Equal("sha256:" + Pin("files")[0].GetProperty("sha256").GetString(), result.TraineddataDigest);
        Assert.Equal("ocr", TextRecognition.Stage);
        Assert.True(result.Duration > TimeSpan.Zero);
    }

    [OcrFact]
    public void Lines_are_recognised_in_element_order_and_geometry_is_untouched()
    {
        (Uxc.Vom.Vom vom, TextLayout layout) = Layout(Projectmock);
        Box[] before = [.. layout.Lines.Select(l => l.Bounds)];

        OcrResult result = Recognize(Projectmock);

        Assert.Equal(layout.Lines.Select(l => l.ElementId), result.Lines.Select(l => l.ElementId));
        Assert.Equal(before, layout.Lines.Select(l => l.Bounds));
        Assert.All(layout.Lines, l => Assert.Equal(vom[l.ElementId].Bounds, l.Bounds));
    }

    [Fact]
    public void Missing_training_data_is_refused_with_exit_5_and_the_fetch_script()
    {
        string missing = Path.Combine(Path.GetTempPath(), "uxc-no-such-dir", "eng.traineddata");

        UxcRefusal refusal = Assert.Throws<UxcRefusal>(() => new TesseractRecognizer(missing));

        Assert.Equal(ExitCode.EnvironmentUnavailable, refusal.ExitCode);
        Assert.Contains("tools/fetch-tessdata.ps1", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("--ocr none", refusal.Message, StringComparison.Ordinal);
        Assert.Contains(missing, refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_path_that_is_not_traineddata_is_refused()
    {
        string other = typeof(TesseractRecognizerTests).Assembly.Location;

        UxcRefusal refusal = Assert.Throws<UxcRefusal>(() => new TesseractRecognizer(other));

        Assert.Equal(ExitCode.EnvironmentUnavailable, refusal.ExitCode);
    }

    [OcrFact]
    public void Multi_threaded_OpenMP_is_refused_with_exit_5_before_the_engine_loads()
    {
        SecondProcess.Result refused = SecondProcess.Run("ocr-start", new Dictionary<string, string?> { ["OMP_THREAD_LIMIT"] = "4" });
        SecondProcess.Result unset = SecondProcess.Run("ocr-start", new Dictionary<string, string?> { ["OMP_THREAD_LIMIT"] = null });

        Assert.True(refused.Exit == (int)ExitCode.EnvironmentUnavailable, $"exit {refused.Exit}: {refused.Stderr}{refused.Stdout}");
        Assert.Contains("OMP_THREAD_LIMIT=4", refused.Stderr, StringComparison.Ordinal);
        Assert.True(unset.Exit == 0, $"exit {unset.Exit}: {unset.Stderr}");
        Assert.StartsWith("tesseract ", unset.Stdout, StringComparison.Ordinal);
    }

    private static TextLineGeometry Geometry(string mockup, int x, int y) =>
        Layout(mockup).Layout.Lines.Single(l => Math.Abs(l.Bounds.X - x) <= 2 && Math.Abs(l.Bounds.Y - y) <= 2);

    private static RecognizedLine Line(string mockup, int x, int y) => Recognize(mockup)[Geometry(mockup, x, y).ElementId];
}
