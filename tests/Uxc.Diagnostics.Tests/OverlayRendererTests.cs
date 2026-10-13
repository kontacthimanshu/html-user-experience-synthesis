using System.Text;
using Cssimg.Core.Pixels;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Ledger;
using Uxc.Diagnostics.Overlays;
using Uxc.Generation.Html;
using Uxc.Grammar.Features;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Ingestion;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Semantic;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;
using Uxc.Spatial;
using Uxc.Testing;
using Uxc.Validation;
using Uxc.Vom;

namespace Uxc.Diagnostics.Tests;

/// <summary>
/// <see cref="OverlayRenderer"/> (tasks.md T173; contracts/run-artifacts.md §7; FR-182/183) on the login golden: every layer of
/// the contract is a PNG of the source's size drawn over it, differences only for a validated run, <c>index.html</c> toggles
/// each layer without script, and the files are byte-stable.
/// </summary>
public sealed class OverlayRendererTests
{
    private static readonly ArtifactHeader Header = new("r-test", "uxc test", "sha256:" + new string('0', 64));

    private static readonly Lazy<OverlayInputs> Login = new(() =>
    {
        PixelMatrix m = new ImageIngestor().Ingest(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic", "mockup.png")).Matrix;
        RegionLedger ledger = new();
        Uxc.Vom.Vom vom = new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(m, ledger), 1);
        SpatialGraph graph = new SpatialGraphBuilder().Build(vom);
        InferenceContext context = new(vom, graph, new RelationalGeometryBuilder().Build(vom, graph), pixels: m);
        FeatureRegistry features = new();
        foreach (Type t in typeof(IFeatureExtractor).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false, IsPublic: true } && typeof(IFeatureExtractor).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            features.Register((IFeatureExtractor)Activator.CreateInstance(t)!);
        }

        RuleSet rules = new RuleLoader().Load([Path.Combine(TestPaths.RepositoryRoot, "rules")]);
        CandidateScoring scoring = new CandidateScorer(features).Score(rules, context);
        SemanticUiModel model = new SemanticModelBuilder().Build(new SemanticInputs("sha256:" + new string('0', 64), context, scoring), ledger);
        return new OverlayInputs { Source = m, Vom = vom, Geometry = context.Geometry, Model = model, Header = Header };
    });

    private static ValidationReport Validated(params Box[] differences) => new()
    {
        Breakpoint = "source", SourcePxr = "artifacts/source.pxr", VisualSimilarity = 0.97, Threshold = 0.99,
        HardGateFailures = [new HardGateFailure(new ElementId(IdStage.Vom, 3), PrimitiveType.TextRegion, new Box(10, 10, 40, 12))],
        Passed = false, Validated = true, Iterations = [new(0, 0.97, [])],
        UnresolvedDifferences = [.. differences.Select((b, i) => new VisualDifference
        {
            Id = new ElementId(IdStage.Diff, i), Category = DifferenceCategory.Color, Region = b, Magnitude = 0.2, SourceValue = "#FFFFFF", Resolved = false,
        })],
        EnvironmentDrift = [], TextEffectFallbacks = [], Disclaimer = ValidationReport.DisclaimerText,
        Breakpoints = [new BreakpointCheck("sm", 576, 800, 576, false, [], [], "artifacts/render/sm.png", [])],
    };

    private static Image<Rgb24> Png(OutputFile f) => Image.Load<Rgb24>(f.Content);

    [Fact]
    public void Every_contract_layer_is_a_png_of_the_source_size_and_differences_need_a_validated_run()
    {
        OverlayInputs inputs = Login.Value;
        IReadOnlyList<OutputFile> unvalidated = OverlayRenderer.Render(inputs);

        string[] layers = ["alignment.png", "boundaries-explicit.png", "boundaries-latent.png", "classifications.png", "containers.png", "layout-groups.png", "primitive-ids.png", "unknown-regions.png"];
        Assert.Equal([.. layers.Append("index.html").Order(StringComparer.Ordinal)], unvalidated.Select(f => f.Path));
        Assert.All(unvalidated.Where(f => f.Path.EndsWith(".png", StringComparison.Ordinal)), f =>
        {
            using Image<Rgb24> image = Png(f);
            Assert.Equal((inputs.Source.Width, inputs.Source.Height), (image.Width, image.Height));
        });

        IReadOnlyList<OutputFile> validated = OverlayRenderer.Render(inputs with { Report = Validated(new Box(500, 400, 60, 20)) });
        Assert.Contains(validated, f => f.Path == "differences-source.png");
    }

    [Fact]
    public void Classifications_are_drawn_in_their_state_colour_on_the_controls()
    {
        OverlayInputs inputs = Login.Value;
        OutputFile classifications = OverlayRenderer.Render(inputs).Single(f => f.Path == "classifications.png");
        using Image<Rgb24> image = Png(classifications);

        // The email field is Confirmed: its bottom edge (clear of the label chip) carries the Confirmed green.
        SemanticControl email = inputs.Model.Controls.Single(c => c.Type == ControlType.TextInput && inputs.Vom[c.VomId].Bounds.IoU(new Box(471, 347, 340, 38)) >= 0.9);
        Box box = inputs.Vom[email.VomId].Bounds;
        Assert.Equal(new Rgb24(0, 140, 60), image[box.X + (box.Width / 2), box.Bottom - 1]);
    }

    [Fact]
    public void Differences_and_hard_gate_failures_are_marked_where_they_are()
    {
        OverlayInputs inputs = Login.Value;
        Box diff = new(600, 700, 50, 30);
        using Image<Rgb24> image = Png(OverlayRenderer.Render(inputs with { Report = Validated(diff) }).Single(f => f.Path == "differences-source.png"));
        using Image<Rgb24> plain = Png(OverlayRenderer.Render(inputs).Single(f => f.Path == "unknown-regions.png"));

        Rgb24 inside = image[diff.X + 25, diff.Bottom - 5], before = plain[diff.X + 25, diff.Bottom - 5];
        Assert.True(inside.R > inside.G + 30, $"the difference is tinted red: {inside}");
        Assert.NotEqual(before, inside);
        Assert.Equal(new Rgb24(200, 0, 160), image[30, 10 + 12 - 1]);   // the hard-gate failure's bottom edge
    }

    [Fact]
    public void Index_toggles_every_layer_without_script_and_lists_the_breakpoints()
    {
        IReadOnlyList<OutputFile> files = OverlayRenderer.Render(Login.Value with { Report = Validated() });
        string html = Encoding.UTF8.GetString(files.Single(f => f.Path == "index.html").Content);

        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("http", html, StringComparison.OrdinalIgnoreCase);
        foreach (OutputFile png in files.Where(f => f.Path.EndsWith(".png", StringComparison.Ordinal)))
        {
            Assert.Contains($"src=\"{png.Path}\"", html, StringComparison.Ordinal);
        }

        int layers = files.Count(f => f.Path.EndsWith(".png", StringComparison.Ordinal));
        Assert.Equal(layers, html.Split("type=\"checkbox\"").Length - 1);
        Assert.Contains("sm (576px): no regressions", html, StringComparison.Ordinal);
    }

    [Fact]
    public void The_overlays_are_byte_stable()
    {
        OverlayInputs inputs = Login.Value with { Report = Validated(new Box(500, 400, 60, 20)) };

        Assert.Equal(OverlayRenderer.Render(inputs).Select(f => (f.Path, Convert.ToHexString(f.Content))), OverlayRenderer.Render(inputs).Select(f => (f.Path, Convert.ToHexString(f.Content))));
    }

    [Fact]
    public void Every_label_character_has_a_glyph()
    {
        // Types, layout kinds, unknown kinds and difference categories are all drawn in the built-in font (no '?' fallback).
        string[] words = [.. Enum.GetNames<ControlType>(), .. Enum.GetNames<ContainerType>(), .. Enum.GetNames<LayoutKind>(), .. Enum.GetNames<UnknownKind>(), .. Enum.GetNames<DifferenceCategory>(), "MISSING 0123456789 0.96"];
        string question = string.Concat(Enumerable.Range(0, 7).SelectMany(y => Enumerable.Range(0, 5).Select(x => LabelFont.IsSet('?', x, y) ? '#' : '.')));
        Assert.All(words.SelectMany(w => w).Where(c => c != '?').Distinct(), c =>
            Assert.NotEqual(question, string.Concat(Enumerable.Range(0, 7).SelectMany(y => Enumerable.Range(0, 5).Select(x => LabelFont.IsSet(c, x, y) ? '#' : '.')))));
    }
}
