using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Generation.Css;
using Uxc.Generation.Html;
using Uxc.Semantic.Model;

namespace Uxc.Generation.Bootstrap.Tests;

/// <summary><see cref="IconGlyphs"/> (tasks.md T160): a substituted icon is drawn by its Bootstrap Icons glyph.</summary>
public sealed class IconGlyphsTests
{
    private static readonly ElementId Heart = new(IdStage.Sem, 6), Bell = new(IdStage.Sem, 7);

    private static MappedPage Page() => new(
        [new HtmlElement("main", [new("class", "uxc-page-0")],
        [
            new HtmlElement("div", [new("class", "pxr-visual-region uxc-icon-6")]),
            new HtmlElement("div", [new("class", "pxr-visual-region uxc-icon-7")]),
        ])],
        null,
        [new StyleTarget(new ElementId(IdStage.Sem, 0), "uxc-page-0", "main"), new StyleTarget(Heart, "uxc-icon-6", "div"), new StyleTarget(Bell, "uxc-icon-7", "div")]);

    private static IconDecision Decision(bool substituted, string name) => new(substituted,
        new IconGlyph(name, "f417", new Box(-1, -32, 34, 30), [.. Enumerable.Repeat(1.0, 34 * 30)]), substituted ? 0.83 : 0.5, substituted ? 2.8 : 9,
        24.53, (0.77, -1.5), new Color(220, 53, 69), "test");

    [Fact]
    public void A_substituted_icon_becomes_its_glyph_keeping_its_class_and_hidden_from_assistive_technology()
    {
        (MappedPage page, IReadOnlyList<CssRule> rules) = IconGlyphs.Apply(Page(), new Dictionary<ElementId, IconDecision>
        {
            [Heart] = Decision(true, "heart"),
            [Bell] = Decision(false, "bell"),
        });
        string html = string.Concat(page.Body.Select(HtmlEmitter.Fragment));

        Assert.Contains("<i class=\"bi bi-heart pxr-visual-region uxc-icon-6\" aria-hidden=\"true\"></i>", html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"pxr-visual-region uxc-icon-7\"></div>", html, StringComparison.Ordinal);   // kept: its crop draws it
        Assert.Equal("i", page.Elements.Single(e => e.SemanticId == Heart).Tag);
        Assert.Equal("div", page.Elements.Single(e => e.SemanticId == Bell).Tag);

        Assert.Equal([".uxc-icon-6", ".uxc-icon-6::before"], rules.Select(r => r.Selector));
        Assert.All(rules, r => r.Validate());
        // Lengths are quantised to 1/64 px like every generated length.
        Assert.Contains(rules[0].Declarations, d => d.Property == "font-size" && d.Value == "24.53125px");
        Assert.Contains(rules[0].Declarations, d => d.Property == "color" && d.Value == "#DC3545");
        Assert.Contains(rules[1].Declarations, d => d.Property == "margin" && d.Value == "-1.5px 0 0 0.765625px");
    }

    [Fact]
    public void Without_substitutions_the_page_is_unchanged()
    {
        MappedPage page = Page();

        (MappedPage same, IReadOnlyList<CssRule> rules) = IconGlyphs.Apply(page, new Dictionary<ElementId, IconDecision> { [Bell] = Decision(false, "bell") });

        Assert.Same(page, same);
        Assert.Empty(rules);
    }

    [Fact]
    public void Only_free_standing_icons_are_candidates_for_a_glyph()
    {
        // A list box's scroll arrow is part of the list box: its crop draws it, never a look-alike glyph (T161 review).
        Uxc.Core.Inference.Confidence sure = new(0.9, Uxc.Core.Inference.ConfidenceState.Confirmed);
        SemanticContainer root = new() { Id = new ElementId(IdStage.Sem, 0), VomId = new ElementId(IdStage.Vom, 0), Type = ContainerType.Page, Confidence = sure };
        SemanticControl Control(int n, ControlType type, Box box) => new() { Id = new ElementId(IdStage.Sem, n), VomId = new ElementId(IdStage.Vom, n), Type = type, SourceGeometry = box, Confidence = sure };
        SemanticUiModel model = new()
        {
            Id = "model", MockupId = "sha256:" + new string('0', 64), Page = root, Containers = [root],
            Controls =
            [
                Control(1, ControlType.ListBox, new Box(0, 0, 540, 173)),
                Control(2, ControlType.Icon, new Box(509, 6, 15, 12)),      // the list box's scroll arrow
                Control(3, ControlType.Icon, new Box(600, 20, 24, 24)),     // a free-standing heart
                Control(4, ControlType.Unknown, new Box(590, 10, 60, 60)),  // an unknown region around it does not count
            ],
        };

        Assert.Equal([new ElementId(IdStage.Sem, 3)], IconGlyphs.Candidates(model).Select(c => c.Id));
    }
}
