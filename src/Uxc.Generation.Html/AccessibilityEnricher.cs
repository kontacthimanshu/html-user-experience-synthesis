using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Semantic.Model;

namespace Uxc.Generation.Html;

/// <summary>What the enricher reads besides the markup.</summary>
/// <param name="Model">The Semantic UI Model.</param>
/// <param name="ElementOfClass">Each generated element's per-element class and the semantic element it stands for.</param>
/// <param name="IdOf">The HTML id of a semantic element (the generator's own, so links resolve).</param>
public sealed record AccessibilityInputs(SemanticUiModel Model, IReadOnlyDictionary<string, ElementId> ElementOfClass, Func<ElementId, string> IdOf);

/// <summary>
/// Accessibility enrichment of the generated markup (tasks.md T135; contracts/generated-output.md §5; FR-134–FR-139), a pass
/// over the mapped body that changes no rendering.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>Form relations.</b> A field with help text or a validation message (FR-104–FR-106) is described by them:
/// <c>aria-describedby</c> names their ids, and they get those ids. (Labels are already <c>&lt;label for&gt;</c> by the
/// mapper; every form control has its id.)</item>
/// <item><b>Placeholders.</b> A text-entry field no label names, whose text is a placeholder hint, gets that text as its
/// <c>aria-label</c>.</item>
/// <item><b>Roles.</b> ARIA roles and tab stops stay on Confirmed semantics only: a generic region (<c>pxr-visual-region</c>)
/// loses any <c>role</c> or <c>tabindex</c>, so nothing looks operable that is not.</item>
/// <item><b>Decorative text</b> gets <c>aria-hidden="true"</c> (FR-216).</item>
/// <item><b>Images.</b> Meaningful media — an Image or an Avatar — gets a non-empty <c>alt</c>: the text of a caption
/// directly below it (a paragraph or label within 24 px, overlapping half its width), else <see cref="ImageAlt"/> or
/// <see cref="AvatarAlt"/>, with <c>data-uxc-alt="todo"</c> for review. Anything else — decorative, or not classified as
/// media — gets <c>alt=""</c> (FR-138).</item>
/// </list>
/// </remarks>
public static class AccessibilityEnricher
{
    /// <summary>The placeholder alt text of a meaningful image without a caption.</summary>
    public const string ImageAlt = "Image";

    /// <summary>The placeholder alt text of an avatar.</summary>
    public const string AvatarAlt = "Avatar";

    /// <summary>The class of generic regions.</summary>
    public const string GenericRegion = "pxr-visual-region";

    /// <summary>The largest gap, in px, between an image and the caption below it.</summary>
    public const int CaptionGap = 24;

    private static readonly HashSet<ControlType> TextEntry = [ControlType.TextInput, ControlType.PasswordInput, ControlType.NumericInput, ControlType.SearchInput, ControlType.TextArea];

    /// <summary>The body with its accessibility metadata.</summary>
    public static IReadOnlyList<HtmlNode> Enrich(IReadOnlyList<HtmlNode> body, AccessibilityInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(inputs);
        Pass pass = new(inputs);
        return [.. body.Select(pass.Rewrite)];
    }

    private sealed class Pass
    {
        private readonly AccessibilityInputs _in;
        private readonly Dictionary<ElementId, SemanticControl> _controls;
        private readonly HashSet<ElementId> _labelled;
        private readonly Dictionary<ElementId, ElementId[]> _describedBy = [];
        private readonly HashSet<ElementId> _needsId = [];

        public Pass(AccessibilityInputs inputs)
        {
            _in = inputs;
            _controls = inputs.Model.Controls.ToDictionary(c => c.Id);
            _labelled = [.. inputs.Model.Controls.Where(c => c.LabelFor is not null).Select(c => c.LabelFor!.Value)];
            foreach (SemanticControl c in inputs.Model.Controls)
            {
                ElementId[] by = [.. new[] { c.Relations.HelpText, c.Relations.ValidationMessage }.Where(id => id is not null).Select(id => id!.Value)];
                if (by.Length > 0)
                {
                    _describedBy[c.Id] = by;
                    _needsId.UnionWith(by);
                }
            }
        }

