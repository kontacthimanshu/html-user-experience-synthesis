using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Semantic.Model;
using Uxc.Vom;

namespace Uxc.Semantic.Forms;

/// <summary>The form relations of one page: label links and each field's relations to the text and controls around it.</summary>
/// <param name="Labels">Label → field links, in label id order (FR-104).</param>
/// <param name="Relations">Each related field's relations, by the field's semantic id (FR-105).</param>
public sealed record FormStructure(IReadOnlyList<LabelLink> Labels, IReadOnlyDictionary<ElementId, ControlRelations> Relations);

/// <summary>What the form structure is inferred from.</summary>
/// <param name="Vom">The VOM (bounds of every element).</param>
/// <param name="Controls">The semantic controls, text included.</param>
/// <param name="Containers">The semantic containers (an input-group add-on holding its text is one), the page excluded or not.</param>
/// <param name="Blockers">Boxes a label may not reach across (headings, other fields).</param>
/// <param name="Pixels">The source pixels (for a text's ink colour), if available.</param>
public sealed record FormInputs(Uxc.Vom.Vom Vom, IReadOnlyList<SemanticControl> Controls, IReadOnlyList<SemanticContainer> Containers, IReadOnlyList<Box> Blockers, PixelMatrix? Pixels);

/// <summary>
/// Infers form structure from the spatial arrangement of the semantic controls (tasks.md T115; FR-104–FR-106): label→field,
/// field→help text, field→validation message, prefixes and suffixes, and attached buttons. Only reliable relations are recorded:
/// each one needs a single candidate in its place, and a text serves one relation at most.
/// </summary>
/// <remarks>
/// <para>
/// <b>Labels</b> (FR-104, US1): a <see cref="ControlType.Label"/> directly above a text-entry field (gap at most
/// <see cref="LabelGapFactor"/> × the label's height, left edges within the alignment tolerance) or directly to its left
/// (vertically centred on it), with no heading or other field between them; pairs are taken nearest first, each label and
/// field once.
/// </para>
/// <para>
/// <b>Help text and validation messages</b> (FR-105): a text (of whatever type: a red message may read as a link) that is no
/// label, directly under a field (its top at most 1.5 ×
/// its height below the field, left edges within the alignment tolerance) and under no other field; red or green ink (CIE a*
/// beyond ±20 and dominant over b*) makes it the field's validation message, any other its help text.
/// </para>
/// <para>
/// <b>Prefixes, suffixes and attached buttons</b> (FR-105): an element touching the field (within two device px) on its left
/// or right and spanning at least 80 % of its height: a <see cref="ControlType.Button"/> is the attached button, anything else
/// (an add-on box, a text, an icon) the prefix (left) or suffix (right).
/// </para>
/// <para>Fields are the field-like controls (<see cref="Fields"/>). Deterministic: candidates are taken in fixed orders.</para>
/// </remarks>
public sealed class FormStructureInferrer
{
    /// <summary>The farthest a label may sit from its field, in label heights.</summary>
    public const double LabelGapFactor = 3;

    /// <summary>The control types a label can name (the text-entry family, US1).</summary>
    public static IReadOnlySet<ControlType> Labellable { get; } = new HashSet<ControlType>
    {
        ControlType.TextInput, ControlType.PasswordInput, ControlType.NumericInput, ControlType.SearchInput, ControlType.TextArea,
    };

    /// <summary>The field-like controls that help text, messages, add-ons and buttons attach to.</summary>
    public static IReadOnlySet<ControlType> Fields { get; } = new HashSet<ControlType>
    {
        ControlType.TextInput, ControlType.PasswordInput, ControlType.NumericInput, ControlType.SearchInput, ControlType.TextArea,
        ControlType.Select, ControlType.ListBox, ControlType.Checkbox, ControlType.RadioButton, ControlType.Toggle, ControlType.Slider,
    };

    /// <summary>Infers the form structure of <paramref name="inputs"/>.</summary>
    public FormStructure Infer(FormInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        List<LabelLink> labels = Labels(inputs);
        HashSet<ElementId> labelIds = [.. labels.Select(l => l.LabelId)];
        Uxc.Vom.Vom vom = inputs.Vom;
        SemanticControl[] fields = [.. inputs.Controls.Where(c => Fields.Contains(c.Type)).OrderBy(c => c.Id)];
        Dictionary<ElementId, ControlRelations> relations = [];
        void Set(SemanticControl field, Func<ControlRelations, ControlRelations> change) =>
            relations[field.Id] = change(relations.GetValueOrDefault(field.Id) ?? ControlRelations.None);

        // Help text and validation messages: a text under exactly one field, nearest field first.
        SemanticControl[] texts = [.. inputs.Controls.Where(c => !labelIds.Contains(c.Id) && IsText(vom[c.VomId])).OrderBy(c => c.Id)];
        HashSet<ElementId> usedText = [];
        foreach (SemanticControl field in fields)
        {
            Box f = vom[field.VomId].Bounds;
            SemanticControl[] under = [.. texts.Where(t => !usedText.Contains(t.Id) && Under(vom[t.VomId].Bounds, f, vom.ScaleFactor))
                .Where(t => !fields.Any(o => o.Id != field.Id && Under(vom[t.VomId].Bounds, vom[o.VomId].Bounds, vom.ScaleFactor)))];
            if (under.Length != 1)
            {
                continue;   // none, or more than one: not reliable
            }

            SemanticControl text = under[0];
            usedText.Add(text.Id);
            bool message = Ink(vom[text.VomId].Bounds, inputs.Pixels) is Color ink && Signal(ink);
            Set(field, r => message ? r with { ValidationMessage = text.Id } : r with { HelpText = text.Id });
        }

        // Prefixes, suffixes and attached buttons: one element (a control, or an add-on box holding its text) touching each side
        // across the field's height.
        (ElementId Id, ElementId VomId, bool Button)[] parts =
        [
            .. inputs.Controls.Where(c => !labelIds.Contains(c.Id) && !usedText.Contains(c.Id)).Select(c => (c.Id, c.VomId, c.Type == ControlType.Button)),
            .. inputs.Containers.Where(c => c.VomId is ElementId v && v != vom.Root.Id).Select(c => (c.Id, c.VomId!.Value, false)),
        ];
        foreach (SemanticControl field in fields)
        {
            Box f = vom[field.VomId].Bounds;
            foreach (bool left in new[] { true, false })
            {
                (ElementId Id, ElementId VomId, bool Button)[] touching = [.. parts.Where(p => p.Id != field.Id && Touches(vom[p.VomId].Bounds, f, left, vom.ScaleFactor))];
                if (touching.Length != 1)
                {
                    continue;
                }

                (ElementId id, _, bool button) = touching[0];
                Set(field, r => button ? r with { AttachedButton = id } : left ? r with { Prefix = id } : r with { Suffix = id });
            }
        }

        return new FormStructure(labels, relations);
    }

