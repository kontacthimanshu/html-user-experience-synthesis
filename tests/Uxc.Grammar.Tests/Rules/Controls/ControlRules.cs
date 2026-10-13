using System.Text.Json;
using Uxc.Core.Geometry;
using Uxc.Core.Inference;
using Uxc.Grammar.Features;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Primitives.Shapes;
using Uxc.Testing.Builders;
using Uxc.Vom;
using static Uxc.Grammar.Tests.Rules.Baseline.BaselineRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

/// <summary>
/// The US2 rules under test (tasks.md T081), scored with the whole built-in rule set as production loads it
/// (<see cref="Baseline.BaselineRules"/>), plus the helpers their tests share: rule lookup, state predicates and style sets.
/// </summary>
internal static class ControlRules
{
    /// <summary>The rule files under test and the tasks that add them.</summary>
    public static IReadOnlyDictionary<string, string> Files { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["controls/text-area.rule.json"] = "T085",
        ["controls/password-input.rule.json"] = "T086",
        ["controls/search-input.rule.json"] = "T086",
        ["controls/numeric-input.rule.json"] = "T086",
        ["controls/radio-button.rule.json"] = "T087",
        ["controls/checkbox.rule.json"] = "T088",
        ["controls/select.rule.json"] = "T089",
        ["controls/toggle.rule.json"] = "T090",
        ["controls/slider.rule.json"] = "T091",
        ["controls/progress-bar.rule.json"] = "T092",
        ["controls/badge.rule.json"] = "T092",
        ["controls/link.rule.json"] = "T092",
        ["controls/list-box.rule.json"] = "T092",
        ["controls/button.rule.json"] = "T093",
        ["media/image.rule.json"] = "T094",
        ["media/icon.rule.json"] = "T094",
        ["media/avatar.rule.json"] = "T094",
        ["controls/unknown-control.rule.json"] = "T095",
        ["controls/latent-text-input.rule.json"] = "T103",
        ["controls/latent-text-area.rule.json"] = "T103",
    };

    /// <summary>Requires <paramref name="file"/> to exist, naming the task that adds it otherwise.</summary>
    public static void Require(string file) =>
        Assert.True(File.Exists(Path.Combine(Baseline.BaselineRules.Directory, file)), $"rules/{file} does not exist yet (tasks.md {Files[file]})");

    /// <summary>The loaded rule from <paramref name="file"/>.</summary>
    public static GrammarRule Rule(string file)
    {
        Require(file);
        string full = Path.GetFullPath(Path.Combine(Baseline.BaselineRules.Directory, file));
        return Baseline.BaselineRules.RuleSet.Rules.Single(r => string.Equals(Path.GetFullPath(r.Path), full, StringComparison.OrdinalIgnoreCase)).Rule;
    }

    /// <summary>
    /// The <c>states[]</c> entries of <paramref name="file"/> named <paramref name="state"/> (with <paramref name="value"/>,
    /// when given), failing with the implementing task when the rule does not declare it.
    /// </summary>
    public static (GrammarRule Rule, IReadOnlyList<StateRule> Entries) StateOf(string file, string state, string? value = null)
    {
        GrammarRule rule = Rule(file);

        // A boolean state may be declared bare ("checked") or with "value": true; a valued state must match its value. A
        // state may have several entries (checked ⇐ a check glyph, or ⇐ a filled interior): it holds when any does.
        StateRule[] entries = [.. rule.States.Where(s => s.State == state)
            .Where(s => value is null ? s.Value is null || ValueText(s) == "true" : ValueText(s) == value)];
        Assert.True(entries.Length > 0,
            $"rules/{file} declares no state '{state}'{(value is null ? string.Empty : $" = '{value}'")} (tasks.md {Files[file]}); it declares [{string.Join(", ", rule.States.Select(Describe))}]");
        return (rule, entries);
    }

    /// <summary>Whether the state's <c>when</c> predicate holds on <paramref name="element"/>, with its measured value.</summary>
    public static (bool Holds, FeatureValue Value) Evaluate(GrammarRule rule, StateRule state, VomElement element, InferenceContext context)
    {
        FeatureValue v = Baseline.BaselineRules.Features.Evaluate(state.When.Feature, element, context, FeatureParameters.For(state.When, rule));
        return (v.Value >= state.When.EffectiveMin, v);
    }

