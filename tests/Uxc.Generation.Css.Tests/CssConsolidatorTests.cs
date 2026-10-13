using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Semantic.Model;

namespace Uxc.Generation.Css.Tests;

/// <summary>
/// <see cref="CssConsolidator"/> (tasks.md T168; FR-150–FR-153, FR-159): a pattern group's shared appearance moves to one shared
/// class, geometry stays per element, repeated colours and tokens become <c>--pxr-*</c> custom properties used only where
/// exactly equal, and every element computes what it did.
/// </summary>
public sealed class CssConsolidatorTests
{
    private static readonly Confidence Sure = new(0.9, ConfidenceState.Confirmed);

    private static ElementId Sem(int n) => new(IdStage.Sem, n);

    private static SemanticUiModel Model(DesignTokenSet? tokens = null)
    {
        SemanticContainer page = new() { Id = Sem(0), VomId = new ElementId(IdStage.Vom, 0), Type = ContainerType.Page, Confidence = Sure };
        return new SemanticUiModel
        {
            Id = "model", MockupId = "sha256:" + new string('0', 64), Page = page, Containers = [page],
            Patterns = [new PatternGroup { Id = "pat-001", PrototypeId = Sem(1), MemberIds = [Sem(1), Sem(2), Sem(3)], ClassificationConsistency = 1 }],
            DesignTokens = tokens,
        };
    }

    private static readonly StyleTarget[] Targets = [new(Sem(1), "uxc-card-1", "div"), new(Sem(2), "uxc-card-2", "div"), new(Sem(3), "uxc-card-3", "div"), new(Sem(4), "uxc-label-4", "label")];

    // Three cards: the same look, their own place; card 3's border differs.
    private static CssStylesheet Sheet() => new(
    [
        Card(1, "0 0 0 40px", "#DEE2E6"),
        Card(2, "0 0 0 24px", "#DEE2E6"),
        Card(3, "0 0 0 24px", "#FFC107"),
        new CssRule(".uxc-label-4", [new("color", "#6C757D"), new("margin", "4px 0 0 0")], "sem:00004 vom:00004"),
    ]);

    private static CssRule Card(int n, string margin, string border) => new($".uxc-card-{n}",
    [
        new("width", "384px"), new("margin", margin),
        new("background-color", "#FFFFFF"),
        new("border-style", "solid"), new("border-width", "1px"), new("border-color", border), new("border-radius", "12px"),
        new("color", "#212529"),
    ], $"sem:0000{n} vom:0000{n}");

    private static CssRule Rule(CssStylesheet s, string selector) => s.Rules.Single(r => r.Selector == selector);

    private static string[] Properties(CssRule r) => [.. r.Declarations.Select(d => d.Property)];

    [Fact]
    public void The_members_shared_appearance_moves_to_one_shared_class_and_geometry_stays_with_each()
    {
        CssStylesheet s = CssConsolidator.Consolidate(Sheet(), Model(), Targets);

        CssRule shared = Rule(s, ".uxc-pattern-1");
        Assert.Equal(["background-color", "color"], Properties(shared));                // borders differ on card 3: they stay
        Assert.True(s.Rules.ToList().IndexOf(shared) < s.Rules.ToList().IndexOf(Rule(s, ".uxc-card-1")), "the shared rule comes first");
        Assert.Equal(["width", "margin", "border-style", "border-width", "border-color", "border-radius"], Properties(Rule(s, ".uxc-card-1")));
        Assert.Equal("0 0 0 40px", Rule(s, ".uxc-card-1").Declarations.Single(d => d.Property == "margin").Value);
        Assert.Equal(["color", "margin"], Properties(Rule(s, ".uxc-label-4")));       // not a member: untouched
        Assert.All(s.Rules, r => r.Validate());
    }

    [Fact]
    public void A_family_moves_only_whole_and_only_when_every_member_has_it_identically()
    {
        CssStylesheet same = new([Card(1, "0", "#DEE2E6"), Card(2, "0", "#DEE2E6"), Card(3, "0", "#DEE2E6")]);

        CssStylesheet s = CssConsolidator.Consolidate(same, Model(), Targets);

        Assert.Equal(["background-color", "border-style", "border-width", "border-color", "border-radius", "color"], Properties(Rule(s, ".uxc-pattern-1")));
        Assert.Equal(["width", "margin"], Properties(Rule(s, ".uxc-card-2")));
    }

    [Fact]
    public void Repeated_colours_become_root_custom_properties_used_where_exactly_equal()
    {
        string css = CssConsolidator.Consolidate(Sheet(), Model(), Targets).Emit();

        Assert.StartsWith(":root {", css, StringComparison.Ordinal);
        Assert.Matches(@":root \{[^}]*--pxr-text-1: #212529;[^}]*\} /\* sem:00000 \*/", css);    // three cards' text
        Assert.Matches(@"--pxr-bg-1: #FFFFFF;", css);
        Assert.Contains("color: var(--pxr-text-1);", css, StringComparison.Ordinal);
        Assert.DoesNotContain("--pxr-border-1: #FFC107", css, StringComparison.Ordinal);       // used once: stays literal
        Assert.Contains("border-color: #FFC107;", css, StringComparison.Ordinal);
        Assert.Contains("color: #6C757D;", css, StringComparison.Ordinal);                     // used once
    }

    [Fact]
    public void A_token_replaces_only_a_value_exactly_its_own()
    {
        DesignTokenSet tokens = new() { Radii = [new DesignToken<double>("radius-1", 12, 3)] };
        CssStylesheet sheet = new([Card(1, "0", "#DEE2E6"), new CssRule(".uxc-label-4", [new("border-radius", "12.25px")], "sem:00004 vom:00004")]);

        string css = CssConsolidator.Consolidate(sheet, Model(tokens), Targets).Emit();

        Assert.Contains("--pxr-radius-1: 12px;", css, StringComparison.Ordinal);
        Assert.Contains("border-radius: var(--pxr-radius-1);", css, StringComparison.Ordinal);
        Assert.Contains("border-radius: 12.25px;", css, StringComparison.Ordinal);            // within the tolerance, yet not normalised
    }

    [Fact]
    public void A_shared_rule_keeps_the_specificity_of_the_rules_it_came_from()
    {
        CssRule Twice(int n) => new($".form-select.uxc-card-{n}.uxc-card-{n}", [new("background-color", "#F8F9FA"), new("width", "10px")], $"sem:0000{n}");
        CssStylesheet sheet = new([Twice(1), Twice(2), Twice(3)]);

        CssStylesheet s = CssConsolidator.Consolidate(sheet, Model(), Targets);

        Assert.Single(s.Rules, r => r.Selector == ".form-select.uxc-pattern-1.uxc-pattern-1");
    }

    [Fact]
    public void Each_member_carries_its_groups_shared_class()
    {
        IReadOnlyDictionary<ElementId, string> classes = CssConsolidator.SharedClasses(Model());

        Assert.Equal(["uxc-pattern-1", "uxc-pattern-1", "uxc-pattern-1"], new[] { Sem(1), Sem(2), Sem(3) }.Select(s => classes[s]));
        Assert.False(classes.ContainsKey(Sem(4)));
    }
}
