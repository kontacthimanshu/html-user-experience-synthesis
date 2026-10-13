using System.Reflection;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Generation.Css;
using Uxc.Generation.Html;
using Uxc.Semantic.Model;

namespace Uxc.Generation.Bootstrap.Tests;

/// <summary>The baseline <see cref="BootstrapMapper"/> (tasks.md T071; contracts/generated-output.md §2–§3, §5).</summary>
public sealed class BootstrapMapperTests
{
    private static readonly Confidence Sure = new(0.9, ConfidenceState.Confirmed);
    private static readonly Confidence Maybe = new(0.7, ConfidenceState.Probable);

    private static ElementId Sem(int n) => new(IdStage.Sem, n);

    private static ElementId Lay(int n) => new(IdStage.Lay, n);

    private static SemanticControl Control(int n, ControlType type, string? text = null, ElementId? labelFor = null, bool recognized = true) => new()
    {
        Id = Sem(n),
        VomId = new ElementId(IdStage.Vom, n),
        Type = type,
        Text = text,
        TextRecognized = text is not null && recognized,
        LabelFor = labelFor,
        Confidence = type == ControlType.Unknown ? Maybe : Sure,
    };

    private static SemanticContainer Container(int n, ContainerType type, params int[] children) => new()
    {
        Id = Sem(n),
        VomId = new ElementId(IdStage.Vom, n),
        Type = type,
        ChildIds = [.. children.Select(Sem)],
        Confidence = Sure,
    };

    private static LayoutNode Layout(int lay, int container, LayoutKind kind, params (int Id, Box Box)[] children) => new()
    {
        Id = Lay(lay),
        ContainerId = Sem(container),
        Kind = kind,
        OrderedChildren = [.. children.Select(c => Sem(c.Id))],
        SourceGeometry = [.. children.Select(c => new ChildGeometry(Sem(c.Id), c.Box))],
        Confidence = Sure,
    };

    private static SemanticUiModel Model(IReadOnlyList<SemanticControl> controls, IReadOnlyList<SemanticContainer> containers, IReadOnlyList<LayoutNode>? layout = null) => new()
    {
        Id = "model",
        MockupId = "sha256:" + new string('0', 64),
        Page = containers[0],
        Controls = controls,
        Containers = containers,
        Layout = layout ?? [],
    };

    private static string Html(MappedPage page) => string.Concat(page.Body.Select(HtmlEmitter.Fragment));

    // The login card: a heading, two labelled inputs (one masked), a button, and a decorative region.
    private static SemanticUiModel Login() => Model(
        [
            Control(3, ControlType.Heading, "Sign in"),
            Control(5, ControlType.Label, "Email", labelFor: Sem(9)),
            Control(9, ControlType.TextInput, "name@example.com"),
            Control(14, ControlType.Label, "Password", labelFor: Sem(15)),
            Control(15, ControlType.PasswordInput),
            Control(20, ControlType.Button, "Sign in"),
            Control(2, ControlType.Unknown),
        ],
        [Container(0, ContainerType.Page, 1), Container(1, ContainerType.Unknown, 2, 3, 5, 9, 14, 15, 20)]);

    [Fact]
    public void The_login_card_maps_to_bootstrap_form_markup()
    {
        string html = Html(new BootstrapMapper().Map(Login()));

        Assert.Equal(
            "<main class=\"uxc-page-0\">\n" +
            "  <div class=\"pxr-visual-region uxc-region-1\">\n" +
            "    <div class=\"pxr-visual-region uxc-unknown-2\"></div>\n" +
            "    <h1 class=\"uxc-heading-3\">Sign in</h1>\n" +
            "    <label for=\"sem-00009\" class=\"form-label uxc-label-5\">Email</label>\n" +
            "    <input type=\"text\" class=\"form-control uxc-textinput-9\" id=\"sem-00009\" value=\"name@example.com\">\n" +
            "    <label for=\"sem-00015\" class=\"form-label uxc-label-14\">Password</label>\n" +
            "    <input type=\"password\" class=\"form-control uxc-passwordinput-15\" id=\"sem-00015\">\n" +
            "    <button type=\"button\" class=\"btn uxc-button-20\">Sign in</button>\n" +
            "  </div>\n" +
            "</main>\n",
            html);
    }

