using System.Collections.ObjectModel;
using Uxc.Core.Errors;
using Uxc.Core.Ids;

namespace Uxc.Core.Ledger;

/// <summary>What happened to a source region (data-model §16; research R-015).</summary>
public enum Disposition
{
    /// <summary>Intermediate: the region became a VOM element (target: <c>vom:</c>). It still needs a terminal disposition.</summary>
    Recognized,

    /// <summary>Terminal: absorbed into another region or element (target: <c>px:</c> or <c>vom:</c>), with a reason.</summary>
    Merged,

    /// <summary>Terminal: represented by a specialised semantic element (target: <c>sem:</c>).</summary>
    Classified,

    /// <summary>Terminal: deliberately suppressed as background, with an explicit reason (FR-042).</summary>
    SuppressedBackground,

    /// <summary>Terminal: preserved as a generic visual region (target: <c>sem:</c>; FR-110–FR-113).</summary>
    GenericPreserved,

    /// <summary>
    /// Intermediate: the region was cut out of another along a latent separator (target: that <c>px:</c> region), with the
    /// reason (tasks.md T106). It still needs a terminal disposition.
    /// </summary>
    Split,
}

/// <summary>One append-only ledger entry.</summary>
/// <param name="RegionId">The source region (<c>px:</c>).</param>
/// <param name="Disposition">What happened to it.</param>
/// <param name="TargetId">The element it went to, when the disposition has one.</param>
/// <param name="Reason">Why, for merges and background suppression.</param>
/// <param name="Stage">The pipeline stage that recorded it.</param>
public sealed record LedgerEntry(ElementId RegionId, Disposition Disposition, ElementId? TargetId, string? Reason, string Stage)
{
    /// <summary>True for the four terminal dispositions (everything except <see cref="Disposition.Recognized"/> and <see cref="Disposition.Split"/>).</summary>
    public bool IsTerminal => Disposition is not (Disposition.Recognized or Disposition.Split);
}

/// <summary>
/// The region ledger was violated: a region would have been silently lost, accounted for twice, or
/// referenced without being registered. This is an internal defect; the CLI exits with code 3
/// (contracts/cli.md §8) and writes no output.
/// </summary>
public sealed class LedgerViolationException : UxcException
{
    /// <summary>Creates the exception.</summary>
    public LedgerViolationException(string stage, IReadOnlyList<ElementId> unaccountedRegions, string message)
        : base(message)
    {
        Stage = stage;
        UnaccountedRegions = unaccountedRegions;
    }

    /// <inheritdoc />
    public override ExitCode ExitCode => ExitCode.LedgerViolation;

    /// <summary>The stage at which the violation was detected.</summary>
    public string Stage { get; }

    /// <summary>Regions without the required entries, in id order (empty for other violations).</summary>
    public IReadOnlyList<ElementId> UnaccountedRegions { get; }
}

/// <summary>
/// Append-only accounting of every source region, so that "no silent loss" (Constitution Principle II;
/// FR-014, SC-001) is a machine-checked invariant rather than a review item (research R-015).
/// </summary>
/// <remarks>
/// <para>
/// Segmentation registers every <c>px:</c> region. Each later stage appends entries and never removes
/// any. <see cref="Disposition.Recognized"/> is intermediate; the other four dispositions are terminal,
/// and a region may receive only one of them.
/// </para>
/// <para>
/// <see cref="AssertComplete"/> runs after every stage: each region has at least one entry.
/// <see cref="AssertFinal"/> runs at the end: each region has exactly one terminal disposition.
/// Not thread-safe: entry order is part of the deterministic artefact (FR-185).
/// </para>
/// </remarks>
public sealed class RegionLedger
{
    private const int SampleSize = 20;

    private readonly SortedDictionary<ElementId, RegionState> _regions = [];
    private readonly List<LedgerEntry> _entries = [];

    /// <summary>All registered regions, in id order.</summary>
    public IReadOnlyCollection<ElementId> Regions => _regions.Keys;

    /// <summary>All entries in the order they were appended.</summary>
    public IReadOnlyList<LedgerEntry> Entries => _entries.AsReadOnly();

