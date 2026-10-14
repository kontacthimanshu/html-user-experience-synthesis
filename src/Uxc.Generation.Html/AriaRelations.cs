using System.Text.RegularExpressions;
using Uxc.Core.Ids;
using Uxc.Semantic.Model;

namespace Uxc.Generation.Html;

/// <summary>
/// WAI-ARIA names, relations and states for the generated page (contracts/generated-output.md §5; FR-134–FR-139): a pass over
/// the finished document, after <see cref="ElementIds"/> gave every body element an id, so each reference it writes points
/// at an element that exists. It changes no rendering.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><b>Unnamed fields.</b> A form control (or a progress bar) that no <c>&lt;label for&gt;</c>, <c>aria-label</c> or
/// <c>aria-labelledby</c> names is labelled by the text element just before it (a check box, radio or switch by the text
/// just after its wrapper): <c>aria-labelledby</c>. A text that labels a field no longer describes any field
/// (<c>aria-describedby</c>): it is that field's name.</item>
/// <item><b>Required.</b> A field whose label ends with <c>*</c> gets <c>aria-required="true"</c>.</item>
/// <item><b>Landmarks and groups.</b> <c>nav</c>, <c>aside</c>, <c>section</c>, forms, dialogs, toolbars, tab lists and
/// tables are named by their first heading (<c>aria-labelledby</c>); a tab list or table without one, by a heading just before
/// it. A navigation, sidebar, dialog or toolbar with no heading gets a placeholder <c>aria-label</c> ("Navigation",
/// "Sidebar", "Dialog", "Toolbar", numbered when repeated) with <c>data-uxc-aria="todo"</c> for review.</item>
/// <item><b>Dialogs</b> are also described by their first text after the heading (<c>aria-describedby</c>).</item>
/// <item><b>Unnamed buttons, links and tabs</b> (no text, no name) are named after their Bootstrap Icons glyph
/// (<c>bi-x</c> → "Close"), else get a placeholder ("Button", "Link", "Tab 2") with <c>data-uxc-aria="todo"</c>.</item>
/// <item><b>Accordions.</b> Each header button controls its panel (<c>aria-controls</c>); the panel is a
/// <c>role="region"</c> labelled by its button.</item>
/// <item><b>Lists.</b> A <c>ul</c> or <c>ol</c> with no role gets <c>role="list"</c>: uxc.css removes list markers, and some
/// screen readers then stop announcing the list.</item>
/// <item><b>Disabled links</b> (links cannot be <c>disabled</c>) get <c>aria-disabled="true"</c>.</item>
/// </list>
/// Nothing here adds a role to a generic region or a tab stop to anything: only Confirmed semantics carry roles (§5), and
/// every interactive control stays in the Tab order (FR-137).
/// </remarks>
public static partial class AriaRelations
{
    /// <summary>The attribute marking a placeholder name for review.</summary>
    public const string ReviewAttribute = "data-uxc-aria";

    private static readonly HashSet<string> Fields = ["input", "select", "textarea"];

    private static readonly HashSet<string> Interactive = ["a", "button", "input", "select", "textarea", "label"];

    private static readonly HashSet<string> Headings = ["h1", "h2", "h3", "h4", "h5", "h6"];

    // Common Bootstrap Icons, by the name stripped of its -lg/-fill/-circle/-square variants.
    private static readonly Dictionary<string, string> IconNames = new(StringComparer.Ordinal)
    {
        ["x"] = "Close", ["list"] = "Menu", ["search"] = "Search", ["three-dots"] = "More", ["three-dots-vertical"] = "More",
        ["plus"] = "Add", ["dash"] = "Remove", ["trash"] = "Delete", ["trash3"] = "Delete", ["pencil"] = "Edit", ["gear"] = "Settings",
        ["bell"] = "Notifications", ["person"] = "Account", ["house"] = "Home", ["envelope"] = "Mail", ["heart"] = "Like",
        ["star"] = "Favourite", ["share"] = "Share", ["download"] = "Download", ["upload"] = "Upload", ["filter"] = "Filter",
        ["funnel"] = "Filter", ["check"] = "Confirm", ["check2"] = "Confirm", ["info"] = "Information", ["question"] = "Help",
        ["chevron-left"] = "Previous", ["chevron-right"] = "Next", ["arrow-left"] = "Back", ["arrow-right"] = "Forward",
        ["chevron-down"] = "Expand", ["chevron-up"] = "Collapse", ["eye"] = "Show", ["eye-slash"] = "Hide", ["calendar"] = "Calendar",
        ["box-arrow-right"] = "Sign out", ["cart"] = "Cart", ["printer"] = "Print", ["arrow-clockwise"] = "Refresh",
    };

