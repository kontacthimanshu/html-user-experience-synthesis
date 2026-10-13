using Uxc.Semantic.Model;

namespace Uxc.Generation.Html;

/// <summary>
/// Whether a page links the vendored Bootstrap bundle (tasks.md T137; research R-012; FR-205–FR-207;
/// contracts/generated-output.md §1).
/// </summary>
/// <remarks>
/// The bundle is linked only when <c>--interactive</c> (or <c>output.interactive</c>) is on <b>and</b> the model holds a
/// component whose behaviour is Bootstrap's: a modal, an accordion or tabs (a dropdown too, once the model has a type for
/// one). Otherwise the page has no <c>&lt;script&gt;</c> at all. The bundle, when linked, is the only script there can be:
/// external, integrity-pinned, appended last by <see cref="HtmlDocumentBuilder"/>.
/// </remarks>
public static class ScriptPolicy
{
    /// <summary>The container types whose behaviour needs the Bootstrap bundle.</summary>
    public static readonly IReadOnlySet<ContainerType> NeedsBundle = new HashSet<ContainerType> { ContainerType.Modal, ContainerType.Accordion, ContainerType.Tabs };

    /// <summary>Whether <paramref name="model"/> holds a component whose behaviour needs the bundle.</summary>
    public static bool Needs(SemanticUiModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return NeedsBundle.Contains(model.Page.Type) || model.Containers.Any(c => NeedsBundle.Contains(c.Type));
    }

    /// <summary>Whether the page of <paramref name="model"/> links the bundle, given the <c>--interactive</c> setting.</summary>
    public static bool IncludeBundle(bool interactive, SemanticUiModel model) => interactive && Needs(model);
}
