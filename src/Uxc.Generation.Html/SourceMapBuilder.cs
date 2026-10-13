using Uxc.Core.Ids;
using Uxc.Core.Ledger;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;

namespace Uxc.Generation.Html;

/// <summary>
/// Builds <c>source-map.json</c> (contracts/run-artifacts.md §2; data-model §11; SC-025): one entry per generated element
/// that renders a semantic element, resolving <c>sem:</c> → <c>vom:</c> → <c>px:</c>.
/// </summary>
/// <remarks>
/// An element is found in the document by its per-element class. Its node path counts same-name element siblings from
/// 1 (<c>/html/body/main[1]/div[2]</c>). The regions are those the ledger finally accounted to the semantic element
/// (classified or preserved). Pure layout wrappers (the column divs of a row, and rows derived from layout alone, which
/// have no VOM element) are not entries.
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
    /// The source map of <paramref name="document"/> with each semantic element's source regions given (<c>uxc generate</c>, T198:
    /// the regions recorded by the run's own source map, since regeneration reads no pixels and runs no ledger).
    /// </summary>
    public static SourceMapPayload Build(HtmlElement document, IReadOnlyList<(ElementId SemanticId, string ClassName)> classes, SemanticUiModel model,
        IReadOnlyDictionary<ElementId, IReadOnlyList<ElementId>> regions)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(classes);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(regions);

        Dictionary<string, string> paths = new(StringComparer.Ordinal);
        Walk(document, "/html", paths);

        Dictionary<ElementId, ElementId> vomOf = [];
        foreach (SemanticControl c in model.Controls)
        {
            vomOf[c.Id] = c.VomId;
        }

        foreach (SemanticContainer c in model.Containers.Where(c => c.VomId is not null))
        {
            vomOf[c.Id] = c.VomId!.Value;
        }

        List<SourceMapEntry> entries = [];
        foreach ((ElementId semanticId, string className) in classes)
        {
            if (!vomOf.TryGetValue(semanticId, out ElementId vomId) || !paths.TryGetValue(className, out string? node))
            {
                continue;
            }

            entries.Add(new SourceMapEntry(node, "." + className, semanticId, vomId, [.. (regions.GetValueOrDefault(semanticId) ?? []).Order()]));
        }

        return new SourceMapPayload(entries);
    }

    // Records the path of every element by each class it carries (the first occurrence wins).
    private static void Walk(HtmlElement element, string path, Dictionary<string, string> paths)
    {
        if (element.Attributes.FirstOrDefault(a => a.Name == "class")?.Value is string classes)
        {
            foreach (string cls in classes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                paths.TryAdd(cls, path);
            }
        }

        Dictionary<string, int> seen = new(StringComparer.Ordinal);
        foreach (HtmlElement child in element.Children.OfType<HtmlElement>())
        {
            int n = seen[child.Name] = seen.GetValueOrDefault(child.Name) + 1;
            Walk(child, $"{path}/{child.Name}[{n}]", paths);
        }
    }
}
