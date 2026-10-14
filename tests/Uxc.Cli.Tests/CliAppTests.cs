using System.Text.Json;
using System.Text.Json.Nodes;
using Uxc.Cli.CommandLine;
using Uxc.Cli.Output;
using Uxc.Core.Errors;
using Uxc.Core.Ledger;

namespace Uxc.Cli.Tests;

// The CLI application: reporting, --json, and exit-code mapping with severity ordering (tasks.md T053; contracts/cli.md §8).
public sealed class CliAppTests
{
    private sealed class Handler(Func<ParsedCommand, CommandResult> run) : ICommandHandler
    {
        public Task<CommandResult> ExecuteAsync(ParsedCommand command, CancellationToken cancellation) => Task.FromResult(run(command));
    }

    private sealed record Run(int Exit, string Out, string Err);

    private static async Task<Run> Execute(ICommandHandler handler, params string[] args)
    {
        Dictionary<string, ICommandHandler> handlers = CommandCatalog.All.ToDictionary(c => c.Name, _ => handler, StringComparer.Ordinal);
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(handlers).RunAsync(args, stdout, stderr);
        return new(exit, stdout.ToString(), stderr.ToString());
    }

    private static Task<Run> Default(params string[] args) => ExecuteWith(CliApp.DefaultHandlers, args);

    private static async Task<Run> ExecuteWith(IReadOnlyDictionary<string, ICommandHandler> handlers, string[] args)
    {
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(handlers).RunAsync(args, stdout, stderr);
        return new(exit, stdout.ToString(), stderr.ToString());
    }

    private static readonly string[] Generate = ["regenerate", "run"];

    private static Handler Throws(Exception e) => new(_ => throw e);

    // ---- Help and version --------------------------------------------------------------------------------------

    [Fact]
    public async Task Version_and_help_succeed_and_no_command_is_an_invalid_request()
    {
        Run version = await Default("--version");
        Run help = await Default("--help");
        Run commandHelp = await Default("golden", "render", "--help");
        Run none = await Default();

        Assert.Equal((0, "uxc 0.1.0"), (version.Exit, version.Out.Trim()));
        Assert.Equal(0, help.Exit);
        Assert.All(CommandCatalog.All, c => Assert.Contains(c.Name, help.Out, StringComparison.Ordinal));
        Assert.StartsWith("uxc golden render <fixture.html> --out <out>", commandHelp.Out, StringComparison.Ordinal);
        Assert.Contains("(default 1)", commandHelp.Out, StringComparison.Ordinal);
        Assert.Equal(4, none.Exit);
    }

    // ---- The shipped skeleton ----------------------------------------------------------------------------------

