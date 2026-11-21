using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uxc.Cli;
using Uxc.Generation.Css;
using Uxc.Golden.Tests.Harness;
using Uxc.Semantic.Model;
using Uxc.Testing;
using Uxc.Text.Effects;

namespace Uxc.Golden.Tests;

// Acceptance tests for spec US15 "Preserve Styled Non-Interactive Text Semantics" (tasks.md T182), scenarios 1–7 and the US15
// edge cases (FR-210–FR-217), on the real `uxc generate` of the styled-text-gallery golden (T181; quickstart Scenario H):
//
//   1. Tag chips and status pills are Tag / StatusLabel, emitted as <span class="badge">, never buttons.
//   2. The "Approved" pill, identical to the real "Approve" button, is non-interactive, and its explanation lists Button as a
//      competing candidate; "Approve" in the card footer stays a button.
//   3. The dismissible chip's text is non-interactive; its × is its only button, named "Remove Berlin".
//   4. No <label> without a control it labels; the section heading above the newsletter input is not that input's label.
//   5. The watermark is real text hidden from assistive technology.
//   6. Every recorded text effect is detected and reproduced in CSS, or the region is raster-preserved and reported.
//   7. The ribbon is a rotated overlay; its card keeps its flow layout and is not absolutely positioned.
//   Edge cases: the uppercase eyebrow is emitted as displayed and is not a heading; the underlined caption is not a link; no
//   styled text carries interactive semantics; the page has exactly the three real buttons.
//
// Written first, per the tasks.md conventions: the text rules, context features, effect detection and generation arrive
// with T186–T191, so most of these fail until then. They carry the trait Story=US15; run the rest with --filter "Story!=US15".
[Trait("Story", "US15")]
[Collection(Goldens.PinnedBrowserCollection.Name)]
public sealed partial class US15_StyledTextTests
{
    private const string Golden = "styled-text-gallery";

    private static readonly string Dir = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", Golden);

    private sealed record Compilation(int Exit, string Stderr, string OutDirectory, GoldenExpectation Expectation)
    {
        private readonly Lazy<CompiledRun> _run = new(() => CompiledRun.Load(OutDirectory));

        public CompiledRun Run => _run.Value;

        public string Html => File.ReadAllText(Path.Combine(OutDirectory, "index.html"));

        public string Css => File.ReadAllText(Path.Combine(OutDirectory, "styles", "uxc.css"));

