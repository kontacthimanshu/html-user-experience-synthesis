using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Grammar.Tests.Rules.Containers;

// The container rule scenes themselves (T109), independent of any rule: every part a container rule test scores resolves to
// its element in the styles that test uses it in (positives in every style family: plain, borderless, white bordered,
// white-on-white, 1× and 2×, both palettes, square to pill; negatives and ambiguous cases at radius 4, as their tests run),
// and every inserted group adopts the members drawn inside it. A red rule test then points at the rule, not at the scene.
public sealed class ContainerScenesTests
{
    private static readonly MatrixStyle[] Families =
    [
        new(1, true, RadiusStyle.Small, Palette.BootstrapLike, false),
        new(2, false, RadiusStyle.None, Palette.Custom, false),
        new(1, true, RadiusStyle.Pill, Palette.Custom, true),
        new(2, false, RadiusStyle.Large, Palette.BootstrapLike, true),
        new(2, true, RadiusStyle.Small, Palette.Custom, true),
        new(1, false, RadiusStyle.Small, Palette.BootstrapLike, true),
    ];

    // Every concrete container rule test class.
    private static IEnumerable<ContainerRuleTests> RuleTests() =>
        typeof(ContainerRuleTests).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(ContainerRuleTests)) && !t.IsAbstract).OrderBy(t => t.Name, StringComparer.Ordinal)
            .Select(t => (ContainerRuleTests)Activator.CreateInstance(t)!);

    public static TheoryData<string, MatrixStyle> Cases()
    {
        TheoryData<string, MatrixStyle> data = [];
        foreach (ContainerRuleTests rule in RuleTests())
        {
            foreach (MatrixStyle style in Families)
            {
                data.Add(rule.GetType().Name, style);
            }
        }

        return data;
    }

    private static ContainerRuleTests Rule(string name) => RuleTests().Single(r => r.GetType().Name == name);

    [Fact]
    public void Every_container_rule_has_a_test_class()
    {
        Assert.Equal(ContainerRules.Files.Keys.Order(StringComparer.Ordinal), RuleTests().Select(r => r.File).Order(StringComparer.Ordinal));
        Assert.All(RuleTests(), r => Assert.True(r.Positives.Length > 0 && r.Negatives.Length > 0 && r.Ambiguous.Length > 0, $"{r.GetType().Name}: positive, negative and ambiguous examples"));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_scored_part_resolves_to_its_element(string ruleTests, MatrixStyle style)
    {
        ContainerRuleTests rule = Rule(ruleTests);
        ContainerScene scene = rule.Scene(style);
        IEnumerable<string> scored = style.Radius == RadiusStyle.Small ? [.. rule.Positives, .. rule.Negatives, .. rule.Ambiguous] : rule.Positives;
        foreach (string key in scored)
        {
            VomElement e = scene.Element(key);
            Assert.True(e.Bounds.IoU(scene.Boxes[key]) >= 0.7, $"{ruleTests} {style} {key}: {e.Id} {e.Bounds}");
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Inserted_groups_adopt_what_they_span(string ruleTests, MatrixStyle style)
    {
        ContainerScene scene = Rule(ruleTests).Scene(style);
        Assert.Equal(scene.Inferred.Count, scene.Context.Vom.Elements.Count(e => e.BoundaryKind == BoundaryKind.Latent));
        foreach (string key in scene.Inferred.Where(k => scene.InferredTypes[k] == PrimitiveType.CompositeRegion))
        {
            Assert.True(scene.Element(key).ChildIds.Count > 0, $"{ruleTests} {style} {key}: the group adopted nothing");
        }
    }
}
