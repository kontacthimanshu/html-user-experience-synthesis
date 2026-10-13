using System.Globalization;
using Uxc.Core.Ids;

namespace Uxc.Generation.Css;

/// <summary>
/// The names that tie generated markup to its stylesheet (contracts/generated-output.md §4): the mapper puts them on
/// elements and the CSS generator writes rules for them, so both derive them here.
/// </summary>
public static class StyleNames
{
    /// <summary>The class of every generic (unclassified) region.</summary>
    public const string GenericRegion = "pxr-visual-region";

    /// <summary>
    /// The per-element class <c>uxc-&lt;type&gt;-&lt;n&gt;</c>: the semantic type in lower case and the semantic id's
    /// ordinal, for example <c>uxc-textinput-12</c>. One class per element in the baseline (US10 consolidates).
    /// </summary>
    public static string ClassOf(string semanticType, ElementId semanticId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(semanticType);
        if (semanticId.Stage != IdStage.Sem)
        {
            throw new ArgumentException($"{semanticId} is not a semantic id.", nameof(semanticId));
        }

        return string.Create(CultureInfo.InvariantCulture, $"uxc-{semanticType.ToLowerInvariant()}-{semanticId.Ordinal}");
    }

    /// <summary>The element id of a generated control that labels or ARIA relations point at, for example <c>sem-00012</c>.</summary>
    public static string IdOf(ElementId semanticId)
    {
        if (semanticId.Stage != IdStage.Sem)
        {
            throw new ArgumentException($"{semanticId} is not a semantic id.", nameof(semanticId));
        }

        return semanticId.ToString().Replace(':', '-');
    }
}
