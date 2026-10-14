using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Semantic.Model;

namespace Uxc.Generation.Html.Tests;

// AriaRelations (contracts/generated-output.md §5): unnamed fields labelled by their neighbouring text, landmarks and groups
// named by their headings (else a placeholder for review), dialogs described, unnamed buttons and tabs named, accordions
// linked to their panels, lists kept lists, disabled links marked; every reference resolves, and no tab stop is added.
public sealed class AriaRelationsTests
{
    private static readonly Confidence Sure = new(0.95, ConfidenceState.Confirmed);

    private static HtmlElement El(string name, string? id, string? cls = null, params HtmlNode[] children) =>
        With(name, id, cls, [], children);

    private static HtmlElement With(string name, string? id, string? cls, HtmlAttribute[] extra, params HtmlNode[] children) =>
        new(name, [.. cls is null ? [] : new HtmlAttribute[] { new("class", cls) }, .. id is null ? [] : new HtmlAttribute[] { new("id", id) }, .. extra], children);

    private static HtmlText T(string text) => new(text);

    private static string Apply(IReadOnlyList<SemanticControl>? controls, params HtmlNode[] body)
    {
        SemanticContainer page = new() { Id = new(IdStage.Sem, 0), Type = ContainerType.Page, Confidence = Sure };
        SemanticUiModel model = new() { Id = "m", MockupId = "sha256:" + new string('0', 64), Page = page, Controls = controls ?? [], Containers = [page], Layout = [] };
        Dictionary<string, ElementId> classes = (controls ?? []).ToDictionary(c => $"uxc-{c.Type.ToString().ToLowerInvariant()}-{c.Id.Ordinal}", c => c.Id, StringComparer.Ordinal);
        HtmlElement document = new("html", [], [new HtmlElement("body", [new("id", "uxc-body")], body)]);
        HtmlElement done = AriaRelations.Apply(document, new AccessibilityInputs(model, classes, id => id.ToString().Replace(':', '-')));
        return HtmlEmitter.Fragment(done.Children.OfType<HtmlElement>().Single());
    }

    [Fact]
    public void An_unnamed_field_is_labelled_by_the_text_before_it_which_stops_describing_another_field()
    {
        string html = Apply(null,
            El("div", "g1", null,
                With("input", "f1", "form-control", [new("type", "text"), new("aria-describedby", "t2 help")]),
                El("div", "t2", "pxr-visual-region", T("Business purpose *")),
                El("textarea", "f2", "form-control")),
            El("p", "help", null, T("Shown to approvers.")));

        Assert.Contains("<textarea class=\"form-control\" id=\"f2\" aria-labelledby=\"t2\" aria-required=\"true\"></textarea>", html, StringComparison.Ordinal);
        Assert.Contains("id=\"f1\" type=\"text\" aria-describedby=\"help\">", html, StringComparison.Ordinal);   // t2 names f2 now
    }

