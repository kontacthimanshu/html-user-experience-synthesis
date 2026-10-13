using System.Text.Json;
using Cssimg.Pxr;
using Uxc.Core.Geometry;
using Uxc.Grammar.Features;
using Uxc.Grammar.Features.Geometric;
using Uxc.Primitives.Shapes;
using Uxc.Testing;
using Uxc.Vom;

namespace Uxc.Grammar.Tests.Features.Geometric;

// Curated-mock-up tests for T042 (constitution § Task Prerequisite: Curated Mock-ups). expected.json is
// review.status "draft", so these passes are provisional. Values are measured on the real mock-up: orange 3 px borders
// on white, white-on-white fields, a non-Bootstrap palette.
public sealed class ProjectmockGeometricTests
{
    private static readonly FeatureRegistry Registry = new FeatureRegistry().RegisterGeometric();

    private static readonly Lazy<InferenceContext> Built = new(() =>
        GeometricScene.Context(PxrDecoder.Decode(File.ReadAllBytes(Path.Combine(TestPaths.Curated("projectmock"), "source.pxr"))), 1));

    private static readonly Lazy<Dictionary<string, (string Type, Box Box, string? LabelFor)>> Controls = new(() =>
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.Curated("projectmock"), "expected.json")));
        return doc.RootElement.GetProperty("controls").EnumerateArray().ToDictionary(
            c => c.GetProperty("id").GetString()!,
            c =>
            {
                JsonElement b = c.GetProperty("box");
                return (c.GetProperty("type").GetString()!,
                    new Box(b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32()),
                    c.TryGetProperty("labelFor", out JsonElement f) ? f.GetString() : null);
            });
    });

    private static VomElement Element(string id)
    {
        (string type, Box box, _) = Controls.Value[id];
        bool text = type is "Heading" or "Label" or "Paragraph";
        return GeometricScene.At(Built.Value, box, 1, text ? PrimitiveType.TextRegion : PrimitiveType.RoundedRectangle, text ? 3 : 1);
    }

    private static double V(string feature, string id) => Registry.Evaluate(feature, Element(id), Built.Value, FeatureParameters.Empty).Value;

    public static TheoryData<string> LabelledControls() => [.. Controls.Value.Values.Where(c => c.LabelFor is not null).Select(c => c.LabelFor!)];

    public static TheoryData<string> TextInputs() => [.. Controls.Value.Where(c => c.Value.Type == "TextInput").Select(c => c.Key)];

    [Theory]
    [MemberData(nameof(LabelledControls))]
    public void Every_labelled_control_has_its_label_above(string control)
    {
        Assert.True(V("labelAbove", control) >= 0.9, Registry.Evaluate("labelAbove", Element(control), Built.Value, FeatureParameters.Empty).Detail);
        Assert.Equal(0, V("labelLeft", control));
    }

    [Theory]
    [MemberData(nameof(TextInputs))]
    public void Text_inputs_carry_the_input_evidence(string id)
    {
        foreach (string f in new[] { "rectangleLike", "singleLineHeight", "visibleBoundary", "sameWidthAsSiblings", "insideForm" })
        {
            Assert.True(V(f, id) >= 0.9, $"{id}.{f} = {V(f, id)}");
        }

        Assert.True(V("repeatedSibling", id) >= 0.75);
        Assert.True(V("alignedFormStructure", id) >= 0.7);
        Assert.Equal(0, V("multiLineGeometry", id));
        Assert.Equal(0, V("centeredContent", id));
        Assert.Equal(0, V("explicitBorderAbsent", id));
        Assert.Equal(0, V("fillContrastToParent", id));   // white on white: only the border bounds it
    }

    [Theory]
    [InlineData("currency")]
    [InlineData("resource-group")]
    public void Filled_inputs_hold_left_aligned_text(string id)
    {
        Assert.Equal(1, V("innerText", id));
        Assert.True(V("leftInnerPadding", id) >= 0.9);
        Assert.True(V("expectedPadding", id) >= 0.9);
    }

    [Fact]
    public void The_text_area_is_multi_line_not_single_line()
    {
        Assert.Equal(1, V("multiLineGeometry", "purpose"));
        Assert.Equal(0, V("singleLineHeight", "purpose"));
        Assert.Equal(0, V("repeatedSibling", "purpose"));
    }

    [Fact]
    public void The_select_value_is_left_aligned_despite_its_chevron()
    {
        Assert.Equal(0, V("centeredContent", "regions"));
        Assert.True(V("leftInnerPadding", "regions") >= 0.9);
        Assert.True(V("singleLineHeight", "regions") >= 0.9);
    }

    [Fact]
    public void The_button_is_a_filled_box_with_centred_text_among_labelled_controls()
    {
        foreach (string f in new[] { "centeredContent", "fillContrastToParent", "explicitBorderAbsent", "innerText", "insideForm", "singleLineHeight", "expectedPadding" })
        {
            Assert.True(V(f, "create") >= 0.9, $"create.{f} = {V(f, "create")}");
        }

        Assert.Equal(0, V("labelAbove", "create"));
        Assert.Equal(0, V("leftInnerPadding", "create"));
        Assert.Equal(0, V("repeatedSibling", "create"));
    }

    [Theory]
    [MemberData(nameof(TextInputs))]
    public void The_schema_example_text_input_evidence_reaches_probable_on_every_text_input(string id)
    {
        // The example rule's weights (rules/grammar-rule.schema.json, tasks.md T063); scoring itself is T043.
        (string Feature, double Weight)[] evidence =
        [
            ("singleLineHeight", 0.15), ("visibleBoundary", 0.15), ("labelAbove", 0.15), ("innerText", 0.10),
            ("repeatedSibling", 0.15), ("alignedFormStructure", 0.20), ("expectedPadding", 0.10),
        ];
        double score = evidence.Sum(e => e.Weight * V(e.Feature, id)) - (0.20 * V("centeredContent", id));

        Assert.True(score >= 0.6, $"{id}: {score}");
    }
}
