using System.Text.Json;
using Cssimg.Pxr;
using Uxc.Core.Geometry;
using Uxc.Grammar.Scoring;
using Uxc.Primitives.Shapes;
using Uxc.Testing;
using static Uxc.Grammar.Tests.Rules.Baseline.BaselineRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

// The US2 control rules on the curated projectmock (constitution § Task Prerequisite: Curated Mock-ups): every expected.json
// control asserted from US2 is won by its expected type, at least Probable, and no US2 rule takes a control US1 already
// recognises. expected.json is review.status "draft", so these passes are provisional. Each case fails, naming its task,
// until that task adds the rule.
[Trait("Story", "US2")]
public sealed class ProjectmockControlRuleTests
{
    private static readonly Lazy<(Uxc.Grammar.Features.InferenceContext Context, CandidateScoring Scoring)> Scored = new(() =>
    {
        Uxc.Grammar.Features.InferenceContext context = Context(PxrDecoder.Decode(File.ReadAllBytes(Path.Combine(TestPaths.Curated("projectmock"), "source.pxr"))), 1);
        return (context, Score(context));
    });

    private static readonly Dictionary<string, string> RuleOf = new(StringComparer.Ordinal)
    {
        ["TextArea"] = "controls/text-area.rule.json",
        ["Select"] = "controls/select.rule.json",
        ["ListBox"] = "controls/list-box.rule.json",
    };

    private static TheoryData<string, string, int, int, int, int> Controls(string story)
    {
        TheoryData<string, string, int, int, int, int> data = [];
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.Curated("projectmock"), "expected.json")));
        foreach (JsonElement c in doc.RootElement.GetProperty("controls").EnumerateArray().Where(c => c.GetProperty("assertFrom").GetString() == story))
        {
            JsonElement b = c.GetProperty("box");
            data.Add(c.GetProperty("id").GetString()!, c.GetProperty("type").GetString()!, b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32());
        }

        return data;
    }

    public static TheoryData<string, string, int, int, int, int> Us2Controls() => Controls("US2");

    public static TheoryData<string, string, int, int, int, int> Us1Controls() => Controls("US1");

    [Theory]
    [MemberData(nameof(Us2Controls))]
    public void Each_us2_control_is_won_by_its_expected_type(string id, string type, int x, int y, int width, int height)
    {
        ControlRules.Require(RuleOf[type]);
        (Uxc.Grammar.Features.InferenceContext context, CandidateScoring scoring) = Scored.Value;
        ElementScoring s = scoring[At(context, new Box(x, y, width, height), e => e.PrimitiveType != PrimitiveType.TextRegion).Id];

        Assert.True(IsCredibly(s, type), $"{id} ({type}): {Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(Us1Controls))]
    public void No_us1_control_is_taken_by_a_us2_rule(string id, string type, int x, int y, int width, int height)
    {
        (Uxc.Grammar.Features.InferenceContext context, CandidateScoring scoring) = Scored.Value;
        bool text = type is "Heading" or "Label" or "Paragraph";
        ElementScoring s = scoring[At(context, new Box(x, y, width, height), e => (e.PrimitiveType == PrimitiveType.TextRegion) == text).Id];

        Assert.False(CredibleType(s) is string won && won != type && RuleOf.ContainsKey(won), $"{id} ({type}) is taken by a US2 rule: {Explain(s)}");
    }

    [Theory]
    [InlineData("PasswordInput")]
    [InlineData("SearchInput")]
    [InlineData("NumericInput")]
    public void A_type_the_mockup_does_not_contain_is_not_recognised(string type)
    {
        // projectmock has no password, search or number field: a scrollbar's end arrows once passed for a spinner (T086).
        (Uxc.Grammar.Features.InferenceContext context, CandidateScoring scoring) = Scored.Value;
        Assert.DoesNotContain(context.Vom.Elements, e => IsCredibly(scoring[e.Id], type));
    }
}
