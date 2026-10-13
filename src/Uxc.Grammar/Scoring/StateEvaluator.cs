using System.Text.Json;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Grammar.Features;
using Uxc.Grammar.Features.Controls;
using Uxc.Grammar.Rules;
using Uxc.Primitives.Shapes;
using Uxc.Spatial;
using Uxc.Vom;
using static Uxc.Grammar.Features.Controls.ControlPixels;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Scoring;

/// <summary>A state observed on an element, with the evidence that grounds it (FR-102/103).</summary>
/// <param name="Name">The state, e.g. <c>checked</c>, <c>variant</c>, <c>selectedValue</c>.</param>
/// <param name="Value">Its value, when it has one (a variant name, a selected value).</param>
/// <param name="Items">Its values, for a list (the selected options of a list box).</param>
/// <param name="Source">The rule whose <c>states[]</c> set it, or <c>built-in</c>.</param>
/// <param name="Evidence">The feature or measurement that grounds it.</param>
/// <param name="Score">The evidence's value in [0, 1].</param>
/// <param name="Detail">What was measured.</param>
public sealed record GroundedState(string Name, string? Value, IReadOnlyList<string> Items, string Source, string Evidence, double Score, string Detail);

/// <summary>The grounded states of every classified element.</summary>
public sealed class StateEvaluation
{
    private readonly Dictionary<ElementId, IReadOnlyList<GroundedState>> _byId;

    internal StateEvaluation(Dictionary<ElementId, IReadOnlyList<GroundedState>> byId) => _byId = byId;

    /// <summary>No states.</summary>
    public static StateEvaluation Empty { get; } = new([]);

    /// <summary>The elements with at least one state, in id order.</summary>
    public IEnumerable<ElementId> Elements => _byId.Keys.Order();

    /// <summary>The states of <paramref name="id"/>, in name order (empty when none).</summary>
    public IReadOnlyList<GroundedState> this[ElementId id] => _byId.TryGetValue(id, out IReadOnlyList<GroundedState>? s) ? s : [];
}

/// <summary>
/// Evaluates the states of classified elements and writes only visually grounded ones (tasks.md T084; FR-102/103).
/// </summary>
/// <remarks>
/// <para>
/// <b>Which elements.</b> Every element whose winning candidate is at least Probable. A state belongs to the element's
/// winner: the states of a losing reading are never written.
/// </para>
/// <para>
/// <b>Rule states.</b> Each <c>states[]</c> entry of the winner's rule is set when its <c>when</c> feature reaches its
/// <c>min</c>. A state declared with several values (a button's <c>variant</c>) takes the value whose evidence is strongest,
/// ties going to the earlier entry. A rule state overrides a built-in one of the same name; a valueless one (a select's
/// <c>selectedValue</c> ⇐ <c>innerText</c>) takes the built-in reading's value.
/// </para>
/// <para>
/// <b>Built-in states</b>, by the winner's type, where the evidence is in the pixels or the layout rather than in one feature:
/// <list type="bullet">
/// <item><b>enabled / disabled</b> (buttons): disabled when its caption contrast is at most 60 % of the median of its sibling
/// buttons of the same variant (T096), or its fill is greyed (chroma at most half theirs); otherwise enabled, the default
/// with no disabled evidence.</item>
/// <item><b>error / success</b> (fields): a red (or green) border, or red (green) text directly below the field.</item>
/// <item><b>focused</b> (fields): a tinted ring just outside the field, differing from what lies a little further out, on at
/// least 80 % of its perimeter.</item>
/// <item><b>selectedValue</b> (select): the OCR text of the lines inside the select's body.</item>
/// <item><b>selectedOptions</b> (list box): the OCR text of every row on a selection highlight, in display order; written
/// only when every highlighted row was recognised.</item>
/// <item><b>value</b> (progress bar, slider; T096): the fill share, or the thumb's position, along the whole track as a
/// whole percentage, when the track shows one.</item>
/// <item><b>active</b> (tab) and <b>selected</b> (navigation item): the one sibling of its kind whose fill, underline or
/// text weight differs from the others'.</item>
/// <item><b>open / collapsed</b> (accordion item): open when content lies directly below its header, collapsed when another
/// item of its kind follows directly or its chevron points right.</item>
/// </list>
/// The container-level states are consumed by the container rules (T112).
/// </para>
/// <para>
/// <b>Opposites.</b> A pair that cannot hold together resolves to the more specific state (indeterminate over checked,
/// disabled over the enabled default), otherwise to the stronger evidence.
/// </para>
/// </remarks>
public sealed class StateEvaluator
{
    /// <summary>The source name of built-in states.</summary>
    public const string BuiltIn = "built-in";