    [Fact]
    public void A_select_is_a_labelled_form_select_with_its_value_as_the_selected_option()
    {
        // contracts/generated-output.md §2 (T089, ahead of T096): Bootstrap's form-select draws the chevron.
        SemanticUiModel model = Model(
            [Control(1, ControlType.Label, "Country", labelFor: Sem(2)), Control(2, ControlType.Select, "Germany"), Control(3, ControlType.Select, "Unread", recognized: false)],
            [Container(0, ContainerType.Page, 1, 2, 3)]);

        string html = Html(new BootstrapMapper().Map(model));

        Assert.Contains("<label for=\"sem-00002\" class=\"form-label uxc-label-1\">Country</label>", html, StringComparison.Ordinal);
        Assert.Contains("<select class=\"form-select uxc-select-2\" id=\"sem-00002\">", html, StringComparison.Ordinal);
        Assert.Contains("<option selected>Germany</option>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Unread", html, StringComparison.Ordinal);   // text not recognised: no option is invented
    }

    [Fact]
    public void A_list_box_has_an_option_per_row_selected_where_highlighted_and_multiple_when_several_are()
    {
        // contracts/generated-output.md §2 (T092, ahead of T096).
        SemanticControl Listed(int n, string rows, params string[] selected) => Control(n, ControlType.ListBox, rows) with
        {
            State = new ControlState { SelectedOptions = selected },
        };

        SemanticUiModel model = Model(
            [Control(1, ControlType.Label, "Environments", labelFor: Sem(2)), Listed(2, "Development\nTest\nStaging", "Development", "Test"), Listed(3, "Small\nMedium", "Medium")],
            [Container(0, ContainerType.Page, 1, 2, 3)]);

        string html = Html(new BootstrapMapper().Map(model));

        Assert.Contains("<label for=\"sem-00002\" class=\"form-label uxc-label-1\">Environments</label>", html, StringComparison.Ordinal);
        Assert.Contains("<select class=\"form-select uxc-listbox-2\" id=\"sem-00002\" multiple size=\"3\">", html, StringComparison.Ordinal);
        Assert.Contains("<option selected>Development</option>", html, StringComparison.Ordinal);
        Assert.Contains("<option selected>Test</option>", html, StringComparison.Ordinal);
        Assert.Contains("<option>Staging</option>", html, StringComparison.Ordinal);
        Assert.Contains("<select class=\"form-select uxc-listbox-3\" id=\"sem-00003\" size=\"2\">", html, StringComparison.Ordinal);   // one selection: single-select
    }

    private static SemanticControl With(SemanticControl c, ControlStateFlags flags = ControlStateFlags.None, double? value = null, ControlVariant? variant = null) =>
        c with { State = new ControlState { Flags = flags, Value = value }, Variant = variant };

    private static string Mapped(params SemanticControl[] controls) =>
        Html(new BootstrapMapper().Map(Model(controls, [Container(0, ContainerType.Page, [.. controls.Select(c => c.Id.Ordinal)])])));

