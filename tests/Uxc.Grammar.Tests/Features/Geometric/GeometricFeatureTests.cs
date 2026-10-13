using System.Text.Json;
using Cssimg.Core.Pixels;
using Uxc.Grammar.Features;
using Uxc.Grammar.Features.Geometric;
using Uxc.Grammar.Rules;
using Uxc.Primitives.Shapes;
using Uxc.Testing.Builders;
using Uxc.Vom;
using static Uxc.Grammar.Tests.Features.Geometric.GeometricScene;

namespace Uxc.Grammar.Tests.Features.Geometric;

// Generic geometric feature extractors (tasks.md T042): each extractor's positive and negative cases on synthetic
// scenes at 1× and 2×, the latent (white-on-white) case, border colours including none, relative-scale handling,
// params, and determinism.
public sealed class GeometricFeatureTests
{
    private static readonly string[] TaskFeatures =
    [
        "rectangleLike", "roundedCorners", "circleLike", "capsuleLike", "smallRelativeSize", "singleLineHeight",
        "multiLineGeometry", "aspectRatio", "visibleBoundary", "explicitBorderAbsent", "fillContrastToParent",
        "centeredContent", "leftInnerPadding", "expectedPadding", "innerText", "adjacentTextRight", "labelAbove",
        "labelLeft", "repeatedSibling", "alignedFormStructure", "sameWidthAsSiblings", "insideForm",
    ];

    private static readonly FeatureRegistry Registry = new FeatureRegistry().RegisterGeometric();

    private static readonly Dictionary<int, InferenceContext> Forms = new() { [1] = Form(1), [2] = Form(2) };

    private static readonly Dictionary<int, InferenceContext> ShapeScenes = new() { [1] = Shapes(1), [2] = Shapes(2) };

    private static double V(string feature, VomElement e, InferenceContext context, FeatureParameters? p = null) =>
        Registry.Evaluate(feature, e, context, p ?? FeatureParameters.Empty).Value;

    private static FeatureParameters Params(params (string Name, object Value)[] values) =>
        FeatureParameters.From(values.ToDictionary(v => v.Name, v => JsonSerializer.SerializeToElement(v.Value)));

    public static TheoryData<int> Scales() => [1, 2];

    [Fact]
    public void Every_task_feature_is_registered_once_in_name_order()
    {
        Assert.Equal(TaskFeatures.Order(StringComparer.Ordinal), Registry.Names);
        Assert.Equal(TaskFeatures.Length, GeometricFeatures.All.Select(f => f.Name).Distinct().Count());
    }