    private static readonly HashSet<string> Fields = new(StringComparer.Ordinal)
    {
        "TextInput", "PasswordInput", "SearchInput", "NumericInput", "TextArea", "Select", "ListBox",
    };

    private static readonly HashSet<string> TabTypes = new(StringComparer.Ordinal) { "Tab" };

    private static readonly HashSet<string> NavigationTypes = new(StringComparer.Ordinal) { "NavItem", "NavigationItem", "NavLink" };

    private static readonly HashSet<string> AccordionTypes = new(StringComparer.Ordinal) { "AccordionItem", "AccordionHeader" };

    // (a, b, preferred when both hold, or null for the stronger evidence)
    private static readonly (string A, string B, string? Preferred)[] Opposites =
    [
        ("checked", "indeterminate", "indeterminate"),
        ("enabled", "disabled", "disabled"),
        ("on", "off", null),
        ("open", "collapsed", null),
        ("error", "success", null),
    ];

    private readonly FeatureRegistry _features;

    /// <summary>Creates the evaluator over the feature registry the rules were validated against.</summary>
    public StateEvaluator(FeatureRegistry features)
    {
        ArgumentNullException.ThrowIfNull(features);
        _features = features;
    }

    /// <summary>Evaluates every classified element.</summary>
    /// <param name="scoring">The candidate scoring.</param>
    /// <param name="rules">The rule set the scoring used.</param>
    /// <param name="context">The inference context (with pixels for the built-in states).</param>
    /// <param name="recognizedText">The OCR text of an accepted text line, or <see langword="null"/>.</param>
    public StateEvaluation Evaluate(CandidateScoring scoring, RuleSet rules, InferenceContext context, Func<ElementId, string?>? recognizedText = null)
    {
        ArgumentNullException.ThrowIfNull(scoring);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(context);
        Func<ElementId, string?> text = recognizedText ?? context.RecognizedText;
        Dictionary<string, GrammarRule> byId = rules.Rules.ToDictionary(r => r.Rule.Id, r => r.Rule, StringComparer.Ordinal);

        Dictionary<ElementId, IReadOnlyList<GroundedState>> result = [];
        foreach (ElementScoring s in scoring.Elements)
        {
            if (s.Winner is not SemanticCandidate winner || s.Confidence.State < ConfidenceState.Probable || !byId.TryGetValue(winner.RuleId, out GrammarRule? rule))
            {
                continue;
            }

            VomElement e = context.Vom[s.ElementId];
            List<GroundedState> states = [.. FromRule(rule, e, context)];
            states.AddRange(Builtin(winner.CandidateType, e, context, scoring, text));
            IReadOnlyList<GroundedState> resolved = Resolve(states);
            if (resolved.Count > 0)
            {
                result[s.ElementId] = resolved;
            }
        }

        return new StateEvaluation(result);
    }

    private IEnumerable<GroundedState> FromRule(GrammarRule rule, VomElement e, InferenceContext context)
    {
        foreach (IGrouping<string, StateRule> group in rule.States.GroupBy(s => s.State, StringComparer.Ordinal))
        {
            GroundedState? best = null;
            foreach (StateRule state in group)
            {
                FeatureValue v = _features.Evaluate(state.When.Feature, e, context, FeatureParameters.For(state.When, rule));
                if (v.Value >= state.When.EffectiveMin && (best is null || v.Value > best.Score))
                {
                    best = new GroundedState(state.State, ValueText(state.Value), [], rule.Id, state.When.Feature, v.Value, v.Detail);
                }
            }

            if (best is not null)
            {
                yield return best;
            }
        }
    }

