using System.Diagnostics;

namespace Uxc.Text.Tests.Ocr;

/// <summary>Runs this test assembly's <see cref="Program"/> in a fresh process.</summary>
public static class SecondProcess
{
    public sealed record Result(int Exit, string Stdout, string Stderr);

    public static Result Run(string command, IReadOnlyDictionary<string, string?>? environment = null)
    {
        ProcessStartInfo start = new(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            UseShellExecute = false,
        };
        start.ArgumentList.Add("exec");
        start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add(command);
        foreach ((string name, string? value) in environment ?? new Dictionary<string, string?>())
        {
            start.Environment[name] = value;
        }

        using Process process = Process.Start(start)!;
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(), stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"'{command}' did not finish within 2 minutes.");
        }

        return new Result(process.ExitCode, stdout.Result, stderr.Result);
    }
}
