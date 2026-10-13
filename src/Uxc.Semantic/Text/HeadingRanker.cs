using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Semantic.Model;

namespace Uxc.Semantic.Text;

/// <summary>Font size from measured glyph heights (the Arial/Helvetica ratios the CSS generator also uses).</summary>
public static class FontMetrics
{
    /// <summary>Cap height as a share of the em.</summary>
    public const double CapHeightEm = 0.716;

    /// <summary>x-height as a share of the em.</summary>
    public const double XHeightEm = 0.519;

    /// <summary>The font size, in px, of a line with <paramref name="xHeight"/> and <paramref name="capHeight"/>.</summary>
    public static double FontSize(double xHeight, double capHeight) => capHeight > xHeight ? capHeight / CapHeightEm : xHeight / XHeightEm;
}

/// <summary>
/// Heading levels by relative size (tasks.md T136; FR-128): the page's headings are grouped by font size — sizes within 8 %
/// (or 1.5 px, whichever is larger) of a group's largest are the same level — and the groups ranked largest first:
/// <c>h1</c>, then <c>h2</c>, …, capped at <c>h6</c>. A heading's size is the largest font size among its text lines, else its
/// box height; ties are one level, so equally large headings are all <c>h1</c>.
/// </summary>
public static class HeadingRanker
{
    /// <summary>The relative size difference below which two headings are one level.</summary>
    public const double SameLevel = 0.08;

    /// <summary>The absolute size difference, in px, below which two headings are one level.</summary>
    public const double SameLevelPx = 1.5;

    /// <summary>The level (1–6) of every heading in <paramref name="sizes"/> (heading id → font size).</summary>
    public static IReadOnlyDictionary<ElementId, int> Rank(IReadOnlyDictionary<ElementId, double> sizes)
    {
        ArgumentNullException.ThrowIfNull(sizes);
        Dictionary<ElementId, int> levels = [];
        double? groupTop = null;
        int level = 0;
        foreach ((ElementId id, double size) in sizes.OrderByDescending(s => s.Value).ThenBy(s => s.Key))
        {
            if (groupTop is not double top || top - size > Math.Max(SameLevelPx, SameLevel * top))
            {
                level = Math.Min(6, level + 1);
                groupTop = size;
            }

            levels[id] = level;
        }

        return levels;
    }

    /// <summary>Each heading control's size: the largest font size of its text lines, else its source box height.</summary>
    public static IReadOnlyDictionary<ElementId, double> Sizes(IReadOnlyList<SemanticControl> controls, IReadOnlyList<TextContent> text)
    {
        ArgumentNullException.ThrowIfNull(controls);
        ArgumentNullException.ThrowIfNull(text);
        Dictionary<ElementId, double> sizes = [];
        foreach (SemanticControl heading in controls.Where(c => c.Type == ControlType.Heading))
        {
            double[] measured = [.. text.Where(t => t.SemanticId == heading.Id && t.Style.FontSize is double).Select(t => t.Style.FontSize!.Value)];
            sizes[heading.Id] = measured.Length > 0 ? measured.Max() : heading.SourceGeometry is Box b ? b.Height : 0;
        }

        return sizes;
    }
}

/// <summary>
/// The page title (tasks.md T136): the most prominent heading's text — the largest, then the topmost, then the first by id —
/// among headings whose text was recognised; else <see cref="Untitled"/>.
/// </summary>
public static class PageTitleSelector
{
    /// <summary>The title of a page without a recognised heading.</summary>
    public const string Untitled = "Untitled";

    /// <summary>The title of the page whose controls are <paramref name="controls"/>, headings sized by <paramref name="sizes"/>.</summary>
    public static string Select(IReadOnlyList<SemanticControl> controls, IReadOnlyDictionary<ElementId, double> sizes)
    {
        ArgumentNullException.ThrowIfNull(controls);
        ArgumentNullException.ThrowIfNull(sizes);
        SemanticControl? top = controls
            .Where(c => c.Type == ControlType.Heading && c.TextRecognized && !string.IsNullOrWhiteSpace(c.Text))
            .OrderByDescending(c => sizes.GetValueOrDefault(c.Id))
            .ThenBy(c => c.SourceGeometry?.Y ?? int.MaxValue)
            .ThenBy(c => c.Id)
            .FirstOrDefault();
        return top is null ? Untitled : top.Text!.Split('\n')[0].Trim();
    }
}
