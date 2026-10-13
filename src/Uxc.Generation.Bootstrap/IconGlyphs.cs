using System.Globalization;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Generation.Css;
using Uxc.Generation.Html;
using Uxc.Semantic.Model;

namespace Uxc.Generation.Bootstrap;

/// <summary>
/// Draws substituted icons with their Bootstrap Icons glyph (tasks.md T160; FR-100): each icon control
/// <see cref="IconSubstitution"/> accepted becomes <c>&lt;i class="bi bi-NAME …" aria-hidden="true"&gt;&lt;/i&gt;</c>, keeping its
/// own class, so the generated rule still sizes and places its box (the icon's ink box).
/// </summary>
/// <remarks>
/// Two rules draw the glyph inside that box: on the element, the font size, a line height of 1 and the ink colour; on its
/// <c>::before</c> (which carries the glyph), <c>display: block</c> and margins that put the em box where the measured offset
/// says, so the glyph's ink lands on the source's (Bootstrap Icons' font has an ascent of 1 em and no descent). Both follow the
/// Bootstrap Icons stylesheet, so they win over its <c>.bi::before</c> rule.
/// </remarks>
public static class IconGlyphs
{
    /// <summary>
    /// The icons a glyph may draw: free-standing Icon controls, not those inside another control's box. A mark inside a control
    /// (a list box's scroll arrows, a field's adornment) belongs to that control: a glyph that only resembles it (at 15 px a
    /// down-pointing triangle passes for <c>bi-suit-heart-fill</c>) would change what the control shows, and its crop is exact.
    /// </summary>
    public static IReadOnlyList<SemanticControl> Candidates(SemanticUiModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        SemanticControl[] others = [.. model.Controls.Where(c => c.Type is not (ControlType.Icon or ControlType.Unknown) && c.SourceGeometry is not null)];
        return [.. model.Controls.Where(c => c.Type == ControlType.Icon && c.SourceGeometry is Box icon
            && !others.Any(o => o.SourceGeometry!.Value.Contains(icon)))];
    }

    /// <summary>The page with each substituted icon drawn by its glyph, and the rules that size and place the glyphs.</summary>
    public static (MappedPage Page, IReadOnlyList<CssRule> Rules) Apply(MappedPage page, IReadOnlyDictionary<ElementId, IconDecision> substituted)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(substituted);
        Dictionary<string, (StyleTarget Target, IconDecision Decision)> byClass = page.Elements
            .Where(e => substituted.TryGetValue(e.SemanticId, out IconDecision? d) && d.Substituted && d.Glyph is not null)
            .ToDictionary(e => e.ClassName, e => (e, substituted[e.SemanticId]), StringComparer.Ordinal);
        if (byClass.Count == 0)
        {
            return (page, []);
        }

        List<CssRule> rules = [];
        foreach ((string cls, (StyleTarget target, IconDecision d)) in byClass.OrderBy(e => e.Key, StringComparer.Ordinal))
        {
            string map = target.SemanticId.ToString();
            rules.Add(new CssRule("." + cls,
            [
                new("font-size", Uxc.Generation.Css.Css.Px(d.FontSize)),
                new("line-height", "1"),
                new("color", Uxc.Generation.Css.Css.Colour(d.Ink)),
                new("overflow", "visible"),
            ], map));
            rules.Add(new CssRule("." + cls + "::before",
            [
                new("display", "block"),
                new("margin", Uxc.Generation.Css.Css.Box(d.Offset.Y, 0, 0, d.Offset.X)),
                new("vertical-align", "baseline"),
            ], map));
        }

        IReadOnlyList<HtmlNode> body = [.. page.Body.Select(n => Rewrite(n, byClass))];
        return (page with
        {
            Body = body,
            Elements = [.. page.Elements.Select(e => byClass.ContainsKey(e.ClassName) ? e with { Tag = "i", FrameworkClasses = [], Parts = [] } : e)],
        }, rules);
    }

    private static HtmlNode Rewrite(HtmlNode node, Dictionary<string, (StyleTarget Target, IconDecision Decision)> byClass)
    {
        if (node is not HtmlElement element)
        {
            return node;
        }

        string? classes = element.Attributes.FirstOrDefault(a => a.Name == "class")?.Value;
        string? match = classes?.Split(' ').FirstOrDefault(byClass.ContainsKey);
        if (match is not null)
        {
            string glyph = string.Create(CultureInfo.InvariantCulture, $"bi bi-{byClass[match].Decision.Glyph!.Name}");
            return new HtmlElement("i", [new("class", $"{glyph} {classes}"), new("aria-hidden", "true")]);
        }

        return element.Children.Count == 0
            ? element
            : element.Rebuild(element.Attributes, [.. element.Children.Select(c => Rewrite(c, byClass))]);
    }
}