    private static string? ValueText(JsonElement? value) => value switch
    {
        null => null,
        { ValueKind: JsonValueKind.String } v => v.GetString(),
        { ValueKind: JsonValueKind.True } => null,
        JsonElement v => v.GetRawText(),
    };

    private IEnumerable<GroundedState> Builtin(string type, VomElement e, InferenceContext c, CandidateScoring scoring, Func<ElementId, string?> text)
    {
        if (type == "Button")
        {
            yield return Disabled(e, c, scoring) ?? new GroundedState("enabled", null, [], BuiltIn, "noDisabledEvidence", 1, "no disabled evidence against its sibling buttons");
        }

        if (Fields.Contains(type))
        {
            foreach (GroundedState s in Validity(e, c))
            {
                yield return s;
            }

            if (Focused(e, c) is GroundedState focus)
            {
                yield return focus;
            }
        }

        if (type == "Select" && SelectedValue(e, c, text) is GroundedState value)
        {
            yield return value;
        }

        if (type == "ListBox" && SelectedOptions(e, c, text) is GroundedState options)
        {
            yield return options;
        }

        if (type is "ProgressBar" or "Slider" && RangeValue(type, e, c) is GroundedState rangeValue)
        {
            yield return rangeValue;
        }

        if ((TabTypes.Contains(type) || NavigationTypes.Contains(type)) && Distinct(type, e, c, scoring) is (string evidence, string detail))
        {
            yield return new GroundedState(TabTypes.Contains(type) ? "active" : "selected", null, [], BuiltIn, evidence, 1, detail);
        }

        if (AccordionTypes.Contains(type) && Expansion(type, e, c, scoring) is GroundedState expansion)
        {
            yield return expansion;
        }
    }

    // ---- Built-in measurements ---------------------------------------------------------------------------------

    private static (double Contrast, double Chroma)? Look(VomElement e, InferenceContext c)
    {
        if (!Analysable(e, c) || Inside(e, c, EdgeInset(e, c)) is not Interior inner || InkIn(inner.Region, inner.Background, c) is not Color ink)
        {
            return null;
        }

        Lab lab = inner.Background.ToLab();
        return (ContrastRatio(ink, inner.Background), Math.Sqrt((lab.A * lab.A) + (lab.B * lab.B)));
    }

    private GroundedState? Disabled(VomElement e, InferenceContext c, CandidateScoring scoring)
    {
        if (Look(e, c) is not (double contrast, double chroma))
        {
            return null;
        }

        // Only buttons of the same variant compare (T096): a secondary button is grey beside a primary one, an outlined
        // one has no fill, a primary's white caption is fainter than dark captions on white; none of that is disabled.
        string? variant = Variant(e, c);
        (double Contrast, double Chroma)[] siblings = [.. c.Siblings(e)
            .Where(o => Credible(scoring, o.Id) == "Button" && Variant(o, c) == variant)
            .Select(o => Look(o, c)).OfType<(double, double)>()];
        if (siblings.Length == 0)
        {
            return null;
        }

        double medianContrast = Median(siblings.Select(s => s.Contrast)), medianChroma = Median(siblings.Select(s => s.Chroma));
        bool faint = contrast <= 0.6 * medianContrast;
        bool greyed = medianChroma >= 20 && chroma <= 0.5 * medianChroma;
        return faint || greyed
            ? new GroundedState("disabled", null, [], BuiltIn, faint ? "lowContrastToSiblings" : "greyedFillToSiblings", 1,
                $"caption contrast {F(contrast)}:1 against siblings' {F(medianContrast)}:1, fill chroma {F(chroma)} against {F(medianChroma)}")
            : null;
    }

    private static readonly string[] Variants = ["primary", "secondary", "danger", "outlined", "icon-only", "link-style"];

