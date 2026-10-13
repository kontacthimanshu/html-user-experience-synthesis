using System.Text.Json;
using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Errors;
using Uxc.Core.Ledger;
using Uxc.Grammar.Features;
using Uxc.Grammar.Rules;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Spatial;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Grammar.Tests.Features;

// Feature extractor contract, registry and inference context (written first, for tasks.md T041).
public sealed class FeatureRegistryTests
{
    private sealed class Constant(string name, double value) : IFeatureExtractor
    {
        public string Name => name;

        public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters) =>
            new(value * parameters.GetDouble("scale", 1), $"constant {value}");
    }

    private sealed class WidthOverScale : IFeatureExtractor
    {
        public string Name => "widthOverScale";

        public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
        {
            double scale = context.Scale(element.Id, parameters.RelativeTo);
            return new FeatureValue(element.Bounds.Width / (scale * parameters.Tolerance("factor", 10)), $"width {element.Bounds.Width} / scale {scale}");
        }
    }

    private static InferenceContext Context(PixelMatrix m)
    {
        PrimitiveDetection detection = new PrimitiveDetector(new SegmentationConfig()).Detect(m, new RegionLedger());
        Uxc.Vom.Vom vom = new VomBuilder().Build(detection, 1);
        SpatialGraph graph = new SpatialGraphBuilder().Build(vom);
        return new InferenceContext(vom, graph, new RelationalGeometryBuilder().Build(vom, graph));
    }

    // A bordered input containing the word "ln" (x-height 8), and a bare grey bar beside it.
    private static PixelMatrix Form() =>
        new MatrixBuilder(300, 100, MatrixBuilder.White)
            .Fill(20, 20, 140, 40, MatrixBuilder.White).Border(20, 20, 140, 40, MatrixBuilder.Hex("#FF6500"), 2)
            .Fill(30, 30, 2, 12, MatrixBuilder.Hex("#1B1B34")).Fill(35, 34, 7, 2, MatrixBuilder.Hex("#1B1B34"))
            .Fill(35, 34, 2, 8, MatrixBuilder.Hex("#1B1B34")).Fill(40, 34, 2, 8, MatrixBuilder.Hex("#1B1B34"))
            .Fill(190, 20, 90, 40, MatrixBuilder.Hex("#CECECE"))
            .Build();

    [Fact]
    public void Registered_extractors_are_evaluated_by_name_with_their_parameters()
    {
        FeatureRegistry registry = new();
        registry.Register(new Constant("half", 0.5));
        InferenceContext context = Context(Form());

        FeatureValue value = registry.Evaluate("half", context.Vom.Root, context,
            FeatureParameters.From(new Dictionary<string, JsonElement> { ["scale"] = JsonSerializer.SerializeToElement(1.5) }));

        Assert.Equal(0.75, value.Value);
        Assert.Equal("constant 0.5", value.Detail);
    }

    [Fact]
    public void Names_are_sorted_and_feed_the_rule_validator()
    {
        FeatureRegistry registry = new();
        registry.Register(new Constant("rectangleLike", 1));
        registry.Register(new Constant("labelAbove", 1));

        Assert.Equal(["labelAbove", "rectangleLike"], registry.Names);
        Assert.Empty(new RuleValidator(registry.Names).Validate(new RuleSet([], [], [], "sha256:" + new string('0', 64))));
    }

    [Fact]
    public void Duplicate_names_and_invalid_names_are_refused_at_registration()
    {
        FeatureRegistry registry = new();
        registry.Register(new Constant("labelAbove", 1));

        Assert.Throws<ArgumentException>(() => registry.Register(new Constant("labelAbove", 0)));
        Assert.Throws<ArgumentException>(() => registry.Register(new Constant("label-above", 0)));
    }

    [Fact]
    public void Evaluating_an_unknown_feature_is_an_invalid_request()
    {
        InferenceContext context = Context(Form());

        UxcRefusal e = Assert.ThrowsAny<UxcRefusal>(() => new FeatureRegistry().Evaluate("nope", context.Vom.Root, context, FeatureParameters.Empty));

        Assert.Equal(ExitCode.InvalidRequest, e.ExitCode);
        Assert.Contains("nope", e.Found, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1.7, 1.0)]
    [InlineData(-0.2, 0.0)]
    [InlineData(0.42, 0.42)]
    public void Feature_values_are_clamped_to_the_unit_interval(double raw, double expected)
    {
        Assert.Equal(expected, new FeatureValue(raw, "x").Value);
    }

    [Fact]
    public void A_NaN_feature_value_is_a_defect_not_a_score()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FeatureValue(double.NaN, "x"));
    }

    [Fact]
    public void Parameters_expose_params_tolerances_and_resolution_from_a_rule()
    {
        GrammarRule rule = ReadTemp("""
            { "id": "p", "version": "1.0.0", "target": "P", "appliesTo": ["Rectangle"],
              "evidence": [{ "feature": "widthOverScale", "weight": 1, "params": { "factor": 4, "mode": "strict", "on": true } }],
              "thresholds": { "probable": 0.5, "confirmed": 0.9 },
              "tolerances": { "factor": 20, "gapPx": 3 },
              "resolution": { "relativeTo": "pageWidth" } }
            """);

        FeatureParameters p = FeatureParameters.For(rule.Evidence[0], rule);

        Assert.Equal(4, p.GetDouble("factor", 0));
        Assert.Equal("strict", p.GetString("mode", ""));
        Assert.True(p.GetBool("on", false));
        Assert.Equal(7, p.GetDouble("missing", 7));
        Assert.Equal(20, p.Tolerance("factor", 0));   // rule tolerances, separate from params
        Assert.Equal(3, p.Tolerance("gapPx", 0));
        Assert.Equal(1, p.Tolerance("absent", 1));
        Assert.Equal(RelativeTo.PageWidth, p.RelativeTo);
        Assert.Equal(RelativeTo.FontXHeight, FeatureParameters.Empty.RelativeTo);
    }

    [Fact]
    public void The_context_scales_by_font_x_height_sibling_median_page_width_and_density()
    {
        InferenceContext context = Context(Form());
        VomElement input = context.Vom.Elements.Single(e => e.Border is not null);
        VomElement text = context.Vom.Elements.Single(e => e.PrimitiveType == PrimitiveType.TextRegion);
        VomElement bar = context.Vom.Elements.Single(e => e.Fill == Uxc.Core.Colors.Color.Parse("#CECECE"));

        Assert.Equal(text.Text!.XHeight, context.Scale(text.Id, RelativeTo.FontXHeight));
        Assert.Equal(text.Text.XHeight, context.Scale(input.Id, RelativeTo.FontXHeight));   // from its text child
        Assert.Equal(text.Text.XHeight, context.Scale(bar.Id, RelativeTo.FontXHeight));     // page median: no text of its own
        Assert.Equal(context.Graph.LocalScale[bar.Id], context.Scale(bar.Id, RelativeTo.SiblingMedian));
        Assert.Equal(300, context.Scale(bar.Id, RelativeTo.PageWidth));
        Assert.Equal(30, context.Scale(input.Id, RelativeTo.LocalDensity));   // the 30 px gap to the bar
        Assert.Single(context.TextLines);
    }

    [Fact]
    public void The_context_navigates_the_tree_and_the_graph()
    {
        InferenceContext context = Context(Form());
        VomElement input = context.Vom.Elements.Single(e => e.Border is not null);
        VomElement text = context.Vom.Elements.Single(e => e.PrimitiveType == PrimitiveType.TextRegion);

        Assert.Equal(input.Id, context.Parent(text)!.Id);
        Assert.Equal([text.Id], context.Children(input).Select(e => e.Id));
        Assert.Contains(context.Siblings(input), s => s.Fill == Uxc.Core.Colors.Color.Parse("#CECECE"));
        Assert.NotNull(context.Edge(text.Id, RelationKind.ContainedBy, input.Id));
        Assert.Null(context.RecognizedText(text.Id));   // no OCR yet
    }

    [Fact]
    public void Extractors_receive_the_rule_resolution()
    {
        FeatureRegistry registry = new();
        registry.Register(new WidthOverScale());
        InferenceContext context = Context(Form());
        VomElement bar = context.Vom.Elements.Single(e => e.Fill == Uxc.Core.Colors.Color.Parse("#CECECE"));

        FeatureValue value = registry.Evaluate("widthOverScale", bar, context, FeatureParameters.Empty with { RelativeTo = RelativeTo.PageWidth });

        Assert.Equal(90.0 / (300 * 10), value.Value, 6);
    }

    private static GrammarRule ReadTemp(string json)
    {
        string path = Path.Combine(Path.GetTempPath(), $"p-{Guid.NewGuid():N}.rule.json");
        File.WriteAllText(path, json);
        try
        {
            return RuleLoader.Read(path);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
