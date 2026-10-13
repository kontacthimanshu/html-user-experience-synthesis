using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Semantic.Model;

namespace Uxc.Semantic.Overrides;

/// <summary>
/// One reviewer correction (data-model §15; contracts/overrides.md; FR-194–FR-199): a typed value for one element, found by its
/// VOM id or, when the id no longer exists, by its anchor box (IoU ≥ 0.8, OverrideResolver).
/// </summary>
/// <param name="Index">Its position in the file (0-based), as the reader's messages and the run report name it.</param>
/// <param name="TargetId">The VOM element it corrects.</param>
/// <param name="Anchor">The element's box when the override was written, in source px, for resolution after an id shift.</param>
/// <param name="Value">The correction; its kind is <see cref="OverrideValue.Kind"/>.</param>
/// <param name="Author">Who made it, if recorded.</param>
/// <param name="Note">Why, if recorded.</param>
public sealed record ManualOverride(int Index, ElementId TargetId, Box? Anchor, OverrideValue Value, string? Author = null, string? Note = null)
{
    /// <summary>The kind of correction.</summary>
    public OverrideKind Kind => Value.Kind;
}

/// <summary>A correction's value, one record per <see cref="OverrideKind"/>.</summary>
public abstract record OverrideValue
{
    /// <summary>The kind this value belongs to.</summary>
    public abstract OverrideKind Kind { get; }

    /// <summary>The value as the explanations and the report record it.</summary>
    public abstract string Describe();
}

/// <summary>A control's type (the winning candidate replaced; Confirmed, source Override).</summary>
public sealed record ControlTypeOverride(ControlType Type) : OverrideValue
{
    /// <inheritdoc />
    public override OverrideKind Kind => OverrideKind.ControlType;

    /// <inheritdoc />
    public override string Describe() => Type.ToString();
}

/// <summary>A container's type.</summary>
public sealed record ContainerTypeOverride(ContainerType Type) : OverrideValue
{
    /// <inheritdoc />
    public override OverrideKind Kind => OverrideKind.ContainerType;

    /// <inheritdoc />
    public override string Describe() => Type.ToString();
}

/// <summary>A container's layout, replacing the inferred one.</summary>
/// <param name="Layout">The layout kind.</param>
/// <param name="Columns">For a grid: its columns.</param>
/// <param name="Rows">For a grid: its rows.</param>
/// <param name="Gap">The gap between children, in px.</param>
public sealed record LayoutOverride(LayoutKind Layout, int? Columns = null, int? Rows = null, double? Gap = null) : OverrideValue
{
    /// <inheritdoc />
    public override OverrideKind Kind => OverrideKind.Layout;

    /// <inheritdoc />
    public override string Describe() => string.Join(' ', new[]
    {
        OverridesLoader.LayoutName(Layout),
        Columns is int c ? $"columns={c}" : null,
        Rows is int r ? $"rows={r}" : null,
        Gap is double g ? $"gap={g.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : null,
    }.Where(p => p is not null));
}

/// <summary>Corrected text; the geometry stays the source's (US14 scenario 3).</summary>
public sealed record TextOverride(string Text) : OverrideValue
{
    /// <inheritdoc />
    public override OverrideKind Kind => OverrideKind.Text;

    /// <inheritdoc />
    public override string Describe() => Text;
}

/// <summary>A layout node's responsive hints: the breakpoint below which it stacks, and/or its column spans.</summary>
/// <param name="StackBelow">A breakpoint name: sm, md, lg, xl or xxl.</param>
/// <param name="Spans">Column spans (1–12), one per child.</param>
public sealed record ResponsiveOverride(string? StackBelow, IReadOnlyList<int>? Spans) : OverrideValue
{
    /// <inheritdoc />
    public override OverrideKind Kind => OverrideKind.Responsive;

    /// <inheritdoc />
    public override string Describe() => string.Join(' ', new[]
    {
        StackBelow is string s ? $"stackBelow={s}" : null,
        Spans is { } spans ? $"spans={string.Join(',', spans)}" : null,
    }.Where(p => p is not null));
}

/// <summary>A decision on a low-confidence reading.</summary>
public enum ConfidenceDecision
{
    /// <summary>Preserve the element as a generic region, whatever its candidates.</summary>
    KeepGeneric,

    /// <summary>Accept its Probable winning candidate as if Confirmed.</summary>
    AcceptProbable,
}

/// <summary>A confidence decision.</summary>
public sealed record ConfidenceDecisionOverride(ConfidenceDecision Decision) : OverrideValue
{
    /// <inheritdoc />
    public override OverrideKind Kind => OverrideKind.ConfidenceDecision;

    /// <inheritdoc />
    public override string Describe() => Decision == ConfidenceDecision.KeepGeneric ? "keepGeneric" : "acceptProbable";
}

/// <summary>A read overrides file: its corrections in file order, and the digest of its bytes (the manifest's <c>digests.overrides</c>).</summary>
public sealed record OverrideSet(IReadOnlyList<ManualOverride> Overrides, string Digest);
