using System.Globalization;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Semantic.Model;

namespace Uxc.Generation.Html.Tests;

// AccessibilityEnricher (tasks.md T135; contracts/generated-output.md §5; FR-134–FR-139): fields described by their help
// text and validation message, an unlabelled field named by its placeholder, generic regions without roles or tab stops,
// decorative text hidden, meaningful images with a caption or placeholder alt for review, everything else alt="".
public sealed class AccessibilityEnricherTests
{
    private static readonly Confidence Sure = new(0.95, ConfidenceState.Confirmed);

    private static ElementId Sem(int n) => new(IdStage.Sem, n);

    private static string IdOf(ElementId id) => "sem-" + id.Ordinal.ToString("D5", CultureInfo.InvariantCulture);

    private static string Class(string type, int n) => $"uxc-{type}-{n}";

    private static SemanticControl Control(int n, ControlType type, string? text = null, Box? box = null) => new()
    {
        Id = Sem(n), VomId = new ElementId(IdStage.Vom, n), Type = type, Text = text, TextRecognized = text is not null, SourceGeometry = box, Confidence = Sure,
    };

    private static string Enrich(IReadOnlyList<SemanticControl> controls, params HtmlElement[] body)
    {
        SemanticContainer page = new() { Id = Sem(0), Type = ContainerType.Page, ChildIds = [.. controls.Select(c => c.Id)], Confidence = Sure };
        SemanticUiModel model = new() { Id = "m", MockupId = "sha256:" + new string('0', 64), Page = page, Controls = controls, Containers = [page], Layout = [] };
        Dictionary<string, ElementId> classes = controls.ToDictionary(c => Class(c.Type.ToString().ToLowerInvariant(), c.Id.Ordinal), c => c.Id, StringComparer.Ordinal);
        return string.Concat(AccessibilityEnricher.Enrich(body, new AccessibilityInputs(model, classes, IdOf)).Select(HtmlEmitter.Fragment));
    }

    private static HtmlElement Input(int n, params HtmlAttribute[] extra) =>
        new("input", [new("type", "text"), new("class", $"form-control {Class("textinput", n)}"), new("id", IdOf(Sem(n))), .. extra]);

    [Fact]
    public void A_field_is_described_by_its_help_text_and_validation_message_which_get_ids()
    {
        SemanticControl field = Control(1, ControlType.TextInput, "x") with { Relations = new ControlRelations { HelpText = Sem(2), ValidationMessage = Sem(3) } };
        string html = Enrich([field, Control(2, ControlType.Paragraph, "We never share it"), Control(3, ControlType.Paragraph, "Required")],
            Input(1), new HtmlElement("p", [new("class", Class("paragraph", 2))], [new HtmlText("We never share it")]), new HtmlElement("p", [new("class", Class("paragraph", 3))], [new HtmlText("Required")]));

        Assert.Contains("aria-describedby=\"sem-00002 sem-00003\"", html, StringComparison.Ordinal);
        Assert.Contains("<p class=\"uxc-paragraph-2\" id=\"sem-00002\">", html, StringComparison.Ordinal);
        Assert.Contains("<p class=\"uxc-paragraph-3\" id=\"sem-00003\">", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_an_unlabelled_field_showing_a_placeholder_is_named_by_it()
    {
        SemanticControl hint = Control(1, ControlType.TextInput, "you@example.com") with { State = new ControlState { Flags = ControlStateFlags.Placeholder } };
        SemanticControl labelled = Control(2, ControlType.TextInput, "Search") with { State = new ControlState { Flags = ControlStateFlags.Placeholder } };
        SemanticControl value = Control(3, ControlType.TextInput, "Ada Lovelace");
        SemanticControl label = Control(4, ControlType.Label, "Query") with { LabelFor = Sem(2) };

        string html = Enrich([hint, labelled, value, label], Input(1), Input(2), Input(3));

        Assert.Contains("id=\"sem-00001\" aria-label=\"you@example.com\"", html, StringComparison.Ordinal);
        Assert.Single(html.Split("aria-label").Skip(1));   // the labelled field and the one holding a value get none
    }

    [Fact]
    public void Generic_regions_lose_roles_and_tab_stops_and_decorative_text_is_hidden()
    {
        string html = Enrich([Control(1, ControlType.Unknown), Control(2, ControlType.DecorativeText, "SALE")],
            new HtmlElement("div", [new("class", $"{AccessibilityEnricher.GenericRegion} {Class("unknown", 1)}"), new("role", "button"), new("tabindex", "0")]),
            new HtmlElement("span", [new("class", Class("decorativetext", 2))], [new HtmlText("SALE")]));

        Assert.DoesNotContain("role=", html, StringComparison.Ordinal);
        Assert.DoesNotContain("tabindex", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"uxc-decorativetext-2\" aria-hidden=\"true\">SALE</span>", html, StringComparison.Ordinal);
    }

    private static HtmlElement Img(string type, int n) =>
        new("img", [new("src", $"assets/regions/sem-{n:D5}.png"), new("alt", "Image"), new("data-uxc-alt", "todo"), new("class", Class(type, n))]);

    [Fact]
    public void Meaningful_images_get_their_caption_or_a_placeholder_for_review_and_others_an_empty_alt()
    {
        Box photo = new(100, 100, 200, 120), avatar = new(400, 100, 48, 48), other = new(600, 100, 80, 80);
        SemanticControl caption = Control(4, ControlType.Paragraph, "The Analytical Engine", new Box(110, 230, 180, 14));
        string html = Enrich([Control(1, ControlType.Image, box: photo), Control(2, ControlType.Avatar, box: avatar), Control(3, ControlType.Unknown, box: other), caption],
            Img("image", 1), Img("avatar", 2), Img("unknown", 3));

        Assert.Contains("class=\"uxc-image-1\" alt=\"The Analytical Engine\" data-uxc-alt=\"todo\"", html, StringComparison.Ordinal);
        Assert.Contains("class=\"uxc-avatar-2\" alt=\"Avatar\" data-uxc-alt=\"todo\"", html, StringComparison.Ordinal);
        Assert.Contains("class=\"uxc-unknown-3\" alt=\"\">", html, StringComparison.Ordinal);   // not classified as media: decorative
    }

    [Fact]
    public void An_image_without_a_caption_close_below_it_gets_the_type_placeholder()
    {
        SemanticControl far = Control(2, ControlType.Paragraph, "Far away", new Box(100, 300, 200, 14));
        string html = Enrich([Control(1, ControlType.Image, box: new Box(100, 100, 200, 120)), far], Img("image", 1));

        Assert.Contains("alt=\"Image\" data-uxc-alt=\"todo\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Enrichment_keeps_every_element_class_and_child()
    {
        HtmlElement tree = new("form", [new("class", "uxc-form-9")], [Input(1), new HtmlElement("p", [new("class", Class("paragraph", 2))], [new HtmlText("Hi")])]);
        string html = Enrich([Control(1, ControlType.TextInput, "x"), Control(2, ControlType.Paragraph, "Hi")], tree);

        Assert.Equal(HtmlEmitter.Fragment(tree), html);   // nothing to add: unchanged
    }
}