    // The button variant the buttonVariant feature reads (T093), or null without it or when none matches.
    private string? Variant(VomElement e, InferenceContext c)
    {
        if (!_features.TryGet("buttonVariant", out IFeatureExtractor f))
        {
            return null;
        }

        return Variants.FirstOrDefault(v => f.Evaluate(e, c, FeatureParameters.From(new Dictionary<string, System.Text.Json.JsonElement>
        {
            ["variant"] = System.Text.Json.JsonSerializer.SerializeToElement(v),
        })).Value >= 0.5);
    }

    // Lab hue in degrees, chroma.
    private static (double Hue, double Chroma) Hue(Color colour)
    {
        Lab lab = colour.ToLab();
        double hue = Math.Atan2(lab.B, lab.A) * 180 / Math.PI;
        return (hue < 0 ? hue + 360 : hue, Math.Sqrt((lab.A * lab.A) + (lab.B * lab.B)));
    }

    private static bool Red(Color k) => Hue(k) is var (h, ch) && ch >= 25 && (h >= 345 || h <= 45);

    private static bool Green(Color k) => Hue(k) is var (h, ch) && ch >= 20 && h >= 110 && h <= 170;

    private static IEnumerable<GroundedState> Validity(VomElement e, InferenceContext c)
    {
        Color? border = e.Border?.Color ?? EdgeColour(e, c);
        VomElement? below = Nearest(e, c, RelationKind.Above) is (VomElement b, SpatialRelationship r) && IsText(b)
            && r.Measure <= 2 * Scale(e, c, FeatureParameters.Empty) && b.Bounds.X < e.Bounds.Right && b.Bounds.Right > e.Bounds.X ? b : null;
        Color? note = below is not null ? InkIn(below.Bounds, Around(below, c), c) : null;

        foreach ((string name, Func<Color, bool> test) in new (string, Func<Color, bool>)[] { ("error", Red), ("success", Green) })
        {
            if (border is Color k && test(k))
            {
                yield return new GroundedState(name, null, [], BuiltIn, "borderColour", 1, $"border {k}");
            }
            else if (note is Color n && test(n))
            {
                yield return new GroundedState(name, null, [], BuiltIn, "messageBelow", 1, $"text below ({below!.Id}) in {n}");
            }
        }
    }

