using System.Text.Json;
using Uxc.Cli.Pipeline;

namespace Uxc.Golden.Tests.Harness;

/// <summary>
/// Runs a golden through the real <see cref="CompilePipeline"/> for <see cref="GoldenHarness"/> (tasks.md T079): the
/// curated golden's <c>source.pxr</c> or the synthetic golden's <c>mockup.png</c> is compiled into the harness's
/// output directory with the golden's <c>source.scaleFactor</c>, and the published output is read back exactly as
/// <c>uxc generate</c> wrote it (<see cref="CompiledRun"/>).
/// </summary>
public static class PipelineAdapter
{
    /// <summary>A harness over the real pipeline.</summary>
    /// <param name="options">Adjusts the compile options of each golden (for example <c>--ocr none</c>); defaults otherwise.</param>
    /// <param name="bless">Bless mode; <see langword="null"/> follows <see cref="GoldenHarness.BlessVariable"/>.</param>
    /// <param name="runRoot">Where runs are written; the harness default otherwise.</param>
    public static GoldenHarness Harness(Func<CompileOptions, CompileOptions>? options = null, bool? bless = null, string? runRoot = null) =>
        new((input, cancellation) => RunAsync(input, options, cancellation), bless, runRoot);

    /// <summary>Compiles <paramref name="input"/> and returns what the harness compares.</summary>
    public static async Task<PipelineOutput> RunAsync(GoldenInput input, Func<CompileOptions, CompileOptions>? options = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        CompileOptions compile = new()
        {
            Input = input.SourcePxrPath ?? input.MockupPath,
            Out = input.OutputDirectory,
            Scale = ScaleFactor(input.Directory),
            Internals = true,   // the harness reads the analysis artefacts
            Force = true,   // the harness creates the run directory before calling the pipeline
        };

        CompileResult result = await new CompilePipeline().RunAsync(options is null ? compile : options(compile), cancellation).ConfigureAwait(false);
        return CompiledRun.Load(result.OutDirectory).Output;
    }

    // expected.json's source.scaleFactor, 1 when absent (the expectation model does not carry the source block).
    private static double ScaleFactor(string goldenDirectory)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(goldenDirectory, GoldenExpectation.FileName)));
        return doc.RootElement.TryGetProperty("source", out JsonElement source) && source.TryGetProperty("scaleFactor", out JsonElement scale)
            ? scale.GetDouble()
            : 1;
    }
}
