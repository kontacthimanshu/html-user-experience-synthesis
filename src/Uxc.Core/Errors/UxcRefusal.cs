namespace Uxc.Core.Errors;

/// <summary>Base of every uxc exception that maps to a specific process exit code.</summary>
public abstract class UxcException : Exception
{
    /// <summary>Creates the exception.</summary>
    protected UxcException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }

    /// <summary>The exit code the CLI reports for this failure (contracts/cli.md §8).</summary>
    public abstract ExitCode ExitCode { get; }
}

/// <summary>
/// A refused input, request or environment. Every refusal names what was found, what was required and
/// at least one way forward (contracts/cli.md, introduction), and maps to exit code 2, 4 or 5.
/// </summary>
public class UxcRefusal : UxcException
{
    /// <summary>Creates a refusal.</summary>
    /// <param name="exitCode"><see cref="ExitCode.InputRefused"/>, <see cref="ExitCode.InvalidRequest"/> or <see cref="ExitCode.EnvironmentUnavailable"/>.</param>
    /// <param name="found">What was found.</param>
    /// <param name="required">What was required.</param>
    /// <param name="instead">A way forward.</param>
    public UxcRefusal(ExitCode exitCode, string found, string required, string instead)
        : this(exitCode, found, required, instead, context: null, inner: null)
    {
    }

    /// <summary>Creates a refusal with a leading context (for example the file that was refused).</summary>
    protected UxcRefusal(ExitCode exitCode, string found, string required, string instead, string? context, Exception? inner)
        : base(Compose(exitCode, found, required, instead, context), inner)
    {
        ExitCode = exitCode;
        Found = found;
        Required = required;
        Instead = instead;
    }

    /// <inheritdoc />
    public override ExitCode ExitCode { get; }

    /// <summary>What was found.</summary>
    public string Found { get; }

    /// <summary>What was required.</summary>
    public string Required { get; }

    /// <summary>A way forward.</summary>
    public string Instead { get; }

    private static string Compose(ExitCode exitCode, string found, string required, string instead, string? context)
    {
        if (exitCode is not (ExitCode.InputRefused or ExitCode.InvalidRequest or ExitCode.EnvironmentUnavailable))
        {
            throw new ArgumentOutOfRangeException(nameof(exitCode), exitCode,
                "A refusal maps to InputRefused (2), InvalidRequest (4) or EnvironmentUnavailable (5).");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(found);
        ArgumentException.ThrowIfNullOrWhiteSpace(required);
        ArgumentException.ThrowIfNullOrWhiteSpace(instead);

        string prefix = string.IsNullOrWhiteSpace(context) ? string.Empty : context.TrimEnd() + " ";
        return $"{prefix}Found: {Sentence(found)} Required: {Sentence(required)} Instead: {Sentence(instead)}";
    }

    private static string Sentence(string text) => text.Trim().TrimEnd('.') + ".";
}
