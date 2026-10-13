using Uxc.Core.Ids;
using Uxc.Grammar.Features;
using Uxc.Grammar.Features.Text;
using Uxc.Semantic.Model;

namespace Uxc.Semantic.Text;

/// <summary>
/// The dismiss glyphs of tags and status labels (tasks.md T191; FR-213, data-model §8): a chip's × is a separate interactive
/// button, its text stays non-interactive. Run on the built controls.
/// </summary>
/// <remarks>
/// For each Tag or StatusLabel, the controls drawn inside its element (VOM descendants) in its right 40 %, carrying no text,
/// whose own pixels are a × (the grammar's <c>dismissGlyph</c> feature, at least 0.5): the most ×-like becomes an icon-only
/// Button and the tag's <see cref="ControlRelations.Dismiss"/>. The grammar classifies the glyph region by itself, where a
/// small × holding marks reads like a tiny tag; only its place in the chip tells what it is.
/// </remarks>
public static class DismissAffordances
{
    /// <summary>The ×-likeness from which a glyph inside a tag is its dismiss button.</summary>
    public const double MinDismiss = 0.5;

    private static readonly DismissGlyphFeature Glyph = new();

    /// <summary>The controls with each dismissible tag linked to its dismiss button, which is retyped as an icon-only Button.</summary>
    public static IReadOnlyList<SemanticControl> Link(IReadOnlyList<SemanticControl> controls, InferenceContext context)
    {
        ArgumentNullException.ThrowIfNull(controls);
        ArgumentNullException.ThrowIfNull(context);
        Uxc.Vom.Vom vom = context.Vom;
        Dictionary<ElementId, ElementId> dismissOf = [];   // glyph → tag
        Dictionary<ElementId, ElementId> dismissFor = [];  // tag → glyph
        foreach (SemanticControl tag in controls.Where(c => c.Type is ControlType.Tag or ControlType.StatusLabel).OrderBy(c => c.Id))
        {
            Uxc.Core.Geometry.Box box = vom[tag.VomId].Bounds;
            SemanticControl? glyph = controls
                .Where(c => c.Id != tag.Id && !dismissOf.ContainsKey(c.Id) && !dismissFor.ContainsKey(c.Id) && string.IsNullOrEmpty(c.Text)
                    && vom.IsDescendantOf(c.VomId, tag.VomId)
                    && vom[c.VomId].Bounds.X + (vom[c.VomId].Bounds.Width / 2.0) >= box.X + (0.6 * box.Width))
                .Select(c => (Control: c, Value: Glyph.Evaluate(vom[c.VomId], context, FeatureParameters.Empty).Value))
                .Where(x => x.Value >= MinDismiss)
                .OrderByDescending(x => x.Value).ThenBy(x => x.Control.Id)
                .Select(x => x.Control).FirstOrDefault();
            if (glyph is not null)
            {
                dismissOf[glyph.Id] = tag.Id;
                dismissFor[tag.Id] = glyph.Id;
            }
        }

        return [.. controls.Select(c => dismissFor.TryGetValue(c.Id, out ElementId glyph)
            ? c with { Relations = c.Relations with { Dismiss = glyph } }
            : dismissOf.ContainsKey(c.Id)
                ? c with { Type = ControlType.Button, Variant = ControlVariant.IconOnly, Interactive = true, TextEffects = Uxc.Text.Effects.TextEffectSet.None }
                : c)];
    }
}
