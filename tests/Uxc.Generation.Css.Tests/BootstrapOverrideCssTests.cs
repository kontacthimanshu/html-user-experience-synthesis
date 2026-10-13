using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Semantic.Model;
using static Uxc.Generation.Css.Tests.CssGeneratorTests;

namespace Uxc.Generation.Css.Tests;

// Bootstrap-override correctness (tasks.md T138; FR-146/147): an element emitted with a Bootstrap component class has its
// colour, background, border, radius, padding, font and shadow written explicitly — measured, else neutral — at a
// specificity Bootstrap's rules cannot beat; the framework's own elements inside it are neutralised too.
public sealed class BootstrapOverrideCssTests
{
    private static readonly string[] Seven = ["color", "background", "border", "border-radius", "padding", "font-size", "font-weight", "line-height", "box-shadow"];

    // The login golden with the targets the mapper would send, some given framework classes and parts.
    private static (Run Run, CssStylesheet Css) Generate(Func<StyleTarget, StyleTarget> frame)
    {
        Run run = Login.Value;
        return (run, new CssGenerator().Generate(new CssInputs(run.Model, run.Vom, [.. Targets(run.Model).Select(frame)], run.Lines)));
    }

    private static ElementId Button(Run run) =>
        run.Model.Controls.Where(c => run.Vom[c.VomId].Bounds.IoU(new Box(471, 507, 340, 44)) >= 0.8).OrderBy(c => c.Id).First().Id;

    private static ElementId Card(Run run) =>
        run.Vom.Elements.Single(e => e.Bounds.IoU(new Box(430, 150, 420, 480)) >= 0.9).Id.WithStage(IdStage.Sem);

    private static bool Covers(IEnumerable<CssDeclaration> d, string group) => d.Any(x => group switch
    {
        "background" => x.Property is "background" or "background-color" or "background-image",
        "border" => x.Property.StartsWith("border", StringComparison.Ordinal) && !x.Property.Contains("radius", StringComparison.Ordinal),
        "padding" => x.Property.StartsWith("padding", StringComparison.Ordinal),
        _ => x.Property == group,
    });

    [Fact]
    public void A_button_writes_all_seven_groups_measured_or_neutral()
    {
        (Run run, CssStylesheet css) = Generate(t => t.SemanticId == Button(Login.Value) ? t with { FrameworkClasses = ["btn"] } : t);
        string cls = StyleNames.ClassOf("Button", Button(run));
        CssRule rule = Assert.Single(css.Rules, r => r.Selector == "." + cls);

        Assert.All(Seven, g => Assert.True(Covers(rule.Declarations, g), $"{g} is not written"));
        Dictionary<string, string> d = rule.Declarations.ToDictionary(x => x.Property, x => x.Value);
        Assert.Equal("#FFFFFF", d["color"]);   // measured values stay
        Assert.Equal("44px", d["line-height"]);
        Assert.Equal("none", d["box-shadow"]);   // unmeasured groups are neutral, never Bootstrap's
    }

    [Fact]
    public void Without_framework_classes_nothing_is_added()
    {
        (Run run, CssStylesheet css) = Generate(t => t);
        Assert.Equal(Login.Value.Css.Emit(), css.Emit());
    }

    [Fact]
    public void A_more_specific_bootstrap_rule_is_beaten_by_a_repeated_class_rule_and_geometry_stays_on_one_class()
    {
        // .nav-tabs .nav-item.show .nav-link reaches four classes: the visual groups go to a rule repeating the class four
        // times; width and margin stay in the one-class rule the responsive overrides target.
        (Run run, CssStylesheet css) = Generate(t => t.SemanticId == Button(Login.Value) ? t with { FrameworkClasses = ["nav-link", "active"] } : t);
        string cls = "." + StyleNames.ClassOf("Button", Button(run));
        CssRule geometry = Assert.Single(css.Rules, r => r.Selector == cls);
        CssRule visual = Assert.Single(css.Rules, r => r.Selector == cls + cls + cls + cls);

        Assert.Contains(geometry.Declarations, x => x.Property == "width");
        Assert.DoesNotContain(geometry.Declarations, x => Seven.Any(g => Covers([x], g)));
        Assert.All(Seven, g => Assert.True(Covers(visual.Declarations, g), $"{g} is not written"));
        Assert.Equal(geometry.SourceMap, visual.SourceMap);
    }

    [Fact]
    public void A_cards_body_and_a_tables_cells_are_neutralised_inside_the_element()
    {
        (Run run, CssStylesheet css) = Generate(t => t.SemanticId == Card(Login.Value)
            ? t with { FrameworkClasses = ["card", "table"], Parts = [new FrameworkPart(["card-body"], Child: true), new FrameworkPart(["nav-item"], Child: false)] }
            : t);
        string cls = "." + StyleNames.ClassOf("region", Card(run));

        CssRule body = Assert.Single(css.Rules, r => r.Selector == cls + " > .card-body");
        Assert.Contains(body.Declarations, x => x.Property == "padding" && x.Value == "0");
        Assert.All(Seven, g => Assert.True(Covers(body.Declarations, g), $"card-body: {g} is not written"));
        CssRule cells = Assert.Single(css.Rules, r => r.Selector == cls + cls + " > * > * > *");
        Assert.All(Seven, g => Assert.True(Covers(cells.Declarations, g), $"cells: {g} is not written"));
        Assert.DoesNotContain(css.Rules, r => r.Selector.Contains(".nav-item", StringComparison.Ordinal));   // sets none of the groups
    }

    [Fact]
    public void A_drawn_widget_keeps_bootstraps_drawing_only_where_the_source_measures_nothing()
    {
        // A check box's input (a part of its .form-check wrapper, at Bootstrap's three classes: owner twice and the input).
        (Run run, CssStylesheet css) = Generate(t => t.SemanticId == Card(Login.Value)
            ? t with { FrameworkClasses = ["form-check"], Parts = [new FrameworkPart(["form-check-input"], Child: true)] }
            : t);
        string cls = "." + StyleNames.ClassOf("region", Card(run));

        CssRule input = Assert.Single(css.Rules, r => r.Selector == cls + cls + " > .form-check-input");
        Assert.DoesNotContain(input.Declarations, x => x.Property is "border" or "border-radius");   // unmeasured here: Bootstrap draws them
        Assert.Contains(input.Declarations, x => x.Property == "padding" && x.Value == "0");
        Assert.DoesNotContain(input.Declarations, x => x.Property == "background-color" && x.Value == "transparent");   // the mark stays drawn
    }
}
