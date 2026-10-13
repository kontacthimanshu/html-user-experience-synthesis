using System.Text.RegularExpressions;
using Uxc.Generation.Css;

namespace Uxc.Contract.Tests;

// Bootstrap-override correctness on the compiled goldens (tasks.md T138; FR-146/147; contracts/generated-output.md §4): every
// element emitted with a Bootstrap component class has colour, background, border, radius, padding, font and shadow written
// by uxc.css at a specificity Bootstrap's rules cannot beat — on its own per-element class, or, for the framework's elements
// inside one (a card's body, a check box's input, a table's cells), through that element's class. A drawn widget (a check
// box's input, a bar) may leave an unmeasured background, border or radius to Bootstrap's drawing.
public sealed partial class GeneratedOutputContractTests
{
    private const VisualProperty DrawnKeeps = VisualProperty.Background | VisualProperty.Border | VisualProperty.Radius;

    [GeneratedRegex("<(?<close>/?)(?<tag>[a-z][a-z0-9]*)(?<attrs>(?:\\s+[^\\s>=]+(?:=\"[^\"]*\")?)*)\\s*/?>")]
    private static partial Regex AnyTag();

    [GeneratedRegex("@media[^{]*\\{(?:[^{}]*\\{[^{}]*\\})*\\s*\\}")]
    private static partial Regex MediaBlock();

    [GeneratedRegex("(?<selector>[^{}/]+?)\\s*\\{(?<body>[^{}]*)\\}")]
    private static partial Regex CssRuleText();

    private static List<(string Selector, VisualProperty Writes)> VisualRules(string css)
    {
        string flat = MediaBlock().Replace(Regex.Replace(css, "/\\*.*?\\*/", string.Empty, RegexOptions.Singleline), string.Empty);
        return [.. CssRuleText().Matches(flat).Select(m => (m.Groups["selector"].Value.Trim(), m.Groups["body"].Value.Split(';')
            .Where(d => d.Contains(':', StringComparison.Ordinal)).Select(d => d[..d.IndexOf(':', StringComparison.Ordinal)].Trim())
            .Aggregate(VisualProperty.None, (all, p) => all | Group(p))))];
    }

    private static VisualProperty Group(string p) => p switch
    {
        "color" => VisualProperty.Colour,
        "background" or "background-color" or "background-image" => VisualProperty.Background,
        _ when p.Contains("radius", StringComparison.Ordinal) => VisualProperty.Radius,
        _ when p.StartsWith("border", StringComparison.Ordinal) => VisualProperty.Border,
        _ when p.StartsWith("padding", StringComparison.Ordinal) => VisualProperty.Padding,
        "font-size" or "font-weight" or "line-height" => VisualProperty.Font,
        "box-shadow" => VisualProperty.Shadow,
        _ => VisualProperty.None,
    };

    // Each element with a Bootstrap component class: its classes and the per-element class of it or its nearest ancestor.
    private static List<(string[] Classes, string? Own, string? Owner, string Tag)> Components(string html)
    {
        List<(string[], string?, string?, string)> found = [];
        Stack<(string Tag, string? Own)> open = new();
        foreach (Match m in AnyTag().Matches(html))
        {
            string tag = m.Groups["tag"].Value;
            if (m.Groups["close"].Value == "/")
            {
                while (open.Count > 0 && open.Pop().Tag != tag)
                {
                }

                continue;
            }

            string[] classes = (Attributes(m.Groups["attrs"].Value).GetValueOrDefault("class") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string? own = classes.FirstOrDefault(c => Regex.IsMatch(c, "^uxc-[a-z]+-\\d+$"));
            string? owner = open.FirstOrDefault(o => o.Own is not null).Own;
            if (BootstrapDefaultsTable.IsComponent(classes))
            {
                found.Add((classes, own, owner, tag));
            }

            if (!Uxc.Generation.Html.HtmlElement.VoidElements.Contains(tag))
            {
                open.Push((tag, own));
            }
        }

        return found;
    }

    private static int Classes(string compound) => compound.Count(ch => ch == '.');

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task Every_bootstrap_component_has_every_visual_group_written_at_a_winning_specificity(string golden)
    {
        Output o = await Compile(golden);
        List<(string Selector, VisualProperty Writes)> rules = VisualRules(o.Css);
        List<string> missing = [];
        foreach ((string[] classes, string? own, string? owner, string tag) in Components(o.Html))
        {
            int needed = BootstrapDefaultsTable.Specificity(classes);
            VisualProperty required = BootstrapDefaultsTable.Draws(classes) ? VisualProperty.All & ~DrawnKeeps : VisualProperty.All;
            VisualProperty written;
            if (own is not null)
            {
                // Its own rules: the class (repeated) alone, or the list box's .form-select-qualified selector; or the same for the
                // shared class of its pattern group, where consolidation moved what the members share (T168).
                string mine = string.Join('|', classes.Where(c => c == own || c.StartsWith("uxc-pattern-", StringComparison.Ordinal)).Select(Regex.Escape));
                written = rules.Where(r => Regex.IsMatch(r.Selector, $"^(\\.form-select)?(\\.({mine}))+$") && Classes(r.Selector) >= needed)
                    .Aggregate(VisualProperty.None, (all, r) => all | r.Writes);
            }
            else
            {
                // A part, through its owner: (.owner)+ [>] .part, the owner's classes plus the part's beating Bootstrap's.
                string part = classes.First(c => BootstrapDefaultsTable.IsComponent([c]));
                written = owner is null ? VisualProperty.None : rules
                    .Where(r => Regex.IsMatch(r.Selector, $"^(\\.{Regex.Escape(owner)})+ (> )?\\.{Regex.Escape(part)}$") && Classes(r.Selector) >= needed)
                    .Aggregate(VisualProperty.None, (all, r) => all | r.Writes);
            }

            if ((written & required) != required)
            {
                missing.Add($"<{tag} class=\"{string.Join(' ', classes)}\"> (owner {owner}): missing {required & ~written}");
            }

            if (classes.Contains("table") && own is not null)
            {
                VisualProperty cells = rules.Where(r => r.Selector == $".{own}.{own} > * > * > *").Aggregate(VisualProperty.None, (all, r) => all | r.Writes);
                if (cells != VisualProperty.All)
                {
                    missing.Add($"{own} cells: missing {VisualProperty.All & ~cells}");
                }
            }
        }

        Assert.True(missing.Count == 0, $"{golden}: Bootstrap defaults can show through: " + string.Join("; ", missing));
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task Every_bootstrap_class_on_the_page_is_in_the_defaults_table(string golden)
    {
        // Layout utilities (columns) set none of the groups; everything else the mapper emits must be listed.
        Output o = await Compile(golden);
        string[] unlisted = [.. o.Tags.SelectMany(t => t.Classes).Distinct(StringComparer.Ordinal)
            .Where(c => !c.StartsWith("uxc-", StringComparison.Ordinal) && c != "pxr-visual-region" && !Regex.IsMatch(c, "^col(-[a-z]+)?-\\d+$"))
            .Where(c => !BootstrapDefaultsTable.Classes.ContainsKey(c))];
        Assert.Empty(unlisted);
    }
}