    /// <summary>Asserts the state is set (by any of its entries) on <paramref name="stated"/> and by none on <paramref name="unstated"/>.</summary>
    public static void AssertState(string file, string state, string? value, InferenceContext context, VomElement stated, VomElement? unstated, string what)
    {
        (GrammarRule rule, IReadOnlyList<StateRule> entries) = StateOf(file, state, value);
        (StateRule Entry, bool Holds, FeatureValue Value)[] on = [.. entries.Select(e => Evaluate(rule, e, stated, context) is var (h, v) ? (e, h, v) : default)];
        Assert.True(on.Any(o => o.Holds), $"{what}: no entry of {state} holds on {stated.Id} {stated.Bounds}: "
            + string.Join("; ", on.Select(o => $"{Describe(o.Entry)}: {o.Value.Value:0.###} ({o.Value.Detail})")));
        if (unstated is not null)
        {
            foreach (StateRule entry in entries)
            {
                (bool off, FeatureValue u) = Evaluate(rule, entry, unstated, context);
                Assert.False(off, $"{what}: {Describe(entry)} also holds on {unstated.Id} {unstated.Bounds}: {u.Value:0.###} ({u.Detail})");
            }
        }
    }

    /// <summary>A state entry as text: <c>name = value ⇐ feature ≥ min</c>.</summary>
    public static string Describe(StateRule s) =>
        $"{s.State}{(s.Value is null ? string.Empty : " = " + ValueText(s))} ⇐ {s.When.Feature} ≥ {s.When.EffectiveMin:0.##}";

