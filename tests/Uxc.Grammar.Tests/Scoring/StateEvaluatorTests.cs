using System.Text.Json;
using Cssimg.Core.Pixels;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Grammar.Features;
using Uxc.Grammar.Features.Geometric;
using Uxc.Grammar.Features.Controls;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Grammar.Tests.Rules.Controls;
using Uxc.Primitives.Shapes;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Grammar.Tests.Scoring;

// StateEvaluator (tasks.md T084; FR-102/103): rule states[] set from their `when` features, one value per state, opposites
// resolved, only for credible winners; and the built-in states grounded in pixels, layout and OCR. Rules here are small
// purpose-built ones: a fixed "pick" feature decides which elements win which type, so each test isolates the state logic
// from recognition (the US2 rules arrive with T085–T095).
public sealed class StateEvaluatorTests
{
    private sealed class Fixed(string name, Func<VomElement, double> value) : IFeatureExtractor
    {
        public string Name => name;

        public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters) => new(value(element), $"{name} fixed");
    }

    private static readonly RuleTarget[] AnyShape =
        [RuleTarget.Rectangle, RuleTarget.RoundedRectangle, RuleTarget.Circle, RuleTarget.Ellipse, RuleTarget.Polygon, RuleTarget.IconRegion, RuleTarget.TextRegion,
            RuleTarget.UnknownRegion];   // a slider's track and thumb can be one opaque region (T096)

    private static GrammarRule Rule(string id, string target, StateRule[]? states = null, double pickWeight = 1) => new()
    {
        Id = id, Version = "1.0.0", Target = target, AppliesTo = AnyShape,
        Evidence = [new WeightedFeature { Feature = "pick" + id, Weight = pickWeight }],
        Thresholds = new RuleThresholds { Probable = 0.6, Confirmed = 0.8 },
        States = states ?? [],
    };

    private static StateRule State(string name, string feature, object? value = null, double? min = null) => new()
    {
        State = name, When = new FeatureRef { Feature = feature, Min = min }, Value = value is null ? null : JsonSerializer.SerializeToElement(value),
    };

    // Scores `rules` where rule r picks exactly the elements in picks[r.Id], and evaluates the states.
    private static (StateEvaluation States, InferenceContext Context) Run(
        InferenceContext context, IReadOnlyDictionary<string, HashSet<ElementId>> picks, IEnumerable<IFeatureExtractor> extra, Func<ElementId, string?>? text, params GrammarRule[] rules)
    {
        FeatureRegistry registry = new FeatureRegistry().RegisterControls();
        foreach ((string id, HashSet<ElementId> chosen) in picks)
        {
            registry.Register(new Fixed("pick" + id, e => chosen.Contains(e.Id) ? 1 : 0));
        }

        foreach (IFeatureExtractor f in extra)
        {
            registry.Register(f);
        }

        RuleSet set = new([.. rules.Select(r => new LoadedRule(r, "test", 0))], [.. rules.Select(r => new LoadedRule(r, "test", 0))], [], "sha256:" + new string('0', 64));
        CandidateScoring scoring = new CandidateScorer(registry).Score(set, context);
        return (new StateEvaluator(registry).Evaluate(scoring, set, context, text), context);
    }

    private static VomElement At(InferenceContext c, Box box)
    {
        VomElement best = c.Vom.Elements.Where(e => e.Id != c.Vom.Root.Id).OrderByDescending(e => e.Bounds.IoU(box)).ThenBy(e => e.Id).First();
        Assert.True(best.Bounds.IoU(box) >= 0.7, $"no element at {box}; nearest {best.Id} {best.PrimitiveType} {best.Bounds}");
        return best;
    }

    private static string Names(StateEvaluation s, VomElement e) => string.Join(",", s[e.Id].Select(g => g.Value is null ? g.Name : $"{g.Name}={g.Value}"));

    // ---- Rule states -----------------------------------------------------------------------------------------------

    [Fact]
    public void Rule_states_are_set_from_their_features_and_opposites_resolve_to_the_specific_one()
    {
        Scene s = ControlScenes.LoneChoices(MatrixStyle.Default);
        VomElement ticked = At(s.Context, s.Boxes["checked"]), empty = At(s.Context, s.Boxes["unchecked"]), barred = At(s.Context, s.Boxes["mixed"]);
        GrammarRule box = Rule("box", "Checkbox",
        [
            State("checked", "checkGlyphInside"), State("checked", "filledInterior"), State("indeterminate", "indeterminateBar"),
        ]);

        (StateEvaluation states, _) = Run(s.Context, new Dictionary<string, HashSet<ElementId>> { ["box"] = [ticked.Id, empty.Id, barred.Id] }, [], null, box);

        Assert.Equal("checked", Names(states, ticked));
        Assert.Equal("indeterminate", Names(states, barred));   // filled too, but the bar is the more specific state
        Assert.Equal(string.Empty, Names(states, empty));
        GroundedState g = Assert.Single(states[ticked.Id]);
        Assert.Equal(("box", 1.0), (g.Source, g.Score));
        Assert.Contains(g.Evidence, new[] { "checkGlyphInside", "filledInterior" });
    }

    [Fact]
    public void A_state_with_several_values_takes_the_one_with_the_strongest_evidence()
    {
        Scene s = ControlScenes.LoneChoices(MatrixStyle.Default);
        VomElement e = At(s.Context, s.Boxes["checked"]);
        GrammarRule button = Rule("btn", "Button",
        [
            State("variant", "f070", "outlined"), State("variant", "f090", "primary"), State("variant", "f040", "danger"),
        ]);
        IFeatureExtractor[] fixeds = [new Fixed("f040", _ => 0.4), new Fixed("f070", _ => 0.7), new Fixed("f090", _ => 0.9)];

        (StateEvaluation states, _) = Run(s.Context, new Dictionary<string, HashSet<ElementId>> { ["btn"] = [e.Id] }, fixeds, null, button);

        Assert.Equal("primary", states[e.Id].Single(g => g.Name == "variant").Value);
    }

    [Fact]
    public void Only_credible_winners_get_states()
    {
        Scene s = ControlScenes.LoneChoices(MatrixStyle.Default);
        VomElement e = At(s.Context, s.Boxes["checked"]);
        GrammarRule weak = Rule("weak", "Checkbox", [State("checked", "checkGlyphInside")], pickWeight: 0.5);   // below probable

        (StateEvaluation states, _) = Run(s.Context, new Dictionary<string, HashSet<ElementId>> { ["weak"] = [e.Id] }, [], null, weak);

        Assert.Empty(states[e.Id]);
        Assert.Empty(states.Elements);
    }

    // ---- Built-in: buttons -----------------------------------------------------------------------------------------

    // A row of four buttons (CSS px 420×120): three primary, the last drawn as Bootstrap draws a disabled one (65 % opacity).
    private static (InferenceContext Context, Box[] Buttons) ButtonRow(int s)
    {
        MatrixBuilder b = new(420 * s, 120 * s, MatrixBuilder.White);
        Rgba accent = MatrixBuilder.Hex("#0D6EFD"), faded = MatrixBuilder.Hex("#5C9EFE");
        Box[] boxes = new Box[4];
        for (int i = 0; i < 4; i++)
        {
            int x = 24 + (i * 96);
            b.RoundedRect(x * s, 40 * s, 84 * s, 38 * s, 4 * s, i == 3 ? faded : accent);
            BaselineRules.Word(b, s, x + 30, 64, "non", i == 3 ? MatrixBuilder.Hex("#D6E6FE") : MatrixBuilder.White);
            boxes[i] = new Box(x * s, 40 * s, 84 * s, 38 * s);
        }

        return (BaselineRules.Context(b.Build(), s), boxes);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_button_faded_against_its_siblings_is_disabled_and_the_others_are_enabled(int scale)
    {
        (InferenceContext c, Box[] boxes) = ButtonRow(scale);
        VomElement[] buttons = [.. boxes.Select(b => At(c, b))];

        (StateEvaluation states, _) = Run(c, new Dictionary<string, HashSet<ElementId>> { ["b"] = [.. buttons.Select(e => e.Id)] }, [], null, Rule("b", "Button"));

        Assert.Equal(["enabled", "enabled", "enabled", "disabled"], buttons.Select(e => Names(states, e)));
        Assert.Equal(StateEvaluator.BuiltIn, states[buttons[3].Id].Single().Source);
    }

    [Fact]
    public void A_lone_button_is_enabled_by_default()
    {
        (InferenceContext c, Box[] boxes) = ButtonRow(1);
        VomElement only = At(c, boxes[3]);

        (StateEvaluation states, _) = Run(c, new Dictionary<string, HashSet<ElementId>> { ["b"] = [only.Id] }, [], null, Rule("b", "Button"));

        Assert.Equal("enabled", Names(states, only));   // nothing to compare with: no disabled evidence
    }

    [Fact]
    public void A_rule_state_overrides_a_built_in_one_of_the_same_name()
    {
        (InferenceContext c, Box[] boxes) = ButtonRow(1);
        VomElement e = At(c, boxes[0]);
        GrammarRule button = Rule("b", "Button", [State("disabled", "always")]);

        (StateEvaluation states, _) = Run(c, new Dictionary<string, HashSet<ElementId>> { ["b"] = [e.Id] }, [new Fixed("always", _ => 1)], null, button);

        GroundedState g = Assert.Single(states[e.Id]);   // disabled from the rule; the built-in enabled default yields to it
        Assert.Equal(("disabled", "b"), (g.Name, g.Source));
    }

    // ---- Built-in: field validity and focus ------------------------------------------------------------------------

    // Five fields (CSS px 360×420): red border, green border, plain with a focus ring, plain with red text below, plain.
    private static (InferenceContext Context, Box[] Fields) Fields(int s)
    {
        MatrixBuilder b = new(360 * s, 420 * s, MatrixBuilder.White);
        Rgba grey = MatrixBuilder.Hex("#CED4DA"), red = MatrixBuilder.Hex("#DC3545"), green = MatrixBuilder.Hex("#198754"), ring = MatrixBuilder.Hex("#9EC5FE");
        Rgba[] borders = [red, green, grey, grey, grey];
        Box[] boxes = new Box[5];
        for (int i = 0; i < 5; i++)
        {
            int y = 24 + (i * 80);
            if (i == 2)
            {
                b.RoundedRect(20 * s, (y - 4) * s, 308 * s, 46 * s, 8 * s, ring);
            }

            b.RoundedRect(24 * s, y * s, 300 * s, 38 * s, 4 * s, borders[i]);
            b.RoundedRect(25 * s, (y + 1) * s, 298 * s, 36 * s, 3 * s, MatrixBuilder.White);
            BaselineRules.Word(b, s, 36, y + 24, "nol", MatrixBuilder.Hex("#212529"));
            if (i == 3)
            {
                BaselineRules.Word(b, s, 24, y + 56, "lono nol", red);
            }

            boxes[i] = new Box(24 * s, y * s, 300 * s, 38 * s);
        }

        return (BaselineRules.Context(b.Build(), s), boxes);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Field_validity_and_focus_are_grounded_in_borders_messages_and_rings(int scale)
    {
        (InferenceContext c, Box[] boxes) = Fields(scale);
        VomElement[] fields = [.. boxes.Select(b => At(c, b))];

        (StateEvaluation states, _) = Run(c, new Dictionary<string, HashSet<ElementId>> { ["f"] = [.. fields.Select(e => e.Id)] }, [], null, Rule("f", "TextInput"));

        Assert.Equal(["error", "success", "focused", "error", string.Empty], fields.Select(e => Names(states, e)));
        Assert.Equal("borderColour", states[fields[0].Id].Single().Evidence);
        Assert.Equal("messageBelow", states[fields[3].Id].Single().Evidence);
    }

    // ---- Built-in: selected value and options (OCR) ----------------------------------------------------------------

    [Fact]
    public void A_select_reports_the_text_read_inside_its_body()
    {
        Scene s = ControlScenes.Selection(MatrixStyle.Default);
        VomElement select = At(s.Context, s.Boxes["select"]);
        ElementId inner = s.Context.TextLines.Single(t => select.Bounds.Contains(t.Bounds)).Id;
        var picks = new Dictionary<string, HashSet<ElementId>> { ["s"] = [select.Id] };

        (StateEvaluation read, _) = Run(s.Context, picks, [], id => id == inner ? "Germany" : null, Rule("s", "Select"));
        (StateEvaluation unread, _) = Run(s.Context, picks, [], _ => null, Rule("s", "Select"));

        Assert.Equal("selectedValue=Germany", Names(read, select));
        Assert.Empty(unread[select.Id]);   // no recognised text: no grounded value
    }

    [Fact]
    public void A_rule_declared_selected_value_keeps_its_evidence_and_takes_the_text_read()
    {
        // select.rule.json (T089) declares selectedValue ⇐ innerText with no value: the built-in OCR reading supplies it.
        Scene s = ControlScenes.Selection(MatrixStyle.Default);
        VomElement select = At(s.Context, s.Boxes["select"]);
        ElementId inner = s.Context.TextLines.Single(t => select.Bounds.Contains(t.Bounds)).Id;
        var picks = new Dictionary<string, HashSet<ElementId>> { ["s"] = [select.Id] };
        GrammarRule rule = Rule("s", "Select", [State("selectedValue", "innerText")]);

        (StateEvaluation read, _) = Run(s.Context, picks, [new InnerTextFeature()], id => id == inner ? "Germany" : null, rule);
        (StateEvaluation unread, _) = Run(s.Context, picks, [new InnerTextFeature()], _ => null, rule);

        Assert.Equal("selectedValue=Germany", Names(read, select));
        Assert.Equal(("s", "innerText"), (read[select.Id].Single().Source, read[select.Id].Single().Evidence));
        Assert.Equal("selectedValue", Names(unread, select));   // grounded by the rule, its value unread
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_progress_bar_reports_its_fill_and_a_slider_its_thumb_position(int scale)
    {
        // T096: the value is read along the whole track: 96 of 240 px filled; the thumb centred at 168 of 24–264.
        Scene s = ControlScenes.Ranges(MatrixStyle.Default with { Scale = scale });
        VomElement Part(string key) => s.Context.Vom.Elements
            .Where(e => s.Boxes[key].Contains(e.Bounds) || s.Boxes[key].IoU(e.Bounds) > 0.3)
            .Where(e => e.PrimitiveType != Uxc.Primitives.Shapes.PrimitiveType.TextRegion).OrderBy(e => e.Id).First();
        VomElement progress = Part("progress"), slider = Part("slider");
        var picks = new Dictionary<string, HashSet<ElementId>> { ["p"] = [progress.Id], ["s"] = [slider.Id] };

        (StateEvaluation states, _) = Run(s.Context, picks, [], null, Rule("p", "ProgressBar"), Rule("s", "Slider"));

        Assert.Equal("value=40", Names(states, progress));
        Assert.Equal("value=60", Names(states, slider));
    }

    // A list box (on a CSS px 600×400 page) of four rows 32 px apart, rows 2 and 3 highlighted, no scrollbar beside it.
    private static (InferenceContext Context, Box List) MultiList()
    {
        MatrixBuilder b = new(600, 400, MatrixBuilder.White);
        b.RoundedRect(24, 24, 200, 132, 4, MatrixBuilder.Hex("#CED4DA"));
        b.RoundedRect(25, 25, 198, 130, 3, MatrixBuilder.White);
        b.Fill(25, 57, 198, 64, MatrixBuilder.Hex("#0D6EFD"));
        string[] rows = ["nol", "lono", "non", "olo"];
        for (int i = 0; i < 4; i++)
        {
            BaselineRules.Word(b, 1, 36, 25 + (32 * i) + 22, rows[i], i is 1 or 2 ? MatrixBuilder.White : MatrixBuilder.Hex("#212529"));
        }

        return (BaselineRules.Context(b.Build(), 1), new Box(24, 24, 200, 132));
    }

    [Fact]
    public void A_list_box_reports_exactly_its_highlighted_rows_when_every_one_was_read()
    {
        // Single selection, from the T081 scene.
        Scene s = ControlScenes.Selection(MatrixStyle.Default);
        VomElement single = At(s.Context, s.Boxes["single"]);
        string Text(ElementId id) => "row " + id.Ordinal;
        (StateEvaluation one, _) = Run(s.Context, new Dictionary<string, HashSet<ElementId>> { ["l"] = [single.Id] }, [], Text, Rule("l", "ListBox"));
        GroundedState selected = one[single.Id].Single(g => g.Name == "selectedOptions");
        VomElement line = s.Context.TextLines.Single(t => Text(t.Id) == Assert.Single(selected.Items));
        Assert.InRange(line.Bounds.Y, s.Boxes["single"].Y + 28, s.Boxes["single"].Y + 56);   // the second row, the highlighted one

        // Multiple selection: both highlighted rows, in display order.
        (InferenceContext c, Box box) = MultiList();
        VomElement multi = At(c, box);
        var picks = new Dictionary<string, HashSet<ElementId>> { ["l"] = [multi.Id] };
        (StateEvaluation two, _) = Run(c, picks, [], Text, Rule("l", "ListBox"));
        GroundedState both = two[multi.Id].Single(g => g.Name == "selectedOptions");
        VomElement[] lines = [.. both.Items.Select(i => c.TextLines.Single(t => Text(t.Id) == i))];
        Assert.Equal(2, lines.Length);
        Assert.True(lines[0].Bounds.Y < lines[1].Bounds.Y);
        Assert.All(lines, l => Assert.InRange(l.Bounds.Y, 57, 121));

        // One highlighted row unread: the selection is not grounded, so nothing is written.
        (StateEvaluation partial, _) = Run(c, picks, [], id => id == lines[0].Id ? null : Text(id), Rule("l", "ListBox"));
        Assert.DoesNotContain(partial[multi.Id], g => g.Name == "selectedOptions");
    }

    // ---- Built-in: active tab, accordion ---------------------------------------------------------------------------

    [Fact]
    public void The_one_tab_drawn_differently_from_its_siblings_is_active()
    {
        MatrixBuilder b = new(400, 120, MatrixBuilder.White);
        Box[] boxes = new Box[3];
        for (int i = 0; i < 3; i++)
        {
            b.RoundedRect(24 + (i * 110), 40, 100, 32, 4, MatrixBuilder.Hex(i == 1 ? "#0D6EFD" : "#E9ECEF"));
            boxes[i] = new Box(24 + (i * 110), 40, 100, 32);
        }

        InferenceContext c = BaselineRules.Context(b.Build(), 1);
        VomElement[] tabs = [.. boxes.Select(x => At(c, x))];

        (StateEvaluation states, _) = Run(c, new Dictionary<string, HashSet<ElementId>> { ["t"] = [.. tabs.Select(e => e.Id)] }, [], null, Rule("t", "Tab"));

        Assert.Equal([string.Empty, "active", string.Empty], tabs.Select(e => Names(states, e)));
    }

    [Fact]
    public void An_accordion_item_with_content_below_is_open_and_one_followed_by_the_next_item_is_collapsed()
    {
        MatrixBuilder b = new(360, 260, MatrixBuilder.White);
        Rgba header = MatrixBuilder.Hex("#E9ECEF"), body = MatrixBuilder.Hex("#CFE2FF");
        b.Fill(24, 20, 300, 30, header);
        b.Fill(24, 54, 300, 60, body);     // the open item's panel
        b.Fill(24, 118, 300, 30, header);
        b.Fill(24, 152, 300, 30, header);
        InferenceContext c = BaselineRules.Context(b.Build(), 1);
        VomElement first = At(c, new Box(24, 20, 300, 30)), second = At(c, new Box(24, 118, 300, 30)), third = At(c, new Box(24, 152, 300, 30));

        (StateEvaluation states, _) = Run(c, new Dictionary<string, HashSet<ElementId>> { ["a"] = [first.Id, second.Id, third.Id] }, [], null, Rule("a", "AccordionItem"));

        Assert.Equal(["open", "collapsed", string.Empty], new[] { first, second, third }.Select(e => Names(states, e)));
    }

    [Fact]
    public void Evaluation_is_deterministic()
    {
        (InferenceContext c, Box[] boxes) = Fields(1);
        var picks = new Dictionary<string, HashSet<ElementId>> { ["f"] = [.. boxes.Select(b => At(c, b).Id)] };
        (StateEvaluation a, _) = Run(c, picks, [], null, Rule("f", "TextInput"));
        (StateEvaluation b2, _) = Run(c, picks, [], null, Rule("f", "TextInput"));

        Assert.Equal(a.Elements, b2.Elements);
        Assert.All(a.Elements, id => Assert.Equal(a[id], b2[id]));
    }
}