    /// <summary>Registers a source region. Each <c>px:</c> id may be registered once.</summary>
    public void Register(ElementId regionId)
    {
        if (regionId.Stage != IdStage.Px)
        {
            throw new ArgumentException($"Only source regions (px:) are registered in the ledger; got {regionId}.", nameof(regionId));
        }

        if (!_regions.TryAdd(regionId, new RegionState()))
        {
            throw new ArgumentException($"{regionId} is already registered.", nameof(regionId));
        }
    }

    /// <summary>The region became a VOM element (intermediate).</summary>
    public void Recognize(ElementId regionId, ElementId vomId, string stage) =>
        Append(regionId, Disposition.Recognized, vomId, null, stage);

    /// <summary>
    /// Registers <paramref name="piece"/>, cut out of the registered region <paramref name="from"/> along a latent separator
    /// (tasks.md T106), and records the split with its reason. The piece still needs a terminal disposition.
    /// </summary>
    public void Split(ElementId piece, ElementId from, string reason, string stage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stage);
        ValidateShape(piece, Disposition.Split, from, reason);
        if (!_regions.ContainsKey(from))
        {
            throw new LedgerViolationException(stage, [],
                $"Region ledger violated at stage '{stage}': {piece} was cut from {from}, which was never registered.");
        }