    private static bool IsText(VomElement e) => e.PrimitiveType == Uxc.Primitives.Shapes.PrimitiveType.TextRegion;

    // A text right under a field: its top at most 1.5 × its height below the field's bottom, left edges aligned.
    private static bool Under(Box t, Box f, double sf) =>
        t.Y >= f.Bottom - sf && t.Y - f.Bottom <= 1.5 * t.Height && Math.Abs(t.X - f.X) <= Math.Max(2 * t.Height, 8 * sf);

    // An element touching the field's left (or right) edge within two device px, across at least 80 % of its height.
    private static bool Touches(Box p, Box f, bool left, double sf)
    {
        int gap = left ? f.X - p.Right : p.X - f.Right;
        int overlap = Math.Min(p.Bottom, f.Bottom) - Math.Max(p.Y, f.Y);
        return gap >= -sf && gap <= 2 * sf && overlap >= 0.8 * f.Height;
    }

    // The ink of a text: its colour farthest from white (a text's core; anti-aliasing fringes are paler).
    private static Color? Ink(Box b, PixelMatrix? m)
    {
        if (m is null)
        {
            return null;
        }

        Color? best = null;
        double far = 0;
        Lab white = new Color(255, 255, 255).ToLab();
        for (int y = Math.Max(0, b.Y); y < Math.Min(m.Height, b.Bottom); y++)
        {
            for (int x = Math.Max(0, b.X); x < Math.Min(m.Width, b.Right); x++)
            {
                Rgba p = m[x, y];
                Color k = new(p.R, p.G, p.B);
                double d = DeltaE.Ciede2000(k.ToLab(), white);
                if (d > far)
                {
                    (far, best) = (d, k);
                }
            }
        }

        return best;
    }

    // A validation colour: red or green (a* beyond ±20 and dominant over b*).
    private static bool Signal(Color c)
    {
        Lab lab = c.ToLab();
        return Math.Abs(lab.A) > 20 && Math.Abs(lab.A) > Math.Abs(lab.B);
    }

    // Label → field links (FR-104): above or left, unblocked, nearest first, each label and field once.
    private static List<LabelLink> Labels(FormInputs inputs)
    {
        Uxc.Vom.Vom vom = inputs.Vom;
        SemanticControl[] labels = [.. inputs.Controls.Where(c => c.Type == ControlType.Label)];
        SemanticControl[] fields = [.. inputs.Controls.Where(c => Labellable.Contains(c.Type))];
        List<(double Distance, SemanticControl Label, SemanticControl Field)> pairs = [];
        foreach (SemanticControl label in labels)
        {
            Box l = vom[label.VomId].Bounds;
            double tolerance = Math.Max(2 * l.Height, 8 * vom.ScaleFactor), maxGap = LabelGapFactor * l.Height;
            foreach (SemanticControl field in fields)
            {
                Box f = vom[field.VomId].Bounds;
                int above = f.Y - l.Bottom, left = f.X - l.Right;
                Box between;
                if (above >= 0 && above <= maxGap && Math.Abs(l.X - f.X) <= tolerance)
                {
                    between = new Box(Math.Min(l.X, f.X), l.Bottom, Math.Max(l.Right, f.Right) - Math.Min(l.X, f.X), above);
                }
                else if (left >= 0 && left <= maxGap && Math.Abs((l.Y + (l.Height / 2.0)) - (f.Y + (f.Height / 2.0))) <= f.Height / 2.0)
                {
                    between = new Box(l.Right, Math.Min(l.Y, f.Y), left, Math.Max(l.Bottom, f.Bottom) - Math.Min(l.Y, f.Y));
                }
                else
                {
                    continue;
                }

                bool blocked = inputs.Blockers.Any(b => b != l && b != f && between.Width > 0 && between.Height > 0 && between.Intersect(b) is not null);
                if (!blocked)
                {
                    pairs.Add((Math.Max(above, left), label, field));
                }
            }
        }

        List<LabelLink> links = [];
        HashSet<ElementId> usedLabels = [], usedFields = [];
        foreach ((_, SemanticControl label, SemanticControl field) in pairs.OrderBy(p => p.Distance).ThenBy(p => p.Label.Id).ThenBy(p => p.Field.Id))
        {
            if (!usedLabels.Contains(label.Id) && !usedFields.Contains(field.Id))
            {
                usedLabels.Add(label.Id);
                usedFields.Add(field.Id);
                links.Add(new LabelLink(label.Id, field.Id));
            }
        }

        return [.. links.OrderBy(l => l.LabelId)];
    }
}