    [Fact]
    public void Choice_controls_are_form_checks_with_their_observed_state()
    {
        // contracts/generated-output.md §2 (T096): form-check (form-switch for a toggle) around the input; checked when the
        // image shows it checked, selected or on; the indeterminate bar is drawn by uxc.css, so it adds no attribute.
        string html = Mapped(
            With(Control(1, ControlType.Checkbox), ControlStateFlags.Checked),
            With(Control(2, ControlType.Checkbox), ControlStateFlags.Indeterminate),
            With(Control(3, ControlType.RadioButton), ControlStateFlags.Selected),
            With(Control(4, ControlType.Toggle), ControlStateFlags.On),
            With(Control(5, ControlType.Toggle), ControlStateFlags.Off));

        Assert.Contains("<div class=\"form-check uxc-checkbox-1\">\n    <input class=\"form-check-input\" type=\"checkbox\" id=\"sem-00001\" checked>", html, StringComparison.Ordinal);
        Assert.Contains("<input class=\"form-check-input\" type=\"checkbox\" id=\"sem-00002\">", html, StringComparison.Ordinal);
        Assert.Contains("<input class=\"form-check-input\" type=\"radio\" id=\"sem-00003\" checked>", html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"form-check form-switch uxc-toggle-4\">", html, StringComparison.Ordinal);
        Assert.Contains("<input class=\"form-check-input\" type=\"checkbox\" id=\"sem-00004\" role=\"switch\" checked>", html, StringComparison.Ordinal);
        Assert.Contains("<input class=\"form-check-input\" type=\"checkbox\" id=\"sem-00005\" role=\"switch\">", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Ranges_carry_their_value_and_badges_and_links_their_text()
    {
        string html = Mapped(
            With(Control(1, ControlType.Slider), value: 60),
            With(Control(2, ControlType.ProgressBar), value: 40),
            Control(3, ControlType.ProgressBar),
            Control(4, ControlType.Badge, "New"),
            Control(5, ControlType.Link, "View documentation"));

        Assert.Contains("<input type=\"range\" class=\"form-range uxc-slider-1\" id=\"sem-00001\" value=\"60\">", html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"progress uxc-progressbar-2\" role=\"progressbar\" aria-valuemin=\"0\" aria-valuemax=\"100\" aria-valuenow=\"40\">", html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"progress-bar\"></div>", html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"progress uxc-progressbar-3\" role=\"progressbar\" aria-valuemin=\"0\" aria-valuemax=\"100\">", html, StringComparison.Ordinal);   // no value seen: none claimed
        Assert.Contains("<span class=\"badge uxc-badge-4\">New</span>", html, StringComparison.Ordinal);
        Assert.Contains("<a href=\"#\" class=\"uxc-link-5\">View documentation</a>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Disabled_buttons_variants_and_fields_in_error_are_marked()
    {
        string html = Mapped(
            With(Control(1, ControlType.Button, "Save"), ControlStateFlags.Disabled, variant: ControlVariant.Primary),
            With(Control(2, ControlType.Button, "Learn more"), variant: ControlVariant.LinkStyle),
            With(Control(3, ControlType.TextInput, "x"), ControlStateFlags.Error));

        Assert.Contains("<button type=\"button\" class=\"btn uxc-button-1 uxc-btn-primary\" disabled>Save</button>", html, StringComparison.Ordinal);
        Assert.Contains("<button type=\"button\" class=\"btn uxc-button-2 uxc-btn-link-style\">Learn more</button>", html, StringComparison.Ordinal);
        Assert.Contains("id=\"sem-00003\" value=\"x\" aria-invalid=\"true\">", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_field_showing_a_hint_has_it_as_its_placeholder_not_its_value()
    {
        // contracts/generated-output.md §2: the Placeholder state (muted text the user types over) maps to placeholder="…".
        string html = Mapped(
            With(Control(1, ControlType.TextInput, "name@example.com"), ControlStateFlags.Placeholder),
            Control(2, ControlType.TextInput, "Ada Lovelace"),
            With(Control(3, ControlType.PasswordInput, "Enter your password"), ControlStateFlags.Placeholder),
            With(Control(4, ControlType.SearchInput, "Search orders"), ControlStateFlags.Placeholder),
            With(Control(5, ControlType.TextArea, "Tell us more"), ControlStateFlags.Placeholder));

        Assert.Contains("<input type=\"text\" class=\"form-control uxc-textinput-1\" id=\"sem-00001\" placeholder=\"name@example.com\">", html, StringComparison.Ordinal);
        Assert.Contains("<input type=\"text\" class=\"form-control uxc-textinput-2\" id=\"sem-00002\" value=\"Ada Lovelace\">", html, StringComparison.Ordinal);
        Assert.Contains("<input type=\"password\" class=\"form-control uxc-passwordinput-3\" id=\"sem-00003\" placeholder=\"Enter your password\">", html, StringComparison.Ordinal);
        Assert.Contains("<input type=\"search\" class=\"form-control uxc-searchinput-4\" id=\"sem-00004\" placeholder=\"Search orders\">", html, StringComparison.Ordinal);
        Assert.Contains("<textarea class=\"form-control uxc-textarea-5\" id=\"sem-00005\" placeholder=\"Tell us more\"></textarea>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("value=\"name@example.com\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_masked_value_is_one_placeholder_bullet_per_mask_character_never_a_value()
    {
        // contracts/generated-output.md §2: the browser draws the mask; nothing is pre-filled or submitted.
        SemanticControl password = Control(1, ControlType.PasswordInput) with { Mask = new MaskedValue(12, new Box(10, 10, 80, 6), new Uxc.Core.Colors.Color(0, 0, 0), 7) };

        string html = Mapped(password);

        Assert.Contains("<input type=\"password\" class=\"form-control uxc-passwordinput-1\" id=\"sem-00001\" placeholder=\"" + string.Concat(Enumerable.Repeat("&#x2022;", 12)) + "\">", html, StringComparison.Ordinal);
        Assert.DoesNotContain("value=", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_label_without_a_resolved_form_control_is_plain_text()
    {
        // FR-215: no labelFor, or one that names something that is not a generated form control.
        SemanticUiModel model = Model(
            [Control(1, ControlType.Label, "Orphan"), Control(2, ControlType.Label, "On a button", labelFor: Sem(3)), Control(3, ControlType.Button, "Go")],
            [Container(0, ContainerType.Page, 1, 2, 3)]);

        string html = Html(new BootstrapMapper().Map(model));

        Assert.DoesNotContain("<label", html, StringComparison.Ordinal);
        Assert.Contains("<p class=\"uxc-label-1\">Orphan</p>", html, StringComparison.Ordinal);
        Assert.Contains("<p class=\"uxc-label-2\">On a button</p>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void The_largest_heading_is_h1_and_titles_the_page()
    {
        SemanticUiModel model = Model(
            [Control(1, ControlType.Heading, "Section"), Control(2, ControlType.Heading, "Main title"), Control(3, ControlType.Paragraph, "Body")],
            [Container(0, ContainerType.Page, 1, 2, 3)],
            [Layout(0, 0, LayoutKind.Vertical, (1, new Box(0, 0, 100, 20)), (2, new Box(0, 40, 200, 34)), (3, new Box(0, 90, 300, 14)))]);

        MappedPage page = new BootstrapMapper().Map(model);
        string html = Html(page);

        Assert.Contains("<h2 class=\"uxc-heading-1\">Section</h2>", html, StringComparison.Ordinal);
        Assert.Contains("<h1 class=\"uxc-heading-2\">Main title</h1>", html, StringComparison.Ordinal);
        Assert.Contains("<p class=\"uxc-paragraph-3\">Body</p>", html, StringComparison.Ordinal);
        Assert.Equal("Main title", page.Title);
    }

    [Fact]
    public void Ranked_heading_levels_and_the_model_title_are_used()
    {
        // T136: HeadingRanker's levels and PageTitleSelector's title take precedence over the baseline h1/h2 choice.
        SemanticUiModel model = Model(
            [Control(1, ControlType.Heading, "Top") with { HeadingLevel = 1 }, Control(2, ControlType.Heading, "Sub") with { HeadingLevel = 3 }],
            [Container(0, ContainerType.Page, 1, 2)]) with { Title = "Chosen" };

        MappedPage page = new BootstrapMapper().Map(model);
        string html = Html(page);

        Assert.Contains("<h1 class=\"uxc-heading-1\">Top</h1>", html, StringComparison.Ordinal);
        Assert.Contains("<h3 class=\"uxc-heading-2\">Sub</h3>", html, StringComparison.Ordinal);
        Assert.Equal("Chosen", page.Title);
    }

    [Fact]
    public void Without_a_heading_there_is_no_title()
    {
        Assert.Null(new BootstrapMapper().Map(Model([Control(1, ControlType.Paragraph, "x")], [Container(0, ContainerType.Page, 1)])).Title);
    }

    [Theory]
    [InlineData(new[] { 300, 300 }, new[] { "6", "6" })]
    [InlineData(new[] { 200, 200, 200 }, new[] { "4", "4", "4" })]
    [InlineData(new[] { 300, 600 }, new[] { "4", "8" })]
    [InlineData(new[] { 100, 100, 100, 100, 100 }, new[] { "2", "2", "2", "2", "2" })]
    [InlineData(new[] { 10, 10, 1000 }, new[] { "1", "1", "10" })]
    public void A_horizontal_layout_is_a_row_of_columns_that_stack_below_md(int[] widths, string[] spans)
    {
        int[] ids = [.. Enumerable.Range(1, widths.Length)];
        int x = 0;
        (int, Box)[] geometry = [.. ids.Select(i => { Box b = new(x, 0, widths[i - 1], 30); x += widths[i - 1] + 10; return (i, b); })];
        SemanticUiModel model = Model(
            [.. ids.Select(i => Control(i, ControlType.Button, $"B{i}"))],
            [Container(0, ContainerType.Page, 100), Container(100, ContainerType.Unknown, ids)],
            [Layout(0, 100, LayoutKind.Horizontal, geometry)]);

        string html = Html(new BootstrapMapper().Map(model));

        Assert.Contains("<div class=\"row pxr-visual-region uxc-region-100\">", html, StringComparison.Ordinal);
        for (int i = 0; i < ids.Length; i++)
        {
            Assert.Contains($"<div class=\"col-12 col-md-{spans[i]}\">\n      <button type=\"button\" class=\"btn uxc-button-{ids[i]}\">B{ids[i]}</button>", html, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_row_derived_from_layout_is_a_bootstrap_row_without_the_generic_class()
    {
        SemanticUiModel model = Model(
            [Control(1, ControlType.Label, "First"), Control(2, ControlType.Label, "Last")],
            [Container(0, ContainerType.Page, 9), new SemanticContainer { Id = Sem(9), LayoutNodeId = Lay(1), Type = ContainerType.Row, ChildIds = [Sem(1), Sem(2)], SourceGeometry = new Box(0, 0, 500, 20), Confidence = Sure }],
            [Layout(1, 9, LayoutKind.Horizontal, (1, new Box(0, 0, 200, 20)), (2, new Box(300, 0, 200, 20)))]);

        string html = Html(new BootstrapMapper().Map(model));

        Assert.Contains("<div class=\"row uxc-row-9\">", html, StringComparison.Ordinal);
        Assert.DoesNotContain("pxr-visual-region", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_kept_as_a_raster_has_no_text_node_and_multi_line_text_breaks_lines()
    {
        SemanticUiModel model = Model(
            [Control(1, ControlType.Paragraph, "Unclear", recognized: false), Control(2, ControlType.Paragraph, "One\nTwo")],
            [Container(0, ContainerType.Page, 1, 2)]);

        string html = Html(new BootstrapMapper().Map(model));

        Assert.Contains("<p class=\"uxc-paragraph-1\"></p>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Unclear", html, StringComparison.Ordinal);
        Assert.Contains("  <p class=\"uxc-paragraph-2\">\n    One\n    <br>\n    Two\n  </p>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Generic_regions_keep_their_text_and_get_no_role_or_tab_stop()
    {
        SemanticUiModel model = Model([Control(1, ControlType.Unknown, "Create Project")], [Container(0, ContainerType.Page, 1)]);

        string html = Html(new BootstrapMapper().Map(model));

        Assert.Contains("<div class=\"pxr-visual-region uxc-unknown-1\">Create Project</div>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("role=", html, StringComparison.Ordinal);
        Assert.DoesNotContain("tabindex", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_semantic_element_is_generated_once_with_a_unique_class_in_document_order()
    {
        SemanticUiModel model = Login();

        MappedPage page = new BootstrapMapper().Map(model);

        Assert.Equal(model.Controls.Count + model.Containers.Count, page.Elements.Count);
        Assert.Equal(page.Elements.Count, page.Elements.Select(e => e.ClassName).Distinct().Count());
        Assert.Equal([Sem(0), Sem(1), Sem(2), Sem(3), Sem(5), Sem(9), Sem(14), Sem(15), Sem(20)], page.Elements.Select(e => e.SemanticId));
        Assert.All(page.Elements, e => Assert.Equal(StyleNames.ClassOf(e.ClassName.Split('-')[1], e.SemanticId), e.ClassName));
    }

    [Fact]
    public void The_mapper_reads_only_the_semantic_model()
    {
        // FR-122: the mapper's only input is the Semantic UI Model (with its layout nodes).
        Assert.Equal([typeof(SemanticUiModel)], typeof(BootstrapMapper).GetMethod(nameof(BootstrapMapper.Map))!.GetParameters().Select(p => p.ParameterType));
    }

    [Fact]
    public void The_mapped_body_fits_the_document_skeleton()
    {
        MappedPage page = new BootstrapMapper().Map(Login());
        HtmlElement document = HtmlDocumentBuilder.Build(new HtmlDocumentOptions
        {
            UxcVersion = "0.1.0",
            BootstrapVersion = "5.3.8",
            BootstrapCss = new VendoredAsset("vendor/bootstrap/bootstrap.min.css", "sha384-abc"),
            Title = page.Title,
        }, page.Body);

        string html = HtmlEmitter.Document(document);

        Assert.Contains("<title>Sign in</title>", html, StringComparison.Ordinal);
        Assert.Contains("  <body class=\"uxc-page\">\n    <main class=\"uxc-page-0\">", html, StringComparison.Ordinal);
    }
}