        Register(piece);
        Append(piece, Disposition.Split, from, reason, stage);
    }

    /// <summary>The region was absorbed into <paramref name="into"/> (a registered <c>px:</c> region or a <c>vom:</c> element).</summary>
    public void Merge(ElementId regionId, ElementId into, string reason, string stage) =>
        Append(regionId, Disposition.Merged, into, reason, stage);

    /// <summary>The region is represented by a specialised semantic element.</summary>
    public void Classify(ElementId regionId, ElementId semanticId, string stage) =>
        Append(regionId, Disposition.Classified, semanticId, null, stage);

    /// <summary>The region was deliberately suppressed as background, for an explicit reason.</summary>
    public void SuppressBackground(ElementId regionId, string reason, string stage) =>
        Append(regionId, Disposition.SuppressedBackground, null, reason, stage);

    /// <summary>The region is preserved as a generic visual region.</summary>
    public void PreserveGeneric(ElementId regionId, ElementId semanticId, string stage) =>
        Append(regionId, Disposition.GenericPreserved, semanticId, null, stage);

    /// <summary>The latest disposition of a region, or <see langword="null"/> if it has no entry yet.</summary>
    public Disposition? CurrentDisposition(ElementId regionId) =>
        _regions.TryGetValue(regionId, out RegionState? state) ? state.Current : null;

    /// <summary>Throws <see cref="LedgerViolationException"/> if any registered region has no entry after <paramref name="stage"/>.</summary>
    public void AssertComplete(string stage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stage);
        List<ElementId> missing = [.. _regions.Where(r => r.Value.Current is null).Select(r => r.Key)];
        if (missing.Count > 0)
        {
            throw Violation(stage, missing, "have no ledger entry after this stage",
                "every px: region must be recognized, merged, classified, explicitly suppressed or generically preserved (Constitution Principle II)");
        }
    }

    /// <summary>
    /// Throws <see cref="LedgerViolationException"/> if a region still only recognised as a VOM element names an element that
    /// <paramref name="exists"/> says is gone after <paramref name="stage"/>: the stage dropped the element, and with it the
    /// only route by which those regions could be accounted for (tasks.md T141).
    /// </summary>
    public void AssertElements(string stage, Func<ElementId, bool> exists)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stage);
        ArgumentNullException.ThrowIfNull(exists);
        List<ElementId> dropped = [.. _regions.Where(r => r.Value is { Current: Disposition.Recognized, Target: ElementId t } && !exists(t)).Select(r => r.Key)];
        if (dropped.Count > 0)
        {
            throw Violation(stage, dropped, "were recognised as VOM elements that no longer exist",
                "a stage may not drop a VOM element whose regions are not yet accounted for (Constitution Principle II)");
        }
    }

    /// <summary>Throws <see cref="LedgerViolationException"/> unless every registered region has exactly one terminal disposition.</summary>
    public void AssertFinal()
    {
        List<ElementId> open = [.. _regions.Where(r => r.Value.Terminal is null).Select(r => r.Key)];
        if (open.Count > 0)
        {
            throw Violation("final", open, "have no terminal disposition",
                "every px: region must end merged, classified, explicitly suppressed or generically preserved");
        }
    }

    private void Append(ElementId regionId, Disposition disposition, ElementId? target, string? reason, string stage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stage);
        ValidateShape(regionId, disposition, target, reason);

        if (!_regions.TryGetValue(regionId, out RegionState? state))
        {
            throw new LedgerViolationException(stage, [],
                $"Region ledger violated at stage '{stage}': {regionId} was never registered, so it cannot be accounted for. " +
                "Register every px: region during segmentation.");
        }

        if (disposition == Disposition.Merged && target is { Stage: IdStage.Px } into && !_regions.ContainsKey(into))
        {
            throw new LedgerViolationException(stage, [],
                $"Region ledger violated at stage '{stage}': {regionId} was merged into {into}, which was never registered.");
        }

        bool terminal = disposition is not (Disposition.Recognized or Disposition.Split);
        if (terminal && state.Terminal is Disposition existing)
        {
            throw new LedgerViolationException(stage, [],
                $"Region ledger violated at stage '{stage}': {regionId} already has the terminal disposition {existing} " +
                $"and cannot also be {disposition}. Each region is accounted for exactly once.");
        }

        _entries.Add(new LedgerEntry(regionId, disposition, target, reason, stage));
        state.Current = disposition;
        state.Target = target;
        if (terminal)
        {
            state.Terminal = disposition;
        }
    }

    private static void ValidateShape(ElementId regionId, Disposition disposition, ElementId? target, string? reason)
    {
        switch (disposition)
        {
            case Disposition.Recognized:
                RequireTarget(target, disposition, IdStage.Vom);
                break;

            case Disposition.Classified:
            case Disposition.GenericPreserved:
                RequireTarget(target, disposition, IdStage.Sem);
                break;

            case Disposition.Merged:
                if (target is not ElementId into || into.Stage is not (IdStage.Px or IdStage.Vom))
                {
                    throw new ArgumentException($"A merge must target a px: region or a vom: element; got {Describe(target)}.", nameof(target));
                }

                if (into == regionId)
                {
                    throw new ArgumentException($"{regionId} cannot be merged into itself.", nameof(target));
                }

                ArgumentException.ThrowIfNullOrWhiteSpace(reason);
                break;

            case Disposition.SuppressedBackground:
                ArgumentException.ThrowIfNullOrWhiteSpace(reason);
                break;

            case Disposition.Split:
                if (target is not ElementId source || source.Stage != IdStage.Px || source == regionId)
                {
                    throw new ArgumentException($"A split must name the px: region it was cut from; got {Describe(target)}.", nameof(target));
                }

                ArgumentException.ThrowIfNullOrWhiteSpace(reason);
                break;
        }
    }

    private static void RequireTarget(ElementId? target, Disposition disposition, IdStage stage)
    {
        if (target is not ElementId t || t.Stage != stage)
        {
            throw new ArgumentException($"{disposition} must target a {stage.ToString().ToLowerInvariant()}: element; got {Describe(target)}.", nameof(target));
        }
    }

    private static string Describe(ElementId? id) => id?.ToString() ?? "none";

    private static LedgerViolationException Violation(string stage, List<ElementId> regions, string problem, string required)
    {
        string sample = string.Join(", ", regions.Take(SampleSize));
        string more = regions.Count > SampleSize ? $", … and {regions.Count - SampleSize} more" : string.Empty;
        string noun = regions.Count == 1 ? "region" : "regions";
        return new LedgerViolationException(stage, new ReadOnlyCollection<ElementId>(regions),
            $"Region ledger violated at stage '{stage}': {regions.Count} {noun} {problem} ({sample}{more}). " +
            $"Required: {required}. This is an internal defect in the stage that dropped them; no output is written.");
    }

    private sealed class RegionState
    {
        public Disposition? Current { get; set; }

        public Disposition? Terminal { get; set; }

        public ElementId? Target { get; set; }
    }
}
