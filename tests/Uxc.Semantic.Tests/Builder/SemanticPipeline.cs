using System.Collections.Concurrent;
using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Ledger;
using Uxc.Grammar.Features;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Ingestion;
using Uxc.Layout;
using Uxc.Primitives;
using Uxc.Semantic.Model;
using Uxc.Spatial;
using Uxc.Testing;
using Uxc.Text.Lines;
using Uxc.Text.Ocr;
using Uxc.Vom;

namespace Uxc.Semantic.Tests.Builder;

/// <summary>The US1 pipeline up to the semantic model, on the golden mock-ups, with the built-in rules.</summary>
public static class SemanticPipeline
{
    public const string Login = "synthetic/login-basic/mockup.png";
    public const string Desktop = "synthetic/desktop-mixed/mockup.png";
    public const string Projectmock = "curated/projectmock/mockup.png";
    public const string Typography = "synthetic/typography/mockup.png";

    public sealed record Run(SemanticInputs Inputs, RegionLedger Ledger, SemanticUiModel Model);

    private static readonly ConcurrentDictionary<string, Lazy<Run>> Runs = new();

    private static readonly Lazy<(FeatureRegistry Registry, RuleSet Rules)> Grammar = new(() =>
    {
        FeatureRegistry registry = new();
        foreach (Type t in typeof(IFeatureExtractor).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false, IsPublic: true } && typeof(IFeatureExtractor).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            registry.Register((IFeatureExtractor)Activator.CreateInstance(t)!);
        }

        return (registry, new RuleLoader().Load([Path.Combine(TestPaths.RepositoryRoot, "rules")]));
    });

    /// <summary>
    /// The pipeline's result for <paramref name="mockup"/>; <paramref name="ocr"/> false runs it with <c>--ocr none</c>.
    /// A different <paramref name="run"/> name gives an independent run of the same inputs.
    /// </summary>
    public static Run For(string mockup, bool ocr = true, string run = "") => Runs.GetOrAdd($"{mockup}|{ocr}|{run}", key => new Lazy<Run>(() =>
    {
        PixelMatrix matrix = new ImageIngestor().Ingest(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", mockup)).Matrix;
        RegionLedger ledger = new();
        PrimitiveDetection detection = new PrimitiveDetector(new SegmentationConfig()).Detect(matrix, ledger);
        Uxc.Vom.Vom vom = new VomBuilder().Build(detection, 1);
        SpatialGraph graph = new SpatialGraphBuilder().Build(vom);
        InferenceContext context = new(vom, graph, new RelationalGeometryBuilder().Build(vom, graph));
        CandidateScoring scoring = new CandidateScorer(Grammar.Value.Registry).Score(Grammar.Value.Rules, context);
        TextLayout layout = new TextLineDetector().Detect(vom, detection, matrix);
        OcrResult result;
        lock (Gate)
        {
            using ITextRecognizer recognizer = ocr ? new TesseractRecognizer(Path.Combine(TestPaths.RepositoryRoot, "tools", "tessdata", "eng.traineddata")) : new NoOcrRecognizer();
            result = TextRecognition.Recognize(recognizer, layout, 0.80);
        }

        SemanticInputs inputs = new(matrix.SourceDigest, context, scoring, result, layout, new LayoutInferrer().Infer(vom, graph));
        return new Run(inputs, ledger, new SemanticModelBuilder().Build(inputs, ledger));
    })).Value;

    private static readonly Lock Gate = new();
}
