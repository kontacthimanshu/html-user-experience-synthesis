using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Controls.ControlRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

// Per-rule tests for rules/controls/unknown-control.rule.json (T095): the rule documents the fallback (the engine assigns
// Unknown when no rule reaches Probable), so it targets Unknown and never makes an element credible by itself. With every
// US2 rule loaded, a bare rectangle and a lone photographic square still have no credible type beyond what their own rules
// claim (scale × palette × border or none). Written first: fails until T095 adds the rule.
[Trait("Story", "US2")]
public sealed class UnknownControlRuleTests
{
    private const string Rule = "controls/unknown-control.rule.json";

    [Fact]
    public void The_fallback_rule_targets_unknown()
    {
        GrammarRule rule = ControlRules.Rule(Rule);
        Assert.Equal("Unknown", rule.Target);
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void A_bare_rectangle_has_no_credible_type(MatrixStyle style)
    {
        Require(Rule);
        ElementScoring s = ScoreOf(BaselineScenes.BareRectangle(style), "rect");
        Assert.True(BaselineRules.CredibleType(s) is null, $"{style}: one visual characteristic alone must not classify an element (FR-044); {BaselineRules.Explain(s)}");
    }

    [Theory]
    [MemberData(nameof(BaselineRules.CoreStyles), MemberType = typeof(BaselineRules))]
    public void The_fallback_never_wins_by_itself(MatrixStyle style)
    {
        Require(Rule);
        Scene scene = BaselineScenes.BareRectangle(style);
        CandidateScoring scoring = BaselineRules.Score(scene.Context);
        string id = ControlRules.Rule(Rule).Id;
        Assert.DoesNotContain(scene.Context.Vom.Elements, e => scoring[e.Id].Winner?.RuleId == id && scoring[e.Id].Confidence.State >= Core.Inference.ConfidenceState.Probable);
    }
}

// Every states[] entry of every US2 rule has a state-detection case (tasks.md T081): a rule that adds a state must add its
// case here and in its rule's test file. Rules not yet added are skipped (their own tests already fail naming the task).
[Trait("Story", "US2")]
public sealed class StateCoverageTests
{
    // (rule file, state, value): value null for a boolean state declared bare or as true.
    private static readonly HashSet<(string File, string State, string? Value)> Covered =
    [
        ("controls/radio-button.rule.json", "selected", null),
        ("controls/checkbox.rule.json", "checked", null),
        ("controls/checkbox.rule.json", "indeterminate", null),
        ("controls/toggle.rule.json", "on", null),
        ("controls/toggle.rule.json", "off", null),
        ("controls/list-box.rule.json", "multiple", null),
        ("controls/select.rule.json", "selectedValue", null),
        ("controls/button.rule.json", "variant", "primary"),
        ("controls/button.rule.json", "variant", "secondary"),
        ("controls/button.rule.json", "variant", "danger"),
        ("controls/button.rule.json", "variant", "outlined"),
        ("controls/button.rule.json", "variant", "icon-only"),
        ("controls/button.rule.json", "variant", "link-style"),
        ("controls/search-input.rule.json", "placeholder", null),
        ("controls/latent-text-input.rule.json", "placeholder", null),
    ];

    [Fact]
    public void Every_declared_state_has_a_detection_case()
    {
        List<string> missing = [];
        foreach (string file in Files.Keys.Where(f => File.Exists(Path.Combine(BaselineRules.Directory, f))))
        {
            foreach (StateRule s in ControlRules.Rule(file).States)
            {
                string? value = ValueText(s) is "true" or null ? null : ValueText(s);
                if (!Covered.Contains((file, s.State, value)))
                {
                    missing.Add($"rules/{file}: {Describe(s)}");
                }
            }
        }

        Assert.True(missing.Count == 0, "states without a detection case: " + string.Join("; ", missing));
    }

    [Fact]
    public void Every_covered_state_is_one_the_tasks_require()
    {
        // The task list's states (T087–T093; T090's "on/off" is two), plus T135's placeholder on the search and latent text
        // inputs: the cases above must not drift from them.
        Assert.Equal(15, Covered.Count);
        Assert.All(Covered, c => Assert.True(Files.ContainsKey(c.File), c.File));
    }
}
