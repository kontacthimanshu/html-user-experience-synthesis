using System.Text.RegularExpressions;
using Uxc.Testing;

namespace Uxc.Generation.Css.Tests;

// BootstrapDefaultsTable (tasks.md T138; FR-146/147) re-derived from the vendored bootstrap.min.css: for each class, the
// groups set by the rules whose subject carries it (static states only; selectors naming a class the mapper never emits
// cannot match and are skipped) and the specificity a later uxc.css rule needs to beat them.
public sealed partial class BootstrapDefaultsTableTests
{
    // The class combinations one generated element carries (BootstrapMapper): a selector's subject must fit in one.
    private static readonly string[][] Elements =
    [
        ["nav-link", "active"], ["accordion-button", "collapsed"], ["accordion-collapse", "collapse", "show"], ["breadcrumb-item", "active"],
        ["page-item", "active"], ["form-check", "form-switch"], ["row"], ["d-flex", "flex-wrap"],
    ];

    private static readonly (VisualProperty Group, Func<string, bool> Sets)[] Groups =
    [
        (VisualProperty.Colour, p => p == "color"),
        (VisualProperty.Background, p => p is "background" or "background-color" or "background-image"),
        (VisualProperty.Border, p => (p == "border" || p.StartsWith("border-", StringComparison.Ordinal)) && !p.Contains("radius", StringComparison.Ordinal)),
        (VisualProperty.Radius, p => p.Contains("radius", StringComparison.Ordinal)),
        (VisualProperty.Padding, p => p.StartsWith("padding", StringComparison.Ordinal)),
        (VisualProperty.Font, p => p is "font" or "font-size" or "font-weight" or "font-family" or "line-height"),
        (VisualProperty.Shadow, p => p == "box-shadow"),
    ];

