using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Uxc.Core.Ids;

/// <summary>The pipeline stage that owns an id, which is also its text prefix (data-model §1).</summary>
public enum IdStage
{
    /// <summary><c>px:</c> a source region produced by segmentation (the ledger's unit of accounting).</summary>
    Px,

    /// <summary><c>vom:</c> a Visual Object Model element.</summary>
    Vom,

    /// <summary><c>sem:</c> a Semantic UI Model element.</summary>
    Sem,

    /// <summary><c>lay:</c> a layout node.</summary>
    Lay,

    /// <summary><c>diff:</c> a visual difference found by validation.</summary>
    Diff,

    /// <summary><c>ctr:</c> a container hierarchy node (tasks.md T114; owned by <c>Uxc.Containers</c>).</summary>
    Ctr,
}

/// <summary>
/// A stable, stage-scoped element identifier such as <c>vom:00042</c> (data-model §1; research R-014).
/// </summary>
/// <remarks>
/// <para>
/// The text form is the stage prefix, a colon and the ordinal zero-padded to at least five digits.
/// Exactly one spelling is valid for each id, so ids round-trip through artefacts unchanged and two
/// runs over the same input produce identical text.
/// </para>
/// <para>
/// Ids order by stage, then by ordinal <em>number</em>. For ordinals up to 99,999 this is the same as
/// ordinal string comparison. Beyond that the padding no longer equalises lengths: <c>"px:100000"</c>
/// would sort before <c>"px:99999"</c> as text. Large mock-ups at the 4096 px limit can exceed 99,999
/// regions, so anything that orders ids, including canonical JSON writers, must sort by
/// <see cref="ElementId"/>, never by its string.
/// </para>
/// </remarks>
[System.Text.Json.Serialization.JsonConverter(typeof(Uxc.Core.Serialization.ElementIdJsonConverter))]
public readonly record struct ElementId : IComparable<ElementId>
{
    /// <summary>Minimum number of ordinal digits in the text form.</summary>
    public const int MinimumDigits = 5;

    /// <summary>Creates an id for <paramref name="stage"/> with a non-negative <paramref name="ordinal"/>.</summary>
    public ElementId(IdStage stage, int ordinal)
    {
        if (!Enum.IsDefined(stage))
        {
            throw new ArgumentOutOfRangeException(nameof(stage), stage, "Unknown id stage.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
        Stage = stage;
        Ordinal = ordinal;
    }

    /// <summary>The owning stage.</summary>
    public IdStage Stage { get; }

    /// <summary>The ordinal within the stage, assigned in deterministic order by the producing stage.</summary>
    public int Ordinal { get; }

    /// <summary>The canonical text form, for example <c>vom:00042</c>.</summary>
    public string Value =>
        string.Create(CultureInfo.InvariantCulture, $"{Prefix(Stage)}:{Ordinal.ToString("D" + MinimumDigits, CultureInfo.InvariantCulture)}");

    /// <summary>Order: stage, then ordinal number.</summary>
    public static bool operator <(ElementId left, ElementId right) => left.CompareTo(right) < 0;

    /// <summary>Order: stage, then ordinal number.</summary>
    public static bool operator >(ElementId left, ElementId right) => left.CompareTo(right) > 0;

    /// <summary>Order: stage, then ordinal number.</summary>
    public static bool operator <=(ElementId left, ElementId right) => left.CompareTo(right) <= 0;

    /// <summary>Order: stage, then ordinal number.</summary>
    public static bool operator >=(ElementId left, ElementId right) => left.CompareTo(right) >= 0;

    /// <summary>Parses the canonical text form; anything else is a <see cref="FormatException"/>.</summary>
    public static ElementId Parse(string text) =>
        TryParse(text, out ElementId id)
            ? id
            : throw new FormatException(
                $"'{text}' is not an element id. Expected a lower-case stage prefix (px, vom, sem, lay, diff), a colon and " +
                $"an ordinal of at least {MinimumDigits} digits without extra leading zeros, for example 'vom:00042'.");

    /// <summary>Parses the canonical text form: known prefix, colon, digits only, no extra leading zeros.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out ElementId id)
    {
        id = default;
        int colon = text?.IndexOf(':', StringComparison.Ordinal) ?? -1;
        if (text is null || colon <= 0 || !TryStage(text.AsSpan(0, colon), out IdStage stage))
        {
            return false;
        }

        ReadOnlySpan<char> digits = text.AsSpan(colon + 1);
        if (digits.Length < MinimumDigits || digits.ContainsAnyExceptInRange('0', '9') ||
            !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int ordinal))
        {
            return false;
        }

        // Exactly one spelling per id: longer than the minimum is allowed only when the number needs it.
        if (digits.Length > MinimumDigits && digits[0] == '0')
        {
            return false;
        }

        id = new ElementId(stage, ordinal);
        return true;
    }

    /// <summary>The id with the same ordinal in another stage (for example <c>vom:00042</c> to <c>sem:00042</c>).</summary>
    public ElementId WithStage(IdStage stage) => new(stage, Ordinal);

    /// <inheritdoc />
    public int CompareTo(ElementId other)
    {
        int byStage = Stage.CompareTo(other.Stage);
        return byStage != 0 ? byStage : Ordinal.CompareTo(other.Ordinal);
    }

    /// <inheritdoc />
    public override string ToString() => Value;

    private static string Prefix(IdStage stage) => stage switch
    {
        IdStage.Px => "px",
        IdStage.Vom => "vom",
        IdStage.Sem => "sem",
        IdStage.Lay => "lay",
        IdStage.Diff => "diff",
        IdStage.Ctr => "ctr",
        _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "Unknown id stage."),
    };

    private static bool TryStage(ReadOnlySpan<char> prefix, out IdStage stage)
    {
        switch (prefix)
        {
            case "px": stage = IdStage.Px; return true;
            case "vom": stage = IdStage.Vom; return true;
            case "sem": stage = IdStage.Sem; return true;
            case "lay": stage = IdStage.Lay; return true;
            case "diff": stage = IdStage.Diff; return true;
            case "ctr": stage = IdStage.Ctr; return true;
            default: stage = default; return false;
        }
    }
}

/// <summary>
/// Hands out consecutive ids for one stage, starting at 0. A stage creates one allocator per run and
/// allocates in its deterministic element order (research R-014), so identical inputs give identical
/// ids. Not thread-safe: allocation order is part of the determinism contract.
/// </summary>
public sealed class IdAllocator
{
    private int _next;

    /// <summary>Creates an allocator for <paramref name="stage"/>.</summary>
    public IdAllocator(IdStage stage)
    {
        _ = new ElementId(stage, 0); // validates the stage
        Stage = stage;
    }

    /// <summary>The stage whose ids this allocator produces.</summary>
    public IdStage Stage { get; }

    /// <summary>How many ids have been allocated so far.</summary>
    public int Count => _next;

    /// <summary>Allocates the next id.</summary>
    public ElementId Next()
    {
        if (_next == int.MaxValue)
        {
            throw new InvalidOperationException($"The {Stage} id space is exhausted.");
        }

        return new ElementId(Stage, _next++);
    }
}
