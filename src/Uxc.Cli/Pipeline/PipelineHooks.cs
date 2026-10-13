namespace Uxc.Cli.Pipeline;

/// <summary>
/// A test-only fault-injection seam (tasks.md T144; spec US8 scenario 4; Constitution Principle II): it lets a test break a
/// stage's output on purpose and prove the pipeline refuses the run — for example, dropping a VOM element must end in a
/// ledger violation (exit 3) naming the unaccounted <c>px:</c> regions, never in silent loss (T141).
/// </summary>
/// <remarks>
/// Internal, and visible only to <c>Uxc.Golden.Tests</c> (<c>InternalsVisibleTo</c>): production code cannot reach it, and the
/// pipeline's default is <see cref="PipelineHooks.None"/>, which changes nothing. Every hook defaults to returning its input
/// unchanged, so an injector overrides only the stage it breaks.
/// </remarks>
internal interface IPipelineFaultInjector
{
    /// <summary>The VOM as the vom stage built it; the pipeline continues with what this returns.</summary>
    Uxc.Vom.Vom AfterVom(Uxc.Vom.Vom vom) => vom;
}

/// <summary>The pipeline's fault-injection hooks (tasks.md T144).</summary>
internal static class PipelineHooks
{
    /// <summary>The production injector: every hook returns its input unchanged.</summary>
    public static IPipelineFaultInjector None { get; } = new NoFaults();

    private sealed class NoFaults : IPipelineFaultInjector;
}
