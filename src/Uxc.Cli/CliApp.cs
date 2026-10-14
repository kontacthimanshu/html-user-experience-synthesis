using System.Reflection;
using Uxc.Cli.CommandLine;
using Uxc.Cli.Output;
using Uxc.Core.Errors;

namespace Uxc.Cli;

/// <summary>Runs one parsed command.</summary>
public interface ICommandHandler
{
    /// <summary>Executes <paramref name="command"/>; failures are thrown and mapped to exit codes by <see cref="CliApp"/>.</summary>
    Task<CommandResult> ExecuteAsync(ParsedCommand command, CancellationToken cancellation);
}

/// <summary>A command that the contract defines but a later task implements (exit 6, naming the task).</summary>
public sealed class CommandNotImplementedException(string command, string task)
    : UxcException($"'uxc {command}' is not implemented yet (tasks.md {task}).")
{
    /// <inheritdoc />
    public override ExitCode ExitCode => ExitCode.InternalError;
}

/// <summary>The placeholder handler for a command implemented by <paramref name="task"/>.</summary>
public sealed class NotYetImplemented(string task) : ICommandHandler
{
    /// <summary>The implementing task.</summary>
    public string Task { get; } = task;

    /// <inheritdoc />
    public Task<CommandResult> ExecuteAsync(ParsedCommand command, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(command);
        throw new CommandNotImplementedException(command.Name, Task);
    }
}

/// <summary>
/// The <c>uxc</c> application (tasks.md T053): parses the command line against <see cref="CommandCatalog"/>, runs the
/// command's handler, reports through <see cref="Reporter"/>, and maps every outcome to an exit code. Exceptions map
/// through <see cref="ExitCodes.For"/>; when a command reports more than one condition, the most severe wins
/// (6 &gt; 3 &gt; 5 &gt; 2 &gt; 4 &gt; 1 &gt; 0, contracts/cli.md §8).
/// </summary>
public sealed class CliApp
{
    private readonly CommandParser _parser;
    private readonly IReadOnlyDictionary<string, ICommandHandler> _handlers;

    /// <summary>Creates the application with <paramref name="handlers"/> keyed by command name (for example <c>golden render</c>).</summary>
    public CliApp(IReadOnlyDictionary<string, ICommandHandler> handlers, IReadOnlyList<CommandSpec>? commands = null)
    {
        ArgumentNullException.ThrowIfNull(handlers);
        _parser = new CommandParser(commands ?? CommandCatalog.All);
        _handlers = handlers;
    }

    /// <summary>The handlers of the shipped build: every command is listed, each with the task that implements it.</summary>
    public static IReadOnlyDictionary<string, ICommandHandler> DefaultHandlers { get; } = new Dictionary<string, ICommandHandler>(StringComparer.Ordinal)
    {
        ["generate"] = new Commands.CompileCommand(),
        ["analyze"] = new Commands.AnalyzeCommand(),
        ["regenerate"] = new Commands.GenerateCommand(),
        ["validate"] = new Commands.ValidateCommand(),
        ["explain"] = new Commands.ExplainCommand(),
        ["rules list"] = Commands.RulesCommand.List(),
        ["rules validate"] = Commands.RulesCommand.Validate(),
        ["golden run"] = new Commands.GoldenRunCommand(),
        ["golden render"] = new Commands.GoldenRenderCommand(),
    };

    /// <summary>The uxc version (the assembly's informational version).</summary>
    public static string Version =>
        typeof(CliApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(CliApp).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>Runs <paramref name="args"/> and returns the process exit code.</summary>
    public async Task<int> RunAsync(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        Reporter reporter = new(stdout, stderr);
        bool json = args.Contains("--json", StringComparer.Ordinal);

        if (args.Count == 1 && args[0] is "--version")
        {
            reporter.Print([$"uxc {Version}"]);
            return (int)ExitCode.Success;
        }

        if (args.Count == 0 || args.Any(a => a is "--help" or "-h") || args[0] == "help")
        {
            reporter.Print(Help(args.Where(a => !a.StartsWith('-') && a != "help").ToArray()));
            return (int)(args.Count == 0 ? ExitCode.InvalidRequest : ExitCode.Success);
        }

        ParsedCommand? parsed = null;
        try
        {
            parsed = _parser.Parse(args);
            if (!_handlers.TryGetValue(parsed.Name, out ICommandHandler? handler))
            {
                throw new CommandNotImplementedException(parsed.Name, "(no handler registered)");
            }

            CommandResult result = await handler.ExecuteAsync(parsed, cancellation).ConfigureAwait(false);
            if (result.ExitCode is not (ExitCode.Success or ExitCode.NotAccepted))
            {
                throw new InvalidOperationException($"'{parsed.Name}' returned exit {(int)result.ExitCode}; failures must be thrown so they are reported on stderr.");
            }

            reporter.Report(parsed.Name, result, parsed.Json);
            return (int)result.ExitCode;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            ExitCode code = Classify(e);
            reporter.Fail(parsed?.Name ?? _parser.CommandName(args), e, code, parsed?.Json ?? json);
            return (int)code;
        }
    }

    /// <summary>
    /// The exit code for a failure: a uxc exception's own code; cancellation and anything unexpected are internal
    /// errors; an aggregate takes the most severe of its parts.
    /// </summary>
    public static ExitCode Classify(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception switch
        {
            AggregateException a => ExitCodes.MostSevere(a.Flatten().InnerExceptions.Select(Classify)),
            _ => ExitCodes.For(exception),
        };
    }

    /// <summary>Help: all commands, or one command's usage and options.</summary>
    public IEnumerable<string> Help(IReadOnlyList<string> words)
    {
        CommandSpec? spec = _parser.Commands.Where(c => c.Path.Count <= words.Count && c.Path.Select((w, i) => words[i] == w).All(m => m))
            .OrderByDescending(c => c.Path.Count).FirstOrDefault();
        if (spec is null)
        {
            yield return $"uxc {Version} — PXR UX-to-HTML compiler";
            yield return string.Empty;
            yield return "Commands:";
            int width = _parser.Commands.Max(c => c.Name.Length);
            foreach (CommandSpec c in _parser.Commands)
            {
                yield return $"  {c.Name.PadRight(width)}  {c.Summary}";
            }

            yield return string.Empty;
            yield return "Run 'uxc <command> --help' for a command's options. Exit codes: 0 accepted, 1 not accepted, 2 input refused,";
            yield return "3 ledger violation, 4 invalid request, 5 environment unavailable, 6 internal error.";
            yield break;
        }

        yield return spec.Usage();
        yield return string.Empty;
        yield return spec.Summary;
        yield return string.Empty;
        int w = spec.AllOptions.Max(o => o.Name.Length) + 2;
        foreach (OptionSpec o in spec.AllOptions)
        {
            string name = ("--" + o.Name).PadRight(w);
            string extra = (o.Required ? " (required)" : string.Empty) + (o.Default is string d ? $" (default {d})" : string.Empty) + (o.Negatable ? $"; --no-{o.Name} turns it off" : string.Empty);
            yield return $"  {name}  {o.Help}{extra}";
        }
    }
}