        public JsonElement Explanations
        {
            get
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(OutDirectory, "artifacts", "explanations.json")));
                return doc.RootElement.GetProperty("payload").Clone();
            }
        }

        public override string ToString() => $"exit {Exit}; stderr: {Stderr.Trim()}";
    }

    private static readonly Lazy<Task<Compilation>> Compiled = new(async () =>
    {
        string root = Path.Combine(Path.GetTempPath(), "uxc-us15-e2e");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        string output = Path.Combine(root, Golden + "-" + Guid.NewGuid().ToString("N"));
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Path.Combine(Dir, "mockup.png"), "--out", output, "--json"], stdout, stderr);
        return new Compilation(exit, stderr.ToString(), output, GoldenExpectation.Load(Dir));
    });

    private static async Task<Compilation> Compile()
    {
        Compilation c = await Compiled.Value;
        Assert.True(c.Exit is 0 or 1, c.ToString());
        return c;
    }

    private static ExpectedControl Expected(Compilation c, string id) => c.Expectation.Controls.Single(x => x.Id == id);

    // The semantic control matched to expected item `id` (IoU ≥ 0.7), required to have the expected type.
    private static SemanticControl Control(Compilation c, string id)
    {
        ItemMatch m = ExpectationMatcher.MatchControls(c.Expectation, c.Run.Output.Controls, UserStory.All).Matches.Single(x => x.ExpectedId == id);
        Assert.True(m.Actual is not null, $"{id} ({m.ExpectedType} at {m.ExpectedBox}) was not produced as any control");
        Assert.True(m.TypeCorrect, $"{id}: expected {m.ExpectedType}, got {m.Actual!.Type}");
        return c.Run.ControlOf[m.Actual!];
    }

    // The semantic control drawn at expected item `id`, whatever its type (null when none matches).
    private static SemanticControl? Any(Compilation c, string id)
    {
        ItemMatch m = ExpectationMatcher.MatchControls(c.Expectation, c.Run.Output.Controls, UserStory.All).Matches.Single(x => x.ExpectedId == id);
        return m.Actual is null ? null : c.Run.ControlOf[m.Actual];
    }

    private static string ClassOf(SemanticControl control) => StyleNames.ClassOf(control.Type.ToString(), control.Id);

    // The opening tag of the generated element carrying `cls`.
    private static string Tag(Compilation c, SemanticControl control)
    {
        string cls = ClassOf(control);
        Match m = Regex.Match(c.Html, $"<[a-z][a-z0-9]*\\b[^>]*\\bclass=\"[^\"]*\\b{Regex.Escape(cls)}\\b[^\"]*\"[^>]*>");
        Assert.True(m.Success, $"no generated element has class {cls}");
        return m.Value;
    }

    // The declarations written for `cls` in uxc.css (every rule whose selector names it).
    private static string RulesFor(Compilation c, string cls) => string.Join(";", Regex.Matches(c.Css, @"(?<sel>[^{}]+)\{(?<body>[^{}]*)\}")
        .Where(m => Regex.IsMatch(m.Groups["sel"].Value, $"\\.{Regex.Escape(cls)}\\b")).Select(m => m.Groups["body"].Value));

    private static readonly string[] StyledIds = ["tag-design", "tag-research", "tag-remote", "chip", "status-1042", "status-1043", "status-1044", "ribbon", "eyebrow", "watermark"];

    // ---- Scenario 1: tags and status labels are not buttons ---------------------------------------------------------------

    [Theory]
    [InlineData("tag-design")]
    [InlineData("tag-research")]
    [InlineData("tag-remote")]
    [InlineData("status-1042")]
    [InlineData("status-1043")]
    [InlineData("status-1044")]
    public async Task Tags_and_status_pills_are_badges_not_buttons(string id)
    {
        Compilation c = await Compile();
        SemanticControl control = Control(c, id);
        string tag = Tag(c, control);

        Assert.False(control.Interactive, $"{id} is interactive");
        Assert.StartsWith("<span", tag, StringComparison.Ordinal);
        Assert.Contains("badge", tag, StringComparison.Ordinal);
    }

    // ---- Scenario 2: the look-alike pill ------------------------------------------------------------------------------------

    [Fact]
    public async Task The_pill_identical_to_the_button_is_non_interactive_with_button_as_a_competing_candidate()
    {
        Compilation c = await Compile();
        SemanticControl pill = Control(c, "status-1042"), button = Control(c, "approve");

        Assert.False(pill.Interactive);
        Assert.True(button.Interactive);
        Assert.StartsWith("<button", Tag(c, button), StringComparison.Ordinal);

        // The explanation keeps the interactive reading: Button among the pill's competing candidates (FR-212, FR-184).
        JsonElement entry = c.Explanations.GetProperty(pill.Id.ToString());
        Assert.Contains(entry.GetProperty("competing").EnumerateArray(), x => x.GetProperty("type").GetString() == "Button");
        string[] evidence = [.. entry.GetProperty("winner").GetProperty("evidence").EnumerateArray().Select(x => x.GetProperty("feature").GetString()!)];
        Assert.Contains(evidence, f => f is "inDataColumn" or "repeatedVariedShortText");
    }

    // ---- Scenario 3: the dismissible chip ----------------------------------------------------------------------------------

    [Fact]
    public async Task The_chip_text_is_non_interactive_and_its_dismiss_glyph_is_its_only_button()
    {
        Compilation c = await Compile();
        SemanticControl chip = Control(c, "chip"), dismiss = Control(c, "chip-dismiss");

        Assert.False(chip.Interactive);
        Assert.StartsWith("<span", Tag(c, chip), StringComparison.Ordinal);
        string button = Tag(c, dismiss);
        Assert.StartsWith("<button", button, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Remove Berlin\"", button, StringComparison.Ordinal);

        // The chip's element holds exactly one button: the dismiss glyph.
        int start = c.Html.IndexOf(Tag(c, chip), StringComparison.Ordinal);
        int end = c.Html.IndexOf("</span>", c.Html.IndexOf("</button>", start, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(c.Html[start..end], "<button\\b"));
    }

    // ---- Scenario 4: labels only with a control ----------------------------------------------------------------------------

    [GeneratedRegex("<label\\b(?<attrs>[^>]*)>")]
    private static partial Regex LabelTag();

    [Fact]
    public async Task Every_label_names_a_generated_control_and_the_section_heading_is_not_a_label()
    {
        Compilation c = await Compile();
        string html = c.Html;
        foreach (Match label in LabelTag().Matches(html))
        {
            Match target = Regex.Match(label.Groups["attrs"].Value, "\\bfor=\"(?<id>[^\"]+)\"");
            Assert.True(target.Success, $"a <label> without for: {label.Value}");
            Assert.Matches($"<(input|select|textarea|button)\\b[^>]*\\bid=\"{Regex.Escape(target.Groups["id"].Value)}\"", html);
        }

        SemanticControl heading = Control(c, "newsletter"), email = Control(c, "newsletter-email");
        Assert.Null(heading.LabelFor);
        Assert.DoesNotContain($"<label for=\"{StyleNames.IdOf(email.Id)}\"", html, StringComparison.Ordinal);
    }

    // ---- Scenario 5: decorative text ---------------------------------------------------------------------------------------

    [Fact]
    public async Task The_watermark_is_real_text_hidden_from_assistive_technology()
    {
        Compilation c = await Compile();
        SemanticControl watermark = Control(c, "watermark");
        string tag = Tag(c, watermark);

        Assert.Contains("aria-hidden=\"true\"", tag, StringComparison.Ordinal);
        Assert.Matches(Regex.Escape(tag) + "\\s*DRAFT\\s*<", c.Html);   // real text, not an image
    }

    // ---- Scenario 6: text effects ------------------------------------------------------------------------------------------

    public static TheoryData<string, string> Effects() => new()
    {
        { "hero", "shadow" },
        { "eyebrow", "uppercase" },
        { "old-price", "decoration" },
        { "caption", "decoration" },
        { "ribbon", "rotation" },
        { "gradient", "gradientFill" },
        { "outlined", "stroke" },
        { "sidebar-text", "writingMode" },
    };

    [Theory]
    [MemberData(nameof(Effects))]
    public async Task Each_text_effect_is_detected_and_reproduced_in_css_or_reported_as_a_raster_fallback(string id, string effect)
    {
        Compilation c = await Compile();
        SemanticControl control = Any(c, id) ?? throw new Xunit.Sdk.XunitException($"{id} was not produced");
        TextEffectSet effects = control.TextEffects;
        bool detected = effect switch
        {
            "shadow" => effects.Shadows.Count > 0,
            "uppercase" => effects.Uppercase is not null,
            "decoration" => effects.Decoration is { } d && (id == "old-price" ? d.LineThrough : d.Underline),
            "rotation" => effects.Rotation is { } r && Math.Abs(r.Degrees - 45) <= 5,
            "gradientFill" => effects.GradientFill is not null,
            "stroke" => effects.Stroke is not null,
            _ => effects.WritingMode is not null,
        };
        Assert.True(detected, $"{id}: {effect} not detected");

        string css = RulesFor(c, ClassOf(control));
        string? property = effect switch
        {
            "shadow" => "text-shadow",
            "decoration" => id == "old-price" ? "line-through" : "underline",
            "rotation" => "rotate(",
            "gradientFill" => "background-clip: text",
            "stroke" => "-webkit-text-stroke",
            "writingMode" => "writing-mode",
            _ => null,   // uppercase: the recognised capitals themselves (FR-217)
        };
        bool reproduced = property is null || css.Contains(property, StringComparison.Ordinal);
        bool reported = c.Run.ValidationReport.TryGetProperty("textEffectFallbacks", out JsonElement fallbacks)
            && fallbacks.EnumerateArray().Any(f => f.GetRawText().Contains(control.Id.ToString(), StringComparison.Ordinal));
        Assert.True(reproduced || reported, $"{id}: {effect} is neither in its CSS ({css}) nor reported as a raster fallback");
    }

    // ---- Scenario 7: the ribbon overlay --------------------------------------------------------------------------------------

    [Fact]
    public async Task The_ribbon_is_a_rotated_overlay_and_its_card_keeps_its_flow_layout()
    {
        Compilation c = await Compile();
        SemanticControl ribbon = Control(c, "ribbon");
        Assert.False(ribbon.Interactive);
        Assert.Matches(@"transform:\s*rotate\(4[0-9](\.\d+)?deg\)", RulesFor(c, ClassOf(ribbon)));

        // The card is a positioned containing block, not absolutely positioned itself; only the ribbon, one of its children, is an
        // overlay. An AbsoluteOverlay node is keyed to the overlaying element, its only child (data-model.md §LayoutModel).
        SemanticContainer card = c.Run.Output.Model.Containers.Single(x => x.Type == ContainerType.Card
            && x.SourceGeometry is { } g && g.IoU(c.Expectation.Containers.Single(e => e.Id == "card").Box!.Value) >= 0.7);
        string cardCss = RulesFor(c, StyleNames.ClassOf(card.Type.ToString(), card.Id));
        Assert.DoesNotContain("position: absolute", cardCss, StringComparison.Ordinal);
        Assert.Contains("position: relative", cardCss, StringComparison.Ordinal);
        Assert.Contains(ribbon.Id, card.ChildIds);
        LayoutNode overlay = c.Run.Output.Model.Layout.Single(l => l.ContainerId == ribbon.Id && l.Kind == LayoutKind.AbsoluteOverlay);
        Assert.Equal([ribbon.Id], overlay.OrderedChildren);
        Assert.DoesNotContain(c.Run.Output.Model.Layout, l => l.Kind == LayoutKind.AbsoluteOverlay && card.ChildIds.Contains(l.ContainerId) && l.ContainerId != ribbon.Id);
    }

    // ---- Edge cases (FR-210, FR-215, FR-217) ---------------------------------------------------------------------------------

    [Fact]
    public async Task The_uppercase_eyebrow_is_emitted_as_displayed_and_is_not_a_heading()
    {
        Compilation c = await Compile();
        SemanticControl eyebrow = Control(c, "eyebrow");
        string tag = Tag(c, eyebrow);

        Assert.DoesNotMatch("^<h[1-6]", tag);
        Assert.Matches(Regex.Escape(tag) + "\\s*FEATURED\\s*<", c.Html);
    }

    [Theory]
    [InlineData("caption")]
    [InlineData("sidebar-text")]
    public async Task Link_or_label_looking_text_is_neither(string id)
    {
        Compilation c = await Compile();
        SemanticControl control = Control(c, id);
        string[] not = [.. Expected(c, id).Extra["notType"].EnumerateArray().Select(x => x.GetString()!)];

        Assert.DoesNotContain(control.Type.ToString(), not);
        Assert.DoesNotMatch("^<(a|label|button)\\b", Tag(c, control));
    }

    [Fact]
    public async Task No_styled_text_has_interactive_semantics_and_the_page_has_exactly_the_three_real_buttons()
    {
        Compilation c = await Compile();
        foreach (string id in StyledIds)
        {
            SemanticControl? control = Any(c, id);
            Assert.True(control is not null, $"{id} was not produced");
            Assert.False(control!.Interactive, $"{id} ({control.Type}) is interactive");
            Assert.DoesNotMatch("(role=\"(button|link)\"|tabindex=|href=|onclick)", Tag(c, control));
        }

        Assert.Equal(3, Regex.Count(c.Html, "<button\\b"));   // the chip's ×, Approve and Subscribe
    }
}
