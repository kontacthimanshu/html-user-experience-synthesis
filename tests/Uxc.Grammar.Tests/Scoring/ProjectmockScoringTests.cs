using System.Text.Json;
using Cssimg.Pxr;
using Uxc.Core.Geometry;
using Uxc.Core.Inference;
using Uxc.Grammar.Features;
using Uxc.Grammar.Features.Geometric;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Features.Geometric;
using Uxc.Primitives.Shapes;
using Uxc.Testing;
using Uxc.Vom;

namespace Uxc.Grammar.Tests.Scoring;

// Curated-mock-up tests for T043 (constitution § Task Prerequisite: Curated Mock-ups). expected.json is review.status
// "draft", so these passes are provisional. The rules are provisional stand-ins built from the geometric features: the
// schema example text-input rule (without the US2 selectIndicatorRight), and a button and a text-area rule shaped like
// tasks.md T064 and T085. The shipped rule files arrive with those tasks.
public sealed class ProjectmockScoringTests
{
    private static readonly Lazy<InferenceContext> Built = new(() =>
        GeometricScene.Context(PxrDecoder.Decode(File.ReadAllBytes(Path.Combine(TestPaths.Curated("projectmock"), "source.pxr"))), 1));

    private static readonly Lazy<Dictionary<string, (string Type, Box Box)>> Controls = new(() =>
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.Curated("projectmock"), "expected.json")));
        return doc.RootElement.GetProperty("controls").EnumerateArray().ToDictionary(
            c => c.GetProperty("id").GetString()!,
            c =>
            {
                JsonElement b = c.GetProperty("box");
                return (c.GetProperty("type").GetString()!,
                    new Box(b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32()));
            });
    });

    private static WeightedFeature W(string feature, double weight) => new() { Feature = feature, Weight = weight };

    private static GrammarRule Rule(string id, string target, WeightedFeature[] evidence, WeightedFeature[] counter) => new()
    {
        Id = id,
        Version = "0.0.1",
        Target = target,
        AppliesTo = [RuleTarget.Rectangle, RuleTarget.RoundedRectangle, RuleTarget.Latent],
        Requires = [new FeatureRef { Feature = "rectangleLike" }],
        Evidence = evidence,
        CounterEvidence = counter,
        Thresholds = new RuleThresholds { Probable = 0.6, Confirmed = 0.8 },
    };

    private static readonly GrammarRule[] Rules =
    [
        Rule("text-input", "TextInput",
            [W("singleLineHeight", 0.15), W("visibleBoundary", 0.15), W("labelAbove", 0.15), W("innerText", 0.10), W("repeatedSibling", 0.15), W("alignedFormStructure", 0.20), W("expectedPadding", 0.10)],
            [W("centeredContent", 0.20)]),
        Rule("button", "Button",
            [W("centeredContent", 0.25), W("singleLineHeight", 0.15), W("fillContrastToParent", 0.20), W("expectedPadding", 0.15), W("insideForm", 0.15), W("repeatedSibling", 0.10)],
            [W("labelAbove", 0.20), W("leftInnerPadding", 0.20)]),
        Rule("text-area", "TextArea",
            [W("multiLineGeometry", 0.35), W("labelAbove", 0.15), W("visibleBoundary", 0.10), W("insideForm", 0.10), W("sameWidthAsSiblings", 0.10), W("alignedFormStructure", 0.20)],
            [W("singleLineHeight", 0.30), W("centeredContent", 0.20)]),
    ];

    private static readonly Lazy<CandidateScoring> Scored = new(() => new CandidateScorer(new FeatureRegistry().RegisterGeometric()).Score(Rules, Built.Value));

    private static ElementScoring Of(string id) =>
        Scored.Value[GeometricScene.At(Built.Value, Controls.Value[id].Box, 1, PrimitiveType.RoundedRectangle, 1).Id];

    public static TheoryData<string, string> Expected()
    {
        TheoryData<string, string> data = [];
        foreach ((string id, (string type, Box _)) in Controls.Value.Where(c => c.Value.Type is "TextInput" or "TextArea" or "Button"))
        {
            data.Add(id, type);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Expected))]
    public void Each_input_text_area_and_button_wins_its_expected_type_at_least_probably(string id, string type)
    {
        ElementScoring s = Of(id);

        Assert.Equal(type, s.Winner?.CandidateType);
        Assert.True(s.Confidence.State is ConfidenceState.Confirmed or ConfidenceState.Probable,
            $"{id}: {s.Confidence}; " + string.Join("; ", s.Candidates.Select(c => $"{c.RuleId} {c.Confidence}")));
        Assert.Equal(Rules.Length, s.Candidates.Count);   // every rule's reading is kept for explanation
    }

    [Fact]
    public void The_text_inputs_are_confirmed_with_explained_evidence()
    {
        foreach (string id in new[] { "name", "currency", "resource-group" })
        {
            ElementScoring s = Of(id);
            Assert.Equal(ConfidenceState.Confirmed, s.Confidence.State);
            EvidenceItem label = s.Winner!.Evidence.Single(e => e.Feature == "labelAbove");
            Assert.Contains("above", label.Detail, StringComparison.Ordinal);
        }
    }
}
