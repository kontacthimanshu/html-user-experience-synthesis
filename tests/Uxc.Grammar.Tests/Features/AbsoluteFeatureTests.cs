using Uxc.Core.Geometry;
using Uxc.Grammar.Features;
using Uxc.Grammar.Features.Absolute;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Tests.Features.Geometric;
using Uxc.Vom;

namespace Uxc.Grammar.Tests.Features;

// Absolute-pixel features and the secondaryOnly marker (tasks.md T180; FR-115–FR-117): the marked extractors measure in CSS
// px, read the same at 1× and 2×, give 0 when the rule disallows absolute px, and the validator warns when a rule requires
// one or weighs one above 0.15. Every other built-in extractor is relative.
public sealed class AbsoluteFeatureTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-absolute-" + Guid.NewGuid().ToString("N"));

    public AbsoluteFeatureTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static FeatureRegistry BuiltIn()
    {
        FeatureRegistry registry = new();
        foreach (Type t in typeof(IFeatureExtractor).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false, IsPublic: true } && typeof(IFeatureExtractor).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            registry.Register((IFeatureExtractor)Activator.CreateInstance(t)!);
        }

        return registry;
    }

    private static VomElement At(InferenceContext c, Box box, int s) =>
        c.Vom.Elements.Where(e => e.ParentId is not null).OrderByDescending(e => e.Bounds.IoU(new Box(box.X * s, box.Y * s, box.Width * s, box.Height * s))).First();

    [Fact]
    public void Only_the_absolute_pixel_features_are_secondary_only()
    {
        Assert.Equal(["absoluteControlHeight", "absoluteSmallSize"], BuiltIn().SecondaryOnly);
        Assert.False(((IFeatureExtractor)new Uxc.Grammar.Features.Geometric.SingleLineHeightFeature()).SecondaryOnly);   // relative, with a capped px share
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void They_measure_css_px_so_1x_and_2x_agree(int s)
    {
        InferenceContext c = GeometricScene.Form(s);
        FeatureRegistry registry = BuiltIn();
        VomElement checkbox = At(c, GeometricScene.Checkbox, s), input = At(c, GeometricScene.Input1, s);

        Assert.Equal(1, registry.Evaluate("absoluteSmallSize", checkbox, c, FeatureParameters.Empty).Value);       // 18 CSS px
        Assert.Equal(0, registry.Evaluate("absoluteSmallSize", input, c, FeatureParameters.Empty).Value);          // 300 CSS px
        Assert.Equal(1, registry.Evaluate("absoluteControlHeight", input, c, FeatureParameters.Empty).Value);      // 36 CSS px
        Assert.Contains("CSS px", registry.Evaluate("absoluteControlHeight", input, c, FeatureParameters.Empty).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void A_rule_that_disallows_absolute_px_gets_zero_from_them()
    {
        InferenceContext c = GeometricScene.Form(1);
        FeatureParameters disallowed = FeatureParameters.Empty with { AllowAbsolutePx = false };

        FeatureValue v = BuiltIn().Evaluate("absoluteControlHeight", At(c, GeometricScene.Input1, 1), c, disallowed);
        Assert.Equal(0, v.Value);
        Assert.Contains("allowAbsolutePx", v.Detail, StringComparison.Ordinal);
    }

    private IReadOnlyList<RuleWarning> Warnings(string requires, string evidence)
    {
        string dir = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "x.rule.json"), $$"""
            { "id": "x", "version": "1.0.0", "target": "TextInput", "appliesTo": ["Rectangle"],
              "requires": {{requires}}, "evidence": {{evidence}}, "thresholds": { "probable": 0.6, "confirmed": 0.8 } }
            """);
        RuleSet set = new RuleLoader().Load([dir]);
        RuleValidator validator = RuleValidator.For(BuiltIn());
        Assert.Empty(validator.Validate(set));   // never an error: FR-117 allows them as secondary evidence
        return validator.Warnings(set);
    }

    [Fact]
    public void Requiring_an_absolute_pixel_feature_is_warned_about()
    {
        IReadOnlyList<RuleWarning> w = Warnings("""[{ "feature": "absoluteControlHeight" }]""",
            """[{ "feature": "rectangleLike", "weight": 0.9 }, { "feature": "absoluteControlHeight", "weight": 0.1 }]""");

        Assert.Contains(w, x => x.Message.Contains("requires[0] 'absoluteControlHeight'", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0.15, false)]
    [InlineData(0.16, true)]
    [InlineData(0.5, true)]
    public void Weighing_one_above_0_15_is_warned_about(double weight, bool warned)
    {
        string w = weight.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string rest = (1 - weight).ToString(System.Globalization.CultureInfo.InvariantCulture);
        IReadOnlyList<RuleWarning> warnings = Warnings("[]", $$"""[{ "feature": "rectangleLike", "weight": {{rest}} }, { "feature": "absoluteSmallSize", "weight": {{w}} }]""");

        Assert.Equal(warned, warnings.Any(x => x.Message.Contains("evidence[1] 'absoluteSmallSize'", StringComparison.Ordinal)));
    }

    [Fact]
    public void No_built_in_rule_misuses_them()
    {
        RuleSet set = new RuleLoader().Load([Path.Combine(Uxc.Testing.TestPaths.RepositoryRoot, "rules")]);

        Assert.Empty(RuleValidator.For(BuiltIn()).Warnings(set));
    }
}
