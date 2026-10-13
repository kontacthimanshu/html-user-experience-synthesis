using System.Text.Json;
using Cssimg.Pxr;
using Uxc.Core.Geometry;
using Uxc.Grammar.Scoring;
using Uxc.Primitives.Shapes;
using Uxc.Testing;
using static Uxc.Grammar.Tests.Rules.Baseline.BaselineRules;

namespace Uxc.Grammar.Tests.Rules.Baseline;

// The baseline rules on the curated projectmock (constitution § Task Prerequisite: Curated Mock-ups). Every expected.json
// control asserted from US1 is won by its expected type, at least Probable. expected.json is review.status "draft", so
// these passes are provisional. Written first: fails until T063–T065 add the rules.
[Trait("Story", "US1")]
public sealed class ProjectmockBaselineRuleTests
{
    private static readonly Lazy<(Uxc.Grammar.Features.InferenceContext Context, CandidateScoring Scoring)> Scored = new(() =>
    {
        Uxc.Grammar.Features.InferenceContext context = Context(PxrDecoder.Decode(File.ReadAllBytes(Path.Combine(TestPaths.Curated("projectmock"), "source.pxr"))), 1);
        return (context, Score(context));
    });

    public static TheoryData<string, string, int, int, int, int> Us1Controls()
    {
        TheoryData<string, string, int, int, int, int> data = [];
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.Curated("projectmock"), "expected.json")));
        foreach (JsonElement c in doc.RootElement.GetProperty("controls").EnumerateArray().Where(c => c.GetProperty("assertFrom").GetString() == "US1"))
        {
            JsonElement b = c.GetProperty("box");
            data.Add(c.GetProperty("id").GetString()!, c.GetProperty("type").GetString()!, b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32());
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Us1Controls))]
    public void Each_us1_control_is_won_by_its_expected_type(string id, string type, int x, int y, int width, int height)
    {
        RequireRule(type switch
        {
            "TextInput" => "controls/text-input.rule.json",
            "Button" => "controls/button.rule.json",
            _ => $"text/{type.ToLowerInvariant()}.rule.json",
        });
        (Uxc.Grammar.Features.InferenceContext context, CandidateScoring scoring) = Scored.Value;
        bool text = type is "Heading" or "Label" or "Paragraph";
        ElementScoring s = scoring[At(context, new Box(x, y, width, height), e => (e.PrimitiveType == PrimitiveType.TextRegion) == text).Id];

        Assert.True(IsCredibly(s, type), $"{id} ({type}): {Explain(s)}");
    }
}
