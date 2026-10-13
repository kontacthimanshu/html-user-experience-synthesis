using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Primitives;
using Uxc.Rendering;
using Uxc.Rendering.Cdp;
using Uxc.Semantic.Model;
using Uxc.Validation.Matching;
using Uxc.Vom;

namespace Uxc.Validation;

/// <summary>The comparison of one render with the source: the render's VOM, the matching and the measured error.</summary>
/// <param name="RenderVom">The VOM built from the render matrix, by the same detector as the source.</param>
/// <param name="Matching">The source-to-render matching.</param>
/// <param name="Measurement">The error components, score, hard gate and differences.</param>
public sealed record ValidationEvaluation(Uxc.Vom.Vom RenderVom, VomMatching Matching, ErrorMeasurement Measurement);

/// <summary>A validated render: the browser render and its evaluation.</summary>
/// <param name="Render">The browser render (screenshot, matrix, PXR, record).</param>
/// <param name="Evaluation">Its comparison with the source.</param>
public sealed record ValidationRun(PageRender Render, ValidationEvaluation Evaluation);

/// <summary>
/// The baseline validation engine (research R-011; tasks.md T075): renders the generated output at the source viewport
/// and device scale factor, turns the render into a VOM with the same <see cref="PrimitiveDetector"/> and
/// <see cref="VomBuilder"/> as the source, matches the two VOMs, measures the visual error and writes the report.
/// </summary>
/// <remarks>
/// Rendering is separate from comparison: <see cref="Evaluate"/> needs no browser, so the correction loop and unit
/// tests can compare matrices directly. The render's region ledger is local to validation; the source ledger is never
/// touched.
/// </remarks>
public sealed class ValidationEngine
{
    private readonly UxcConfig _config;
    private readonly ErrorModel _errors;

    /// <summary>Creates the engine from the run configuration.</summary>
    public ValidationEngine(UxcConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _config = config;
        _errors = new ErrorModel(config);
    }

