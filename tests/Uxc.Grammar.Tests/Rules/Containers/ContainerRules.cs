using System.Text.Json;
using Uxc.Core.Inference;
using Uxc.Grammar.Features;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Grammar.Tests.Rules.Containers;

/// <summary>
/// The US4 container rules under test (tasks.md T109), scored with the whole built-in rule set as production loads it, and
/// the helpers their tests share: rule lookup, the rule's own candidate on a scene part, state predicates and style sets.
/// </summary>
internal static class ContainerRules
{
    /// <summary>The rule files under test and the tasks that add them.</summary>
    public static IReadOnlyDictionary<string, string> Files { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["containers/card.rule.json"] = "T111",
        ["containers/panel.rule.json"] = "T111",
        ["containers/section.rule.json"] = "T111",
        ["containers/form.rule.json"] = "T111",
        ["containers/fieldset.rule.json"] = "T111",
        ["containers/form-group.rule.json"] = "T111",
        ["containers/navbar.rule.json"] = "T112",
        ["containers/sidebar.rule.json"] = "T112",
        ["containers/toolbar.rule.json"] = "T112",
        ["containers/tabs.rule.json"] = "T112",
        ["containers/accordion.rule.json"] = "T112",
        ["containers/breadcrumb.rule.json"] = "T112",
        ["containers/pagination.rule.json"] = "T112",
        ["containers/list.rule.json"] = "T112",
        ["containers/modal.rule.json"] = "T112",
        ["containers/dialog.rule.json"] = "T112",
        ["containers/alert.rule.json"] = "T112",
        ["containers/tooltip-like.rule.json"] = "T112",
        ["containers/table.rule.json"] = "T113",
        ["containers/grid.rule.json"] = "T113",
    };

    /// <summary>Requires <paramref name="file"/> to exist, naming the task that adds it otherwise.</summary>
    public static void Require(string file) =>
        Assert.True(File.Exists(Path.Combine(BaselineRules.Directory, file)), $"rules/{file} does not exist yet (tasks.md {Files[file]})");

    /// <summary>The loaded rule from <paramref name="file"/>.</summary>
    public static GrammarRule Rule(string file)
    {
        Require(file);
        string full = Path.GetFullPath(Path.Combine(BaselineRules.Directory, file));
        return BaselineRules.RuleSet.Rules.Single(r => string.Equals(Path.GetFullPath(r.Path), full, StringComparison.OrdinalIgnoreCase)).Rule;
    }

    /// <summary>The candidate <paramref name="rule"/> produced for <paramref name="element"/>, or null.</summary>
    public static SemanticCandidate? Candidate(InferenceContext context, VomElement element, GrammarRule rule) =>
        BaselineRules.Score(context)[element.Id].Candidates.SingleOrDefault(c => c.RuleId == rule.Id);

    /// <summary>A readable account of everything that scored <paramref name="element"/>.</summary>
    public static string Explain(InferenceContext context, VomElement element) =>
        $"{element.Id} {element.PrimitiveType} {element.Bounds} {element.BoundaryKind}: " + BaselineRules.Explain(BaselineRules.Score(context)[element.Id]);

    /// <summary>
    /// The plain style a positive must reach Confirmed in: bordered, radius 4, a fill distinct from the page.
    /// </summary>
    public static bool Plain(MatrixStyle style) => style.Bordered && style.Radius == RadiusStyle.Small && !style.FillEqualsParent;

    /// <summary>
    /// The <c>states[]</c> entries of <paramref name="file"/> named <paramref name="state"/>, failing with the implementing
    /// task when the rule does not declare it.
    /// </summary>
    public static (GrammarRule Rule, IReadOnlyList<StateRule> Entries) StateOf(string file, string state)
    {
        GrammarRule rule = Rule(file);
        StateRule[] entries = [.. rule.States.Where(s => s.State == state)];
        Assert.True(entries.Length > 0,
            $"rules/{file} declares no state '{state}' (tasks.md {Files[file]}); it declares [{string.Join(", ", rule.States.Select(s => s.State))}]");
        return (rule, entries);
    }

    /// <summary>
    /// Asserts state <paramref name="state"/> of <paramref name="file"/> holds (by any entry) on <paramref name="stated"/> and
    /// by none on <paramref name="unstated"/>.
    /// </summary>
    public static void AssertState(string file, string state, InferenceContext context, VomElement stated, VomElement unstated, string what)
    {
        (GrammarRule rule, IReadOnlyList<StateRule> entries) = StateOf(file, state);
        FeatureValue Value(StateRule s, VomElement e) => BaselineRules.Features.Evaluate(s.When.Feature, e, context, FeatureParameters.For(s.When, rule));

        (StateRule Entry, FeatureValue Value)[] on = [.. entries.Select(s => (s, Value(s, stated)))];
        Assert.True(on.Any(o => o.Value.Value >= o.Entry.When.EffectiveMin), $"{what}: no entry of {state} holds on {stated.Id} {stated.Bounds}: "
            + string.Join("; ", on.Select(o => $"{o.Entry.When.Feature} ≥ {o.Entry.When.EffectiveMin:0.##}: {o.Value.Value:0.###} ({o.Value.Detail})")));
        foreach (StateRule s in entries)
        {
            FeatureValue off = Value(s, unstated);
            Assert.False(off.Value >= s.When.EffectiveMin, $"{what}: {s.State} ⇐ {s.When.Feature} also holds on {unstated.Id} {unstated.Bounds}: {off.Value:0.###} ({off.Detail})");
        }
    }

