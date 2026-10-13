using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Generation.Html;
using Uxc.Semantic.Model;

namespace Uxc.Generation.Bootstrap.Tests;

/// <summary>
/// The container rows of contracts/generated-output.md §2 (tasks.md T116): each container type's element, the tabs' and the
/// accordion's static state, tables with a header row, and the breadcrumb, pagination, alert and tooltip-like controls.
/// </summary>
public sealed class ContainerMappingTests
{
    private static readonly Confidence Sure = new(0.9, ConfidenceState.Confirmed);

    private static ElementId Sem(int n) => new(IdStage.Sem, n);

    private static SemanticControl Control(int n, ControlType type, string? text = null) => new()
    {
        Id = Sem(n),
        VomId = new ElementId(IdStage.Vom, n),
        Type = type,
        Text = text,
        TextRecognized = text is not null,
        Confidence = Sure,
    };

    private static SemanticContainer Container(int n, ContainerType type, params int[] children) => new()
    {
        Id = Sem(n),
        VomId = new ElementId(IdStage.Vom, n),
        Type = type,
        ChildIds = [.. children.Select(Sem)],
        Confidence = Sure,
    };

    private static (string Html, MappedPage Page) Map(IReadOnlyList<SemanticControl> controls, IReadOnlyList<SemanticContainer> containers, IReadOnlyList<LayoutNode>? layout = null)
    {
        MappedPage page = new BootstrapMapper().Map(new SemanticUiModel
        {
            Id = "model",
            MockupId = "sha256:" + new string('0', 64),
            Page = containers[0],
            Controls = controls,
            Containers = containers,
            Layout = layout ?? [],
        });
        return (string.Concat(page.Body.Select(HtmlEmitter.Fragment)), page);
    }

    public static TheoryData<ContainerType, string> Elements => new()
    {
        { ContainerType.Form, "<form class=\"uxc-form-1\">" },
        { ContainerType.FormGroup, "<div class=\"uxc-formgroup-1\">" },
        { ContainerType.Fieldset, "<fieldset class=\"uxc-fieldset-1\">" },
        { ContainerType.Section, "<section class=\"uxc-section-1\">" },
        { ContainerType.Navbar, "<nav class=\"navbar uxc-navbar-1\">" },
        { ContainerType.Sidebar, "<aside class=\"uxc-sidebar-1\">" },
        { ContainerType.Toolbar, "<div class=\"uxc-toolbar-1\" role=\"toolbar\">" },
        { ContainerType.Modal, "<div class=\"uxc-modal-1\" role=\"dialog\" aria-modal=\"true\">" },
        { ContainerType.Dialog, "<div class=\"uxc-dialog-1\" role=\"dialog\" aria-modal=\"true\">" },
        { ContainerType.Card, "<div class=\"card uxc-card-1\">" },
        { ContainerType.Panel, "<div class=\"card uxc-panel-1\">" },
        { ContainerType.Unknown, "<div class=\"pxr-visual-region uxc-region-1\">" },
    };

    [Theory]
    [MemberData(nameof(Elements))]
    public void Each_container_type_has_its_element_and_keeps_its_children(ContainerType type, string open)
    {
        (string html, _) = Map([Control(2, ControlType.Button, "Save")], [Container(0, ContainerType.Page, 1), Container(1, type, 2)]);

        Assert.Contains(open, html, StringComparison.Ordinal);
        Assert.Contains("<button type=\"button\" class=\"btn uxc-button-2\">Save</button>", html, StringComparison.Ordinal);
        Assert.True(html.IndexOf(open, StringComparison.Ordinal) < html.IndexOf("uxc-button-2", StringComparison.Ordinal));
        if (type is ContainerType.Card or ContainerType.Panel)
        {
            Assert.Contains("<div class=\"card-body\">", html, StringComparison.Ordinal);   // the wrapper holds a body
        }
    }

