using Uxc.Core.Errors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Semantic.Model;
using Uxc.Semantic.Overrides;
using Uxc.Testing;

namespace Uxc.Semantic.Tests.Overrides;

/// <summary>
/// <see cref="OverrideResolver"/> (tasks.md T196; contracts/overrides.md "Resolution"): by id first, then by anchor (best IoU ≥ 0.8,
/// ties by id); unresolved overrides reported and never applied; two of one kind on one element a conflict refused with exit 4,
/// whether they found it by id or anchor.
/// </summary>
public sealed class OverrideResolverTests
{
    private static readonly string Golden = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "white-minimal-form", "overrides.json");

    // The golden's targets with their boxes (white-minimal-form's VOM, T192).
    private static readonly (ElementId Id, Box Bounds)[] Elements =
    [
        (ElementId.Parse("vom:00000"), new Box(0, 0, 1280, 800)),
        (ElementId.Parse("vom:00001"), new Box(430, 105, 174, 17)),
        (ElementId.Parse("vom:00008"), new Box(430, 332, 64, 13)),
        (ElementId.Parse("vom:00025"), new Box(426, 415, 420, 44)),
        (ElementId.Parse("vom:00027"), new Box(430, 164, 420, 65)),
        (ElementId.Parse("vom:00030"), new Box(429, 540, 420, 116)),
    ];

    private static OverrideSet Set(string entries) => OverridesLoader.Parse($$"""{ "schema": "uxc/overrides@1", "overrides": [ {{entries}} ] }""", "t");

    [Fact]
    public void Every_golden_override_resolves_by_its_id()
    {
        OverrideResolution r = OverrideResolver.Resolve(OverridesLoader.Load(Golden), Elements);

        Assert.Empty(r.Unresolved);
        Assert.Empty(r.Conflicts);
        Assert.Equal(6, r.Resolved.Count);
        Assert.All(r.Resolved, x => Assert.Equal((x.Override.TargetId, ResolvedBy.Id), (x.ElementId, x.By)));
        r.ThrowIfConflicts();   // no conflict: nothing thrown
    }

    [Fact]
    public void A_shifted_id_resolves_by_its_anchor_to_the_best_overlapping_element()
    {
        // The field moved a few px and was renumbered: its anchor still overlaps it with IoU ≥ 0.8.
        OverrideResolution r = OverrideResolver.Resolve(
            Set("""{ "target": "vom:09925", "anchor": { "x": 428, "y": 417, "width": 420, "height": 44 }, "kind": "controlType", "value": "SearchInput" }"""),
            Elements);

        ResolvedOverride x = Assert.Single(r.Resolved);
        Assert.Equal((ElementId.Parse("vom:00025"), ResolvedBy.Anchor), (x.ElementId, x.By));
        Assert.InRange(x.AnchorIoU!.Value, 0.8, 1);
    }

    [Fact]
    public void An_override_finding_neither_id_nor_anchor_is_unresolved_and_reported()
    {
        OverrideResolution r = OverrideResolver.Resolve(Set("""
            { "target": "vom:09925", "anchor": { "x": 10, "y": 10, "width": 30, "height": 30 }, "kind": "text", "value": "x" },
            { "target": "vom:09926", "kind": "text", "value": "y" },
            { "target": "vom:00008", "kind": "text", "value": "Company name" }
            """), Elements);

        Assert.Equal([0, 1], r.Unresolved.Select(u => u.Override.Index));
        Assert.Contains("no element matches its anchor", r.Unresolved[0].Reason, StringComparison.Ordinal);
        Assert.Contains("no anchor", r.Unresolved[1].Reason, StringComparison.Ordinal);
        Assert.Equal(ElementId.Parse("vom:00008"), Assert.Single(r.Resolved).ElementId);   // the others still resolve

        string[] notes = [.. r.UnresolvedNotes()];
        Assert.Equal(2, notes.Length);
        Assert.StartsWith("unresolved override overrides[0] (text on vom:09925)", notes[0], StringComparison.Ordinal);
    }

    [Fact]
    public void An_anchor_below_the_overlap_threshold_does_not_resolve()
    {
        // Half the field's height off: IoU well under 0.8.
        OverrideResolution r = OverrideResolver.Resolve(
            Set("""{ "target": "vom:09925", "anchor": { "x": 426, "y": 437, "width": 420, "height": 44 }, "kind": "text", "value": "x" }"""), Elements);
        Assert.Empty(r.Resolved);
        Assert.Single(r.Unresolved);
    }

    [Fact]
    public void Two_overrides_of_one_kind_on_one_element_conflict_by_id_or_anchor_and_neither_applies()
    {
        OverrideResolution r = OverrideResolver.Resolve(Set("""
            { "target": "vom:00025", "kind": "controlType", "value": "SearchInput" },
            { "target": "vom:09925", "anchor": { "x": 426, "y": 415, "width": 420, "height": 44 }, "kind": "controlType", "value": "TextArea" },
            { "target": "vom:00025", "kind": "text", "value": "Search" }
            """), Elements);

        OverrideConflict c = Assert.Single(r.Conflicts);
        Assert.Equal((ElementId.Parse("vom:00025"), OverrideKind.ControlType), (c.ElementId, c.Kind));
        Assert.Equal([0, 1], c.Overrides.Select(o => o.Index));
        Assert.Equal(OverrideKind.Text, Assert.Single(r.Resolved).Override.Kind);   // another kind on the same element is no conflict

        OverrideConflictException e = Assert.Throws<OverrideConflictException>(r.ThrowIfConflicts);
        Assert.Equal(ExitCode.InvalidRequest, e.ExitCode);
        Assert.Contains("controlType overrides on vom:00025 (overrides[0], overrides[1])", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolution_is_deterministic_and_reads_the_vom_elements_only()
    {
        OverrideSet set = OverridesLoader.Load(Golden);
        Assert.Equal(OverrideResolver.Resolve(set, Elements).Resolved, OverrideResolver.Resolve(set, [.. Elements.Reverse()]).Resolved);
    }
}