    [Fact]
    public void Every_command_has_a_handler_and_every_handler_a_command()
    {
        Assert.Equal(CommandCatalog.All.Select(c => c.Name).Order(StringComparer.Ordinal), CliApp.DefaultHandlers.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task An_unimplemented_command_exits_6_naming_its_task()
    {
        // Every catalogued command has its handler since T201; the placeholder still reports the task that implements it.
        Run r = await Execute(new NotYetImplemented("T999"), Generate);

        Assert.Equal(6, r.Exit);
        Assert.Contains("tasks.md T999", r.Err, StringComparison.Ordinal);
        Assert.Empty(r.Out);
        Assert.DoesNotContain(CliApp.DefaultHandlers.Values, h => h is NotYetImplemented);
    }

    [Fact]
    public async Task Golden_run_refuses_a_suite_that_does_not_exist()
    {
        Run r = await Default("golden", "run", Path.Combine(Path.GetTempPath(), "uxc-no-suite-" + Guid.NewGuid().ToString("N")));

        Assert.Equal(4, r.Exit);
        Assert.Contains("no suite directory", r.Err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Validate_refuses_a_directory_that_is_not_a_compile_output()
    {
        // T152: implemented; a directory without index.html and the run's artefacts is refused with exit 4.
        Run r = await Default("validate", Path.Combine(Path.GetTempPath(), "uxc-not-a-run-" + Guid.NewGuid().ToString("N")));

        Assert.Equal(4, r.Exit);
        Assert.Contains("uxc generate", r.Err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Generate_refuses_a_directory_that_is_not_a_compile_output()
    {
        // T198: implemented; generate reads the run's model and generation inputs, so anything else is refused with exit 4.
        Run r = await Default("regenerate", Path.Combine(Path.GetTempPath(), "uxc-not-a-run-" + Guid.NewGuid().ToString("N")));

        Assert.Equal(4, r.Exit);
        Assert.Contains("uxc generate", r.Err, StringComparison.Ordinal);
    }

    // ---- Reporting ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_human_report_goes_to_stdout_and_warnings_to_stderr()
    {
        Run r = await Execute(new Handler(_ => new CommandResult { Lines = ["line one", "line two"], Warnings = ["text not recognised"] }), Generate);

        Assert.Equal(0, r.Exit);
        Assert.Equal("line one\nline two\n", r.Out.Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.Contains("uxc: warning: text not recognised", r.Err, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ExitCode.Success, "accepted")]
    [InlineData(ExitCode.NotAccepted, "notAccepted")]
    public async Task Json_writes_exactly_one_object(ExitCode code, string status)
    {
        Run r = await Execute(new Handler(_ => new CommandResult { ExitCode = code, Lines = ["human only"], Data = new JsonObject { ["similarity"] = 0.9931 }, Warnings = ["w"] }),
            "regenerate", "run", "--json");

        Assert.Equal((int)code, r.Exit);
        using JsonDocument doc = JsonDocument.Parse(r.Out);   // throws on trailing content: exactly one value
        JsonElement o = doc.RootElement;
        Assert.Equal(JsonValueKind.Object, o.ValueKind);
        Assert.Equal(("regenerate", (int)code, status), (o.GetProperty("command").GetString(), o.GetProperty("exitCode").GetInt32(), o.GetProperty("status").GetString()));
        Assert.Equal(0.9931, o.GetProperty("data").GetProperty("similarity").GetDouble());
        Assert.Equal("w", o.GetProperty("warnings")[0].GetString());
        Assert.False(o.TryGetProperty("error", out _));
        Assert.DoesNotContain("human only", r.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Json_still_writes_one_object_on_failure_and_the_message_goes_to_stderr()
    {
        Run r = await Execute(Throws(new UxcRefusal(ExitCode.InputRefused, "a 0-byte file", "a PNG or PXR", "export again")), "regenerate", "run", "--json");

        Assert.Equal(2, r.Exit);
        using JsonDocument doc = JsonDocument.Parse(r.Out);
        JsonElement error = doc.RootElement.GetProperty("error");
        Assert.Equal(("error", "a 0-byte file", "a PNG or PXR", "export again"),
            (doc.RootElement.GetProperty("status").GetString(), error.GetProperty("found").GetString(), error.GetProperty("required").GetString(), error.GetProperty("instead").GetString()));
        Assert.StartsWith("uxc: error: Found: a 0-byte file.", r.Err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_parse_failure_with_json_names_the_command()
    {
        Run r = await Default("generate", "m.png", "--json");

        Assert.Equal(4, r.Exit);
        using JsonDocument doc = JsonDocument.Parse(r.Out);
        Assert.Equal("generate", doc.RootElement.GetProperty("command").GetString());
        Assert.Equal("UsageException", doc.RootElement.GetProperty("error").GetProperty("type").GetString());
    }

    // ---- Exit codes ----------------------------------------------------------------------------------------------

    public static TheoryData<int, Exception> Failures() => new()
    {
        { 2, new UxcRefusal(ExitCode.InputRefused, "f", "r", "i") },
        { 3, new LedgerViolationException("primitives", [new(Uxc.Core.Ids.IdStage.Px, 7)], "px:00007 unaccounted") },
        { 4, new UxcRefusal(ExitCode.InvalidRequest, "f", "r", "i") },
        { 5, new UxcRefusal(ExitCode.EnvironmentUnavailable, "f", "r", "i") },
        { 6, new InvalidOperationException("bug") },
        { 6, new OperationCanceledException() },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Exceptions_map_to_their_exit_codes(int expected, Exception failure)
    {
        Assert.Equal(expected, (await Execute(Throws(failure), Generate)).Exit);
    }

    [Fact]
    public async Task An_unexpected_exception_is_reported_as_a_defect()
    {
        Run r = await Execute(Throws(new NullReferenceException("x")), Generate);

        Assert.Equal(6, r.Exit);
        Assert.Contains("defect in uxc (NullReferenceException)", r.Err, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(5, ExitCode.InvalidRequest, ExitCode.EnvironmentUnavailable)]   // 5 > 4
    [InlineData(3, ExitCode.InputRefused, ExitCode.LedgerViolation)]            // 3 > 2
    [InlineData(6, ExitCode.LedgerViolation, ExitCode.InternalError)]           // 6 > 3
    [InlineData(2, ExitCode.InvalidRequest, ExitCode.InputRefused)]             // 2 > 4: not numeric
    [InlineData(5, ExitCode.InputRefused, ExitCode.EnvironmentUnavailable)]     // 5 > 2
    public async Task Several_failures_report_the_most_severe(int expected, ExitCode a, ExitCode b)
    {
        static Exception Of(ExitCode c) => c switch
        {
            ExitCode.InternalError => new InvalidOperationException("internal"),
            ExitCode.LedgerViolation => new LedgerViolationException("s", [new(Uxc.Core.Ids.IdStage.Px, 1)], "lost"),
            _ => new UxcRefusal(c, "f", "r", "i"),
        };

        Assert.Equal(expected, (await Execute(Throws(new AggregateException(Of(a), Of(b))), Generate)).Exit);
    }

    [Fact]
    public async Task A_handler_may_only_return_success_or_not_accepted()
    {
        Run r = await Execute(new Handler(_ => new CommandResult { ExitCode = ExitCode.EnvironmentUnavailable }), Generate);

        Assert.Equal(6, r.Exit);
        Assert.Contains("failures must be thrown", r.Err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_handler_receives_the_parsed_request()
    {
        ParsedCommand? seen = null;

        await Execute(new Handler(c => { seen = c; return new CommandResult(); }), "validate", "out/run", "--threshold", "0.995", "--breakpoints", "sm,md");

        Assert.Equal(("validate", "out/run", 0.995), (seen!.Name, seen.Argument("run-dir"), seen.Double("threshold")));
        Assert.Equal(["sm", "md"], seen.Values("breakpoints"));
    }
}