    [Fact]
    public void A_field_a_label_names_keeps_its_name_and_a_starred_label_makes_it_required()
    {
        string html = Apply(null,
            El("div", "g1", null,
                El("div", "t1", null, T("Ignored")),
                LabelElementPolicy.Label("f1", [new("class", "form-label"), new("id", "l1")], [T("Email *")]),
                With("input", "f1", "form-control", [new("type", "email")])));

        Assert.Contains("<input class=\"form-control\" id=\"f1\" type=\"email\" aria-required=\"true\">", html, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-labelledby", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_check_box_is_labelled_by_the_text_after_its_wrapper()
    {
        string html = Apply(null,
            El("div", "row", null,
                El("div", "w1", "form-check", With("input", "c1", "form-check-input", [new("type", "checkbox")])),
                El("p", "t1", null, T("Remember me"))));

        Assert.Contains("id=\"c1\" type=\"checkbox\" aria-labelledby=\"t1\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Landmarks_are_named_by_their_heading_else_by_a_numbered_placeholder_for_review()
    {
        string html = Apply(null,
            El("nav", "n1", "navbar", El("h2", "h1", null, T("Main"))),
            El("nav", "n2", "navbar", El("div", "x", null, T("Acme"))),
            El("nav", "n3", "navbar"),
            El("aside", "a1", null));

        Assert.Contains("<nav class=\"navbar\" id=\"n1\" aria-labelledby=\"h1\">", html, StringComparison.Ordinal);
        Assert.Contains("<nav class=\"navbar\" id=\"n2\" aria-label=\"Navigation\" data-uxc-aria=\"todo\">", html, StringComparison.Ordinal);
        Assert.Contains("<nav class=\"navbar\" id=\"n3\" aria-label=\"Navigation 2\" data-uxc-aria=\"todo\">", html, StringComparison.Ordinal);
        Assert.Contains("<aside id=\"a1\" aria-label=\"Sidebar\" data-uxc-aria=\"todo\">", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_dialog_is_labelled_by_its_heading_and_described_by_the_text_after_it()
    {
        string html = Apply(null,
            With("div", "d1", null, [new("role", "dialog"), new("aria-modal", "true")],
                El("h1", "h", null, T("Delete message?")),
                El("div", "r", "row", El("div", "c", "col", El("div", "msg", "pxr-visual-region", T("This message will be permanently deleted.")))),
                With("button", "b", "btn", [new("type", "button")], T("Delete"))));

        Assert.Contains("role=\"dialog\" aria-modal=\"true\" aria-labelledby=\"h\" aria-describedby=\"msg\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_tab_list_is_named_by_the_heading_before_it_and_unnamed_tabs_and_icon_buttons_get_names()
    {
        string html = Apply(null,
            El("h1", "h", null, T("Project settings")),
            With("ul", "tl", "nav nav-tabs", [new("role", "tablist")],
                With("li", "i1", "nav-item", [new("role", "presentation")], With("button", "t1", "nav-link", [new("role", "tab")], T("General"))),
                With("li", "i2", "nav-item", [new("role", "presentation")], With("button", "t2", "nav-link", [new("role", "tab")]))),
            With("button", "close", "btn", [new("type", "button")], With("i", "close-i", "bi bi-x-lg", [new("aria-hidden", "true")])),
            With("button", "blank", "btn", [new("type", "button")]));

        Assert.Contains("id=\"tl\" role=\"tablist\" aria-labelledby=\"h\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"t1\" role=\"tab\">General", html, StringComparison.Ordinal);                                    // named by its text
        Assert.Contains("id=\"t2\" role=\"tab\" aria-label=\"Tab 1\" data-uxc-aria=\"todo\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"close\" type=\"button\" aria-label=\"Close\">", html, StringComparison.Ordinal);                 // bi-x-lg
        Assert.Contains("id=\"blank\" type=\"button\" aria-label=\"Button\" data-uxc-aria=\"todo\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("tabindex", html, StringComparison.Ordinal);                                                       // every tab stays reachable
    }

    [Fact]
    public void An_accordion_header_controls_its_panel_which_is_a_region_it_labels()
    {
        string html = Apply(null,
            El("div", "acc", "accordion",
                El("div", "item", "accordion-item",
                    El("h2", "item-h2", "accordion-header", With("button", "hdr", "accordion-button", [new("type", "button"), new("aria-expanded", "true")], T("Shipping"))),
                    El("div", "panel", "accordion-collapse collapse show", El("div", "body", "accordion-body", T("Free over 50."))))));

        Assert.Contains("id=\"hdr\" type=\"button\" aria-expanded=\"true\" aria-controls=\"panel\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"panel\" role=\"region\" aria-labelledby=\"hdr\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Lists_stay_lists_and_a_disabled_link_is_marked_disabled()
    {
        SemanticControl link = new()
        {
            Id = new(IdStage.Sem, 7), VomId = new(IdStage.Vom, 7), Type = ControlType.Link, Text = "Archive", TextRecognized = true, Confidence = Sure,
            State = new ControlState { Flags = ControlStateFlags.Disabled },
        };
        string html = Apply([link],
            El("ul", "l", "list-unstyled", El("li", "l-1", null, With("a", "sem-00007", "uxc-link-7", [new("href", "#")], T("Archive")))),
            With("ul", "tabs", "nav", [new("role", "tablist")]));

        Assert.Contains("id=\"l\" role=\"list\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"tabs\" role=\"tablist\"", html, StringComparison.Ordinal);   // a role of its own is kept
        Assert.Contains("href=\"#\" aria-disabled=\"true\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void The_vendored_bundle_script_is_left_as_it_is()
    {
        VendorManifest vendor = VendorManifest.Load(Path.Combine(Uxc.Testing.TestPaths.RepositoryRoot, "vendor"));
        HtmlElement page = HtmlDocumentBuilder.Build(new HtmlDocumentOptions
        {
            UxcVersion = "0.1.0", BootstrapVersion = vendor.BootstrapVersion, BootstrapCss = vendor.Asset(VendorManifest.BootstrapCss),
            BootstrapBundle = vendor.Asset(VendorManifest.BootstrapBundle), Interactive = true,
        }, [El("main", "m", null)]);
        SemanticContainer root = new() { Id = new(IdStage.Sem, 0), Type = ContainerType.Page, Confidence = Sure };
        SemanticUiModel model = new() { Id = "m", MockupId = "sha256:" + new string('0', 64), Page = root, Controls = [], Containers = [root], Layout = [] };

        HtmlElement done = AriaRelations.Apply(page, new AccessibilityInputs(model, new Dictionary<string, ElementId>(), id => id.ToString()));

        Assert.Contains("<script src=\"vendor/bootstrap/bootstrap.bundle.min.js\"", HtmlEmitter.Document(done), StringComparison.Ordinal);
    }

    [Fact]
    public void Generic_regions_get_no_role_and_named_elements_are_left_as_they_are()
    {
        string html = Apply(null,
            El("div", "r", "pxr-visual-region", El("div", "x", "pxr-visual-region", T("Overview"))),
            With("nav", "n", "navbar", [new("aria-label", "Primary")]),
            With("input", "q", "form-control", [new("type", "search"), new("aria-label", "Search")]));

        Assert.Contains("<div class=\"pxr-visual-region\" id=\"r\">", html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"pxr-visual-region\" id=\"x\">Overview</div>", html, StringComparison.Ordinal);
        Assert.Contains("<nav class=\"navbar\" id=\"n\" aria-label=\"Primary\"></nav>", html, StringComparison.Ordinal);
        Assert.Contains("<input class=\"form-control\" id=\"q\" type=\"search\" aria-label=\"Search\">", html, StringComparison.Ordinal);
    }
}
