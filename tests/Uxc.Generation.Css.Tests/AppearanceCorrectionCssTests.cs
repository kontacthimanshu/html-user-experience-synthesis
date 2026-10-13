using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Shapes;
using Uxc.Semantic.Model;
using static Uxc.Generation.Css.Tests.CssGeneratorTests;

namespace Uxc.Generation.Css.Tests;

// The appearance corrections of a StyleAdjustment (tasks.md T150; research R-012), as CssGenerator writes them: border
// overrides, text scale and shifts, generic re-emission and hiding — applied to the login golden's elements.
public sealed class AppearanceCorrectionCssTests
{
    private static ElementId Button(Run run) =>
        run.Model.Controls.Where(c => run.Vom[c.VomId].Bounds.IoU(new Box(471, 507, 340, 44)) >= 0.8).OrderBy(c => c.Id).First().Id;

    private static ElementId Heading(Run run) =>
        run.Model.Controls.Where(c => run.Vom[c.VomId].PrimitiveType == PrimitiveType.TextRegion).OrderByDescending(c => run.Vom[c.VomId].Bounds.Height).ThenBy(c => c.Id).First().Id;

    private static Dictionary<string, string> RuleOf(StyleAdjustment adjustment, Func<Run, ElementId> element)
    {
        Run run = Login.Value;
        ElementId id = element(run);
        CssStylesheet css = new CssGenerator().Generate(new CssInputs(run.Model, run.Vom, Targets(run.Model), run.Lines, new Dictionary<ElementId, StyleAdjustment> { [id] = adjustment }));
        StyleTarget target = Targets(run.Model).Single(t => t.SemanticId == id);
        return css.Rules.Single(r => r.Selector == "." + target.ClassName).Declarations.ToDictionary(d => d.Property, d => d.Value);
    }

    private static Dictionary<string, string> Plain(Func<Run, ElementId> element) => RuleOf(StyleAdjustment.None, element);

    [Fact]
    public void A_border_correction_draws_the_given_widths_colour_and_radii()
    {
        Dictionary<string, string> rule = RuleOf(new StyleAdjustment
        {
            BorderWidths = new Sides(2, 2, 2, 2), BorderColor = new Color(0xDC, 0x35, 0x45), BorderRadius = new Corners(8, 8, 8, 8),
        }, Button);

        Assert.Equal("solid", rule["border-style"]);
        Assert.Equal("2px", rule["border-width"]);
        Assert.Equal("#DC3545", rule["border-color"]);
        Assert.Equal("8px", rule["border-radius"]);
        Assert.False(rule.ContainsKey("border"));
    }

    [Fact]
    public void Zero_border_widths_remove_the_border()
    {
        Dictionary<string, string> rule = RuleOf(new StyleAdjustment { BorderWidths = new Sides(0, 0, 0, 0) }, Button);

        Assert.Equal("0", rule["border"]);
        Assert.False(rule.ContainsKey("border-width"));
    }

    [Fact]
    public void Text_corrections_scale_the_font_shift_the_line_and_indent()
    {
        Dictionary<string, string> plain = Plain(Heading);
        Dictionary<string, string> rule = RuleOf(new StyleAdjustment { FontScale = 1.25, LineHeight = -4, TextIndent = 3 }, Heading);
        double Px(string v) => double.Parse(v[..^2], System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(Css.Px(Px(plain["font-size"]) * 1.25), rule["font-size"]);
        Assert.Equal(Css.Px(Px(plain["line-height"]) - 4), rule["line-height"]);
        Assert.Equal("3px", rule["text-indent"]);
    }

    [Fact]
    public void A_generic_re_emission_draws_the_measured_appearance_visibly()
    {
        Dictionary<string, string> rule = RuleOf(new StyleAdjustment { EmitGeneric = true }, Button);
        Run run = Login.Value;
        Uxc.Vom.VomElement vom = run.Vom[run.Model.Controls.Single(c => c.Id == Button(run)).VomId];

        Assert.Equal("visible", rule["visibility"]);
        Assert.Equal(Css.Colour(vom.Fill!.Value), rule["background-color"]);
    }

    [Fact]
    public void Hiding_keeps_the_element_in_the_flow()
    {
        Dictionary<string, string> rule = RuleOf(new StyleAdjustment { Hidden = true }, Button);

        Assert.Equal("hidden", rule["visibility"]);
        Assert.True(rule.ContainsKey("width") && rule.ContainsKey("margin"));   // its geometry stays
    }

    [Fact]
    public void Adjustments_combine_shifts_add_scales_multiply_and_overrides_take_the_later()
    {
        StyleAdjustment a = new(Top: 2) { FontScale = 1.5, LineHeight = 2, BorderColor = new Color(1, 2, 3) };
        StyleAdjustment b = new(Top: 3) { FontScale = 2, LineHeight = -1, BorderColor = new Color(4, 5, 6), Hidden = true };
        StyleAdjustment sum = a.Plus(b);

        Assert.Equal(5, sum.Top);
        Assert.Equal(3, sum.FontScale);
        Assert.Equal(1, sum.LineHeight);
        Assert.Equal(new Color(4, 5, 6), sum.BorderColor);
        Assert.True(sum.Hidden);
        Assert.Equal(StyleAdjustment.None, StyleAdjustment.None.Plus(StyleAdjustment.None));
    }
}
