using System.Text;
using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Diagnostics.Explanations;
using Uxc.Grammar.Features;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Ingestion;
using Uxc.Primitives;
using Uxc.Semantic;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;
using Uxc.Spatial;
using Uxc.Testing;
using Uxc.Vom;

namespace Uxc.Diagnostics.Tests;

/// <summary>
/// <see cref="ExplanationBuilder"/> (tasks.md T171; spec US12) on the login golden's real scoring and model: every control and
/// drawn container has one entry; a winner's evidence contributions account for its score; competitors are sorted; the ledger
/// line names each source region's final disposition; and the artefact is byte-stable.
/// </summary>
public sealed class ExplanationBuilderTests
{
    private static readonly Box Email = new(471, 347, 340, 38);

    private sealed record Built(SemanticUiModel Model, CandidateScoring Scoring, RegionLedger Ledger, Uxc.Vom.Vom Vom);

    private static readonly Lazy<Built> Login = new(() =>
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
        return new Built(model, scoring, ledger, vom);
    });

    private static ElementId EmailId(Built b) => b.Vom.Elements.Where(e => e.ParentId is not null && e.Bounds.IoU(Email) >= 0.9).OrderByDescending(e => e.Bounds.IoU(Email)).First().Id;

    [Fact]
    public void Every_control_and_drawn_container_has_one_entry()
    {
        Built b = Login.Value;
        SortedDictionary<ElementId, Explanation> entries = ExplanationBuilder.Build(b.Model, b.Scoring, b.Ledger);

        ElementId[] expected = [.. b.Model.Controls.Select(c => c.Id), .. b.Model.Containers.Where(c => c.VomId is not null).Select(c => c.Id)];
        Assert.Equal(expected.Order(), entries.Keys);   // in semantic id order
        Assert.All(b.Model.Controls, c => Assert.Equal((c.VomId, c.Type.ToString()), (entries[c.Id].VomId, entries[c.Id].Type)));
    }

    [Fact]
    public void A_winners_contributions_account_for_its_score_and_competitors_are_sorted()
    {
        Built b = Login.Value;
        Explanation email = ExplanationBuilder.Build(b.Model, b.Scoring, b.Ledger)[EmailId(b).WithStage(IdStage.Sem)];

        ExplainedWinner winner = email.Winner!;
        Assert.Equal(("TextInput", "text-input", ConfidenceState.Confirmed), (winner.Type, winner.RuleId, winner.State));
        double sum = winner.Evidence.Sum(e => e.Contribution) + winner.CounterEvidence.Sum(e => e.Contribution);
        Assert.Equal(Math.Round(Math.Clamp(sum, 0, 1), 6), Math.Round(winner.Score, 6));
        Assert.All(winner.CounterEvidence, e => Assert.True(e.Contribution <= 0));
        Assert.Equal(email.Competing.Select(c => c.Score).OrderByDescending(s => s), email.Competing.Select(c => c.Score));
        Assert.DoesNotContain(email.Competing, c => c.RuleId == winner.RuleId);
    }

    [Fact]
    public void The_ledger_line_names_each_source_regions_final_disposition()
    {
        Built b = Login.Value;
        ElementId sem = EmailId(b).WithStage(IdStage.Sem);
        Explanation email = ExplanationBuilder.Build(b.Model, b.Scoring, b.Ledger)[sem];

        Assert.NotEmpty(email.SourceRegions);
        Assert.Equal(email.SourceRegions.Order(), email.SourceRegions);
        string[] parts = email.Ledger.Split("; ");
        Assert.Equal(email.SourceRegions.Count, parts.Length);
        Assert.All(parts.Zip(email.SourceRegions), p => Assert.Equal($"{p.Second} Classified → {sem}", p.First));
    }

    [Fact]
    public void The_artefact_is_byte_stable()
    {
        Built b = Login.Value;
        ArtifactHeader header = new("r-test", "uxc test", "sha256:" + new string('0', 64));

        byte[] first = ExplanationBuilder.Serialize(header, ExplanationBuilder.Build(b.Model, b.Scoring, b.Ledger));
        byte[] second = ExplanationBuilder.Serialize(header, ExplanationBuilder.Build(b.Model, b.Scoring, b.Ledger));

        Assert.Equal(first, second);
        string json = Encoding.UTF8.GetString(first);
        Assert.Contains("\"schema\": \"uxc/explanations@1\"", json, StringComparison.Ordinal);
        Assert.Contains("\"contribution\"", json, StringComparison.Ordinal);
    }
}
