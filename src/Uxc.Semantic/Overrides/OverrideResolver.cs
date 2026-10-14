using System.Globalization;
using Uxc.Core.Errors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;

namespace Uxc.Semantic.Overrides;

/// <summary>How an override found its element.</summary>
public enum ResolvedBy
{
    /// <summary>Its target id exists.</summary>
    Id,

    /// <summary>Its target id is gone; its anchor box matches an element (IoU ≥ 0.8).</summary>
    Anchor,
}

/// <summary>An override and the VOM element it applies to.</summary>
/// <param name="Override">The override.</param>
/// <param name="ElementId">The element it resolved to.</param>
/// <param name="By">How it resolved.</param>
/// <param name="AnchorIoU">For an anchor resolution, the overlap found.</param>
public sealed record ResolvedOverride(ManualOverride Override, ElementId ElementId, ResolvedBy By, double? AnchorIoU = null);

/// <summary>An override that found no element, and why.</summary>
public sealed record UnresolvedOverride(ManualOverride Override, string Reason);

/// <summary>Overrides of one kind that resolved to one element (contracts/overrides.md: a conflict).</summary>
public sealed record OverrideConflict(ElementId ElementId, Uxc.Semantic.Model.OverrideKind Kind, IReadOnlyList<ManualOverride> Overrides);

/// <summary>The outcome of resolving an overrides file against a VOM.</summary>
/// <param name="Resolved">The overrides that found their element, in file order (none of them in a conflict).</param>
/// <param name="Unresolved">The overrides that found none, in file order: reported, never applied.</param>
/// <param name="Conflicts">The conflicts, by element then kind: the run is refused (exit 4).</param>
public sealed record OverrideResolution(IReadOnlyList<ResolvedOverride> Resolved, IReadOnlyList<UnresolvedOverride> Unresolved, IReadOnlyList<OverrideConflict> Conflicts)
{
    /// <summary>Refuses the run when there is a conflict (exit 4), naming each element, kind and file position.</summary>
    /// <exception cref="OverrideConflictException">There is at least one conflict.</exception>
    public void ThrowIfConflicts()
    {
        if (Conflicts.Count > 0)
        {
            throw new OverrideConflictException(Conflicts);
        }
    }

    /// <summary>One line per unresolved override, for the run report and the command output.</summary>
    public IEnumerable<string> UnresolvedNotes() => Unresolved.Select(u =>
        string.Create(CultureInfo.InvariantCulture, $"unresolved override overrides[{u.Override.Index}] ({OverridesLoader.KindName(u.Override.Kind)} on {u.Override.TargetId}): {u.Reason}; not applied"));
}

/// <summary>Two or more overrides of one kind on one element (contracts/overrides.md): the run is refused with exit 4.</summary>
public sealed class OverrideConflictException : UxcRefusal
{
    /// <summary>Creates the refusal for <paramref name="conflicts"/>.</summary>
    public OverrideConflictException(IReadOnlyList<OverrideConflict> conflicts)
        : base(ExitCode.InvalidRequest,
            "conflicting overrides: " + string.Join("; ", conflicts.Select(c =>
                $"{c.Overrides.Count} {OverridesLoader.KindName(c.Kind)} overrides on {c.ElementId} (overrides[{string.Join("], overrides[", c.Overrides.Select(o => o.Index))}])")),
            "at most one override of each kind per element",
            "keep one of each conflicting pair in the overrides file")
    {
        Conflicts = conflicts;
    }

    /// <summary>The conflicts.</summary>
    public IReadOnlyList<OverrideConflict> Conflicts { get; }
}

/// <summary>
/// Finds the element each override applies to (tasks.md T196; contracts/overrides.md "Resolution"; data-model §15): by its target
/// id; when that id is no longer in the VOM, by its anchor, the element whose box overlaps the anchor best with IoU ≥ 0.8 (ties
/// by element id). An override that finds neither is unresolved: reported, never applied. Two overrides of one kind that
/// resolve to one element, by id or anchor, are a conflict: none of them is applied, and the run is refused.
/// </summary>
/// <remarks>Resolution reads element ids and boxes only (vom.json), never pixels, so <c>uxc regenerate</c> can run it.</remarks>
public static class OverrideResolver
{
    /// <summary>The overlap from which an anchor finds its element.</summary>
    public const double MinAnchorIoU = 0.8;

    /// <summary>Resolves <paramref name="set"/> against the elements of <paramref name="vom"/>.</summary>
    public static OverrideResolution Resolve(OverrideSet set, Uxc.Vom.Vom vom)
    {
        ArgumentNullException.ThrowIfNull(vom);
        return Resolve(set, [.. vom.Elements.Select(e => (e.Id, e.Bounds))]);
    }

    /// <summary>Resolves <paramref name="set"/> against <paramref name="elements"/> (each VOM element's id and box).</summary>
    public static OverrideResolution Resolve(OverrideSet set, IReadOnlyList<(ElementId Id, Box Bounds)> elements)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(elements);
        HashSet<ElementId> ids = [.. elements.Select(e => e.Id)];
        List<ResolvedOverride> resolved = [];
        List<UnresolvedOverride> unresolved = [];
        foreach (ManualOverride o in set.Overrides)
        {
            if (ids.Contains(o.TargetId))
            {
                resolved.Add(new ResolvedOverride(o, o.TargetId, ResolvedBy.Id));
                continue;
            }

            if (o.Anchor is not Box anchor)
            {
                unresolved.Add(new UnresolvedOverride(o, $"{o.TargetId} is not in the VOM and the override has no anchor"));
                continue;
            }

            (ElementId Id, double IoU) best = elements.Select(e => (e.Id, IoU: e.Bounds.IoU(anchor)))
                .OrderByDescending(e => e.IoU).ThenBy(e => e.Id).FirstOrDefault();
            if (best.IoU >= MinAnchorIoU)
            {
                resolved.Add(new ResolvedOverride(o, best.Id, ResolvedBy.Anchor, Math.Round(best.IoU, 4)));
            }
            else
            {
                unresolved.Add(new UnresolvedOverride(o, string.Create(CultureInfo.InvariantCulture,
                    $"{o.TargetId} is not in the VOM and no element matches its anchor {anchor} (best IoU {best.IoU:0.##} < {MinAnchorIoU})")));
            }
        }

        OverrideConflict[] conflicts = [.. resolved
            .GroupBy(r => (r.ElementId, r.Override.Kind))
            .Where(g => g.Count() > 1)
            .OrderBy(g => g.Key.ElementId).ThenBy(g => g.Key.Kind)
            .Select(g => new OverrideConflict(g.Key.ElementId, g.Key.Kind, [.. g.Select(r => r.Override)]))];
        HashSet<int> conflicting = [.. conflicts.SelectMany(c => c.Overrides).Select(o => o.Index)];
        return new OverrideResolution([.. resolved.Where(r => !conflicting.Contains(r.Override.Index))], unresolved, conflicts);
    }
}