    /// <summary>
    /// The viewport that reproduces the source: its size in CSS px (device px / scale factor, rounded) and the scale
    /// factor as device scale factor.
    /// </summary>
    public static (Viewport Viewport, double DeviceScaleFactor) SourceViewport(PixelMatrix source, double scaleFactor)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scaleFactor);
        return (new Viewport((int)Math.Round(source.Width / scaleFactor), (int)Math.Round(source.Height / scaleFactor)), scaleFactor);
    }

    /// <summary>Renders <paramref name="htmlPath"/> at the source viewport and compares it with the source.</summary>
    /// <exception cref="BrowserUnavailableException">The pinned browser is unavailable (exit 5).</exception>
    public async Task<ValidationRun> ValidateAsync(
        PageRenderer renderer, string htmlPath, PixelMatrix source, Uxc.Vom.Vom sourceVom, string? generatedUiId = null, SemanticUiModel? model = null,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentException.ThrowIfNullOrWhiteSpace(htmlPath);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(sourceVom);

        (Viewport viewport, double dsf) = SourceViewport(source, sourceVom.ScaleFactor);
        PageRender render = await renderer.RenderAsync(htmlPath, viewport, dsf, "source", generatedUiId, cancellation).ConfigureAwait(false);
        return new ValidationRun(render, Evaluate(source, sourceVom, render.Matrix, model));
    }

    /// <summary>
    /// Compares <paramref name="render"/> with the source, without a browser. With <paramref name="model"/>, each difference
    /// carries its correction target (T149).
    /// </summary>
    public ValidationEvaluation Evaluate(PixelMatrix source, Uxc.Vom.Vom sourceVom, PixelMatrix render, SemanticUiModel? model = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(sourceVom);
        ArgumentNullException.ThrowIfNull(render);

        double scale = sourceVom.ScaleFactor;
        PrimitiveDetection detection = new PrimitiveDetector(_config.Segmentation, scale).Detect(render, new RegionLedger());
        Uxc.Vom.Vom renderVom = new VomBuilder().Build(detection, scale);
        VomMatching matching = VomMatcher.Match(sourceVom, renderVom, Wholes(model, scale));
        SemanticTargets? targets = model is null ? null : SemanticTargets.For(model, sourceVom);
        return new ValidationEvaluation(renderVom, matching, _errors.Measure(source, render, sourceVom, matching, targets));
    }

    // The areas compared whole: each field's masked value, with a device pixel per scale unit of slack for its rims.
    private static IReadOnlyList<Box>? Wholes(SemanticUiModel? model, double scale)
    {
        int slack = Math.Max(1, (int)Math.Round(scale));
        Box[] masks = [.. (model?.Controls ?? []).Where(c => c.Mask is not null)
            .Select(c => c.Mask!.Extent).Select(e => new Box(e.X - slack, e.Y - slack, e.Width + (2 * slack), e.Height + (2 * slack)))];
        return masks.Length == 0 ? null : masks;
    }

    /// <summary>
    /// The report of <paramref name="measurement"/>. <paramref name="iterations"/> defaults to iteration 0 alone; the
    /// differences listed are the measurement's.
    /// </summary>
    /// <param name="measurement">The last measurement.</param>
    /// <param name="sourcePxr">The source PXR, relative to the output directory.</param>
    /// <param name="renderPxr">The render PXR, relative to the output directory.</param>
    /// <param name="iterations">The validation passes, iteration 0 first.</param>
    /// <param name="breakpoint"><c>source</c>, or the breakpoint name.</param>
    public ValidationReport Report(
        ErrorMeasurement measurement, string sourcePxr, string renderPxr, IReadOnlyList<ValidationIteration>? iterations = null, string breakpoint = "source")
    {
        ArgumentNullException.ThrowIfNull(measurement);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePxr);
        ArgumentException.ThrowIfNullOrWhiteSpace(renderPxr);
        ArgumentException.ThrowIfNullOrWhiteSpace(breakpoint);

        // The report shows the score at four decimals; the decision uses the same value so the report never contradicts itself.
        double similarity = Score(measurement.VisualSimilarity);
        double threshold = _config.Validation.Threshold;
        return new ValidationReport
        {
            Breakpoint = breakpoint,
            SourcePxr = sourcePxr,
            RenderPxr = renderPxr,
            Components = measurement.Components,
            Weights = measurement.Weights,
            Error = measurement.Error,
            VisualSimilarity = similarity,
            Threshold = threshold,
            HardGateFailures = measurement.HardGateFailures,
            Passed = IsAccepted(measurement, threshold),
            Validated = true,
            Iterations = iterations ?? [new ValidationIteration(0, similarity, [])],
            UnresolvedDifferences = measurement.Differences,
            EnvironmentDrift = [],
            TextEffectFallbacks = [],
            Disclaimer = ValidationReport.DisclaimerText,
        };
    }

    /// <summary>The report of a run compiled with <c>--no-validate</c>: never passed, with the NOT VALIDATED notice.</summary>
    public ValidationReport NotValidated(string sourcePxr, string breakpoint = "source")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePxr);
        return new ValidationReport
        {
            Notice = ValidationReport.NotValidatedNotice,
            Breakpoint = breakpoint,
            SourcePxr = sourcePxr,
            Threshold = _config.Validation.Threshold,
            HardGateFailures = [],
            Passed = false,
            Validated = false,
            Iterations = [],
            UnresolvedDifferences = [],
            EnvironmentDrift = [],
            TextEffectFallbacks = [],
            Disclaimer = ValidationReport.DisclaimerText,
        };
    }

    /// <summary>The similarity as the report shows it: rounded to four decimals.</summary>
    public static double Score(double similarity) => Math.Round(similarity, 4, MidpointRounding.ToEven);

    /// <summary>The acceptance rule: the reported similarity reaches <paramref name="threshold"/> and the hard gate is clear.</summary>
    public static bool IsAccepted(ErrorMeasurement measurement, double threshold)
    {
        ArgumentNullException.ThrowIfNull(measurement);
        return Score(measurement.VisualSimilarity) >= threshold && measurement.HardGateFailures.Count == 0;
    }
}