    /// <summary>The declared value as text (strings unquoted), or null.</summary>
    public static string? ValueText(StateRule s) => s.Value is JsonElement v ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()) : null;

    /// <summary>Every point of the rule test matrix (64): positives must hold across all of them.</summary>
    public static TheoryData<MatrixStyle> AllStyles() => BaselineRules.AllStyles();

    /// <summary>
    /// One style per scale × palette × border × fill (radius 4): the axes for negative and ambiguous cases, white-on-white
    /// (a borderless container in the page's own colour) included.
    /// </summary>
    public static TheoryData<MatrixStyle> CoreStyles()
    {
        TheoryData<MatrixStyle> data = [];
        foreach (MatrixStyle style in MatrixStyle.All().Where(s => s.Radius == RadiusStyle.Small))
        {
            data.Add(style);
        }

        return data;
    }

    /// <summary>The plain style per scale and palette: the axes for state cases.</summary>
    public static TheoryData<MatrixStyle> StateStyles()
    {
        TheoryData<MatrixStyle> data = [];
        foreach (MatrixStyle style in MatrixStyle.All().Where(Plain))
        {
            data.Add(style);
        }

        return data;
    }
}

/// <summary>
/// The rule test matrix for one container rule (tasks.md T109; Conventions "Rule test matrix"): its positives are credibly
/// its target in every style (Confirmed in the plain style), its negatives never are, and its ambiguous cases keep the
/// reading without confirming it. Each derived class names its rule, its scene and the scene parts of each kind. The rule's
/// own candidate is asserted, whatever else scores the element. Written first: fails until T111–T113 add the rules.
/// </summary>
public abstract class ContainerRuleTests
{
    /// <summary>The rule file, relative to <c>rules/</c>.</summary>
    protected internal abstract string File { get; }

    /// <summary>The container type the rule targets.</summary>
    protected internal abstract string Target { get; }

    /// <summary>The scene the parts are drawn in.</summary>
    protected internal abstract ContainerScene Scene(MatrixStyle style);

    /// <summary>Parts that are the target.</summary>
    protected internal abstract string[] Positives { get; }

    /// <summary>Parts that are not the target.</summary>
    protected internal abstract string[] Negatives { get; }

    /// <summary>Parts whose evidence conflicts: the reading must be kept but not confirmed.</summary>
    protected internal abstract string[] Ambiguous { get; }

    [Theory]
    [MemberData(nameof(ContainerRules.AllStyles), MemberType = typeof(ContainerRules))]
    public void Its_positives_are_credibly_the_target(MatrixStyle style)
    {
        GrammarRule rule = ContainerRules.Rule(File);
        ContainerScene scene = Scene(style);
        foreach (string key in Positives)
        {
            VomElement e = scene.Element(key);
            SemanticCandidate? c = ContainerRules.Candidate(scene.Context, e, rule);
            Assert.True(c is not null && c.CandidateType == Target && c.Confidence.State >= ConfidenceState.Probable,
                $"{style} {key}: {ContainerRules.Explain(scene.Context, e)}");
            if (ContainerRules.Plain(style))
            {
                Assert.True(c!.Confidence.State == ConfidenceState.Confirmed, $"{style} {key}: a plain {Target} must be Confirmed; {ContainerRules.Explain(scene.Context, e)}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(ContainerRules.CoreStyles), MemberType = typeof(ContainerRules))]
    public void Its_negatives_are_not_the_target(MatrixStyle style)
    {
        GrammarRule rule = ContainerRules.Rule(File);
        ContainerScene scene = Scene(style);
        foreach (string key in Negatives)
        {
            VomElement e = scene.Element(key);
            SemanticCandidate? c = ContainerRules.Candidate(scene.Context, e, rule);
            Assert.True(c is null || c.Confidence.State < ConfidenceState.Probable, $"{style} {key}: {ContainerRules.Explain(scene.Context, e)}");
        }
    }

    [Theory]
    [MemberData(nameof(ContainerRules.CoreStyles), MemberType = typeof(ContainerRules))]
    public void Its_ambiguous_cases_keep_the_reading_without_confirming_it(MatrixStyle style)
    {
        GrammarRule rule = ContainerRules.Rule(File);
        ContainerScene scene = Scene(style);
        foreach (string key in Ambiguous)
        {
            VomElement e = scene.Element(key);
            SemanticCandidate? c = ContainerRules.Candidate(scene.Context, e, rule);
            Assert.True(c is not null, $"{style} {key}: the {Target} reading must be kept for explanation; {ContainerRules.Explain(scene.Context, e)}");
            Assert.True(c!.Confidence.State != ConfidenceState.Confirmed, $"{style} {key}: conflicting evidence must not confirm {Target}; {ContainerRules.Explain(scene.Context, e)}");
        }
    }

    [Fact]
    public void The_rule_is_a_container_rule_that_never_relies_on_size_alone()
    {
        GrammarRule rule = ContainerRules.Rule(File);
        Assert.Equal(Target, rule.Target);
        Assert.Equal(RuleKind.Container, rule.Kind);
        Assert.Contains(rule.Requires, f => f.Feature == "containsChildRegions");   // FR-077: size alone is never enough
    }
}
