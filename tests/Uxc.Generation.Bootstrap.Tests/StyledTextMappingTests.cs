using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Generation.Html;
using Uxc.Semantic.Model;

namespace Uxc.Generation.Bootstrap.Tests;

/// <summary>
/// The US15 rows of <see cref="BootstrapMapper"/> (tasks.md T191; contracts/generated-output.md §2; FR-210–FR-216): tags and
/// status labels are badges, a chip's dismiss glyph is its only button, nested and named "Remove &lt;text&gt;", and is not emitted
/// again where its container lists it; a ribbon is a <c>uxc-ribbon</c> span; an eyebrow a paragraph, never a heading; decorative
/// text real text hidden from assistive technology; and no styled text carries interactive semantics.
/// </summary>
public sealed class StyledTextMappingTests
{
    private static readonly Confidence Sure = new(0.9, ConfidenceState.Confirmed);

    private static ElementId Sem(int n) => new(IdStage.Sem, n);

    private static SemanticControl Control(int n, ControlType type, string? text = null) => new()
    {
        Id = Sem(n), VomId = new ElementId(IdStage.Vom, n), Type = type, Text = text, TextRecognized = text is not null, Confidence = Sure,
    };

    private static string Map(params SemanticControl[] controls)
    {
        SemanticContainer page = new() { Id = Sem(0), VomId = new ElementId(IdStage.Vom, 0), Type = ContainerType.Page, ChildIds = [.. controls.Select(c => c.Id)], Confidence = Sure };
        SemanticUiModel model = new() { Id = "model", MockupId = "sha256:" + new string('0', 64), Page = page, Controls = controls, Containers = [page] };
        return string.Concat(new BootstrapMapper().Map(model).Body.Select(HtmlEmitter.Fragment));
    }

    [Fact]
    public void Tags_and_status_labels_are_badges()
    {
        string html = Map(Control(1, ControlType.Tag, "Design"), Control(2, ControlType.StatusLabel, "Approved"));
        Assert.Contains("<span class=\"badge uxc-tag-1\">Design</span>", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"badge uxc-statuslabel-2\">Approved</span>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<button", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_chips_dismiss_glyph_is_its_only_button_nested_and_named()
    {
        SemanticControl chip = Control(1, ControlType.Tag, "Berlin") with { Relations = new ControlRelations { Dismiss = Sem(2) } };
        SemanticControl dismiss = Control(2, ControlType.Button) with { Variant = ControlVariant.IconOnly };
        string html = Map(chip, dismiss);

        Assert.Matches(@"<span class=""badge uxc-tag-1"">\s*Berlin\s*<button type=""button"" class=""btn uxc-button-2 uxc-btn-icon-only"" aria-label=""Remove Berlin""></button>\s*</span>", html);
        Assert.Equal(1, html.Split("<button").Length - 1);   // not emitted again where the page lists it
    }

    [Fact]
    public void A_ribbon_an_eyebrow_and_decorative_text_keep_their_words_and_no_interactive_semantics()
    {
        string html = Map(Control(1, ControlType.Ribbon, "SALE"), Control(2, ControlType.EyebrowText, "FEATURED"), Control(3, ControlType.DecorativeText, "DRAFT"));

        Assert.Contains("<span class=\"uxc-ribbon uxc-ribbon-1\">SALE</span>", html, StringComparison.Ordinal);
        Assert.Contains("<p class=\"uxc-eyebrowtext-2\">FEATURED</p>", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"uxc-decorativetext-3\" aria-hidden=\"true\">DRAFT</span>", html, StringComparison.Ordinal);
        Assert.DoesNotMatch("<h[1-6]|<button|<a |tabindex|role=\"(button|link|tab)\"", html);
    }
}