    [Fact]
    public void The_schema_example_rule_validates_against_the_geometric_registry()
    {
        string schema = File.ReadAllText(Path.Combine(Uxc.Testing.TestPaths.RepositoryRoot, "rules", "grammar-rule.schema.json"));
        using JsonDocument doc = JsonDocument.Parse(schema);
        string[] used = [.. doc.RootElement.GetProperty("examples")[0].EnumerateObject()
            .Where(p => p.Name is "requires" or "evidence" or "counterEvidence")
            .SelectMany(p => p.Value.EnumerateArray()).Select(f => f.GetProperty("feature").GetString()!)
            .Where(f => f != "selectIndicatorRight")];   // a select-specific feature, added with the select rule (US2)

        Assert.NotEmpty(used);
        Assert.All(used, f => Assert.Contains(f, Registry.Names));
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Shape_features_tell_rectangles_rounding_circles_and_pills_apart(int s)
    {
        InferenceContext c = ShapeScenes[s];
        VomElement circle = At(c, Circle, s), pill = At(c, Pill, s), square = At(c, Square, s), rounded = At(c, Rounded, s);

        Assert.Equal(1, V("rectangleLike", square, c));
        Assert.True(V("rectangleLike", rounded, c) >= 0.9);
        Assert.Equal(0, V("rectangleLike", circle, c));
        Assert.Equal(0, V("rectangleLike", pill, c));

        Assert.Equal(0, V("roundedCorners", square, c));
        Assert.True(V("roundedCorners", rounded, c) >= 0.9);

        Assert.Equal(1, V("circleLike", circle, c));
        Assert.Equal(0, V("circleLike", pill, c));
        Assert.Equal(0, V("circleLike", square, c));

        Assert.Equal(1, V("capsuleLike", pill, c));
        Assert.Equal(0, V("capsuleLike", rounded, c));
        Assert.Equal(0, V("capsuleLike", circle, c));
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Rectangle_like_honours_max_radius_in_css_px(int s)
    {
        InferenceContext c = ShapeScenes[s];
        VomElement rounded = At(c, Rounded, s);

        Assert.True(V("rectangleLike", rounded, c, Params(("maxRadius", 8))) >= 0.9);
        Assert.Equal(0, V("rectangleLike", rounded, c, Params(("maxRadius", 4))));
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Aspect_ratio_defaults_to_wide_and_takes_a_band(int s)
    {
        InferenceContext f = Forms[s], c = ShapeScenes[s];
        VomElement input = At(f, Input1, s, PrimitiveType.RoundedRectangle), circle = At(c, Circle, s);

        Assert.Equal(1, V("aspectRatio", input, f));
        Assert.Equal(0, V("aspectRatio", circle, c));
        Assert.Equal(1, V("aspectRatio", circle, c, Params(("min", 0.8), ("max", 1.25))));
        Assert.Equal(0, V("aspectRatio", input, f, Params(("min", 0.8), ("max", 1.25))));
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Size_features_separate_small_single_line_and_multi_line_boxes(int s)
    {
        InferenceContext c = Forms[s];
        VomElement input = At(c, Input1, s, PrimitiveType.RoundedRectangle), area = At(c, TextArea, s), box = At(c, Checkbox, s);

        Assert.True(V("smallRelativeSize", box, c) >= 0.9);
        Assert.Equal(0, V("smallRelativeSize", input, c));

        Assert.True(V("singleLineHeight", input, c) >= 0.9);
        Assert.Equal(0, V("singleLineHeight", area, c));

        Assert.True(V("multiLineGeometry", area, c) >= 0.9);
        Assert.Equal(0, V("multiLineGeometry", input, c));
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Boundary_features_distinguish_border_fill_contrast_and_neither(int s)
    {
        InferenceContext c = Forms[s];
        VomElement input = At(c, Input1, s, PrimitiveType.RoundedRectangle), button = At(c, Button, s, PrimitiveType.RoundedRectangle);
        VomElement label = At(c, Label1, s, PrimitiveType.TextRegion);

        Assert.Equal(1, V("visibleBoundary", input, c));
        Assert.Equal(1, V("visibleBoundary", button, c));
        Assert.Equal(0, V("visibleBoundary", label, c));

        Assert.Equal(0, V("explicitBorderAbsent", input, c));
        Assert.Equal(1, V("explicitBorderAbsent", button, c));

        Assert.Equal(1, V("fillContrastToParent", button, c));
        Assert.Equal(0, V("fillContrastToParent", input, c));
        Assert.Equal(0, V("fillContrastToParent", button, c, Params(("minDeltaE", 60), ("fullDeltaE", 80))));
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Content_features_read_where_the_text_sits(int s)
    {
        InferenceContext c = Forms[s];
        VomElement filled = At(c, Input1, s, PrimitiveType.RoundedRectangle), empty = At(c, Input2, s, PrimitiveType.RoundedRectangle);
        VomElement button = At(c, Button, s, PrimitiveType.RoundedRectangle);

        Assert.True(V("centeredContent", button, c) >= 0.9);
        Assert.Equal(0, V("centeredContent", filled, c));
        Assert.Equal(0, V("centeredContent", empty, c));

        Assert.True(V("leftInnerPadding", filled, c) >= 0.9);
        Assert.Equal(0, V("leftInnerPadding", button, c));

        Assert.True(V("expectedPadding", filled, c) >= 0.9);
        Assert.True(V("expectedPadding", button, c) >= 0.9);
        Assert.Equal(0.5, V("expectedPadding", empty, c));   // indeterminate, not evidence either way

        Assert.Equal(1, V("innerText", filled, c));
        Assert.Equal(1, V("innerText", button, c));
        Assert.Equal(0, V("innerText", empty, c));
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Neighbour_features_find_labels_above_left_and_right(int s)
    {
        InferenceContext c = Forms[s], inline = InlineField(s);
        VomElement input = At(c, Input1, s, PrimitiveType.RoundedRectangle), area = At(c, TextArea, s);
        VomElement button = At(c, Button, s, PrimitiveType.RoundedRectangle), box = At(c, Checkbox, s);
        VomElement inlineInput = At(inline, InlineInput, s, PrimitiveType.RoundedRectangle);

        Assert.True(V("labelAbove", input, c) >= 0.9);
        Assert.True(V("labelAbove", area, c) >= 0.9);
        Assert.Equal(0, V("labelAbove", button, c));
        Assert.Equal(0, V("labelAbove", inlineInput, inline));

        Assert.True(V("labelLeft", inlineInput, inline) >= 0.9);
        Assert.Equal(0, V("labelLeft", input, c));

        Assert.True(V("adjacentTextRight", box, c) >= 0.9);
        Assert.Equal(0, V("adjacentTextRight", input, c));
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Structure_features_see_repetition_alignment_widths_and_form_context(int s)
    {
        InferenceContext c = Forms[s], shapes = ShapeScenes[s];
        VomElement input = At(c, Input1, s, PrimitiveType.RoundedRectangle), button = At(c, Button, s, PrimitiveType.RoundedRectangle);

        Assert.True(V("repeatedSibling", input, c) >= 0.7);
        Assert.Equal(0, V("repeatedSibling", button, c));

        Assert.True(V("alignedFormStructure", input, c) >= 0.7);
        Assert.True(V("alignedFormStructure", button, c) < 0.5);

        Assert.Equal(1, V("sameWidthAsSiblings", input, c));
        Assert.Equal(0, V("sameWidthAsSiblings", button, c));

        Assert.Equal(1, V("insideForm", button, c));
        Assert.Equal(0, V("insideForm", At(shapes, Square, s), shapes));
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void A_white_on_white_latent_input_keeps_its_evidence_and_is_not_penalised_for_lacking_a_border(int s)
    {
        (InferenceContext c, VomElement latent) = LatentField(s);

        Assert.Equal(1, V("rectangleLike", latent, c));
        Assert.True(V("singleLineHeight", latent, c) >= 0.9);
        Assert.True(V("labelAbove", latent, c) >= 0.9);
        Assert.True(V("leftInnerPadding", latent, c) >= 0.9);
        Assert.Equal(1, V("innerText", latent, c));
        Assert.Equal(0, V("visibleBoundary", latent, c));
        Assert.Contains("latent", Registry.Evaluate("visibleBoundary", latent, c, FeatureParameters.Empty).Detail, StringComparison.Ordinal);
        Assert.Equal(1, V("explicitBorderAbsent", latent, c));
    }

    public static TheoryData<string> Borders() => ["#DEE2E6", "#FF6500", "none"];

    [Theory]
    [MemberData(nameof(Borders))]
    public void Input_evidence_holds_for_each_border_colour_and_without_a_border(string border)
    {
        // "none": the edge is drawn in the fill colour, so the box is bounded by fill contrast alone.
        Rgba fill = border == "none" ? MatrixBuilder.Hex("#CFE2FF") : White;
        InferenceContext c = Form(1, border == "none" ? fill : MatrixBuilder.Hex(border), fill);
        VomElement input = At(c, Input1, 1, PrimitiveType.RoundedRectangle);

        foreach (string f in new[] { "rectangleLike", "singleLineHeight", "labelAbove", "innerText", "leftInnerPadding", "sameWidthAsSiblings" })
        {
            Assert.True(V(f, input, c) >= 0.9, $"{f} = {V(f, input, c)} with border {border}");
        }

        Assert.Equal(1, V("visibleBoundary", input, c));
        Assert.Equal(border == "none" ? 1 : 0, V("explicitBorderAbsent", input, c));
    }

    [Fact]
    public void Every_feature_scores_the_same_at_1x_and_2x()
    {
        foreach ((InferenceContext one, InferenceContext two) in new[] { (Forms[1], Forms[2]), (ShapeScenes[1], ShapeScenes[2]), (LatentField(1).Context, LatentField(2).Context) })
        {
            foreach (VomElement e in one.Vom.Elements)
            {
                VomElement twin = two.Vom.Elements.Single(t => t.PrimitiveType == e.PrimitiveType
                    && Math.Abs(t.Bounds.X - (2 * e.Bounds.X)) <= 2 && Math.Abs(t.Bounds.Y - (2 * e.Bounds.Y)) <= 2
                    && Math.Abs(t.Bounds.Width - (2 * e.Bounds.Width)) <= 3 && Math.Abs(t.Bounds.Height - (2 * e.Bounds.Height)) <= 3);
                foreach (string f in Registry.Names)
                {
                    double a = V(f, e, one), b = V(f, twin, two);
                    Assert.True(Math.Abs(a - b) <= 0.1, $"{f} on {e.Id} {e.PrimitiveType}: {a} at 1×, {b} at 2×");
                }
            }
        }
    }

    [Theory]
    [InlineData(RelativeTo.FontXHeight, "x-height")]
    [InlineData(RelativeTo.SiblingMedian, "sibling median")]
    [InlineData(RelativeTo.PageWidth, "page width")]
    [InlineData(RelativeTo.LocalDensity, "local gap")]
    public void Size_features_measure_against_the_rule_resolution(RelativeTo relativeTo, string unit)
    {
        InferenceContext c = Forms[1];
        VomElement input = At(c, Input1, 1, PrimitiveType.RoundedRectangle);
        FeatureParameters p = FeatureParameters.Empty with { RelativeTo = relativeTo };

        foreach (string f in new[] { "smallRelativeSize", "singleLineHeight", "multiLineGeometry", "leftInnerPadding", "expectedPadding" })
        {
            Assert.Contains(unit, Registry.Evaluate(f, input, c, p).Detail, StringComparison.Ordinal);
        }

        Assert.True(V("singleLineHeight", input, c, p) >= 0.8, $"singleLineHeight under {relativeTo}: {Registry.Evaluate("singleLineHeight", input, c, p).Detail}");
        Assert.Equal(0, V("multiLineGeometry", input, c, p));
    }

    [Fact]
    public void Ratio_bands_can_be_overridden_by_params()
    {
        InferenceContext c = Forms[1];
        VomElement input = At(c, Input1, 1, PrimitiveType.RoundedRectangle);   // 36 px tall, x-height 8: 4.5×

        Assert.Equal(1, V("singleLineHeight", input, c));
        Assert.True(V("singleLineHeight", input, c, Params(("maxRatio", 3.0))) < 0.5);
    }

    [Fact]
    public void Absolute_pixel_evidence_is_secondary_and_can_be_switched_off()
    {
        InferenceContext c = Forms[1];
        VomElement box = At(c, Checkbox, 1);
        FeatureParameters relativeOnly = FeatureParameters.Empty with { AllowAbsolutePx = false };

        // 18 px is 2.25 x-heights (in the band) and in the 8–24 CSS px band: both agree.
        Assert.Equal(1, V("smallRelativeSize", box, c));
        Assert.Equal(1, V("smallRelativeSize", box, c, relativeOnly));

        // The absolute share moves the value by at most 0.15.
        foreach (VomElement e in c.Vom.Elements)
        {
            Assert.True(Math.Abs(V("singleLineHeight", e, c) - V("singleLineHeight", e, c, relativeOnly)) <= 0.15 + 1e-9);
        }
    }

    [Fact]
    public void Every_feature_is_bounded_and_deterministic_on_every_element()
    {
        foreach (InferenceContext c in new[] { Forms[1], ShapeScenes[2], LatentField(1).Context, InlineField(2) })
        {
            foreach (RelativeTo r in Enum.GetValues<RelativeTo>())
            {
                FeatureParameters p = FeatureParameters.Empty with { RelativeTo = r };
                foreach (VomElement e in c.Vom.Elements)
                {
                    foreach (IFeatureExtractor f in GeometricFeatures.All)
                    {
                        FeatureValue first = f.Evaluate(e, c, p), second = f.Evaluate(e, c, p);
                        Assert.InRange(first.Value, 0, 1);
                        Assert.Equal((first.Value, first.Detail), (second.Value, second.Detail));
                        Assert.False(string.IsNullOrWhiteSpace(first.Detail));
                    }
                }
            }
        }

        // Two independent builds of the same scene give identical values and details.
        InferenceContext a = Form(1), b = Form(1);
        Assert.Equal(
            a.Vom.Elements.SelectMany(e => GeometricFeatures.All.Select(f => f.Evaluate(e, a, FeatureParameters.Empty))).Select(v => (v.Value, v.Detail)),
            b.Vom.Elements.SelectMany(e => GeometricFeatures.All.Select(f => f.Evaluate(e, b, FeatureParameters.Empty))).Select(v => (v.Value, v.Detail)));
    }

    [Theory]
    [InlineData(RadiusStyle.Large)]
    [InlineData(RadiusStyle.Pill)]
    public void Anti_aliasing_specks_of_rounded_corners_are_not_content(RadiusStyle radius)
    {
        // At 2x, large and pill corners leave anti-aliasing specks inside the border as separate tiny regions. Placed
        // symmetrically, they once made an empty box look centred with zero padding (found by the T061 rule matrix).
        MatrixStyle style = new(2, true, radius, Palette.BootstrapLike, FillEqualsParent: false);
        Rules.Baseline.Scene scene = Rules.Baseline.BaselineScenes.Form(style);
        VomElement empty = Rules.Baseline.BaselineRules.At(scene.Context, scene.Boxes["input2"], e => e.PrimitiveType != PrimitiveType.TextRegion);

        Assert.Contains(scene.Context.Children(empty), x => Math.Max(x.Bounds.Width, x.Bounds.Height) <= 4);   // the specks exist
        Assert.DoesNotContain(scene.Context.Children(empty), x => x.PrimitiveType == PrimitiveType.TextRegion);
        Assert.Equal(0, V("centeredContent", empty, scene.Context));
        Assert.Equal(0.5, V("expectedPadding", empty, scene.Context));   // no content: indeterminate, not zero
    }
}
