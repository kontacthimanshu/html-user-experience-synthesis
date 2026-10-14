using System.Globalization;
using Cssimg.Core.Pixels;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Primitives.Shapes;
using Uxc.Semantic.Model;
using Uxc.Text.Lines;
using Uxc.Validation;

namespace Uxc.Cli.Pipeline;

/// <summary>
/// The compile pipeline's font verification (FontVerifier): which lines it renders, and the model with the typography that
/// matched best.
/// </summary>
internal static class FontStages
{
    /// <summary>
    /// The recognised lines with an estimated face and measured geometry, padded so their ink lies inside, each keyed by its
    /// text style (role, cap height, stroke, colour). Lines of a control with text effects are left to the text-effect verification,
    /// which renders them with their effects.
    /// </summary>
    public static IReadOnlyList<FontLine> Lines(SemanticUiModel model, Uxc.Vom.Vom vom, TextLayout text, PixelMatrix matrix)
    {
        Box page = new(0, 0, matrix.Width, matrix.Height);
        HashSet<ElementId> effects = [.. model.Controls.Where(c => TextEffectVerifier.NeedsRendering(c.TextEffects)).Select(c => c.Id)];
        Dictionary<ElementId, TextLineGeometry> geometry = text.Lines.ToDictionary(l => l.ElementId);
        Dictionary<ElementId, ControlType> types = model.Controls.ToDictionary(c => c.Id, c => c.Type);
        List<FontLine> lines = [];
        foreach (TextContent t in model.TextContent)
        {
            if (string.IsNullOrWhiteSpace(t.Text) || t.Style.FontFamily is null || effects.Contains(t.SemanticId)
                || !geometry.TryGetValue(t.VomId, out TextLineGeometry? g) || vom[t.VomId].PrimitiveType != PrimitiveType.TextRegion)
            {
                continue;
            }

            Box b = vom[t.VomId].Bounds;
            int pad = Math.Max(2, (int)Math.Round(0.3 * b.Height));
            if (new Box(b.X - pad, b.Y - pad, b.Width + (2 * pad), b.Height + (2 * pad)).Intersect(page) is Box region)
            {
                // One text style: the same role, cap height (whole device px), stroke (half px: a weight) and colour (a form's labels).
                string style = string.Create(CultureInfo.InvariantCulture,
                    $"{(types.TryGetValue(t.SemanticId, out ControlType type) ? type.ToString() : "Text")}|{Math.Round(g.CapHeight)}|{Math.Round(g.StrokeWidth * 2) / 2}|{(t.Style.Color ?? g.Color).ToHex()}");
                lines.Add(new FontLine(t.VomId, region, t.Text, t.Style, g, style));
            }
        }

        return lines;
    }

    /// <summary>
    /// The model with each verified line's family (an installed face with its bundled fallback, when one matched), size and
    /// weight in place of the estimate; a face not identified keeps the closest bundled one, and the note of what was tried.
    /// </summary>
    public static SemanticUiModel Apply(SemanticUiModel model, IReadOnlyList<FontChoice> choices)
    {
        Dictionary<ElementId, FontChoice> chosen = choices.ToDictionary(c => c.VomId);
        return model with
        {
            TextContent = [.. model.TextContent.Select(t => chosen.TryGetValue(t.VomId, out FontChoice? c)
                ? t with
                {
                    Style = t.Style with
                    {
                        FontFamily = c.Family,
                        FallbackFamily = c.FallbackFamily,
                        FontSize = c.Size,
                        FontWeight = c.Weight,
                        LetterSpacing = c.LetterSpacing ?? t.Style.LetterSpacing,
                        OriginX = c.OriginX ?? t.Style.OriginX,
                        FontSubstitution = c.Note ?? (c.Family == t.Style.FontFamily ? t.Style.FontSubstitution : null),
                    },
                }
                : t)],
        };
    }

    /// <summary>
    /// The run notes on the text's faces (FR-096): each control whose text is not identified (set in the closest bundled face),
    /// and each set in an installed face (drawn in its bundled fallback where that face is not installed).
    /// </summary>
    public static IEnumerable<string> Notes(SemanticUiModel model)
    {
        static string What(TextContent t) => t.Text is string s && s.Length > 0 ? $"\"{(s.Length > 40 ? s[..40] + "…" : s)}\"" : "text";
        foreach (IGrouping<ElementId, TextContent> sub in model.TextContent.Where(t => t.Style.FontSubstitution is not null).GroupBy(t => t.SemanticId).OrderBy(g => g.Key))
        {
            TextContent first = sub.First();
            yield return $"font substitution: {What(first)} ({sub.Key}) is set in {first.Style.FontFamily} {first.Style.FontWeight}: {first.Style.FontSubstitution}";
        }

        foreach (IGrouping<ElementId, TextContent> local in model.TextContent.Where(t => t.Style.FallbackFamily is not null).GroupBy(t => t.SemanticId).OrderBy(g => g.Key))
        {
            TextContent first = local.First();
            yield return $"installed font: {What(first)} ({local.Key}) is set in {first.Style.FontFamily} {first.Style.FontWeight}, installed on this machine; where it is not, {first.Style.FallbackFamily} draws it";
        }
    }
}