    [Fact]
    public void A_list_is_an_unstyled_ul_with_an_item_per_child()
    {
        (string html, _) = Map(
            [Control(2, ControlType.Paragraph, "Inbox"), Control(3, ControlType.Paragraph, "Sent")],
            [Container(0, ContainerType.Page, 1), Container(1, ContainerType.List, 2, 3)]);

        Assert.Contains("<ul class=\"list-unstyled uxc-list-1\">", html, StringComparison.Ordinal);
        Assert.Equal(2, html.Split("<li>").Length - 1);
        Assert.Contains("<p class=\"uxc-paragraph-2\">Inbox</p>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_table_of_rows_has_its_first_row_as_the_header()
    {
        (string html, _) = Map(
            [Control(4, ControlType.Paragraph, "Name"), Control(5, ControlType.Paragraph, "Role"), Control(7, ControlType.Paragraph, "Ada"), Control(8, ControlType.Paragraph, "Admin")],
            [Container(0, ContainerType.Page, 1), Container(1, ContainerType.Table, 3, 6), Container(3, ContainerType.Row, 4, 5), Container(6, ContainerType.Row, 7, 8)]);

        Assert.Contains("<table class=\"table uxc-table-1\">", html, StringComparison.Ordinal);
        string head = html[html.IndexOf("<thead>", StringComparison.Ordinal)..html.IndexOf("</thead>", StringComparison.Ordinal)];
        string body = html[html.IndexOf("<tbody>", StringComparison.Ordinal)..html.IndexOf("</tbody>", StringComparison.Ordinal)];
        Assert.Equal(2, head.Split("<th scope=\"col\">").Length - 1);
        Assert.Contains(">Name<", head, StringComparison.Ordinal);
        Assert.Equal(2, body.Split("<td>").Length - 1);
        Assert.Contains(">Admin<", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Loose_table_cells_are_grouped_into_rows_by_their_boxes()
    {
        SemanticContainer table = Container(1, ContainerType.Table, 2, 3, 4, 5);
        LayoutNode layout = new()
        {
            Id = new ElementId(IdStage.Lay, 1),
            ContainerId = Sem(1),
            Kind = LayoutKind.Grid,
            OrderedChildren = [.. table.ChildIds],
            SourceGeometry = [new(Sem(2), new Box(0, 0, 50, 20)), new(Sem(3), new Box(60, 2, 50, 18)), new(Sem(4), new Box(0, 30, 50, 20)), new(Sem(5), new Box(60, 30, 50, 20))],
            Confidence = Sure,
        };
        (string html, _) = Map(
            [Control(2, ControlType.Paragraph, "A"), Control(3, ControlType.Paragraph, "B"), Control(4, ControlType.Paragraph, "C"), Control(5, ControlType.Paragraph, "D")],
            [Container(0, ContainerType.Page, 1), table], [layout]);

        Assert.Equal(2, html.Split("<tr>").Length - 1);
        string head = html[html.IndexOf("<thead>", StringComparison.Ordinal)..html.IndexOf("</thead>", StringComparison.Ordinal)];
        Assert.Contains(">A<", head, StringComparison.Ordinal);
        Assert.Contains(">B<", head, StringComparison.Ordinal);
        Assert.DoesNotContain(">C<", head, StringComparison.Ordinal);
    }

    [Fact]
    public void Tabs_are_a_tablist_whose_active_tab_is_selected()
    {
        SemanticContainer tabs = Container(1, ContainerType.Tabs, 2, 3, 4) with { State = new ContainerState { ActiveItem = Sem(3) } };
        (string html, MappedPage page) = Map(
            [Control(2, ControlType.Paragraph, "Overview"), Control(3, ControlType.Paragraph, "Activity"), Control(4, ControlType.Paragraph, "Settings")],
            [Container(0, ContainerType.Page, 1), tabs]);

        Assert.Contains("<ul class=\"nav nav-tabs uxc-tabs-1\" role=\"tablist\">", html, StringComparison.Ordinal);
        Assert.Equal(3, html.Split("<li class=\"nav-item\" role=\"presentation\">").Length - 1);
        Assert.Contains("<button class=\"nav-link active uxc-tab-3\" role=\"tab\" aria-selected=\"true\" type=\"button\">Activity</button>", html, StringComparison.Ordinal);
        Assert.Contains("<button class=\"nav-link uxc-tab-2\" role=\"tab\" aria-selected=\"false\" type=\"button\">Overview</button>", html, StringComparison.Ordinal);
        Assert.Single(page.Elements, e => e.SemanticId == Sem(3));
    }

    [Fact]
    public void A_tab_holding_its_text_is_active_when_it_holds_the_active_item()
    {
        SemanticContainer tabs = Container(1, ContainerType.Tabs, 2, 4) with { State = new ContainerState { ActiveItem = Sem(5) } };
        (string html, _) = Map(
            [Control(3, ControlType.Paragraph, "One"), Control(5, ControlType.Paragraph, "Two")],
            [Container(0, ContainerType.Page, 1), tabs, Container(2, ContainerType.Unknown, 3), Container(4, ContainerType.Unknown, 5)]);

        Assert.Contains("<button class=\"nav-link active uxc-tab-4\" role=\"tab\" aria-selected=\"true\" type=\"button\">Two</button>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void An_accordion_shows_the_open_body_under_its_header_and_collapses_the_rest()
    {
        SemanticContainer accordion = Container(1, ContainerType.Accordion, 2, 3, 5) with { State = new ContainerState { Open = true, ActiveItem = Sem(3) } };
        (string html, _) = Map(
            [Control(2, ControlType.Paragraph, "Shipping"), Control(4, ControlType.Paragraph, "Ships in two days."), Control(5, ControlType.Paragraph, "Returns")],
            [Container(0, ContainerType.Page, 1), accordion, Container(3, ContainerType.Unknown, 4)]);

        Assert.Contains("<div class=\"accordion uxc-accordion-1\">", html, StringComparison.Ordinal);
        Assert.Equal(2, html.Split("<div class=\"accordion-item\">").Length - 1);
        Assert.Contains("<button class=\"accordion-button uxc-accordionitem-2\" type=\"button\" aria-expanded=\"true\">Shipping</button>", html, StringComparison.Ordinal);
        Assert.Contains("<button class=\"accordion-button collapsed uxc-accordionitem-5\" type=\"button\" aria-expanded=\"false\">Returns</button>", html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"accordion-collapse collapse show\">", html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"accordion-collapse collapse\"></div>", html, StringComparison.Ordinal);
        Assert.True(html.IndexOf("Ships in two days.", StringComparison.Ordinal) < html.IndexOf("Returns", StringComparison.Ordinal));
    }

    [Fact]
    public void An_all_collapsed_accordion_shows_no_body()
    {
        SemanticContainer accordion = Container(1, ContainerType.Accordion, 2, 3) with { State = new ContainerState { Open = false } };
        (string html, _) = Map([Control(2, ControlType.Paragraph, "One"), Control(3, ControlType.Paragraph, "Two")], [Container(0, ContainerType.Page, 1), accordion]);

        Assert.DoesNotContain("show", html, StringComparison.Ordinal);
        Assert.Equal(2, html.Split("aria-expanded=\"false\"").Length - 1);
    }

    [Fact]
    public void A_breadcrumb_drops_its_separators_and_marks_the_current_crumb()
    {
        (string html, _) = Map([Control(1, ControlType.Breadcrumb, "Home\n/\nProject settings\n/\nMembers")], [Container(0, ContainerType.Page, 1)]);

        Assert.Contains("<nav aria-label=\"breadcrumb\" class=\"uxc-breadcrumb-1\">", html, StringComparison.Ordinal);
        Assert.Contains("<ol class=\"breadcrumb\">", html, StringComparison.Ordinal);
        Assert.Equal(3, html.Split("<li class=\"breadcrumb-item").Length - 1);
        Assert.Contains("<a href=\"#\">Project settings</a>", html, StringComparison.Ordinal);
        Assert.Contains("<li class=\"breadcrumb-item active\" aria-current=\"page\">Members</li>", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">/<", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Pagination_marks_the_observed_page_and_claims_none_without_one()
    {
        SemanticControl seen = Control(1, ControlType.Pagination, "‹ 1 2 3 ›") with { State = new ControlState { SelectedValue = "2" } };
        (string html, _) = Map([seen, Control(2, ControlType.Pagination, "1 2")], [Container(0, ContainerType.Page, 1, 2)]);

        Assert.Contains("<nav aria-label=\"Pagination\" class=\"uxc-pagination-1\">", html, StringComparison.Ordinal);
        Assert.Contains("<li class=\"page-item active\">", html, StringComparison.Ordinal);
        Assert.Contains("<a class=\"page-link\" href=\"#\" aria-current=\"page\">2</a>", html, StringComparison.Ordinal);
        Assert.Single(html.Split("aria-current").Skip(1));   // the second pagination has no observed page
        Assert.Equal(6, html.Split("<li class=\"page-item").Length - 1);
    }

    [Fact]
    public void Alerts_and_tooltips_are_static_roles_with_their_text()
    {
        (string html, _) = Map([Control(1, ControlType.Alert, "Saved."), Control(2, ControlType.TooltipLike, "Copy link")], [Container(0, ContainerType.Page, 1, 2)]);

        Assert.Contains("<div class=\"alert uxc-alert-1\" role=\"alert\">Saved.</div>", html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"uxc-tooltiplike-2\" role=\"tooltip\">Copy link</div>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("alert-", html.Replace("uxc-alert-1", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);   // no variant default
        Assert.DoesNotContain("data-bs-toggle", html, StringComparison.Ordinal);
    }

    // ---- layout-derived containers (T123) ---------------------------------------------------------------------------------

    private static (SemanticContainer[] Containers, LayoutNode Grid) TwoByTwo(LayoutRealisationChoice realisation)
    {
        LayoutNode grid = new()
        {
            Id = new ElementId(IdStage.Lay, 1), ContainerId = Sem(1), Kind = LayoutKind.Grid, Grid = new GridSpec(2, 2, [100, 100]),
            OrderedChildren = [Sem(2), Sem(3), Sem(4), Sem(5)], Realisation = realisation, Confidence = Sure,
        };
        SemanticContainer Derived(int n, ContainerType type, params int[] children) => new()
        {
            Id = Sem(n), LayoutNodeId = grid.Id, Type = type, ChildIds = [.. children.Select(Sem)], SourceGeometry = new Box(0, 0, 10, 10), Confidence = Sure,
        };

        return ([Container(0, ContainerType.Page, 1), Container(1, ContainerType.Unknown, 10, 13), Derived(10, ContainerType.Row, 11, 12), Derived(13, ContainerType.Row, 14, 15),
            Derived(11, ContainerType.Column, 2), Derived(12, ContainerType.Column, 3), Derived(14, ContainerType.Column, 4), Derived(15, ContainerType.Column, 5)], grid);
    }

    private static SemanticControl[] Cells => [Control(2, ControlType.Paragraph, "a"), Control(3, ControlType.Paragraph, "b"), Control(4, ControlType.Paragraph, "c"), Control(5, ControlType.Paragraph, "d")];

    [Fact]
    public void A_grid_on_twelve_columns_is_rows_of_spanned_columns()
    {
        (SemanticContainer[] containers, LayoutNode grid) = TwoByTwo(new(LayoutRealisationKind.TwelveColumns, [5, 7], "fits"));
        (string html, _) = Map(Cells, containers, [grid]);

        Assert.Contains("<div class=\"row uxc-row-10\">", html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"col-12 col-md-5 uxc-column-11\">", html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"col-12 col-md-7 uxc-column-15\">", html, StringComparison.Ordinal);
        Assert.DoesNotContain("pxr-visual-region uxc-row", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_grid_that_keeps_its_tracks_is_plain_rows_and_columns_for_the_css_grid()
    {
        (SemanticContainer[] containers, LayoutNode grid) = TwoByTwo(new(LayoutRealisationKind.Tracks, [], "unequal gaps"));
        (string html, _) = Map(Cells, containers, [grid]);

        Assert.Contains("<div class=\"uxc-row-10\">", html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"uxc-column-11\">", html, StringComparison.Ordinal);
        Assert.DoesNotContain("col-md", html, StringComparison.Ordinal);
        Assert.DoesNotContain("class=\"row", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_flow_is_a_wrapping_flex_group()
    {
        LayoutNode flow = new() { Id = new ElementId(IdStage.Lay, 1), ContainerId = Sem(1), Kind = LayoutKind.Flow, OrderedChildren = [Sem(3), Sem(4)], Confidence = Sure };
        SemanticContainer group = new() { Id = Sem(2), LayoutNodeId = flow.Id, Type = ContainerType.FlexGroup, ChildIds = [Sem(3), Sem(4)], SourceGeometry = new Box(0, 0, 10, 10), Confidence = Sure };
        (string html, _) = Map([Control(3, ControlType.Badge, "x"), Control(4, ControlType.Badge, "y")], [Container(0, ContainerType.Page, 1), Container(1, ContainerType.Unknown, 2), group], [flow]);

        Assert.Contains("<div class=\"d-flex flex-wrap uxc-flexgroup-2\">", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_form_inside_a_form_is_a_role_form_division_because_forms_cannot_nest()
    {
        (string html, _) = Map([Control(3, ControlType.TextInput, "x")],
            [Container(0, ContainerType.Page, 1), Container(1, ContainerType.Form, 2), Container(2, ContainerType.Form, 3)]);

        Assert.Contains("<form class=\"uxc-form-1\">", html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"uxc-form-2\" role=\"form\">", html, StringComparison.Ordinal);
        Assert.Single(html.Split("<form").Skip(1));
    }
}
