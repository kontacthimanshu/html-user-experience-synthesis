using System.Globalization;
using System.Text.RegularExpressions;
using Uxc.Core.Ids;
using Uxc.Semantic.Model;

namespace Uxc.Generation.Css;

/// <summary>
/// CSS consolidation (tasks.md T168; FR-150–FR-153; contracts/generated-output.md §4): repeated styles become shared classes,
/// repeated colours and design tokens become <c>--pxr-&lt;role&gt;-&lt;n&gt;</c> custom properties, and nothing any element
/// computes changes.
/// </summary>
/// <remarks>
/// <para>
/// <b>Shared classes.</b> The members of each pattern group (<see cref="PatternGroup"/>, T165) carry the class
/// <c>uxc-pattern-&lt;k&gt;</c> (<see cref="SharedClasses"/>; the markup gets it from the mapper). For every rule shape a member's
/// own class appears in alone (a class selector, possibly repeated or with a framework class, never a combinator or a pseudo
/// element) and every member has, the appearance declarations (<see cref="Appearance"/>: background, border, shadow, colour,
/// font, letter spacing, opacity, text) that all members have identically move to one rule of that shape for the shared class,
/// written before the first member's. They move by family (all <c>border-*</c> together, …) and only when the whole family is
/// identical, so a shorthand and its longhands keep their order. Geometry (width, margins, padding, position) stays per element.
/// </para>
/// <para>
/// <b>Custom properties.</b> A <c>:root</c> rule (source map <c>sem:00000</c>, the page) declares every colour used at least
/// <see cref="MinColourUses"/> times (<c>--pxr-text-n</c>, <c>-bg-</c>, <c>-border-</c>, <c>-shadow-</c> or <c>-color-</c>, by its
/// commonest use) and the model's radius and spacing tokens (<c>--pxr-radius-n</c>, <c>--pxr-spacing-n</c>). A declaration uses a
/// variable only where its value is exactly the variable's (FR-152, FR-159): no value is ever rounded to a neighbouring token.
/// </para>
/// <para>
/// <b>Verification.</b> After consolidation each member's declarations, read in cascade order (shared rule, then its own), must
/// be exactly the declarations it had; otherwise consolidation is a defect and throws.
/// </para>
/// </remarks>
public static partial class CssConsolidator
{
    /// <summary>The fewest uses of a colour that make it a custom property (FR-153).</summary>
    public const int MinColourUses = 3;

    /// <summary>The fewest members of a shared class.</summary>
    public const int MinMembers = 2;

    /// <summary>The property families shared between members: appearance only, never geometry.</summary>
    public static IReadOnlySet<string> Appearance { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "background", "border", "box", "color", "font", "letter", "opacity", "text",
    };

    /// <summary>The shared class of every pattern-group member (semantic id → <c>uxc-pattern-k</c>).</summary>
    public static IReadOnlyDictionary<ElementId, string> SharedClasses(SemanticUiModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        Dictionary<ElementId, string> classes = [];
        foreach (PatternGroup group in model.Patterns.Where(g => g.MemberIds.Count >= MinMembers))
        {
            string cls = ClassOf(group);
            foreach (ElementId member in group.MemberIds)
            {
                classes.TryAdd(member, cls);
            }
        }

        return classes;
    }