    /// <summary><paramref name="document"/> with its ARIA names, relations and states.</summary>
    /// <param name="document">The <c>&lt;html&gt;</c> element, every body element with an id.</param>
    /// <param name="inputs">The model, and the semantic element of each per-element class.</param>
    public static HtmlElement Apply(HtmlElement document, AccessibilityInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(inputs);
        Pass pass = new(document, inputs);
        return document.Rebuild(document.Attributes, [.. document.Children.Select(c => c is HtmlElement { Name: "body" } body ? pass.Rewrite(body) : c)]);
    }

    /// <summary>An element's text: its text nodes, a line break as a space, trimmed.</summary>
    public static string TextOf(HtmlElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return Spaces().Replace(string.Concat(Texts(element)), " ").Trim();

        static IEnumerable<string> Texts(HtmlElement e)
        {
            foreach (HtmlNode child in e.Children)
            {
                if (child is HtmlText t)
                {
                    yield return t.Value;
                }
                else if (child is HtmlElement { Name: "br" })
                {
                    yield return " ";
                }
                else if (child is HtmlElement c)
                {
                    foreach (string s in Texts(c))
                    {
                        yield return s;
                    }
                }
            }
        }
    }

    private static string? Get(HtmlElement e, string name) => e.Attributes.FirstOrDefault(a => a.Name == name)?.Value;

    private static bool Has(HtmlElement e, string name) => e.Attributes.Any(a => a.Name == name);

