using System.Globalization;
using System.Text.Json.Nodes;
using Uxc.Cli.CommandLine;
using Uxc.Cli.Output;
using Uxc.Cli.Pipeline;
using Uxc.Semantic.Overrides;

namespace Uxc.Cli.Commands;

/// <summary>
/// <c>uxc regenerate &lt;run-dir&gt; [--overrides] [--interactive]</c> (contracts/cli.md §3; tasks.md T198; FR-122, SC-009): regenerates
/// a compile's HTML and CSS from its serialized Semantic UI Model through <see cref="GeneratePipeline"/>, with reviewer overrides
/// applied, without reading any pixel. An invalid overrides file is refused (exit 4) before the run is read; a conflict before
/// anything is written. Overrides not applied are warnings; the run exits 0.
/// </summary>
public sealed class GenerateCommand : ICommandHandler
{
    private readonly Func<GeneratePipeline> _pipeline;

    /// <summary>Creates the command over <paramref name="pipeline"/> (the default pipeline when null).</summary>
    public GenerateCommand(Func<GeneratePipeline>? pipeline = null) => _pipeline = pipeline ?? (() => new GeneratePipeline());

    /// <inheritdoc />
    public Task<CommandResult> ExecuteAsync(ParsedCommand command, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellation.ThrowIfCancellationRequested();
        return Task.FromResult(Result(_pipeline().Run(Options(command))));
    }

    /// <summary>The pipeline options of <paramref name="command"/>.</summary>
    public static GenerateOptions Options(ParsedCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return new GenerateOptions
        {
            RunDirectory = command.Argument("run-dir")!,
            Overrides = command.Value("overrides") is string overrides ? OverridesLoader.Load(overrides) : null,   // exit 4 before the run is read
            Interactive = command.Flag("interactive"),
        };
    }

    /// <summary>The report of a finished generation.</summary>
    public static CommandResult Result(GenerateResult r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new CommandResult
        {
            Lines =
            [
                string.Create(CultureInfo.InvariantCulture, $"Regenerated index.html and styles/uxc.css from the Semantic UI Model; {r.Applied} override(s) applied."),
                $"Run: {r.RunDirectory}",
            ],
            Warnings = r.Notes,
            Data = new JsonObject
            {
                ["run"] = r.RunDirectory,
                ["overridesApplied"] = r.Applied,
                ["notes"] = new JsonArray([.. r.Notes.Select(n => (JsonNode)JsonValue.Create(n)!)]),
            },
        };
    }
}