        public HtmlNode Rewrite(HtmlNode node)
        {
            if (node is not HtmlElement element)
            {
                return node;
            }

            List<HtmlAttribute> attributes = [.. element.Attributes];
            string[] classes = Get(attributes, "class")?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
            ElementId? sem = classes.Select(c => _in.ElementOfClass.TryGetValue(c, out ElementId id) ? (ElementId?)id : null).FirstOrDefault(id => id is not null);
            SemanticControl? control = sem is ElementId s ? _controls.GetValueOrDefault(s) : null;

            if (classes.Contains(GenericRegion))
            {
                attributes.RemoveAll(a => a.Name is "role" or "tabindex");   // no false affordances
            }

            if (control is not null)
            {
                Control(element, control, attributes);
            }

            if (sem is ElementId target && _needsId.Contains(target) && Get(attributes, "id") is null)
            {
                attributes.Add(new HtmlAttribute("id", _in.IdOf(target)));
            }

            return element.Rebuild(attributes, [.. element.Children.Select(Rewrite)]);
        }

        private void Control(HtmlElement element, SemanticControl control, List<HtmlAttribute> attributes)
        {
            if (control.Type == ControlType.DecorativeText)
            {
                Set(attributes, "aria-hidden", "true");
            }

            if (element.Name == "img")
            {
                Image(control, attributes);
                return;
            }

            if (element.Name is not ("input" or "textarea" or "select"))
            {
                return;
            }

            if (_describedBy.TryGetValue(control.Id, out ElementId[]? by))
            {
                Set(attributes, "aria-describedby", string.Join(' ', by.Select(_in.IdOf)));
            }

            if (TextEntry.Contains(control.Type) && !_labelled.Contains(control.Id) && control.State.Flags.HasFlag(ControlStateFlags.Placeholder)
                && control.TextRecognized && !string.IsNullOrWhiteSpace(control.Text) && Get(attributes, "aria-label") is null)
            {
                attributes.Add(new HtmlAttribute("aria-label", control.Text.Split('\n')[0]));
            }
        }

        // Meaningful media: its caption, else its type's placeholder, for review. Anything else is decorative here.
        private void Image(SemanticControl control, List<HtmlAttribute> attributes)
        {
            attributes.RemoveAll(a => a.Name is "alt" or "data-uxc-alt");
            if (control.Type is not (ControlType.Image or ControlType.Avatar))
            {
                attributes.Add(new HtmlAttribute("alt", string.Empty));
                return;
            }

            string alt = Caption(control) ?? (control.Type == ControlType.Avatar ? AvatarAlt : ImageAlt);
            attributes.Add(new HtmlAttribute("alt", alt));
            attributes.Add(new HtmlAttribute("data-uxc-alt", "todo"));
        }

        // A recognised paragraph or label just below the image, overlapping at least half its width.
        private string? Caption(SemanticControl image)
        {
            if (image.SourceGeometry is not Box b)
            {
                return null;
            }

            return _in.Model.Controls
                .Where(c => c.Type is ControlType.Paragraph or ControlType.Label && c.TextRecognized && !string.IsNullOrWhiteSpace(c.Text)
                    && c.Confidence.State == ConfidenceState.Confirmed && c.SourceGeometry is Box t
                    && t.Y >= b.Bottom && t.Y - b.Bottom <= CaptionGap
                    && Math.Min(t.Right, b.Right) - Math.Max(t.X, b.X) >= b.Width / 2.0)
                .OrderBy(c => c.SourceGeometry!.Value.Y).Select(c => c.Text!.Split('\n')[0]).FirstOrDefault();
        }

        private static string? Get(List<HtmlAttribute> attributes, string name) => attributes.FirstOrDefault(a => a.Name == name)?.Value;

        private static void Set(List<HtmlAttribute> attributes, string name, string value)
        {
            attributes.RemoveAll(a => a.Name == name);
            attributes.Add(new HtmlAttribute(name, value));
        }
    }
}
