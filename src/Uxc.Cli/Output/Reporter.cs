using System.Text.Json.Nodes;
using Uxc.Core.Errors;
using Uxc.Core.Serialization;

namespace Uxc.Cli.Output;

/// <summary>What a command produced: its exit code, a human report, structured data and warnings.</summary>
public sealed record CommandResult
{
    /// <summary>The exit code (0 accepted, 1 completed but not accepted).</summary>
    public ExitCode ExitCode { get; init; } = ExitCode.Success;

    /// <summary>The human report, one entry per line.</summary>
    public IReadOnlyList<string> Lines { get; init; } = [];

    /// <summary>The structured result for <c>--json</c>.</summary>
    public JsonObject Data { get; init; } = [];

    /// <summary>
    /// A JSON value printed as-is with <c>--json</c> in place of the envelope, for a command whose contract names its own
    /// JSON output (<c>uxc explain</c> prints the element's explanations.json entry, contracts/cli.md §5).
    /// </summary>
    public string? RawJson { get; init; }

    /// <summary>Warnings, shown in both formats.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>
/// Writes a command's outcome (tasks.md T053; contracts/cli.md introduction): the human report to stdout, or with
/// <c>--json</c> exactly one canonical JSON object to stdout; errors always go to stderr, naming what was found, what
/// was required and a way forward.
/// </summary>
/// <remarks>
/// The JSON object is <c>{ command, exitCode, status, data, warnings, error? }</c>, where <c>status</c> is
/// <c>accepted</c>, <c>notAccepted</c> or <c>error</c>. It is written even on failure, so a script reading stdout
/// always gets one object.
/// </remarks>
public sealed class Reporter(TextWriter stdout, TextWriter stderr)
{
    /// <summary>Reports a completed command.</summary>
    public void Report(string command, CommandResult result, bool json)
    {
        ArgumentNullException.ThrowIfNull(result);
        foreach (string warning in result.Warnings)
        {
            stderr.WriteLine($"uxc: warning: {warning}");
        }

        if (json && result.RawJson is string raw)
        {
            stdout.WriteLine(raw);
            return;
        }

        if (json)
        {
            Write(Envelope(command, result.ExitCode, result.Data, result.Warnings, error: null));
            return;
        }

        foreach (string line in result.Lines)
        {
            stdout.WriteLine(line);
        }
    }

    /// <summary>Reports a failure: the message to stderr, and with <c>--json</c> the one object to stdout.</summary>
    public void Fail(string? command, Exception exception, ExitCode code, bool json)
    {
        ArgumentNullException.ThrowIfNull(exception);
        stderr.WriteLine($"uxc: error: {exception.Message}");
        if (code == ExitCode.InternalError && exception is not UxcException)
        {
            stderr.WriteLine($"uxc: this is a defect in uxc ({exception.GetType().Name}); please report it with the command line.");
        }

        if (json)
        {
            JsonObject error = new() { ["message"] = exception.Message, ["type"] = exception.GetType().Name };
            if (exception is UxcRefusal r)
            {
                error["found"] = r.Found;
                error["required"] = r.Required;
                error["instead"] = r.Instead;
            }

            Write(Envelope(command, code, [], [], error));
        }
    }

    /// <summary>Writes plain lines to stdout (help, version).</summary>
    public void Print(IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            stdout.WriteLine(line);
        }
    }

    private static JsonObject Envelope(string? command, ExitCode code, JsonObject data, IReadOnlyList<string> warnings, JsonObject? error)
    {
        JsonObject envelope = new()
        {
            ["command"] = command,
            ["exitCode"] = (int)code,
            ["status"] = code switch { ExitCode.Success => "accepted", ExitCode.NotAccepted => "notAccepted", _ => "error" },
            ["data"] = data.DeepClone(),
            ["warnings"] = new JsonArray([.. warnings.Select(w => (JsonNode)w)]),
        };
        if (error is not null)
        {
            envelope["error"] = error;
        }

        return envelope;
    }

    private void Write(JsonObject value) => stdout.Write(CanonicalJson.Serialize(value));
}