    private static string[] Classes(HtmlElement e) => Get(e, "class")?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];

    private static IEnumerable<HtmlElement> Descendants(HtmlElement e)
    {
        foreach (HtmlElement child in e.Children.OfType<HtmlElement>())
        {
            yield return child;
            foreach (HtmlElement d in Descendants(child))
            {
                yield return d;
            }
        }
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"-(lg|sm|fill|circle|square|octagon)(?=-|$)")]
    private static partial Regex IconVariant();

    // Plans every change on the original tree (keyed by element), then rebuilds it once.
    private sealed class Pass
    {
        private readonly AccessibilityInputs _in;
        private readonly Dictionary<ElementId, SemanticControl> _controls;
        private readonly Dictionary<string, string> _labelFor = new(StringComparer.Ordinal);   // control id → its <label>'s text
        private readonly Dictionary<string, int> _placeholders = new(StringComparer.Ordinal);
        private readonly Dictionary<HtmlElement, List<HtmlAttribute>> _changes = new(ReferenceEqualityComparer.Instance);

        public Pass(HtmlElement document, AccessibilityInputs inputs)
        {
            _in = inputs;
            _controls = inputs.Model.Controls.ToDictionary(c => c.Id);
            foreach (HtmlElement label in Descendants(document).Where(e => e.Name == "label"))
            {
                if (Get(label, "for") is string target)
                {
                    _labelFor.TryAdd(target, TextOf(label));
                }
            }
        }

        public HtmlElement Rewrite(HtmlElement body)
        {
            Plan(body);
            _labels.UnionWith(_changes.Values.SelectMany(l => l).Where(a => a.Name == "aria-labelledby" && a.Value is not null).SelectMany(a => a.Value!.Split(' ')));
            return Build(body);
        }

        // The texts a field is now labelled by: they no longer describe another field.
        private readonly HashSet<string> _labels = new(StringComparer.Ordinal);

        private void Plan(HtmlElement e)
        {
            Name(e);
            States(e);
            List<HtmlElement> kids = [.. e.Children.OfType<HtmlElement>()];
            for (int i = 0; i < kids.Count; i++)
            {
                Labelled(kids, i);
                Preceded(kids, i);
            }

            Accordion(e, kids);
            foreach (HtmlElement kid in kids)
            {
                Plan(kid);
            }
        }

        private HtmlElement Build(HtmlElement e)
        {
            if (e.Name == "script")
            {
                return e;   // the vendored bundle stays as the document builder made it
            }

            List<HtmlAttribute> attributes = [.. e.Attributes];
            foreach (HtmlAttribute a in _changes.GetValueOrDefault(e) ?? [])
            {
                attributes.RemoveAll(x => x.Name == a.Name);
                if (a.Value is not null)   // a null value removes the attribute
                {
                    attributes.Add(a);
                }
            }

            // A text that labels a field is that field's name, not another field's description.
            int described = attributes.FindIndex(a => a.Name == "aria-describedby");
            if (described >= 0 && _labels.Count > 0 && Fields.Contains(e.Name))
            {
                string rest = string.Join(' ', attributes[described].Value!.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(d => !_labels.Contains(d)));
                if (rest.Length == 0)
                {
                    attributes.RemoveAt(described);
                }
                else
                {
                    attributes[described] = new HtmlAttribute("aria-describedby", rest);
                }
            }

            return e.Rebuild(attributes, [.. e.Children.Select(c => c is HtmlElement child ? Build(child) : c)]);
        }

        private void Set(HtmlElement e, string name, string? value)
        {
            if (!_changes.TryGetValue(e, out List<HtmlAttribute>? list))
            {
                _changes[e] = list = [];
            }

            list.RemoveAll(a => a.Name == name);
            list.Add(new HtmlAttribute(name, value));
        }

        // Whether the element has the attribute, as planned so far.
        private bool Planned(HtmlElement e, string name) =>
            _changes.TryGetValue(e, out List<HtmlAttribute>? list) && list.FirstOrDefault(a => a.Name == name) is HtmlAttribute a ? a.Value is not null : Has(e, name);

        private bool Named(HtmlElement e) => Planned(e, "aria-label") || Planned(e, "aria-labelledby");

        // A field nothing names, labelled by its neighbouring text: the element before it, or after a check box's wrapper.
        private void Labelled(List<HtmlElement> kids, int i)
        {
            HtmlElement kid = kids[i];
            bool choice = Classes(kid).Contains("form-check");
            HtmlElement? field = choice ? kid.Children.OfType<HtmlElement>().FirstOrDefault(e => e.Name == "input") : kid;
            if (field is null || !Unnamed(field))
            {
                return;
            }

            HtmlElement? text = choice ? (i + 1 < kids.Count ? kids[i + 1] : null) : (i > 0 ? kids[i - 1] : null);
            if (text is null || Get(text, "id") is not string by || !Labelling(text))
            {
                return;
            }

            Set(field, "aria-labelledby", by);
            if (Get(field, "aria-describedby") is string described)
            {
                string rest = string.Join(' ', described.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(d => d != by));
                Set(field, "aria-describedby", rest.Length > 0 ? rest : null);
            }

            if (Required(TextOf(text)) && !Has(field, "aria-required"))
            {
                Set(field, "aria-required", "true");
            }
        }

        private bool Unnamed(HtmlElement e)
        {
            bool control = (Fields.Contains(e.Name) && Get(e, "type") is not ("hidden" or "button" or "submit" or "reset"))
                || Get(e, "role") is "progressbar" or "slider" or "meter";
            return control && !Named(e) && !(Get(e, "id") is string id && _labelFor.ContainsKey(id));
        }

        // A tab list or table with no heading of its own, named by a heading just before it.
        private void Preceded(List<HtmlElement> kids, int i)
        {
            HtmlElement k = kids[i];
            if (i == 0 || !(k.Name == "table" || Get(k, "role") == "tablist") || Named(k) || Own(k).Any(d => Headings.Contains(d.Name)))
            {
                return;
            }

            HtmlElement before = kids[i - 1];
            if (Headings.Contains(before.Name) && Get(before, "id") is string h && TextOf(before).Length > 0)
            {
                Set(k, "aria-labelledby", h);
            }
        }

        // Plain text that can name a field: has text, holds nothing interactive, is not hidden.
        private static bool Labelling(HtmlElement e) =>
            !Interactive.Contains(e.Name) && TextOf(e).Length > 0 && !Descendants(e).Any(d => Interactive.Contains(d.Name)) && !Has(e, "aria-hidden");

        private static bool Required(string label) => label.EndsWith('*');

        // An accordion item: its header button controls the panel after the header, which is a region the button labels.
        private void Accordion(HtmlElement e, List<HtmlElement> kids)
        {
            if (!Classes(e).Contains("accordion-item") || kids.Count < 2)
            {
                return;
            }

            HtmlElement? button = Descendants(kids[0]).FirstOrDefault(d => Classes(d).Contains("accordion-button"));
            HtmlElement panel = kids[1];
            if (button is null || Get(button, "id") is not string b || Get(panel, "id") is not string p || !Classes(panel).Contains("accordion-collapse"))
            {
                return;
            }

            Set(button, "aria-controls", p);
            Set(panel, "role", "region");
            Set(panel, "aria-labelledby", b);
        }

        private void Name(HtmlElement e)
        {
            if (Named(e))
            {
                return;
            }

            string? role = Get(e, "role");
            string? group = e.Name switch
            {
                "nav" => "Navigation",
                "aside" => "Sidebar",
                "section" or "form" or "table" => string.Empty,
                _ => role switch
                {
                    "dialog" or "alertdialog" => "Dialog",
                    "toolbar" => "Toolbar",
                    "form" or "tablist" => string.Empty,
                    _ => null,
                },
            };
            if (group is not null)
            {
                Group(e, group, role);
                return;
            }

            if ((e.Name is "button" or "a" || role == "tab") && TextOf(e).Length == 0 && !Has(e, "title")
                && !Descendants(e).Any(d => d.Name == "img" && Get(d, "alt") is { Length: > 0 }))
            {
                string? icon = Descendants(e).Prepend(e).SelectMany(Classes).FirstOrDefault(c => c.StartsWith("bi-", StringComparison.Ordinal));
                if (icon is not null)
                {
                    Set(e, "aria-label", IconName(icon[3..]));
                }
                else
                {
                    Set(e, "aria-label", Placeholder(role == "tab" ? "Tab" : e.Name == "a" ? "Link" : "Button", numberFirst: role == "tab"));
                    Set(e, ReviewAttribute, "todo");
                }
            }
        }

        // A landmark or group: its first heading names it, and a dialog's first text after that heading describes it; else
        // the placeholder, for review.
        private void Group(HtmlElement e, string placeholder, string? role)
        {
            HtmlElement? heading = Own(e).FirstOrDefault(d => Headings.Contains(d.Name) && Has(d, "id") && TextOf(d).Length > 0);
            if (heading is not null)
            {
                Set(e, "aria-labelledby", Get(heading, "id")!);
                if (role is "dialog" or "alertdialog" && !Has(e, "aria-describedby"))
                {
                    HtmlElement? text = Own(e).SkipWhile(d => !ReferenceEquals(d, heading)).Skip(1)
                        .FirstOrDefault(d => d.Name is "p" or "div" or "span" && Has(d, "id") && d.Children.OfType<HtmlText>().Any(t => t.Value.Trim().Length > 0) && Labelling(d));
                    if (text is not null)
                    {
                        Set(e, "aria-describedby", Get(text, "id")!);
                    }
                }

                return;
            }

            if (placeholder.Length > 0)
            {
                Set(e, "aria-label", Placeholder(placeholder, numberFirst: false));
                Set(e, ReviewAttribute, "todo");
            }
        }

        // The element's descendants, not those inside a nested landmark, dialog, tab list or table (they name themselves).
        private static IEnumerable<HtmlElement> Own(HtmlElement e)
        {
            foreach (HtmlElement child in e.Children.OfType<HtmlElement>())
            {
                yield return child;
                if (child.Name is "nav" or "aside" or "section" or "form" or "table" || Get(child, "role") is "dialog" or "alertdialog" or "toolbar" or "tablist" or "form")
                {
                    continue;
                }

                foreach (HtmlElement d in Own(child))
                {
                    yield return d;
                }
            }
        }

        // "Navigation", then "Navigation 2"; tabs are numbered from the first ("Tab 1").
        private string Placeholder(string name, bool numberFirst)
        {
            int n = _placeholders[name] = _placeholders.GetValueOrDefault(name) + 1;
            return n > 1 || numberFirst ? $"{name} {n}" : name;
        }

        private static string IconName(string glyph)
        {
            string stem = IconVariant().Replace(glyph, string.Empty);
            if (IconNames.TryGetValue(stem, out string? name))
            {
                return name;
            }

            string words = stem.Replace('-', ' ');
            return words.Length == 0 ? "Button" : char.ToUpperInvariant(words[0]) + words[1..];
        }

        private void States(HtmlElement e)
        {
            if (e.Name is "ul" or "ol" && !Has(e, "role"))
            {
                Set(e, "role", "list");
            }

            if (Get(e, "id") is string id && _labelFor.TryGetValue(id, out string? label) && Required(label) && !Has(e, "aria-required"))
            {
                Set(e, "aria-required", "true");
            }

            if (e.Name == "a" && Semantic(e) is SemanticControl c && c.State.Flags.HasFlag(ControlStateFlags.Disabled) && !Has(e, "aria-disabled"))
            {
                Set(e, "aria-disabled", "true");
            }
        }

        private SemanticControl? Semantic(HtmlElement e) =>
            Classes(e).Select(c => _in.ElementOfClass.TryGetValue(c, out ElementId id) ? _controls.GetValueOrDefault(id) : null).FirstOrDefault(c => c is not null);
    }
}