    /// <summary>The shared class of <paramref name="group"/>: <c>uxc-pattern-</c> + its ordinal.</summary>
    public static string ClassOf(PatternGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return "uxc-pattern-" + int.Parse(group.Id.AsSpan(group.Id.LastIndexOf('-') + 1), CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The consolidated stylesheet for <paramref name="model"/>'s elements, whose classes are <paramref name="targets"/>.</summary>
    public static CssStylesheet Consolidate(CssStylesheet sheet, SemanticUiModel model, IReadOnlyList<StyleTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(targets);
        // Colours are counted as the page uses them, before sharing folds a group's repeats into one rule.
        (CssRule? root, Func<CssDeclaration, CssDeclaration> use) = Variables([.. sheet.Rules], sheet.Media ?? [], model);
        List<CssRule> rules = [.. sheet.Rules];
        Dictionary<ElementId, string> own = targets.GroupBy(t => t.SemanticId).ToDictionary(g => g.Key, g => g.First().ClassName);
        foreach (IGrouping<string, KeyValuePair<ElementId, string>> group in SharedClasses(model).GroupBy(s => s.Value, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            string[] members = [.. group.Select(m => own.GetValueOrDefault(m.Key)).OfType<string>().Distinct(StringComparer.Ordinal)];
            if (members.Length >= MinMembers)
            {
                Share(rules, group.Key, members);
            }
        }

        List<CssRule> final = [.. rules.Select(r => r with { Declarations = [.. r.Declarations.Select(use)] })];
        if (root is not null)
        {
            final.Insert(0, root);
        }

        return sheet with
        {
            Rules = final,
            Media = sheet.Media?.Select(b => b with { Rules = [.. b.Rules.Select(r => r with { Declarations = [.. r.Declarations.Select(use)] })] }).ToList(),
        };
    }

    // Moves the appearance families all members share, rule shape by rule shape, into rules for the shared class.
    private static void Share(List<CssRule> rules, string shared, string[] members)
    {
        Dictionary<string, List<int>> byShape = [];
        foreach (string member in members)
        {
            for (int i = 0; i < rules.Count; i++)
            {
                if (Shape(rules[i].Selector, member) is string shape)
                {
                    (byShape.TryGetValue(shape, out List<int>? list) ? list : byShape[shape] = []).Add(i);
                }
            }
        }

        // Shapes every member has exactly once, in the order of their first rule.
        foreach ((string shape, List<int> indices) in byShape.Where(s => s.Value.Count == members.Length
            && members.All(m => s.Value.Count(i => Shape(rules[i].Selector, m) == s.Key) == 1)).OrderBy(s => s.Value.Min()))
        {
            List<(string Family, CssDeclaration[] Declarations)>[] families = [.. indices.Select(i => Families(rules[i].Declarations))];
            string[] common = [.. families[0].Select(f => f.Family)
                .Where(f => Appearance.Contains(f) && families.All(m => Same(m, families[0], f)))];
            if (common.Length == 0)
            {
                continue;
            }

            CssDeclaration[] moved = [.. rules[indices[0]].Declarations.Where(d => common.Contains(Family(d.Property)))];
            List<CssDeclaration[]> before = [.. indices.Select(i => rules[i].Declarations.ToArray())];
            foreach (int i in indices)
            {
                rules[i] = rules[i] with { Declarations = [.. rules[i].Declarations.Where(d => !common.Contains(Family(d.Property)))] };
            }

            // Verification: the shared declarations, then each member's own, are exactly what the member had.
            for (int k = 0; k < indices.Count; k++)
            {
                CssDeclaration[] now = [.. moved, .. rules[indices[k]].Declarations];
                if (!Effective(now).SequenceEqual(Effective(before[k])))
                {
                    throw new InvalidOperationException($"consolidating {shared} would change {rules[indices[k]].Selector}");
                }
            }

            int first = indices.Min();
            string map = rules[first].SourceMap;
            rules.Insert(first, new CssRule(shape.Replace("{c}", shared, StringComparison.Ordinal), moved, map));
        }
    }

    // The rule's shape for one class: its selector with that class as {c}, when the selector is class selectors only.
    private static string? Shape(string selector, string cls) =>
        ClassesOnly().IsMatch(selector) && selector.Split('.', StringSplitOptions.RemoveEmptyEntries).Contains(cls, StringComparer.Ordinal)
            ? string.Join('.', selector.Split('.').Select(part => part == cls ? "{c}" : part))
            : null;

    private static string Family(string property) => property.Split('-')[0];

    private static List<(string Family, CssDeclaration[] Declarations)> Families(IReadOnlyList<CssDeclaration> declarations) =>
        [.. declarations.GroupBy(d => Family(d.Property), StringComparer.Ordinal).Select(g => (g.Key, g.ToArray()))];

    private static bool Same(List<(string Family, CssDeclaration[] Declarations)> a, List<(string Family, CssDeclaration[] Declarations)> b, string family) =>
        a.FirstOrDefault(f => f.Family == family).Declarations is CssDeclaration[] x && b.FirstOrDefault(f => f.Family == family).Declarations is CssDeclaration[] y
        && x.Select(d => (d.Property, d.Value)).SequenceEqual(y.Select(d => (d.Property, d.Value)));

    // What a declaration list computes, per family, in order (the last of each property within its family's sequence).
    private static IEnumerable<(string, string, string)> Effective(IReadOnlyList<CssDeclaration> declarations) =>
        declarations.GroupBy(d => Family(d.Property), StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
            .SelectMany(g => g.Select(d => (g.Key, d.Property, d.Value)));

    // The :root rule of repeated colours and tokens, and the rewrite that makes a declaration use them where exactly equal.
    private static (CssRule? Root, Func<CssDeclaration, CssDeclaration> Use) Variables(List<CssRule> rules, IReadOnlyList<CssMediaBlock> media, SemanticUiModel model)
    {
        List<(string Hex, string Role)> uses = [];
        foreach (CssDeclaration d in rules.Concat(media.SelectMany(b => b.Rules)).SelectMany(r => r.Declarations))
        {
            uses.AddRange(Hex().Matches(d.Value).Select(m => (m.Value.ToUpperInvariant(), Role(d.Property))));
        }

        List<CssDeclaration> root = [];
        Dictionary<string, string> colours = new(StringComparer.Ordinal);
        foreach (IGrouping<string, (string Hex, string Role)> byRole in uses.GroupBy(u => u.Hex, StringComparer.Ordinal)
            .Where(g => g.Count() >= MinColourUses)
            .Select(g => (Hex: g.Key, Count: g.Count(), Role: g.GroupBy(u => u.Role, StringComparer.Ordinal).OrderByDescending(r => r.Count()).ThenBy(r => r.Key, StringComparer.Ordinal).First().Key))
            .OrderByDescending(c => c.Count).ThenBy(c => c.Hex, StringComparer.Ordinal)
            .Select(c => (c.Hex, c.Role))
            .GroupBy(c => c.Role, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            int n = 0;
            foreach ((string hex, string role) in byRole)
            {
                string name = string.Create(CultureInfo.InvariantCulture, $"--pxr-{role}-{++n}");
                colours[hex] = name;
                root.Add(new CssDeclaration(name, hex));
            }
        }

        Dictionary<string, string> radii = new(StringComparer.Ordinal), spacing = new(StringComparer.Ordinal);
        foreach ((DesignToken<double> token, int i) in (model.DesignTokens?.Radii ?? []).Select((t, i) => (t, i)))
        {
            string value = Css.Px(token.Value), name = string.Create(CultureInfo.InvariantCulture, $"--pxr-radius-{i + 1}");
            radii[value] = name;
            root.Add(new CssDeclaration(name, value));
        }

        foreach ((DesignToken<double> token, int i) in (model.DesignTokens?.Spacing ?? []).Select((t, i) => (t, i)))
        {
            string value = Css.Px(token.Value), name = string.Create(CultureInfo.InvariantCulture, $"--pxr-spacing-{i + 1}");
            spacing[value] = name;
            root.Add(new CssDeclaration(name, value));
        }

        CssDeclaration Use(CssDeclaration d)
        {
            if (d.Property == "border-radius" && radii.TryGetValue(d.Value, out string? r))
            {
                return new CssDeclaration(d.Property, $"var({r})");
            }

            if (d.Property is "gap" or "row-gap" or "column-gap" && spacing.TryGetValue(d.Value, out string? s))
            {
                return new CssDeclaration(d.Property, $"var({s})");
            }

            string value = Hex().Replace(d.Value, m => colours.TryGetValue(m.Value.ToUpperInvariant(), out string? v) ? $"var({v})" : m.Value);
            return value == d.Value ? d : new CssDeclaration(d.Property, value);
        }

        return (root.Count == 0 ? null : new CssRule(":root", root, "sem:00000"), Use);
    }

    // A colour's role by the property it is used in.
    private static string Role(string property) => property switch
    {
        "color" => "text",
        _ when property.StartsWith("background", StringComparison.Ordinal) => "bg",
        _ when property.StartsWith("border", StringComparison.Ordinal) || property.StartsWith("outline", StringComparison.Ordinal) => "border",
        "box-shadow" => "shadow",
        _ => "color",
    };

    [GeneratedRegex(@"#[0-9A-Fa-f]{6}(?:[0-9A-Fa-f]{2})?\b")]
    private static partial Regex Hex();

    [GeneratedRegex(@"^(\.[a-z0-9-]+)+$")]
    private static partial Regex ClassesOnly();
}
