using System.Text.RegularExpressions;
using Uxc.Cli;
using Uxc.Cli.Commands;
using Uxc.Cli.Pipeline;
using Uxc.Testing;
using Uxc.Vom;

namespace Uxc.Golden.Tests;

// Ledger fault injection (tasks.md T141; spec US8 scenario 4, Constitution Principle II, contracts/cli.md §8): a test-only
// pipeline hook (an IPipelineFaultInjector, T144) drops one VOM element as the vom stage builds it. Its source regions are then
// recognised but never accounted for, so `uxc generate` must refuse the run — exit 3, naming the unaccounted px: regions,
// writing nothing — rather than silently lose part of the mock-up.
public sealed partial class US8_LedgerFaultTests
{
    private static readonly string Mockup = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic", "mockup.png");

    [GeneratedRegex(@"px:\d+")]
    private static partial Regex PxId();

    private sealed record Outcome(int Exit, string Stderr, string Out);

    // The seam (T144): only the VOM hook is overridden; every other stage passes through.
    private sealed class VomFault(Func<Uxc.Vom.Vom, Uxc.Vom.Vom> fault) : IPipelineFaultInjector
    {
        public Uxc.Vom.Vom AfterVom(Uxc.Vom.Vom vom) => fault(vom);
    }

    // A compile through the CLI with `fault` applied to the VOM.
    private static async Task<Outcome> Compile(Func<Uxc.Vom.Vom, Uxc.Vom.Vom> fault)
    {
        string output = Path.Combine(Path.GetTempPath(), "uxc-us8-fault", Guid.NewGuid().ToString("N"));
        Dictionary<string, ICommandHandler> handlers = new(CliApp.DefaultHandlers, StringComparer.Ordinal)
        {
            ["generate"] = new CompileCommand(() => new CompilePipeline { Faults = new VomFault(fault) }),
        };
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(handlers).RunAsync(["generate", "--internals", Mockup, "--out", output, "--no-validate"], stdout, stderr);
        return new Outcome(exit, stderr.ToString(), output);
    }

    [Fact]
    public async Task Dropping_one_vom_element_exits_3_naming_its_unaccounted_regions()
    {
        VomElement? dropped = null;
        Outcome o = await Compile(vom =>
        {
            dropped = vom.Elements.Where(e => e.ParentId is not null && e.ChildIds.Count == 0 && e.SourceRegions.Count > 0).OrderBy(e => e.Id).First();
            return vom.Without(dropped.Id);
        });

        Assert.True(dropped is not null, "the hook never ran");
        Assert.True(o.Exit == 3, $"exit {o.Exit}, expected 3 (ledger violation): {o.Stderr}");

        // The message names the unaccounted regions: at least one, and only regions of the dropped element.
        string[] named = [.. PxId().Matches(o.Stderr).Select(m => m.Value).Distinct()];
        Assert.NotEmpty(named);
        HashSet<string> own = [.. dropped!.SourceRegions.Select(r => r.ToString())];
        Assert.All(named, id => Assert.Contains(id, own));

        // Nothing is written (contracts/cli.md §8).
        Assert.False(Directory.Exists(o.Out), "a refused run wrote its output directory");
    }

    [Fact]
    public void The_seam_is_internal_and_a_no_op_by_default()
    {
        // T144: production code cannot reach the seam, and a pipeline built normally injects nothing.
        Type seam = typeof(IPipelineFaultInjector);
        Assert.False(seam.IsPublic || seam.IsNestedPublic);
        Assert.False(typeof(CompilePipeline).GetProperty(nameof(CompilePipeline.Faults), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetMethod!.IsPublic);
        Assert.Same(PipelineHooks.None, new CompilePipeline().Faults);
    }

    [Fact]
    public async Task The_production_injector_returns_the_vom_unchanged()
    {
        Uxc.Vom.Vom? seen = null, returned = null;
        _ = await Compile(vom =>
        {
            seen = vom;
            returned = PipelineHooks.None.AfterVom(vom);
            return returned;
        });

        Assert.NotNull(seen);
        Assert.Same(seen, returned);
    }

    [Fact]
    public async Task The_hook_alone_changes_nothing()
    {
        // Control: the same seam returning the VOM unchanged compiles normally, so exit 3 above is the dropped element's doing.
        Outcome o = await Compile(vom => vom);

        Assert.True(o.Exit is 0 or 1, $"exit {o.Exit}: {o.Stderr}");
        Assert.True(File.Exists(Path.Combine(o.Out, "index.html")));
    }

    [Fact]
    public async Task Only_a_leaf_element_can_be_dropped_and_it_leaves_no_reference_behind()
    {
        // The seam refuses a parent (its children would be orphaned, a different defect than an unaccounted region).
        Uxc.Vom.Vom? vom = null;
        _ = await Compile(v =>
        {
            vom = v;
            return v;
        });

        VomElement parent = vom!.Elements.First(e => e.ParentId is not null && e.ChildIds.Count > 0);
        Assert.Throws<ArgumentException>(() => vom.Without(parent.Id));
        Assert.Throws<ArgumentException>(() => vom.Without(vom.Root.Id));

        VomElement leaf = vom.Elements.First(e => e.ParentId is not null && e.ChildIds.Count == 0);
        Uxc.Vom.Vom without = vom.Without(leaf.Id);
        Assert.DoesNotContain(without.Elements, e => e.Id == leaf.Id);
        Assert.DoesNotContain(without.Elements, e => e.ChildIds.Contains(leaf.Id) || e.SiblingIds.Contains(leaf.Id) || e.Overlaps.Contains(leaf.Id));
        Assert.Equal(vom.Elements.Count - 1, without.Elements.Count);
    }
}
