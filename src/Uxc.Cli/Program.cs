using System.Text;

namespace Uxc.Cli;

/// <summary>The <c>uxc</c> entry point (contracts/cli.md).</summary>
public static class Program
{
    /// <summary>Runs the command line and returns its exit code; Ctrl+C cancels the running command.</summary>
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        using CancellationTokenSource cancel = new();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };

        return await new CliApp(CliApp.DefaultHandlers).RunAsync(args, Console.Out, Console.Error, cancel.Token).ConfigureAwait(false);
    }
}