    private static readonly Lazy<List<(string Selector, VisualProperty Sets)>> Rules = new(() =>
    {
        string css = Comment().Replace(File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "vendor", "bootstrap", "bootstrap.min.css")), string.Empty);
        List<(string, VisualProperty)> rules = [];
        Walk(css, rules);
        return rules;
    });

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    // Interaction states, validation, pseudo-elements and the dark theme never apply to the static generated page.
    [GeneratedRegex(@":(hover|focus|focus-visible|focus-within|active|disabled|valid|invalid)\b|::|:(before|after|placeholder)|\[disabled\]|\.is-|\.was-validated|data-bs-theme|\.disabled")]
    private static partial Regex Interactive();

    [GeneratedRegex(@"\.([a-zA-Z_-][\w-]*)")]
    private static partial Regex ClassName();

    [GeneratedRegex(@":not\(([^()]*)\)")]
    private static partial Regex Not();

    private static void Walk(string css, List<(string, VisualProperty)> rules)
    {
        int i = 0;
        while (i < css.Length)
        {
            int open = css.IndexOf('{', i);
            if (open < 0)
            {
                return;
            }

            int depth = 1, k = open + 1;
            while (depth > 0)
            {
                depth += css[k] == '{' ? 1 : css[k] == '}' ? -1 : 0;
                k++;
            }

            string head = css[i..open].Trim(), body = css[(open + 1)..(k - 1)];
            if (head.StartsWith("@media", StringComparison.Ordinal) || head.StartsWith("@supports", StringComparison.Ordinal))
            {
                Walk(body, rules);
            }
            else if (!head.StartsWith('@'))
            {
                VisualProperty sets = body.Split(';').Where(d => d.Contains(':', StringComparison.Ordinal)).Select(d => d[..d.IndexOf(':', StringComparison.Ordinal)].Trim())
                    .Aggregate(VisualProperty.None, (all, p) => all | Groups.Where(g => g.Sets(p)).Aggregate(VisualProperty.None, (a, g) => a | g.Group));
                if (sets != VisualProperty.None)
                {
                    rules.AddRange(SplitList(head).Select(s => (s, sets)));
                }
            }

            i = k;
        }
    }

    private static IEnumerable<string> SplitList(string selectors)
    {
        int depth = 0, start = 0;
        for (int i = 0; i < selectors.Length; i++)
        {
            depth += selectors[i] == '(' ? 1 : selectors[i] == ')' ? -1 : 0;
            if (selectors[i] == ',' && depth == 0)
            {
                yield return selectors[start..i].Trim();
                start = i + 1;
            }
        }

        yield return selectors[start..].Trim();
    }

    private static string Subject(string selector)
    {
        int depth = 0, last = 0;
        for (int i = 0; i < selector.Length; i++)
        {
            depth += selector[i] == '(' ? 1 : selector[i] == ')' ? -1 : 0;
            if (depth == 0 && selector[i] is ' ' or '>' or '+' or '~')
            {
                last = i + 1;
            }
        }

        return selector[last..];
    }

    // Class-level components (classes, attributes, pseudo-classes, :not counting its argument), plus one for type selectors.
    private static int Specificity(string selector)
    {
        string s = Not().Replace(selector, m => " " + m.Groups[1].Value);
        int classes = ClassName().Matches(s).Count + Regex.Matches(s, @"\[[^\]]*\]").Count + Regex.Matches(s, @":[a-z-]+").Count;
        bool types = Regex.IsMatch(s, @"(?:^|[\s>+~])[a-z][a-z0-9]*");
        return classes + (types ? 1 : 0);
    }

    private static (VisualProperty Sets, int Specificity) Derive(string cls)
    {
        HashSet<string> emitted = [.. BootstrapDefaultsTable.Classes.Keys];
        HashSet<string> element = Elements.FirstOrDefault(e => e.Contains(cls))?.ToHashSet() ?? [cls];
        VisualProperty sets = VisualProperty.None;
        int specificity = 1;
        foreach ((string selector, VisualProperty groups) in Rules.Value)
        {
            string subject = Subject(selector);
            if (!Regex.IsMatch(subject, @"\." + Regex.Escape(cls) + @"(?![\w-])") || Interactive().IsMatch(selector)
                || ClassName().Matches(Regex.Replace(selector, "::?[a-z-]+", string.Empty)).Any(m => !emitted.Contains(m.Groups[1].Value))
                || !ClassName().Matches(Not().Replace(subject, string.Empty)).All(m => element.Contains(m.Groups[1].Value)))
            {
                continue;
            }

            sets |= groups;
            specificity = Math.Max(specificity, Specificity(selector));
        }

        return (sets, specificity);
    }

    public static TheoryData<string> Classes => [.. BootstrapDefaultsTable.Classes.Keys.Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Classes))]
    public void Each_class_lists_exactly_the_groups_and_specificity_of_the_vendored_stylesheet(string cls)
    {
        (VisualProperty sets, int specificity) = Derive(cls);
        BootstrapClassDefaults entry = BootstrapDefaultsTable.Classes[cls];
        Assert.Equal((sets, specificity), (entry.Sets, entry.Specificity));
    }

    [Fact]
    public void Table_cells_are_styled_through_the_table_at_one_class_and_a_type()
    {
        (string selector, VisualProperty sets) = Assert.Single(Rules.Value, r => r.Selector.StartsWith(".table>", StringComparison.Ordinal) && !Interactive().IsMatch(r.Selector));
        Assert.Equal(".table>:not(caption)>*>*", selector);
        Assert.Equal(sets, BootstrapDefaultsTable.TableCells.Sets);
        Assert.Equal(Specificity(selector), BootstrapDefaultsTable.TableCells.Specificity);
    }

    [Fact]
    public void Only_the_drawn_widgets_keep_bootstraps_drawing_when_unmeasured()
    {
        Assert.Equal(["form-check-input", "progress", "progress-bar"], BootstrapDefaultsTable.Classes.Values.Where(c => c.Draws).Select(c => c.Class).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void An_element_needs_the_highest_specificity_of_its_classes_and_layout_classes_are_not_components()
    {
        Assert.Equal(4, BootstrapDefaultsTable.Specificity(["nav-link", "active"]));
        Assert.Equal(1, BootstrapDefaultsTable.Specificity(["row", "col-12"]));
        Assert.False(BootstrapDefaultsTable.IsComponent(["row", "d-flex", "flex-wrap", "col-md-6", "pxr-visual-region"]));
        Assert.True(BootstrapDefaultsTable.IsComponent(["btn"]));
        Assert.Equal(VisualProperty.Colour | VisualProperty.Background | VisualProperty.Border | VisualProperty.Radius | VisualProperty.Padding | VisualProperty.Font,
            BootstrapDefaultsTable.Sets(["btn", "uxc-btn-primary"]));
    }
}
