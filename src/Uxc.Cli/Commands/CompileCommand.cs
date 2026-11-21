using System.Globalization;
using System.Text.Json.Nodes;
using Uxc.Cli.CommandLine;
using Uxc.Cli.Output;
using Uxc.Cli.Pipeline;
using Uxc.Core.Configuration;
using Uxc.Core.Errors;
using Uxc.Semantic.Overrides;
using Uxc.Validation;

namespace Uxc.Cli.Commands;

/// <summary>A documented option whose behaviour a later task implements (exit 6, naming the task).</summary>
public sealed class OptionNotImplementedException(string command, string option, string task)
    : UxcException($"'uxc {command} --{option}' is not implemented yet (tasks.md {task}); run without --{option}.")
{
    /// <inheritdoc />
    public override ExitCode ExitCode => ExitCode.InternalError;
}

/// <summary>
/// <c>uxc generate</c> (contracts/cli.md §1; tasks.md T078): runs <see cref="CompilePipeline"/> and reports the run as
/// <b>Accepted</b> (exit 0), <b>Reported</b> (validated but not accepted, with the unresolved differences in the report;
/// exit 1) or <b>Not accepted</b> (not validated, <c>--no-validate</c>; exit 1), with the similarity, threshold, ledger
/// counts and output path. Failures are thrown and mapped by <see cref="CliApp"/> (§8).
/// </summary>
/// <remarks>
/// <c>--threshold</c> and <c>--max-iterations</c> override the configuration only when given, so a <c>--config</c> value
/// is not silently replaced by a default; likewise <c>--ocr</c>, which otherwise follows <c>ocr.engine</c>.
/// <c>--overrides</c> is read and checked here, before any analysis (an invalid file exits 4), and applied after the model (T197).
/// </remarks>
public sealed class CompileCommand : ICommandHandler
{
    private readonly Func<CompilePipeline> _pipeline;

    /// <summary>Creates the command; <paramref name="pipeline"/> builds the pipeline (default: the located installation).</summary>
    public CompileCommand(Func<CompilePipeline>? pipeline = null) => _pipeline = pipeline ?? (() => new CompilePipeline());

    /// <inheritdoc />
    public async Task<CommandResult> ExecuteAsync(ParsedCommand command, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(command);
        CompileResult r = await _pipeline().RunAsync(Options(command), cancellation).ConfigureAwait(false);
        return Result(r);
    }

    /// <summary>The pipeline options of <paramref name="command"/>.</summary>
    /// <exception cref="UxcRefusal">Exit 4: the configuration file is invalid.</exception>
    public static CompileOptions Options(ParsedCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        UxcConfig config = command.Value("config") is string path ? UxcConfigLoader.Load(path) : UxcConfig.Default;
        if (command.Has("threshold"))
        {
            config = config with { Validation = config.Validation with { Threshold = command.Double("threshold")!.Value } };
        }

        if (command.Has("max-iterations"))
        {
            config = config with { Correction = config.Correction with { MaxIterations = command.Int("max-iterations")!.Value } };
        }

        return new CompileOptions
        {
            Input = command.Argument("input")!,
            Out = command.Value("out")!,
            Scale = command.Double("scale")!.Value,
            Config = config,
            RuleDirectories = command.Values("rules"),
            Breakpoints = command.Values("breakpoints"),
            Ocr = command.Has("ocr") ? (command.Value("ocr") == "none" ? OcrMode.None : OcrMode.Tesseract) : null,
            Overrides = command.Value("overrides") is string overrides ? OverridesLoader.Load(overrides) : null,   // exit 4 before any analysis
            Validate = !command.Flag("no-validate"),
            Correct = !command.Flag("no-correct"),
            Interactive = command.Flag("interactive"),
            Diagnostics = command.Flag("diagnostics"),
            Minify = command.Flag("minify"),
            Internals = command.Flag("internals"),
            Force = command.Flag("force"),
            Deterministic = command.Flag("deterministic"),
        };
    }

