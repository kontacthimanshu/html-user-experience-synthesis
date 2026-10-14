using Uxc.Core.Ids;
using Uxc.Core.Ledger;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;

namespace Uxc.Generation.Html;

/// <summary>
/// Builds <c>source-map.json</c> (contracts/run-artifacts.md §2; data-model §11; SC-025): one entry per element of the
/// page's body, the body included, in document order, with its id, tag, selector and classes; an element that renders a
/// semantic element also resolves <c>sem:</c> → <c>vom:</c> → <c>px:</c>.
/// </summary>
/// <remarks>
/// An element renders the semantic element of the first per-element class it carries. Its node path counts same-name
/// element siblings from 1 (<c>/html/body/main[1]/div[2]</c>). The regions are those the ledger finally accounted to the
/// semantic element (classified or preserved). Pure layout wrappers (the column divs of a row) and options render no
/// semantic element: their entries have no semantic id, and their selector is their id. A row derived from layout alone
/// has a semantic id but no VOM element.
/// </remarks>
public static class SourceMapBuilder
{
    /// <summary>The source map of <paramref name="document"/>, whose elements carry the classes in <paramref name="classes"/>.</summary>
    /// <param name="document">The <c>&lt;html&gt;</c> element.</param>
    /// <param name="classes">Each semantic element's per-element class, in document order.</param>
    /// <param name="model">The Semantic UI Model.</param>
    /// <param name="ledger">The region ledger after the semantic stage.</param>
    public static SourceMapPayload Build(HtmlElement document, IReadOnlyList<(ElementId SemanticId, string ClassName)> classes, SemanticUiModel model, RegionLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        Dictionary<ElementId, LedgerEntry> latest = [];
        foreach (LedgerEntry e in ledger.Entries)
        {
            latest[e.RegionId] = e;
        }

        Dictionary<ElementId, IReadOnlyList<ElementId>> regions = latest.Values
            .Where(e => e.Disposition is Disposition.Classified or Disposition.GenericPreserved && e.TargetId is not null)
            .GroupBy(e => e.TargetId!.Value)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<ElementId>)[.. g.Select(e => e.RegionId)]);
        return Build(document, classes, model, regions);
    }

    /// <summary>
    /// The source map of <paramref name="document"/> with each semantic element's source regions given (<c>uxc regenerate</c>, T198:
    /// the regions recorded by the run's own source map, since regeneration reads no pixels and runs no ledger).
    /// </summary>
    public static SourceMapPayload Build(HtmlElement document, IReadOnlyList<(ElementId SemanticId, string ClassName)> classes, SemanticUiModel model,
        IReadOnlyDictionary<ElementId, IReadOnlyList<ElementId>> regions)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(classes);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(regions);

        Dictionary<string, ElementId> semanticOf = new(StringComparer.Ordinal);
        foreach ((ElementId semanticId, string className) in classes)
        {
            semanticOf.TryAdd(className, semanticId);
        }

        Dictionary<ElementId, ElementId?> vomOf = [];
        foreach (SemanticControl c in model.Controls)
        {
            vomOf[c.Id] = c.VomId;
        }

        foreach (SemanticContainer c in model.Containers)
        {
            vomOf[c.Id] = c.VomId;
        }

        List<SourceMapEntry> entries = [];
        if (document.Children.OfType<HtmlElement>().FirstOrDefault(e => e.Name == "body") is HtmlElement body)
        {
            Walk(body, "/html/body[1]", semanticOf, vomOf, regions, entries);
        }

        return new SourceMapPayload(entries);
    }

    private static void Walk(HtmlElement element, string path, Dictionary<string, ElementId> semanticOf, Dictionary<ElementId, ElementId?> vomOf,
        IReadOnlyDictionary<ElementId, IReadOnlyList<ElementId>> regions, List<SourceMapEntry> entries)
    {
        string[] classes = element.Attributes.FirstOrDefault(a => a.Name == "class")?.Value?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
        string id = ElementIds.IdOf(element) ?? throw new ArgumentException($"{path} has no id; ElementIds.Assign gives every body element one.", nameof(element));
        string? own = classes.FirstOrDefault(c => semanticOf.ContainsKey(c) && vomOf.ContainsKey(semanticOf[c]));
        ElementId? semanticId = own is null ? null : semanticOf[own];
        entries.Add(new SourceMapEntry(path, id, element.Name, own is null ? "#" + id : "." + own, classes,
            semanticId is ElementId r ? [.. (regions.GetValueOrDefault(r) ?? []).Order()] : [], semanticId, semanticId is ElementId s ? vomOf[s] : null));

        Dictionary<string, int> seen = new(StringComparer.Ordinal);
        foreach (HtmlElement child in element.Children.OfType<HtmlElement>())
        {
            if (child.Name == "script")   // the vendored Bootstrap bundle: not part of the page
            {
                continue;
            }

            int n = seen[child.Name] = seen.GetValueOrDefault(child.Name) + 1;
            Walk(child, $"{path}/{child.Name}[{n}]", semanticOf, vomOf, regions, entries);
        }
    }
}
