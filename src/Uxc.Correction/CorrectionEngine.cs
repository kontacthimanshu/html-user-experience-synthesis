using Uxc.Core.Configuration;
using Uxc.Core.Ids;
using Uxc.Correction.Mappings;
using Uxc.Generation.Css;
using Uxc.Semantic.Model;
using Uxc.Validation;

namespace Uxc.Correction;

/// <summary>One generated, rendered and validated output.</summary>
/// <typeparam name="T">What the caller keeps per attempt, for example its output directory.</typeparam>
/// <param name="Evaluation">The output's comparison with the source.</param>
/// <param name="Output">The caller's handle on the output.</param>
public sealed record CorrectionAttempt<T>(ValidationEvaluation Evaluation, T Output);

/// <summary>
/// Regenerates the output with <paramref name="adjustments"/>, renders it and validates it: the caller's side of the
/// loop (the compile pipeline, T077). <paramref name="iteration"/> is 1 for the first correction.
/// </summary>
public delegate Task<CorrectionAttempt<T>> Regenerate<T>(
    IReadOnlyDictionary<ElementId, StyleAdjustment> adjustments, int iteration, CancellationToken cancellation);

/// <summary>Why the loop stopped.</summary>
public enum CorrectionStop
{
    /// <summary>Correction is disabled (<c>maxIterations = 0</c>).</summary>
    Disabled,

    /// <summary>The output is accepted.</summary>
    Accepted,

    /// <summary>No difference maps to a correction.</summary>
    NothingToCorrect,

    /// <summary>An iteration improved similarity by less than <c>minImprovement</c>.</summary>
    MinImprovement,

    /// <summary>An iteration lowered similarity or added a hard-gate failure; it was reverted.</summary>
    Regression,

    /// <summary><c>maxIterations</c> were run.</summary>
    MaxIterations,
}

/// <summary>The outcome of the correction loop.</summary>
/// <typeparam name="T">The caller's per-attempt handle.</typeparam>
/// <param name="Best">The kept attempt: the caller must commit its output (a reverted attempt is never the best).</param>
/// <param name="Adjustments">The adjustments that produced <paramref name="Best"/>.</param>
/// <param name="Iterations">Every validation pass, iteration 0 first, including a reverted one.</param>
/// <param name="Corrections">The corrections in effect in <paramref name="Best"/>, in the order applied.</param>
/// <param name="Stop">Why the loop stopped.</param>
public sealed record CorrectionResult<T>(
    CorrectionAttempt<T> Best,
    IReadOnlyDictionary<ElementId, StyleAdjustment> Adjustments,
    IReadOnlyList<ValidationIteration> Iterations,
    IReadOnlyList<AppliedCorrection> Corrections,
    CorrectionStop Stop);

/// <summary>
/// The correction loop (research R-012; FR-173–FR-180; tasks.md T076, T150): maps Position and Size differences to layout
/// corrections (<see cref="GeometryMapping"/>) and Boundary, Text, MissingRegion and UnexpectedRegion differences to style
/// corrections (<see cref="AppearanceMapping"/>), regenerates, re-renders and re-validates, and keeps the best output. Every
/// pass is recorded (iteration, similarity, the corrections it applied, each citing its <c>diff:</c> id), a reverted one too.
/// </summary>
/// <remarks>
/// <para>
/// Corrections change the generated geometry through <see cref="StyleAdjustment"/>s on the style model, never by
/// patching pixels or HTML; adjustments accumulate across iterations because each measurement already includes the
/// previous ones.
/// </para>
/// <para>
/// <b>Stopping.</b> Before each iteration: stop when the output is accepted or nothing maps to a correction. After it:
/// stop and revert when similarity dropped or a new hard-gate failure appeared; stop, keeping it, when it improved by less than <c>minImprovement</c>; stop
/// after <c>maxIterations</c>. Similarities are compared as reported (four decimals), so the loop is deterministic.
/// </para>
/// </remarks>
public sealed class CorrectionEngine
{
    private readonly CorrectionConfig _correction;
    private readonly double _threshold;

    /// <summary>Creates the engine from the run configuration.</summary>
    public CorrectionEngine(UxcConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _correction = config.Correction;
        _threshold = config.Validation.Threshold;
    }

    /// <summary>Runs the loop from <paramref name="initial"/>, the uncorrected output.</summary>
    public async Task<CorrectionResult<T>> RunAsync<T>(
        SemanticUiModel model, CorrectionAttempt<T> initial, Regenerate<T> regenerate, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(initial);
        ArgumentNullException.ThrowIfNull(regenerate);

        CorrectionAttempt<T> best = initial;
        double bestScore = Score(best);
        IReadOnlyDictionary<ElementId, StyleAdjustment> adjustments = new Dictionary<ElementId, StyleAdjustment>();
        List<ValidationIteration> iterations = [new(0, bestScore, [])];
        List<AppliedCorrection> kept = [];

        if (_correction.MaxIterations <= 0)
        {
            return new(best, adjustments, iterations, kept, CorrectionStop.Disabled);
        }

        for (int n = 1; ; n++)
        {
            if (ValidationEngine.IsAccepted(best.Evaluation.Measurement, _threshold))
            {
                return new(best, adjustments, iterations, kept, CorrectionStop.Accepted);
            }

            if (n > _correction.MaxIterations)
            {
                return new(best, adjustments, iterations, kept, CorrectionStop.MaxIterations);
            }

            IReadOnlyList<AppliedCorrection> geometry = GeometryMapping.Plan(model, best.Evaluation, out IReadOnlySet<(ElementId Id, bool Vertical)> placed);
            IReadOnlyList<AppliedCorrection> plan = [.. geometry, .. AppearanceMapping.Plan(model, best.Evaluation, placed)];
            if (plan.Count == 0)
            {
                return new(best, adjustments, iterations, kept, CorrectionStop.NothingToCorrect);
            }

            IReadOnlyDictionary<ElementId, StyleAdjustment> next = GeometryMapping.Apply(adjustments, plan);
            CorrectionAttempt<T> attempt = await regenerate(next, n, cancellation).ConfigureAwait(false);
            double score = Score(attempt);
            iterations.Add(new(n, score, [.. plan.Select(c => c.Log)]));

            // A regression lowers similarity, or loses a source region the kept output still renders (a new hard-gate
            // failure): acceptance rejects any hard-gate failure whatever the score, so a higher score never buys one.
            if (score < bestScore || HardGate(attempt) > HardGate(best))
            {
                return new(best, adjustments, iterations, kept, CorrectionStop.Regression);
            }

            double improvement = score - bestScore;
            (best, bestScore, adjustments) = (attempt, score, next);
            kept.AddRange(plan);
            if (improvement < _correction.MinImprovement && !ValidationEngine.IsAccepted(best.Evaluation.Measurement, _threshold))
            {
                return new(best, adjustments, iterations, kept, CorrectionStop.MinImprovement);
            }
        }
    }

    private static double Score<T>(CorrectionAttempt<T> attempt) => ValidationEngine.Score(attempt.Evaluation.Measurement.VisualSimilarity);

    private static int HardGate<T>(CorrectionAttempt<T> attempt) => attempt.Evaluation.Measurement.HardGateFailures.Count;
}
