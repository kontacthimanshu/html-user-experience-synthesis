using System.Globalization;
using System.Text.Json.Nodes;
using Uxc.Cli.CommandLine;
using Uxc.Cli.Output;
using Uxc.Cli.Pipeline;
using Uxc.Core.Configuration;
using Uxc.Core.Errors;
using Uxc.Semantic.Overrides;

namespace Uxc.Cli.Commands;

/// <summary>
/// <c>uxc analyze &lt;input&gt; --out &lt;dir&gt; [--scale] [--config] [--rules] [--overrides] [--diagnostics] [--force] [--json]</c>
/// (contracts/cli.md §2; tasks.md T174): runs the compile's stages up to the Semantic UI Model and writes <c>artifacts/</c>
/// (and <c>diagnostics/</c> with <c>--diagnostics</c>) but no page — for grammar development. Exit 0 on success.
/// </summary>
/// <remarks><c>--overrides</c> is read and checked before any analysis and applied to the model, as for compile (T197).</remarks>
public sealed class AnalyzeCommand : ICommandHandler
{
    private readonly Func<CompilePipeline> _pipeline;

    /// <summary>Creates the command; <paramref name="pipeline"/> builds the pipeline (default: the located installation).</summary>
    public AnalyzeCommand(Func<CompilePipeline>? pipeline = null) => _pipeline = pipeline ?? (() => new CompilePipeline());

    /// <inheritdoc />
    public async Task<CommandResult> ExecuteAsync(ParsedCommand command, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(command);
        AnalyzeResult r = await _pipeline().AnalyzeAsync(Options(command), cancellation).ConfigureAwait(false);
        return Result(r);
    }

    /// <summary>The pipeline options of <paramref name="command"/>: no validation, the configuration's recognizer.</summary>
    /// <exception cref="UxcRefusal">Exit 4: the configuration file is invalid.</exception>
    public static CompileOptions Options(ParsedCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return new CompileOptions
        {
            Input = command.Argument("input")!,
            Out = command.Value("out")!,
            Scale = command.Double("scale")!.Value,
            Config = command.Value("config") is string path ? UxcConfigLoader.Load(path) : UxcConfig.Default,
            RuleDirectories = command.Values("rules"),
            Validate = false,
            Correct = false,
            Diagnostics = command.Flag("diagnostics"),
            Force = command.Flag("force"),
            Overrides = command.Value("overrides") is string overrides ? OverridesLoader.Load(overrides) : null,   // exit 4 before any analysis
        };
    }

    /// <summary>The report of a finished analysis.</summary>
    public static CommandResult Result(AnalyzeResult r)
    {
        ArgumentNullException.ThrowIfNull(r);
        List<string> lines =
        [
            "Analysis only: artifacts/ written up to the Semantic UI Model; no page was generated or validated.",
            string.Create(CultureInfo.InvariantCulture, $"Model: {r.Controls} control(s), {r.Containers} container(s), {r.UnknownRegions} unknown region(s)."),
            r.Ledger.Summary()[0],   // the ledger line; no page, so no raster-fallback share
            $"Output: {r.OutDirectory}",
        ];
        JsonObject data = new()
        {
            ["out"] = r.OutDirectory,
            ["controls"] = r.Controls,
            ["containers"] = r.Containers,
            ["unknownRegions"] = r.UnknownRegions,
            ["ledgerComplete"] = r.Ledger.Complete,
        };
        return new CommandResult { Lines = lines, Data = data, Warnings = r.Notes };
    }
}