    /// <summary>The declared value as text (strings unquoted), or null.</summary>
    public static string? ValueText(StateRule s) => s.Value is JsonElement v ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()) : null;

    /// <summary>
    /// The control element at <paramref name="box"/> (not a text region, IoU ≥ 0.7). When there is none, the failure names
    /// what the detector made of those pixels instead: a control merged into a neighbouring text line, for example, must be
    /// kept separate upstream (primitive and text-line detection) before any rule can classify it.
    /// </summary>
    public static VomElement Shape(InferenceContext c, Box box)
    {
        VomElement? best = c.Vom.Elements.Where(e => e.PrimitiveType != PrimitiveType.TextRegion)
            .OrderByDescending(e => e.Bounds.IoU(box)).ThenBy(e => e.Id).FirstOrDefault();
        if (best is not null && best.Bounds.IoU(box) >= 0.7)
        {
            return best;
        }

        VomElement? holder = c.Vom.Elements
            .Where(e => e.Bounds.Intersect(box) is Box i && i.Area >= 0.7 * box.Area && e.Id != c.Vom.Root.Id)
            .OrderBy(e => e.Bounds.Area).ThenBy(e => e.Id).FirstOrDefault();
        Assert.Fail(holder is null
            ? $"no control element at {box}: nothing but the page was detected there"
            : $"no control element at {box}: its pixels were detected as part of {holder.Id} {holder.PrimitiveType} {holder.Bounds}; upstream detection must keep the control separate before its rule can classify it");
        return best!;
    }

    /// <summary>
    /// The element inside <paramref name="region"/> that is credibly <paramref name="type"/> and spans at least
    /// <paramref name="minWidthShare"/> of the region's width, if any: for controls a detector may split (a slider's
    /// track around its thumb), where the rule decides which part carries the classification.
    /// </summary>
    public static (VomElement? Element, string Account) CredibleWithin(CandidateScoring scoring, InferenceContext c, Box region, string type, double minWidthShare = 0.5)
    {
        VomElement[] inside = [.. c.Vom.Elements.Where(e => region.Contains(e.Bounds) && e.PrimitiveType != PrimitiveType.TextRegion).OrderBy(e => e.Id)];
        VomElement? hit = inside.FirstOrDefault(e => e.Bounds.Width >= minWidthShare * region.Width && IsCredibly(scoring[e.Id], type));
        string account = string.Join("; ", inside.Select(e => $"{e.Id} {e.PrimitiveType} {e.Bounds} → {Explain(scoring[e.Id])}"));
        return (hit, account);
    }

    /// <summary>The scoring of the scene part <paramref name="key"/>: its control shape, or (for text-only parts) any element.</summary>
    public static ElementScoring ScoreOf(Baseline.Scene scene, string key, bool shape = true) =>
        Score(scene.Context)[(shape ? Shape(scene.Context, scene.Boxes[key]) : At(scene.Context, scene.Boxes[key])).Id];

    /// <summary>
    /// Asserts <paramref name="s"/> is credibly <paramref name="type"/>, and Confirmed in the plain style (bordered, radius 4,
    /// distinct fill) unless the element was inserted as latent.
    /// </summary>
    public static void AssertPositive(ElementScoring s, string type, MatrixStyle style, bool latent, string what)
    {
        Assert.True(IsCredibly(s, type), $"{style} {what}: {Explain(s)}");
        if (Plain(style) && !latent)
        {
            Assert.True(s.Confidence.State == ConfidenceState.Confirmed, $"{style} {what}: a plain {type} must be Confirmed; {Explain(s)}");
        }
    }

    /// <summary>Asserts no element inside <paramref name="region"/> is Confirmed as <paramref name="type"/>, yet one keeps that reading.</summary>
    public static void AssertAmbiguousWithin(CandidateScoring scoring, InferenceContext c, Box region, string type, string what)
    {
        ElementScoring[] inside = [.. c.Vom.Elements.Where(e => region.Contains(e.Bounds) && e.PrimitiveType != PrimitiveType.TextRegion).Select(e => scoring[e.Id])];
        string account = string.Join("; ", inside.Select(Explain));
        Assert.DoesNotContain(inside, s => s.Confidence.State == ConfidenceState.Confirmed && s.Winner?.CandidateType == type);
        Assert.True(inside.Any(s => s.Candidates.Any(k => k.CandidateType == type)), $"{what}: the {type} reading must be kept; {account}");
    }

    /// <summary>Asserts <paramref name="s"/> is not Confirmed as <paramref name="type"/> yet keeps that reading.</summary>
    public static void AssertAmbiguous(ElementScoring s, string type, string what)
    {
        Assert.False(s.Confidence.State == ConfidenceState.Confirmed && s.Winner?.CandidateType == type,
            $"{what}: conflicting evidence must not confirm {type}; {Explain(s)}");
        Assert.True(s.Candidates.Any(c => c.CandidateType == type), $"{what}: the {type} reading must be kept for explanation; {Explain(s)}");
    }

    /// <summary>The plain style a positive must reach Confirmed in: bordered, radius 4, distinct fill.</summary>
    public static bool Plain(MatrixStyle style) => style.Bordered && style.Radius == RadiusStyle.Small && !style.FillEqualsParent;

    /// <summary>
    /// Styles for small fixed-shape controls (checkbox, radio, toggle): scale × palette × border or none × radius 0 or 4.
    /// Radii 12 and pill turn a 16 px square into a circle, which is the checkbox's ambiguous case, not a positive.
    /// </summary>
    public static TheoryData<MatrixStyle> SmallControlStyles()
    {
        TheoryData<MatrixStyle> data = [];
        foreach (int scale in new[] { 1, 2 })
        {
            foreach (Palette palette in Enum.GetValues<Palette>())
            {
                foreach (bool bordered in new[] { true, false })
                {
                    foreach (RadiusStyle radius in new[] { RadiusStyle.None, RadiusStyle.Small })
                    {
                        data.Add(new MatrixStyle(scale, bordered, radius, palette, FillEqualsParent: false));
                    }
                }
            }
        }

        return data;
    }

    /// <summary>
    /// Styles for controls with an intrinsic fill (buttons, badges, ranges, media): scale × palette × every radius, bordered,
    /// distinct fill. Border and white-on-white do not apply to a filled shape's own colour.
    /// </summary>
    public static TheoryData<MatrixStyle> FilledStyles()
    {
        TheoryData<MatrixStyle> data = [];
        foreach (int scale in new[] { 1, 2 })
        {
            foreach (Palette palette in Enum.GetValues<Palette>())
            {
                foreach (RadiusStyle radius in Enum.GetValues<RadiusStyle>())
                {
                    data.Add(new MatrixStyle(scale, Bordered: true, radius, palette, FillEqualsParent: false));
                }
            }
        }

        return data;
    }
}
