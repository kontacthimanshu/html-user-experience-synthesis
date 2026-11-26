using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Options;

namespace Uxc.Web.Services;

/// <summary>What one uxc run produced.</summary>
/// <param name="ExitCode">The process exit code (contracts/cli.md §8), or -1 when it did not finish.</param>
/// <param name="Stdout">Standard output (with <c>--json</c>: one JSON envelope).</param>
/// <param name="Stderr">Standard error (warnings and errors).</param>
/// <param name="TimedOut">The run was killed for exceeding the time limit.</param>
/// <param name="Unavailable">uxc could not be started at all.</param>
public sealed record ConversionOutcome(int ExitCode, string Stdout, string Stderr, bool TimedOut = false, bool Unavailable = false);

/// <summary>Converts one mock-up into an HTML output directory.</summary>
public interface IMockupConverter
{
    /// <summary>Converts <paramref name="input"/> into <paramref name="outputDirectory"/>, demanding <paramref name="threshold"/>.</summary>
    Task<ConversionOutcome> ConvertAsync(string input, string outputDirectory, double threshold, CancellationToken cancellation);
}

/// <summary>
/// Runs the shipped <c>uxc generate</c> command line as a child process:
/// <c>uxc generate &lt;input&gt; --out &lt;dir&gt; --threshold &lt;t&gt; --json</c>. Arguments are passed as a list, never through
/// a shell, and a run that exceeds the time limit is killed with its whole process tree (uxc drives a browser).
/// </summary>
public sealed class UxcProcessConverter(IOptions<ConversionOptions> options, IWebHostEnvironment environment, ILogger<UxcProcessConverter> log) : IMockupConverter
{
    /// <inheritdoc />
    public async Task<ConversionOutcome> ConvertAsync(string input, string outputDirectory, double threshold, CancellationToken cancellation)
    {
        ConversionOptions o = options.Value;
        string? executable = ResolveExecutable(o.Executable, environment.ContentRootPath);
        if (executable is null)
        {
            log.LogError("No uxc executable: set Conversion:Executable, or build src/Uxc.Cli (Release) in the repository.");
            return new ConversionOutcome(-1, string.Empty, "uxc executable not found", Unavailable: true);
        }

        ProcessStartInfo start = new(executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(outputDirectory)!,
        };
        foreach (string a in o.PrefixArguments)
        {
            start.ArgumentList.Add(a);
        }

        foreach (string a in (string[])["generate", input, "--out", outputDirectory, "--threshold", threshold.ToString("0.####", CultureInfo.InvariantCulture), "--json"])
        {
            start.ArgumentList.Add(a);
        }

        using Process process = new() { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception e)
        {
            log.LogError(e, "Could not start uxc at {Executable}", executable);
            return new ConversionOutcome(-1, string.Empty, e.Message, Unavailable: true);
        }

        Task<string> stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        Task<string> stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(TimeSpan.FromMinutes(Math.Max(1, o.TimeoutMinutes)));
        bool timedOut = false;
        try
        {
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            timedOut = !cancellation.IsCancellationRequested;
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // it exited between the timeout and the kill
            }

            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
        }

        string output = await stdout.ConfigureAwait(false);
        string errors = await stderr.ConfigureAwait(false);
        if (timedOut)
        {
            log.LogWarning("uxc timed out after {Minutes} min on {Input}", o.TimeoutMinutes, input);
            return new ConversionOutcome(-1, output, errors, TimedOut: true);
        }

        log.LogInformation("uxc exited {Code} for {Input}", process.ExitCode, input);
        return new ConversionOutcome(process.ExitCode, output, errors);
    }

    /// <summary>
    /// The configured executable, or the repository's own build of src/Uxc.Cli (Release first, then Debug) found by
    /// walking up from <paramref name="contentRoot"/>; null when there is neither.
    /// </summary>
    public static string? ResolveExecutable(string configured, string contentRoot)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;   // may be a bare name on PATH (for example "dotnet")
        }

        string name = OperatingSystem.IsWindows() ? "uxc.exe" : "uxc";
        for (DirectoryInfo? dir = new(contentRoot); dir is not null; dir = dir.Parent)
        {
            foreach (string configuration in (string[])["Release", "Debug"])
            {
                string candidate = Path.Combine(dir.FullName, "src", "Uxc.Cli", "bin", configuration, "net10.0", name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }
}
