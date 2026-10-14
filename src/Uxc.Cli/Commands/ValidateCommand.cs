using System.Globalization;
using System.Text.Json.Nodes;
using Uxc.Cli.CommandLine;
using Uxc.Cli.Output;
using Uxc.Cli.Pipeline;
using Uxc.Core.Configuration;
using Uxc.Core.Errors;
using Uxc.Validation;

namespace Uxc.Cli.Commands;

/// <summary>
/// <c>uxc validate &lt;run-dir&gt;</c> (contracts/cli.md §4; tasks.md T152): re-validates a compile output through
/// <see cref="ValidatePipeline"/> — environment drift is refused (exit 4) unless <c>--accept-drift</c> — and reports like
/// <c>uxc generate</c>: exit 0 when accepted, 1 when not.
/// </summary>
public sealed class ValidateCommand : ICommandHandler
{
    private readonly Func<ValidatePipeline> _pipeline;

    /// <summary>Creates the command over <paramref name="pipeline"/> (the default pipeline when null).</summary>
    public ValidateCommand(Func<ValidatePipeline>? pipeline = null) => _pipeline = pipeline ?? (() => new ValidatePipeline());

    /// <inheritdoc />
    public async Task<CommandResult> ExecuteAsync(ParsedCommand command, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(command);
        ValidateResult r = await _pipeline().RunAsync(Options(command), cancellation).ConfigureAwait(false);
        return Result(r);
    }

    /// <summary>The pipeline options of <paramref name="command"/>.</summary>
    public static ValidateOptions Options(ParsedCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        UxcConfig config = UxcConfig.Default;
        if (command.Has("threshold"))
        {
            config = config with { Validation = config.Validation with { Threshold = command.Double("threshold")!.Value } };
        }

        if (command.Has("max-iterations"))
        {
            config = config with { Correction = config.Correction with { MaxIterations = command.Int("max-iterations")!.Value } };
        }

        return new ValidateOptions
        {
            RunDirectory = command.Argument("run-dir")!,
            Config = config,
            Correct = !command.Flag("no-correct"),
            Breakpoints = command.Values("breakpoints"),
            AcceptDrift = command.Flag("accept-drift"),
        };
    }

    /// <summary>The report of a finished validation.</summary>
    public static CommandResult Result(ValidateResult r)
    {
        ArgumentNullException.ThrowIfNull(r);
        ValidationReport report = r.Report;
        string F(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        List<string> lines =
        [
            $"Status: {(r.Accepted ? "Accepted" : "Reported")}",
            report.VisualSimilarity is double s ? $"Visual similarity: {F(s)} (threshold {F(report.Threshold)}). {report.Disclaimer}" : "Visual similarity: not measured.",
        ];
        if (report.HardGateFailures.Count > 0)
        {
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"Hard gate: {report.HardGateFailures.Count} meaningful source region(s) missing from the render."));
        }

        lines.Add(string.Create(CultureInfo.InvariantCulture,
            $"Correction: {Math.Max(0, report.Iterations.Count - 1)} iteration(s), stopped: {r.CorrectionStop?.ToString() ?? "disabled"}; {report.UnresolvedDifferences.Count} unresolved difference(s){(r.Corrected ? "; styles/uxc.css rewritten" : string.Empty)}."));
        foreach (EnvironmentDrift d in r.Drift)
        {
            lines.Add($"Environment drift accepted: {d.Item} recorded {d.Recorded}, now {d.Current}.");
        }

        foreach (BreakpointCheck b in report.Breakpoints)
        {
            lines.Add(b.Regressions.Count == 0
                ? string.Create(CultureInfo.InvariantCulture, $"Breakpoint {b.Name} ({b.Width} px): no regressions.")
                : string.Create(CultureInfo.InvariantCulture, $"Breakpoint {b.Name} ({b.Width} px): {b.Regressions.Count} regression(s) — {string.Join("; ", b.Regressions)}."));
        }

        if (report.SemanticAccuracy is SemanticAccuracyReport accuracy)   // apart from the visual similarity (T153; SC-017)
        {
            lines.Add("Semantic accuracy (against expectations; not part of the visual similarity): " + string.Join(", ",
                accuracy.PerType.Where(t => t.Expected > 0).Select(t => string.Create(CultureInfo.InvariantCulture, $"{t.Type} P {t.Precision:0.00} R {t.Recall:0.00}"))) + ".");
        }

        lines.Add($"Run: {r.RunDirectory}");
        JsonObject data = new()
        {
            ["status"] = r.Accepted ? "Accepted" : "Reported",
            ["run"] = r.RunDirectory,
            ["passed"] = report.Passed,
            ["visualSimilarity"] = report.VisualSimilarity is double v ? JsonValue.Create(v) : null,
            ["threshold"] = report.Threshold,
            ["hardGateFailures"] = report.HardGateFailures.Count,
            ["unresolvedDifferences"] = report.UnresolvedDifferences.Count,
            ["iterations"] = report.Iterations.Count,
            ["correctionStop"] = r.CorrectionStop?.ToString(),
            ["corrected"] = r.Corrected,
            ["semanticAccuracy"] = report.SemanticAccuracy is SemanticAccuracyReport sa
                ? new JsonArray([.. sa.PerType.Select(t => (JsonNode)new JsonObject
                {
                    ["type"] = t.Type, ["truePositives"] = t.TruePositives, ["expected"] = t.Expected, ["actual"] = t.Actual, ["precision"] = t.Precision, ["recall"] = t.Recall,
                })])
                : null,
            ["environmentDrift"] = new JsonArray([.. r.Drift.Select(d => (JsonNode)new JsonObject { ["item"] = d.Item, ["recorded"] = d.Recorded, ["current"] = d.Current })]),
        };

        return new CommandResult { ExitCode = r.Accepted ? ExitCode.Success : ExitCode.NotAccepted, Lines = lines, Data = data };
    }
}