    // The commonest colour of the element's outermost pixel ring: its drawn border, when the detector reported none.
    private static Color? EdgeColour(VomElement e, InferenceContext c)
    {
        if (c.Pixels is not { } m || !Analysable(e, c))
        {
            return null;
        }

        Box b = e.Bounds;
        Dictionary<Color, int> counts = [];
        void Add(int x, int y)
        {
            Color k = At(m, x, y);
            counts[k] = counts.GetValueOrDefault(k) + 1;
        }

        for (int x = b.X + (b.Width / 4); x < b.Right - (b.Width / 4); x++)
        {
            Add(x, b.Y);
            Add(x, b.Bottom - 1);
        }

        for (int y = b.Y + (b.Height / 4); y < b.Bottom - (b.Height / 4); y++)
        {
            Add(b.X, y);
            Add(b.Right - 1, y);
        }

        return counts.Count == 0 ? null : counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key.R).ThenBy(kv => kv.Key.G).ThenBy(kv => kv.Key.B).First().Key;
    }

    private static GroundedState? Focused(VomElement e, InferenceContext c)
    {
        if (c.Pixels is not { } m || !Analysable(e, c))
        {
            return null;
        }

        // A focus ring is a band just outside the field that differs from what lies a little further out: each probe
        // compares the pixel 2 CSS px outside the edge with the one 8 CSS px out, in the same direction.
        int near = (int)Math.Ceiling(2 * c.Vom.ScaleFactor), far = (int)Math.Ceiling(8 * c.Vom.ScaleFactor);
        Box b = e.Bounds;
        int hits = 0, total = 0;
        Dictionary<Color, int> ring = [];
        void Probe(int x, int y, int dx, int dy)
        {
            if (!m.Contains(x + (dx * far), y + (dy * far)))
            {
                return;
            }

            total++;
            Color k = At(m, x + (dx * near), y + (dy * near));
            if (Distance(k, At(m, x + (dx * far), y + (dy * far))) >= 6)
            {
                hits++;
                ring[k] = ring.GetValueOrDefault(k) + 1;
            }
        }

        for (int x = b.X + (b.Width / 8); x < b.Right - (b.Width / 8); x += Math.Max(1, b.Width / 32))
        {
            Probe(x, b.Y, 0, -1);
            Probe(x, b.Bottom - 1, 0, 1);
        }

        for (int y = b.Y + (b.Height / 4); y < b.Bottom - (b.Height / 4); y += Math.Max(1, b.Height / 16))
        {
            Probe(b.X, y, -1, 0);
            Probe(b.Right - 1, y, 1, 0);
        }

        if (total == 0 || hits < 0.8 * total)
        {
            return null;
        }

        Color tint = ring.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key.R).ThenBy(kv => kv.Key.G).ThenBy(kv => kv.Key.B).First().Key;
        return Hue(tint).Chroma >= 10
            ? new GroundedState("focused", null, [], BuiltIn, "focusRing", hits / (double)total, $"ring {tint} around {F(hits / (double)total)} of the perimeter")
            : null;
    }

    private static GroundedState? SelectedValue(VomElement e, InferenceContext c, Func<ElementId, string?> text)
    {
        VomElement[] lines = [.. InnerText(e, c).OrderBy(t => t.Bounds.Y).ThenBy(t => t.Bounds.X)];
        string?[] words = [.. lines.Select(l => text(l.Id))];
        if (lines.Length == 0 || words.Any(w => string.IsNullOrWhiteSpace(w)))
        {
            return null;
        }

        string value = string.Join(" ", words!);
        return new GroundedState("selectedValue", value, [], BuiltIn, "ocrInsideBody", 1, $"OCR text of {string.Join(", ", lines.Select(l => l.Id))}");
    }

    // A progress bar's fill share, or a slider's thumb position, along the whole track, as a percentage (T096).
    private static GroundedState? RangeValue(string type, VomElement e, InferenceContext c)
    {
        if (c.Pixels is not { } m || TrackShape.Of(e, c, FeatureParameters.Empty, out _) is not Track t)
        {
            return null;
        }

        double? share = type == "Slider" ? TrackShape.ThumbPosition(t, m) : TrackShape.Fill(t, m, out _)?.Share;
        if (share is not double v)
        {
            return null;
        }

        string percent = Math.Round(100 * v).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new GroundedState("value", percent, [], BuiltIn, type == "Slider" ? "thumbPosition" : "fillShare", 1,
            $"{(type == "Slider" ? "thumb at" : "filled for")} {percent} % of the {t.Length}px track");
    }

    private static GroundedState? SelectedOptions(VomElement e, InferenceContext c, Func<ElementId, string?> text)
    {
        if (Rows.Of(e, c, FeatureParameters.Empty, out _) is not Interior inner)
        {
            return null;
        }

        double scale = Scale(e, c, FeatureParameters.Empty);
        List<(int Top, int Bottom)> bands = Rows.Highlights(inner, c, scale);
        bool On((int Top, int Bottom) band, double y) => y >= band.Top && y <= band.Bottom;
        int highlighted = Rows.Text(inner, c, scale).Count(r => bands.Any(b => On(b, r.Center)));
        VomElement[] lines = [.. c.TextLines.Where(t => e.Bounds.Contains(t.Bounds) && bands.Any(b => On(b, t.Bounds.Y + (t.Bounds.Height / 2.0))))
            .OrderBy(t => t.Bounds.Y).ThenBy(t => t.Bounds.X)];
        string?[] options = [.. lines.Select(l => text(l.Id))];
        if (highlighted == 0 || options.Length != highlighted || options.Any(o => string.IsNullOrWhiteSpace(o)))
        {
            return null;   // not every highlighted row was read: the selection is not grounded
        }

        return new GroundedState("selectedOptions", null, [.. options!], BuiltIn, "ocrOfHighlightedRows", 1, $"{highlighted} highlighted rows, OCR of {string.Join(", ", lines.Select(l => l.Id))}");
    }

    // The one sibling of its kind that looks different: its fill, an underline, or heavier text.
    private (string Evidence, string Detail)? Distinct(string type, VomElement e, InferenceContext c, CandidateScoring scoring)
    {
        VomElement[] items = [.. c.Siblings(e).Append(e).Where(o => Credible(scoring, o.Id) == type).OrderBy(o => o.Id)];
        if (items.Length < 2)
        {
            return null;
        }

        Color Fill(VomElement o) => EffectiveFill(o, c) ?? Around(o, c);
        bool Underlined(VomElement o) => _features.TryGet("underlinedText", out IFeatureExtractor f) && f.Evaluate(o, c, FeatureParameters.Empty).Value >= 0.9;
        double Weight(VomElement o) => (o.Text ?? InnerText(o, c).FirstOrDefault()?.Text) is { XHeight: > 0 } t ? t.StrokeWidth / t.XHeight : 0;

        VomElement[] others = [.. items.Where(o => o != e)];
        if (others.All(o => Distance(Fill(o), Fill(others[0])) < 5) && Distance(Fill(e), Fill(others[0])) >= 10)
        {
            return ("distinctFill", $"fill {Fill(e)} among {others.Length} siblings in {Fill(others[0])}");
        }

        if (Underlined(e) && !others.Any(Underlined))
        {
            return ("distinctUnderline", $"the only underlined of {items.Length}");
        }

        double weight = Weight(e), heaviest = others.Max(Weight);
        return heaviest > 0 && weight >= 1.3 * heaviest ? ("heavierText", $"stroke {F(weight)} x-heights against at most {F(heaviest)}") : null;
    }

    private static GroundedState? Expansion(string type, VomElement e, InferenceContext c, CandidateScoring scoring)
    {
        if (Nearest(e, c, RelationKind.Above) is not (VomElement next, SpatialRelationship r) || r.Measure > 1.5 * Scale(e, c, FeatureParameters.Empty))
        {
            return null;
        }

        bool header = Credible(scoring, next.Id) == type;
        bool wide = next.Bounds.Width >= 0.8 * e.Bounds.Width;
        return header
            ? new GroundedState("collapsed", null, [], BuiltIn, "nextHeaderBelow", 1, $"the next item ({next.Id}) follows directly")
            : wide ? new GroundedState("open", null, [], BuiltIn, "contentBelow", 1, $"content ({next.Id}) directly below") : null;
    }

    private static IReadOnlyList<GroundedState> Resolve(List<GroundedState> states)
    {
        Dictionary<string, GroundedState> byName = new(StringComparer.Ordinal);
        foreach (GroundedState s in states)
        {
            if (!byName.TryGetValue(s.Name, out GroundedState? held) || (held.Source == BuiltIn && s.Source != BuiltIn))
            {
                byName[s.Name] = s;   // a rule's own state overrides a built-in one of the same name
            }
            else if (held.Source != BuiltIn && s.Source == BuiltIn && held.Value is null && held.Items.Count == 0)
            {
                // A rule grounds a valued state (selectedValue ⇐ innerText) without reading the value: the built-in
                // reading supplies it, the rule's evidence stays.
                byName[s.Name] = held with { Value = s.Value, Items = s.Items };
            }
        }

        foreach ((string a, string b, string? preferred) in Opposites)
        {
            if (byName.TryGetValue(a, out GroundedState? sa) && byName.TryGetValue(b, out GroundedState? sb))
            {
                byName.Remove(preferred == b || (preferred is null && sb.Score > sa.Score) ? a : b);
            }
        }

        return [.. byName.Values.OrderBy(s => s.Name, StringComparer.Ordinal)];
    }

    // The element's type when its winner is at least Probable; every element has a winner, even at score 0.
    private static string? Credible(CandidateScoring scoring, ElementId id) =>
        scoring[id] is { Winner: SemanticCandidate w, Confidence.State: >= ConfidenceState.Probable } ? w.CandidateType : null;

    private static double Median(IEnumerable<double> values)
    {
        double[] v = [.. values.Order()];
        return v.Length % 2 == 1 ? v[v.Length / 2] : (v[(v.Length / 2) - 1] + v[v.Length / 2]) / 2;
    }
}