    /// <summary>The report of a finished compile.</summary>
    public static CommandResult Result(CompileResult r)
    {
        ArgumentNullException.ThrowIfNull(r);
        ValidationReport report = r.Report;
        string status = r.Accepted ? "Accepted" : report.Validated ? "Reported" : "Not accepted";
        string F(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

        List<string> lines = [];
        if (!report.Validated)
        {
            lines.Add(ValidationReport.NotValidatedNotice);
        }

        lines.Add($"Status: {status}");
        lines.Add(report.VisualSimilarity is double s
            ? $"Visual similarity: {F(s)} (threshold {F(report.Threshold)}). {report.Disclaimer}"
            : $"Visual similarity: not measured (threshold {F(report.Threshold)}).");
        if (report.HardGateFailures.Count > 0)
        {
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"Hard gate: {report.HardGateFailures.Count} meaningful source region(s) missing from the render."));
        }

        if (report.Validated)
        {
            lines.Add(string.Create(CultureInfo.InvariantCulture,
                $"Correction: {report.Iterations.Count - 1} iteration(s), stopped: {r.CorrectionStop?.ToString() ?? "disabled"}; {report.UnresolvedDifferences.Count} unresolved difference(s)."));
        }

        foreach (BreakpointCheck b in report.Breakpoints)   // regression checks only: no fidelity score there (T151)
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

        lines.AddRange(r.Ledger.Summary());   // the ledger and the raster-fallback share (T143)
        lines.Add($"Output: {r.OutDirectory}");

        JsonObject data = new()
        {
            ["status"] = status,
            ["out"] = r.OutDirectory,
            ["validated"] = report.Validated,
            ["passed"] = report.Passed,
            ["visualSimilarity"] = report.VisualSimilarity is double v ? JsonValue.Create(v) : null,
            ["threshold"] = report.Threshold,
            ["hardGateFailures"] = report.HardGateFailures.Count,
            ["unresolvedDifferences"] = report.UnresolvedDifferences.Count,
            ["iterations"] = report.Iterations.Count,
            ["correctionStop"] = r.CorrectionStop?.ToString(),
            ["rasterFallbackAreaRatio"] = r.RasterFallbackRatio,
            ["ledger"] = new JsonObject
            {
                ["recognized"] = r.Ledger.Recognized,
                ["merged"] = r.Ledger.Merged,
                ["classified"] = r.Ledger.Classified,
                ["suppressedBackground"] = r.Ledger.SuppressedBackground,
                ["genericPreserved"] = r.Ledger.GenericPreserved,
                ["regions"] = r.Ledger.Regions,
                ["complete"] = r.Ledger.Complete,
            },
            ["breakpoints"] = new JsonArray([.. report.Breakpoints.Select(b => (JsonNode)new JsonObject
            {
                ["name"] = b.Name,
                ["width"] = b.Width,
                ["overflow"] = b.Overflow,
                ["regressions"] = new JsonArray([.. b.Regressions.Select(x => (JsonNode)JsonValue.Create(x))]),
            })]),
            ["semanticAccuracy"] = report.SemanticAccuracy is SemanticAccuracyReport sa
                ? new JsonArray([.. sa.PerType.Select(t => (JsonNode)new JsonObject
                {
                    ["type"] = t.Type, ["truePositives"] = t.TruePositives, ["expected"] = t.Expected, ["actual"] = t.Actual, ["precision"] = t.Precision, ["recall"] = t.Recall,
                })])
                : null,
            ["rasterFallbackWarnRatio"] = r.Ledger.RasterFallbackWarnRatio,
            ["rasterFallbackExceeded"] = r.Ledger.RasterFallbackExceeded,
        };

        return new CommandResult
        {
            ExitCode = r.Accepted ? ExitCode.Success : ExitCode.NotAccepted,
            Lines = lines,
            Data = data,
            Warnings = [.. r.Notes.Where(n => n != ValidationReport.NotValidatedNotice)],
        };
    }
}
