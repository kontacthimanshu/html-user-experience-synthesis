using System.Globalization;
using System.Text.Json.Nodes;
using Uxc.Cli.CommandLine;
using Uxc.Cli.Output;
using Uxc.Cli.Pipeline;
using Uxc.Core.Errors;
using Uxc.Validation;

namespace Uxc.Cli.Commands;

/// <summary>
/// <c>uxc golden run [&lt;suite-dir&gt;] [--filter &lt;glob&gt;] [--twice] [--json]</c> (contracts/cli.md §7; tasks.md T201): compiles
/// every golden of the suite (default <c>tests/golden</c>) through <see cref="GoldenRunner"/> and reports one line per golden:
/// visual similarity, semantic precision/recall (overall, and per type in the JSON), ledger completeness and timing; with
/// <c>--twice</c>, whether two runs wrote identical output. Exit: 0 when every golden is accepted (and deterministic), else 1;
/// a golden whose compile failed is reported with its own exit code and message, and the suite goes on (an invalid suite or a
/// filter matching nothing is refused, exit 4).
/// </summary>
public sealed class GoldenRunCommand : ICommandHandler
{
    /// <summary>The suite run when none is given, relative to the working directory.</summary>
    public const string DefaultSuite = "tests/golden";

    private readonly Func<GoldenRunner> _runner;

    /// <summary>Creates the command over <paramref name="runner"/> (the default runner when null).</summary>
    public GoldenRunCommand(Func<GoldenRunner>? runner = null) => _runner = runner ?? (() => new GoldenRunner());

    /// <inheritdoc />
    public async Task<CommandResult> ExecuteAsync(ParsedCommand command, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(command);
        GoldenRunOptions options = new()
        {
            Suite = command.Argument("suite-dir") ?? DefaultSuite,
            Filter = command.Value("filter"),
            Twice = command.Flag("twice"),
        };
        IReadOnlyList<GoldenOutcome> outcomes = await _runner().RunAsync(options, cancellation).ConfigureAwait(false);
        return Result(outcomes, options.Twice);
    }

    /// <summary>The report of a finished suite.</summary>
    public static CommandResult Result(IReadOnlyList<GoldenOutcome> outcomes, bool twice)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        static string F(double? v) => v is double d ? d.ToString("0.0000", CultureInfo.InvariantCulture) : "-";
        static string P(double? v) => v is double d ? d.ToString("0.00", CultureInfo.InvariantCulture) : "-";
        List<string> lines = [];
        List<string> warnings = [];
        foreach (GoldenOutcome o in outcomes)
        {
            string time = string.Create(CultureInfo.InvariantCulture, $"{o.DurationMs / 1000.0:0.0} s");
            if (o.Error is string error)
            {
                lines.Add($"{o.Name}: failed (exit {(int)o.Exit}) after {time}");
                warnings.Add($"{o.Name}: {error}");
                continue;
            }

            string status = o.Exit == ExitCode.Success ? "accepted" : "not accepted";
            string determinism = twice ? (o.Deterministic ? "; deterministic" : $"; NOT deterministic ({o.Differences!.Count} file(s) differ)") : string.Empty;
            lines.Add($"{o.Name}: similarity {F(o.VisualSimilarity)} ({status}); semantic P {P(o.Precision)} R {P(o.Recall)}; ledger {(o.LedgerComplete ? "complete" : "INCOMPLETE")}; {time}{determinism}");
            if (twice && !o.Deterministic)
            {
                warnings.Add($"{o.Name}: differing between runs: {string.Join(", ", o.Differences!)}");
            }
        }

        int accepted = outcomes.Count(o => o.Exit == ExitCode.Success);
        string nondeterministic = twice ? string.Create(CultureInfo.InvariantCulture, $"; non-deterministic {outcomes.Count(o => !o.Deterministic)}") : string.Empty;
        lines.Add(string.Create(CultureInfo.InvariantCulture,
            $"Goldens: {outcomes.Count}; accepted {accepted}; not accepted {outcomes.Count(o => o.Exit == ExitCode.NotAccepted)}; failed {outcomes.Count(o => o.Error is not null)}{nondeterministic}."));

        ExitCode exit = outcomes.All(o => o.Exit == ExitCode.Success && o.Deterministic) ? ExitCode.Success : ExitCode.NotAccepted;
        JsonObject data = new()
        {
            ["goldens"] = new JsonArray([.. outcomes.Select(o => (JsonNode)new JsonObject
            {
                ["name"] = o.Name,
                ["exit"] = (int)o.Exit,
                ["error"] = o.Error,
                ["visualSimilarity"] = o.VisualSimilarity,
                ["threshold"] = o.Threshold,
                ["precision"] = o.Precision,
                ["recall"] = o.Recall,
                ["semanticAccuracy"] = o.Accuracy is SemanticAccuracyReport a
                    ? new JsonArray([.. a.PerType.Select(t => (JsonNode)new JsonObject
                    {
                        ["type"] = t.Type, ["truePositives"] = t.TruePositives, ["expected"] = t.Expected, ["actual"] = t.Actual, ["precision"] = t.Precision, ["recall"] = t.Recall,
                    })])
                    : null,
                ["ledgerComplete"] = o.LedgerComplete,
                ["durationMs"] = o.DurationMs,
                ["deterministic"] = twice ? o.Deterministic : null,
                ["differences"] = o.Differences is { } d ? new JsonArray([.. d.Select(f => (JsonNode)JsonValue.Create(f)!)]) : null,
            })]),
            ["accepted"] = accepted,
            ["total"] = outcomes.Count,
        };
        return new CommandResult { ExitCode = exit, Lines = lines, Warnings = warnings, Data = data };
    }
}
