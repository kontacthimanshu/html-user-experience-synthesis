using System.Globalization;
using Uxc.Core.Ids;

namespace Uxc.Core.Ledger;

/// <summary>
/// What became of a run's source regions (tasks.md T143; spec US8 scenario 4; data-model §11, §16; research R-016): how many
/// regions have each current disposition, whether every one is accounted for, and how much of the page is preserved as raster
/// crops, with a warning above <c>output.rasterFallbackWarnRatio</c>. The CLI's run report prints its <see cref="Summary"/>;
/// <c>ledger.json</c> takes its counts from it.
/// </summary>
/// <param name="Recognized">Regions still only recognised as a VOM element (intermediate; zero in a finished run).</param>
/// <param name="Split">Regions still only cut out of another (intermediate; zero in a finished run).</param>
/// <param name="Merged">Regions absorbed into another region or element.</param>
/// <param name="Classified">Regions represented by a specialised semantic element.</param>
/// <param name="SuppressedBackground">Regions deliberately suppressed as background, each with its reason.</param>
/// <param name="GenericPreserved">Regions preserved as generic visual regions.</param>
/// <param name="Complete">True when every region has exactly one terminal disposition.</param>
/// <param name="RasterFallbackAreaRatio">The share of the page area preserved as raster crops, in [0, 1].</param>
/// <param name="RasterFallbackWarnRatio">The share above which the report warns (<c>output.rasterFallbackWarnRatio</c>).</param>
public sealed record LedgerReport(
    int Recognized,
    int Split,
    int Merged,
    int Classified,
    int SuppressedBackground,
    int GenericPreserved,
    bool Complete,
    double RasterFallbackAreaRatio,
    double RasterFallbackWarnRatio)
{
    /// <summary>The default <c>output.rasterFallbackWarnRatio</c>.</summary>
    public const double DefaultWarnRatio = 0.25;

    /// <summary>The number of source regions.</summary>
    public int Regions => Recognized + Split + Merged + Classified + SuppressedBackground + GenericPreserved;

    /// <summary>True when the raster-preserved share of the page exceeds the warning ratio.</summary>
    public bool RasterFallbackExceeded => RasterFallbackAreaRatio > RasterFallbackWarnRatio;

    /// <summary>The warning for the run report when <see cref="RasterFallbackExceeded"/>, else <see langword="null"/>.</summary>
    public string? Warning => RasterFallbackExceeded
        ? string.Create(CultureInfo.InvariantCulture,
            $"{RasterFallbackAreaRatio:P1} of the page is preserved as raster crops (warning above {RasterFallbackWarnRatio:P0}, output.rasterFallbackWarnRatio): the output is drifting toward a bitmap recreation.")
        : null;

    /// <summary>
    /// The report of <paramref name="ledger"/>: each region counted once, by its latest disposition, with the raster-fallback
    /// share of the run.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A ratio outside [0, 1].</exception>
    public static LedgerReport From(RegionLedger ledger, double rasterFallbackAreaRatio, double rasterFallbackWarnRatio = DefaultWarnRatio)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentOutOfRangeException.ThrowIfLessThan(rasterFallbackAreaRatio, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rasterFallbackAreaRatio, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(rasterFallbackWarnRatio, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rasterFallbackWarnRatio, 1);

        Dictionary<Disposition, int> counts = [];
        bool complete = true;
        foreach (ElementId region in ledger.Regions)
        {
            Disposition? current = ledger.CurrentDisposition(region);
            if (current is Disposition d)
            {
                counts[d] = counts.GetValueOrDefault(d) + 1;
            }

            complete &= current is not (null or Disposition.Recognized or Disposition.Split);
        }

        int Count(Disposition d) => counts.GetValueOrDefault(d);
        return new LedgerReport(Count(Disposition.Recognized), Count(Disposition.Split), Count(Disposition.Merged), Count(Disposition.Classified),
            Count(Disposition.SuppressedBackground), Count(Disposition.GenericPreserved), complete, rasterFallbackAreaRatio, rasterFallbackWarnRatio);
    }

    /// <summary>
    /// The run report's lines: the ledger (complete or not, each terminal disposition, any region still open) and the
    /// raster-fallback share against its warning ratio.
    /// </summary>
    public IReadOnlyList<string> Summary()
    {
        string open = Recognized + Split > 0 ? string.Create(CultureInfo.InvariantCulture, $"; {Recognized} still only recognized, {Split} still only split") : string.Empty;
        return
        [
            string.Create(CultureInfo.InvariantCulture,
                $"Ledger: {(Complete ? "complete" : "INCOMPLETE")}, {Regions} regions — {Merged} merged, {Classified} classified, {SuppressedBackground} suppressed as background, {GenericPreserved} generically preserved{open}."),
            string.Create(CultureInfo.InvariantCulture,
                $"Raster fallback: {RasterFallbackAreaRatio:P1} of the page area ({(RasterFallbackExceeded ? "above" : "within")} the {RasterFallbackWarnRatio:P0} warning level)."),
        ];
    }
}
