using Uxc.Core.Ids;
using Uxc.Core.Ledger;

namespace Uxc.Core.Tests.Ledger;

// LedgerReport (tasks.md T143; spec US8 scenario 4; data-model §11, §16): counts per current disposition, completeness, and the
// raster-fallback share with its warning above output.rasterFallbackWarnRatio; the run report prints its summary.
public sealed class LedgerReportTests
{
    private static ElementId Px(int n) => new(IdStage.Px, n);

    private static ElementId Vom(int n) => new(IdStage.Vom, n);

    private static ElementId Sem(int n) => new(IdStage.Sem, n);

    // Six regions: one merged, two classified, one suppressed, one preserved generically, one split then classified.
    private static RegionLedger Finished()
    {
        RegionLedger ledger = new();
        for (int i = 0; i < 5; i++)
        {
            ledger.Register(Px(i));
        }

        ledger.Merge(Px(0), Px(1), "anti-aliasing", "primitives");
        ledger.Recognize(Px(1), Vom(1), "primitives");
        ledger.Recognize(Px(2), Vom(2), "primitives");
        ledger.SuppressBackground(Px(3), "page background", "primitives");
        ledger.Recognize(Px(4), Vom(4), "primitives");
        ledger.Split(Px(5), Px(4), "latent separator", "latent");
        ledger.Classify(Px(1), Sem(1), "semantic");
        ledger.Classify(Px(5), Sem(5), "semantic");
        ledger.PreserveGeneric(Px(2), Sem(2), "semantic");
        ledger.PreserveGeneric(Px(4), Sem(4), "semantic");
        return ledger;
    }

    [Fact]
    public void Each_region_is_counted_once_by_its_latest_disposition()
    {
        LedgerReport r = LedgerReport.From(Finished(), 0.1);

        Assert.Equal((0, 0, 1, 2, 1, 2), (r.Recognized, r.Split, r.Merged, r.Classified, r.SuppressedBackground, r.GenericPreserved));
        Assert.Equal(6, r.Regions);
        Assert.True(r.Complete);
    }

    [Fact]
    public void Open_regions_make_the_report_incomplete_and_are_named_in_the_summary()
    {
        RegionLedger ledger = new();
        ledger.Register(Px(0));
        ledger.Register(Px(1));
        ledger.Recognize(Px(0), Vom(0), "primitives");

        LedgerReport r = LedgerReport.From(ledger, 0);

        Assert.False(r.Complete);
        Assert.Equal(1, r.Recognized);
        Assert.Equal(1, r.Regions);   // a region with no entry at all has no disposition to count
        Assert.StartsWith("Ledger: INCOMPLETE, 1 regions", r.Summary()[0], StringComparison.Ordinal);
        Assert.Contains("1 still only recognized", r.Summary()[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0.25, 0.25, false)]   // at the level: no warning
    [InlineData(0.2501, 0.25, true)]
    [InlineData(0.6, 0.5, true)]
    [InlineData(0, 0, false)]
    public void Raster_fallback_above_the_warning_ratio_warns(double ratio, double warnAt, bool warns)
    {
        LedgerReport r = LedgerReport.From(Finished(), ratio, warnAt);

        Assert.Equal(warns, r.RasterFallbackExceeded);
        Assert.Equal(warns, r.Warning is not null);
        if (warns)
        {
            Assert.Contains("output.rasterFallbackWarnRatio", r.Warning, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_summary_states_the_ledger_and_the_raster_fallback_share()
    {
        IReadOnlyList<string> lines = LedgerReport.From(Finished(), 0.032).Summary();

        Assert.Equal(
        [
            "Ledger: complete, 6 regions — 1 merged, 2 classified, 1 suppressed as background, 2 generically preserved.",
            "Raster fallback: 3.2 % of the page area (within the 25 % warning level).",
        ], lines);
        Assert.Equal(LedgerReport.DefaultWarnRatio, LedgerReport.From(Finished(), 0).RasterFallbackWarnRatio);
    }

    [Theory]
    [InlineData(-0.01, 0.25)]
    [InlineData(1.01, 0.25)]
    [InlineData(0.1, 1.5)]
    public void Ratios_outside_zero_to_one_are_refused(double ratio, double warnAt)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => LedgerReport.From(new RegionLedger(), ratio, warnAt));
    }
}
