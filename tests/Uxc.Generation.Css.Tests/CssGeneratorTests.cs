using System.Text.RegularExpressions;
using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Grammar.Features;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Ingestion;
using Uxc.Layout;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Semantic;
using Uxc.Semantic.Model;
using Uxc.Spatial;
using Uxc.Testing;
using Uxc.Text.Lines;
using Uxc.Text.Ocr;
using Uxc.Vom;

namespace Uxc.Generation.Css.Tests;

/// <summary>
/// <see cref="CssGenerator"/> and the CSS rule model (tasks.md T072; contracts/generated-output.md §4), on the login
/// golden through the real pipeline (rules, text lines, layout; no OCR, which typography does not need).
/// </summary>
public sealed partial class CssGeneratorTests
{
    internal sealed record Run(Uxc.Vom.Vom Vom, SemanticUiModel Model, CssStylesheet Css, string Text, TextLayout Lines, PixelMatrix Matrix);

    internal static readonly Lazy<Run> Login = new(() => Build(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic", "mockup.png")));

    // The modal over the dimmed inbox (T116): elements that overlap others.
    internal static readonly Lazy<Run> Modal = new(() => Build(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "modal-dialog", "mockup.png")));

    // The curated real form (T092): its multi-select list box.
    internal static readonly Lazy<Run> Projectmock = new(() => Build(Path.Combine(TestPaths.Curated("projectmock"), "mockup.png")));

    private static Run Build(string mockup) => Build(new ImageIngestor().Ingest(mockup).Matrix);

    // The pipeline over a matrix (T123: synthetic layout scenes).
    internal static Run Build(PixelMatrix matrix)
    {
        RegionLedger ledger = new();
        PrimitiveDetection detection = new PrimitiveDetector(new SegmentationConfig()).Detect(matrix, ledger);
        Uxc.Vom.Vom vom = new VomBuilder().Build(detection, 1);
        SpatialGraph graph = new SpatialGraphBuilder().Build(vom);
        InferenceContext context = new(vom, graph, new RelationalGeometryBuilder().Build(vom, graph), pixels: matrix);
        FeatureRegistry registry = new();
        foreach (Type t in typeof(IFeatureExtractor).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false, IsPublic: true } && typeof(IFeatureExtractor).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            registry.Register((IFeatureExtractor)Activator.CreateInstance(t)!);
        }

        CandidateScoring scoring = new CandidateScorer(registry).Score(new RuleLoader().Load([Path.Combine(TestPaths.RepositoryRoot, "rules")]), context);
        TextLayout text = new TextLineDetector().Detect(vom, detection, matrix);
        using NoOcrRecognizer none = new();
        SemanticInputs inputs = new(matrix.SourceDigest, context, scoring, TextRecognition.Recognize(none, text, 0.8), text, new LayoutInferrer().Infer(vom, graph));
        SemanticUiModel model = new SemanticModelBuilder().Build(inputs, ledger);
        CssStylesheet css = new CssGenerator().Generate(new CssInputs(model, vom, Targets(model), text));
        return new Run(vom, model, css, css.Emit(), text, matrix);
    }

    // The mapper's naming (BootstrapMapper): page, row or region for containers; the type for the mapped controls.
    internal static List<StyleTarget> Targets(SemanticUiModel model)
    {
        HashSet<ControlType> mapped = [ControlType.TextInput, ControlType.PasswordInput, ControlType.NumericInput, ControlType.SearchInput,
            ControlType.TextArea, ControlType.Button, ControlType.Label, ControlType.Heading, ControlType.Paragraph, ControlType.Select, ControlType.ListBox,
            ControlType.Checkbox, ControlType.RadioButton, ControlType.Toggle, ControlType.Slider, ControlType.ProgressBar, ControlType.Badge, ControlType.Link];
        List<StyleTarget> targets = [];
        void Visit(ElementId id)
        {
            if (model.Controls.FirstOrDefault(c => c.Id == id) is SemanticControl c)
            {
                string type = mapped.Contains(c.Type) ? c.Type.ToString() : "Unknown";
                targets.Add(new StyleTarget(id, StyleNames.ClassOf(type, id), "div"));
                return;
            }

            SemanticContainer k = model.Containers.Single(x => x.Id == id);
            string kind = k.Type switch { ContainerType.Page => "page", ContainerType.Row => "row", _ => "region" };
            targets.Add(new StyleTarget(id, StyleNames.ClassOf(kind, id), "div"));
            foreach (ElementId child in k.ChildIds)
            {
                Visit(child);
            }
        }

        Visit(model.Page.Id);
        return targets;
    }

    private static Dictionary<string, string> Rule(string className)
    {
        CssRule rule = Login.Value.Css.Rules.Single(r => r.Selector == "." + className);
        return rule.Declarations.ToDictionary(d => d.Property, d => d.Value);
    }

    // The stylesheet of a model changed from the fixture's (what a fuller pipeline would have inferred).
    private static CssStylesheet Regenerate(Run run, SemanticUiModel model) =>
        new CssGenerator().Generate(new CssInputs(model, run.Vom, Targets(model), run.Lines));

    private static string ClassAt(string type, Box box)
    {
        Run run = Login.Value;
        SemanticControl c = run.Model.Controls.Where(c => run.Vom[c.VomId].Bounds.IoU(box) >= 0.8).OrderBy(c => c.Id).First();
        return StyleNames.ClassOf(type, c.Id);
    }

    // ---- The rule model ---------------------------------------------------------------------------------------------

    [Fact]
    public void Rules_are_written_with_their_source_map_comment_and_minified_without_it()
    {
        CssStylesheet sheet = new([
            new CssRule(".uxc-label-5", [new("width", "37px"), new("color", "#212529")], "sem:00005 vom:00005"),
            new CssRule(".uxc-row-9 > *", [new("flex", "0 0 auto")], "sem:00009"),
        ]);

        Assert.Equal(
            ".uxc-label-5 {\n  width: 37px;\n  color: #212529;\n} /* sem:00005 vom:00005 */\n\n.uxc-row-9 > * {\n  flex: 0 0 auto;\n} /* sem:00009 */\n",
            sheet.Emit());
        Assert.Equal(".uxc-label-5{width:37px;color:#212529}\n.uxc-row-9 > *{flex:0 0 auto}\n", sheet.Emit(minify: true));
    }

    [Theory]
    [InlineData("color", "red; background: url(x)")]
    [InlineData("color", "red } body { color: blue")]
    [InlineData("background-image", "url(javascript:x)")]
    [InlineData("color", "/* x */ red")]
    [InlineData("color", "")]
    [InlineData("Color", "red")]
    [InlineData("color:", "red")]
    public void Declarations_that_could_break_out_of_their_rule_are_refused(string property, string value)
    {
        Assert.Throws<ArgumentException>(() => new CssDeclaration(property, value));
    }

    [Fact]
    public void A_fields_hint_is_coloured_as_its_placeholder_in_the_source_ink()
    {
        // login-basic's email shows the muted hint "name@example.com" (the Placeholder state): the mapper emits it as
        // placeholder="…", which the browser paints in ::placeholder's colour, so that colour is the field's measured ink.
        // (This fixture runs no state inference: the email is given the Placeholder state the compile pipeline reports.)
        Run run = Login.Value;
        SemanticControl email = run.Model.Controls.Single(c => c.Type == ControlType.TextInput && run.Vom[c.VomId].Bounds.IoU(new Box(471, 347, 340, 38)) >= 0.9);
        email = email with { Text = "name@example.com", TextRecognized = true, State = email.State with { Flags = email.State.Flags | ControlStateFlags.Placeholder } };
        CssStylesheet css = Regenerate(run, run.Model with { Controls = [.. run.Model.Controls.Select(c => c.Id == email.Id ? email : c)] });
        string cls = StyleNames.ClassOf("TextInput", email.Id);

        Dictionary<string, string> hint = css.Rules.Single(r => r.Selector == "." + cls + "::placeholder").Declarations.ToDictionary(d => d.Property, d => d.Value);

        Assert.Equal(css.Rules.Single(r => r.Selector == "." + cls).Declarations.Single(d => d.Property == "color").Value, hint["color"]);
        Assert.Equal("1", hint["opacity"]);
        Assert.DoesNotContain(css.Rules, r => r.Selector.EndsWith("::placeholder", StringComparison.Ordinal) && !r.Selector.StartsWith("." + cls, StringComparison.Ordinal)
            && !r.Selector.Contains("passwordinput", StringComparison.Ordinal));
    }

    [Fact]
    public void A_passwords_mask_is_its_own_placeholder_at_the_sources_place_size_and_pitch()
    {
        // login-basic's eight dots belong to the password field (no unknown region of their own); its stylesheet draws them
        // as bullets of the email's family, as tall as the source's dots, at their pitch, from where the first one starts.
        Run run = Login.Value;
        Box field = new(471, 429, 340, 38);
        SemanticControl password = run.Model.Controls.Single(c => c.Type == ControlType.PasswordInput);
        MaskedValue mask = Assert.IsType<MaskedValue>(password.Mask);
        string cls = StyleNames.ClassOf("PasswordInput", password.Id);

        Assert.Equal(8, mask.Count);
        Assert.Null(password.Text);
        Assert.DoesNotContain(run.Model.UnknownRegions, u => field.Contains(u.Bounds));
        Assert.DoesNotContain(run.Model.Controls, c => c.Id != password.Id && run.Vom[c.VomId].Bounds.Intersect(mask.Extent) is not null);

        // (This fixture runs no font inference: the email's lines are given the face the compile pipeline matches, Inter 400.)
        SemanticControl email = run.Model.Controls.Single(c => c.Type == ControlType.TextInput);
        CssStylesheet css = Regenerate(run, run.Model with
        {
            TextContent = [.. run.Model.TextContent.Select(t => t.SemanticId == email.Id ? t with { Style = (t.Style ?? new TextStyle()) with { FontFamily = "Inter", FontSize = 15.40625, FontWeight = 400 } } : t)],
        });
        Dictionary<string, string> rule = css.Rules.Single(r => r.Selector == "." + cls).Declarations.ToDictionary(d => d.Property, d => d.Value);
        Dictionary<string, string> hint = css.Rules.Single(r => r.Selector == "." + cls + "::placeholder").Declarations.ToDictionary(d => d.Property, d => d.Value);
        Assert.Equal(Css.Colour(mask.Ink), hint["color"]);
        Assert.Equal("12.5px", rule["font-size"]);         // 4 px dots ÷ Inter's bullet ink of 0.32 em
        Assert.StartsWith("-1.", rule["letter-spacing"], StringComparison.Ordinal);   // 0.5625 em advances closed to the 5.6 px pitch
        Assert.EndsWith(" 11.5px", rule["padding"], StringComparison.Ordinal);   // 13 px inside the border, less the bullet's 0.12 em bearing
    }

    [Theory]
    [InlineData("div{}")]
    [InlineData(".a, .b")]
    [InlineData(".a[href]")]
    [InlineData("#id")]
    [InlineData(".a::after")]
    [InlineData(".a:hover")]
    public void Selectors_outside_the_generated_forms_are_refused(string selector)
    {
        Assert.Throws<ArgumentException>(() => new CssStylesheet([new CssRule(selector, [new("color", "red")], "sem:00001")]).Emit());
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(-0.0, "0")]
    [InlineData(12, "12px")]
    [InlineData(-7, "-7px")]
    [InlineData(13.96648, "13.96875px")]
    [InlineData(0.0078125, "0")]
    [InlineData(27.9329, "27.9375px")]
    public void Lengths_are_exact_px_quantised_to_a_64th(double value, string css)
    {
        Assert.Equal(css, Css.Px(value));
    }

    // ---- The login golden -------------------------------------------------------------------------------------------

    [Fact]
    public void Every_generated_element_has_one_rule_ending_in_its_source_map()
    {
        Run run = Login.Value;
        List<StyleTarget> targets = Targets(run.Model);

        Assert.All(targets, t => Assert.Single(run.Css.Rules, r => r.Selector == "." + t.ClassName));
        Assert.All(run.Css.Rules, r => Assert.Matches(@"^sem:\d{5}( vom:\d{5})?$", r.SourceMap));
        Assert.Equal(run.Css.Rules.Count, SourceMapComment().Matches(run.Text).Count);
    }

    [Fact]
    public void The_page_body_has_no_margin_and_the_page_colour()
    {
        CssRule body = Login.Value.Css.Rules[0];

        Assert.Equal("body.uxc-page", body.Selector);
        Assert.Contains(body.Declarations, d => d.Property == "margin" && d.Value == "0");
        Assert.Contains(body.Declarations, d => d.Property == "background-color" && d.Value == Css.Colour(Login.Value.Vom.Root.Fill!.Value));
    }

    [Fact]
    public void The_card_has_its_exact_size_position_border_radius_and_fill()
    {
        Run run = Login.Value;
        VomElement card = run.Vom.Elements.Single(e => e.Bounds.IoU(new Box(430, 150, 420, 480)) >= 0.9);
        Dictionary<string, string> rule = Rule(StyleNames.ClassOf("region", card.Id.WithStage(IdStage.Sem)));

        Assert.Equal("flow-root", rule["display"]);
        Assert.Equal(Css.Px(card.Bounds.Width), rule["width"]);
        Assert.Equal(Css.Px(card.Bounds.Height), rule["height"]);
        Assert.Equal(Css.Box(card.Bounds.Y, 0, 0, card.Bounds.X), rule["margin"]);
        if (card.Border is null)
        {
            Assert.Equal("0", rule["border"]);
            Assert.Equal(card.Shadow.Count > 0, rule.ContainsKey("box-shadow"));
            return;
        }

        Assert.Equal("solid", rule["border-style"]);
        Assert.Equal(Css.Colour(card.Border!.Color), rule["border-color"]);
        Assert.Equal(Css.Colour(card.Fill!.Value), rule["background-color"]);
        Assert.True(rule.ContainsKey("border-radius"));
    }

    [Fact]
    public void Margins_reproduce_each_childs_source_position_in_the_flow()
    {
        // In the card's vertical flow each child's top margin is its gap from the previous child, and its left margin
        // its offset from the card's content edge (inside the 1 px border).
        Run run = Login.Value;
        SemanticContainer card = run.Model.Containers.Single(c => c.VomId is ElementId v && run.Vom[v].Bounds.IoU(new Box(430, 150, 420, 480)) >= 0.9);
        Box cardBox = run.Vom[card.VomId!.Value].Bounds;
        double border = run.Vom[card.VomId!.Value].Border?.Widths.Top ?? 0;
        double previousBottom = cardBox.Y + border;
        foreach (ElementId child in card.ChildIds)
        {
            // A control, or (T120) the derived row placing the right-aligned link, which has only its source geometry.
            Box b = run.Model.Controls.FirstOrDefault(x => x.Id == child) is SemanticControl c
                ? run.Vom[c.VomId].Bounds
                : run.Model.Containers.Single(x => x.Id == child).SourceGeometry!.Value;
            string margin = run.Css.Rules.First(r => r.SourceMap.StartsWith(child.ToString(), StringComparison.Ordinal)).Declarations.Single(d => d.Property == "margin").Value;   // its own rule first (a row's column rule follows)
            Assert.Equal(Css.Box(b.Y - previousBottom, 0, 0, b.X - (cardBox.X + border)), margin);
            previousBottom = b.Bottom;
        }
    }

    [Fact]
    public void Text_gets_its_size_weight_colour_and_line_box_from_the_measured_line()
    {
        // The login label: Arial 14px semi-bold #212529 (cap height 10 px); the heading: Arial 28px bold.
        Dictionary<string, string> label = Rule(ClassAt("Label", new Box(471, 327, 37, 10)));
        Dictionary<string, string> heading = Rule(ClassAt("Heading", new Box(471, 265, 92, 26)));

        Assert.Equal(Css.Px(10 / CssGenerator.CapHeightEm), label["font-size"]);
        Assert.Equal("#212529", label["color"]);
        Assert.Equal("10px", label["line-height"]);
        Assert.Equal("nowrap", label["white-space"]);
        Assert.Equal("none", label["background"]);
        Assert.Equal(Css.Px(20 / CssGenerator.CapHeightEm), heading["font-size"]);
        Assert.Equal("700", heading["font-weight"]);
    }

    [Fact]
    public void A_text_field_insets_its_value_and_has_its_exact_border()
    {
        Run run = Login.Value;
        VomElement field = run.Vom.Elements.Single(e => e.Bounds.IoU(new Box(471, 347, 340, 38)) >= 0.9 && e.PrimitiveType != PrimitiveType.TextRegion);
        Dictionary<string, string> rule = Rule(ClassAt("TextInput", new Box(471, 347, 340, 38)));

        Assert.Equal(Css.Box(0, 0, 0, 484 - 471 - field.Border!.Widths.Left), rule["padding"]);
        Assert.Equal(Css.Colour(field.Border.Color), rule["border-color"]);
        Assert.Equal("#6C757D", rule["color"]);
    }

    [Fact]
    public void A_list_box_has_its_row_pitch_and_paints_the_source_scrollbar_arrows_and_track()
    {
        // T092: projectmock's list box, 4 rows 33 px apart, with end arrows and no thumb; the pinned renderer hides native
        // scrollbars, so the arrows are painted where the source has them. Its selector matches Bootstrap's
        // .form-select[multiple] reset.
        Run run = Projectmock.Value;
        SemanticControl list = run.Model.Controls.Single(c => c.Type == ControlType.ListBox);
        string cls = StyleNames.ClassOf("ListBox", list.Id);
        CssRule rule = run.Css.Rules.Single(r => r.Selector == $".form-select.{cls}.{cls}");
        Dictionary<string, string> d = rule.Declarations.ToDictionary(x => x.Property, x => x.Value);

        Assert.InRange(double.Parse(d["line-height"].TrimEnd('p', 'x'), System.Globalization.CultureInfo.InvariantCulture), 30, 36);
        Assert.Equal("no-repeat", d["background-repeat"]);
        Assert.Equal("none", d["scrollbar-width"]);   // the source's scrollbar is painted: the browser's own would be a second

        // Five layers: each 15 × 12 arrow as two 8 px halves sharing its middle column, each half coloured to its diagonal from
        // the point (the middle of the top for the up arrow at the top, of the bottom for the down arrow), then the track.
        string[] layers = [.. Regex.Matches(d["background-image"], @"linear-gradient\([^()]*\)").Select(m => m.Value)];
        string[] sizes = d["background-size"].Split(", "), positions = d["background-position"].Split(", ");
        Assert.Equal(5, layers.Length);
        Assert.Equal((5, 5), (sizes.Length, positions.Length));
        Assert.StartsWith("linear-gradient(to top left, ", layers[0], StringComparison.Ordinal);
        Assert.StartsWith("linear-gradient(to top right, ", layers[1], StringComparison.Ordinal);
        Assert.StartsWith("linear-gradient(to bottom left, ", layers[2], StringComparison.Ordinal);
        Assert.StartsWith("linear-gradient(to bottom right, ", layers[3], StringComparison.Ordinal);
        Assert.All(layers.Take(4), l => Assert.EndsWith(" 50%, transparent 50%)", l, StringComparison.Ordinal));
        Assert.All(sizes.Take(4), size => Assert.Equal($"{Css.Px(8)} {Css.Px(12)}", size));
        // The arrows at (522, 521) and (522, 659) in the 3 px bordered list at (10, 512): 509 and 516 px in, 6 and 144 px down.
        Assert.Equal([$"{Css.Px(509)} {Css.Px(6)}", $"{Css.Px(516)} {Css.Px(6)}", $"{Css.Px(509)} {Css.Px(144)}", $"{Css.Px(516)} {Css.Px(144)}"], positions.Take(4));

        // The track, the last (bottom) layer: projectmock's #FCFCFC column, 23 px wide down the whole inner height.
        Assert.Equal(new ScrollTrack(new Box(518, 515, 23, 161), new Uxc.Core.Colors.Color(0xFC, 0xFC, 0xFC)), list.Track);
        Assert.Equal("linear-gradient(#FCFCFC, #FCFCFC)", layers[4]);
        Assert.Equal($"{Css.Px(23)} {Css.Px(161)}", sizes[4]);
        Assert.Equal($"{Css.Px(505)} {Css.Px(0)}", positions[4]);
    }

    [Fact]
    public void A_select_places_bootstraps_chevron_over_the_source_chevron()
    {
        // T096: projectmock's select has a 12×7 chevron near its right edge; Bootstrap's 16×16 chevron image is scaled
        // (16 × 12 / 12 = 16 px) and placed so its stroke (x 2–14, y 5–11 of the box) covers it.
        Run run = Projectmock.Value;
        SemanticControl select = run.Model.Controls.Single(c => c.Type == ControlType.Select);
        Dictionary<string, string> d = run.Css.Rules.Single(r => r.Selector == "." + StyleNames.ClassOf("Select", select.Id))
            .Declarations.ToDictionary(x => x.Property, x => x.Value);

        Assert.Equal("16px 16px", d["background-size"]);
        Assert.Matches(@"^\d+(\.\d+)?px \d+(\.\d+)?px$", d["background-position"]);
    }

    [Fact]
    public void A_button_centres_its_caption_and_has_no_framework_border()
    {
        Dictionary<string, string> rule = Rule(ClassAt("Button", new Box(471, 507, 340, 44)));

        Assert.Equal("center", rule["text-align"]);
        Assert.Equal("0", rule["border"]);
        Assert.Equal("#FFFFFF", rule["color"]);
        Assert.Equal("44px", rule["line-height"]);
    }

    [Fact]
    public void A_horizontal_row_has_zero_gutters_no_wrapping_and_neutral_column_wrappers()
    {
        // Desktop-like: a bordered panel with two boxes side by side.
        Uxc.Testing.Builders.MatrixStyle style = Uxc.Testing.Builders.MatrixStyle.Default;
        PixelMatrix matrix = Uxc.Testing.Builders.MatrixBuilder.For(style, 500, 200).Border(20, 20, 400, 120, style.BorderColor)
            .Box(style, 40, 40, 160, 40).Box(style, 240, 50, 120, 40).Build();
        Uxc.Vom.Vom vom = new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(matrix, new RegionLedger()), 1);
        VomElement panel = vom.Elements.Single(e => e.Bounds.IoU(new Box(20, 20, 400, 120)) >= 0.9);
        VomElement[] boxes = [.. panel.ChildIds.Select(id => vom[id]).OrderBy(e => e.Bounds.X)];
        ElementId Sem(VomElement e) => e.Id.WithStage(IdStage.Sem);
        Confidence sure = new(1, ConfidenceState.Confirmed);
        SemanticContainer page = new() { Id = Sem(vom.Root), VomId = vom.Root.Id, Type = ContainerType.Page, ChildIds = [Sem(panel)], Confidence = sure };
        SemanticContainer region = new() { Id = Sem(panel), VomId = panel.Id, Type = ContainerType.Unknown, ChildIds = [.. boxes.Select(Sem)], Confidence = sure };
        SemanticUiModel model = new()
        {
            Id = "m", MockupId = "x", Page = page, Containers = [page, region],
            Controls = [.. boxes.Select(b => new SemanticControl { Id = Sem(b), VomId = b.Id, Type = ControlType.Unknown, Confidence = sure })],
            Layout = [new LayoutNode { Id = new ElementId(IdStage.Lay, 0), ContainerId = Sem(panel), Kind = LayoutKind.Horizontal, OrderedChildren = [.. boxes.Select(Sem)], Confidence = sure }],
        };
        StyleTarget[] targets = [new(Sem(vom.Root), StyleNames.ClassOf("page", Sem(vom.Root)), "main"), new(Sem(panel), StyleNames.ClassOf("region", Sem(panel)), "div"),
            .. boxes.Select(b => new StyleTarget(Sem(b), StyleNames.ClassOf("Unknown", Sem(b)), "div"))];

        CssStylesheet css = new CssGenerator().Generate(new CssInputs(model, vom, targets));

        Dictionary<string, string> row = css.Rules.Single(r => r.Selector == "." + targets[1].ClassName).Declarations.ToDictionary(d => d.Property, d => d.Value);
        Assert.Equal(("flex", "0", "0", "nowrap"), (row["display"], row["--bs-gutter-x"], row["--bs-gutter-y"], row["flex-wrap"]));
        Assert.Single(css.Rules, r => r.Selector == "." + targets[1].ClassName + " > *");
        double inner = panel.Bounds.X + panel.Border!.Widths.Left, top = panel.Bounds.Y + panel.Border.Widths.Top;
        string Margin(StyleTarget t) => css.Rules.Single(r => r.Selector == "." + t.ClassName).Declarations.Single(d => d.Property == "margin").Value;
        Assert.Equal(Css.Box(boxes[0].Bounds.Y - top, 0, 0, boxes[0].Bounds.X - inner), Margin(targets[2]));
        Assert.Equal(Css.Box(boxes[1].Bounds.Y - top, 0, 0, boxes[1].Bounds.X - boxes[0].Bounds.Right), Margin(targets[3]));
    }

    [Fact]
    public void Correction_adjustments_are_added_to_the_measured_geometry()
    {
        PixelMatrix matrix = Uxc.Testing.Builders.MatrixBuilder.For(Uxc.Testing.Builders.MatrixStyle.Default, 300, 200)
            .Box(Uxc.Testing.Builders.MatrixStyle.Default, 40, 30, 120, 40).Build();
        Uxc.Vom.Vom vom = new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(matrix, new RegionLedger()), 1);
        VomElement box = vom.Elements.Single(e => e.Bounds.IoU(new Box(40, 30, 120, 40)) >= 0.9);
        ElementId page = vom.Root.Id.WithStage(IdStage.Sem), sem = box.Id.WithStage(IdStage.Sem);
        Confidence sure = new(1, ConfidenceState.Confirmed);
        SemanticContainer root = new() { Id = page, VomId = vom.Root.Id, Type = ContainerType.Page, ChildIds = [sem], Confidence = sure };
        SemanticUiModel model = new()
        {
            Id = "m", MockupId = "x", Page = root, Containers = [root],
            Controls = [new SemanticControl { Id = sem, VomId = box.Id, Type = ControlType.Unknown, Confidence = sure }],
        };
        StyleTarget[] targets = [new(sem, StyleNames.ClassOf("Unknown", sem), "div")];
        Dictionary<string, string> Rule(IReadOnlyDictionary<ElementId, StyleAdjustment>? adjust) =>
            new CssGenerator().Generate(new CssInputs(model, vom, targets, Adjustments: adjust)).Rules
                .Single(r => r.Selector == "." + targets[0].ClassName).Declarations.ToDictionary(d => d.Property, d => d.Value);

        Dictionary<string, string> plain = Rule(null), adjusted = Rule(new Dictionary<ElementId, StyleAdjustment> { [sem] = new(Top: -3, Left: 2, Width: 4, Height: -1) });

        Assert.Equal(Css.Box(box.Bounds.Y, 0, 0, box.Bounds.X), plain["margin"]);
        Assert.Equal(Css.Box(box.Bounds.Y - 3, 0, 0, box.Bounds.X + 2), adjusted["margin"]);
        Assert.Equal((Css.Px(box.Bounds.Width + 4), Css.Px(box.Bounds.Height - 1)), (adjusted["width"], adjusted["height"]));
    }

    [Fact]
    public void Overlapping_elements_stack_by_their_paint_order_and_others_get_no_z_index()
    {
        // FR-023 (T116): an element that overlaps another is positioned and gets its VOM z-order as its z-index, so the modal
        // paints above the rows it covers; the rest stay in plain flow.
        Run run = Modal.Value;
        Dictionary<ElementId, Dictionary<string, string>> rules = run.Css.Rules.Where(r => r.Selector != "body.uxc-page")
            .GroupBy(r => ElementId.Parse(r.SourceMap.Split(' ')[0]))
            .ToDictionary(g => g.Key, g => g.First().Declarations.ToDictionary(d => d.Property, d => d.Value));   // the element's own rule comes first
        VomElement modal = run.Vom.Elements.Where(e => e.Bounds.IoU(new Box(440, 240, 400, 232)) >= 0.8).OrderByDescending(e => e.Bounds.IoU(new Box(440, 240, 400, 232))).First();
        Dictionary<string, string> modalRule = rules[modal.Id.WithStage(IdStage.Sem)];

        Assert.NotEmpty(modal.Overlaps);
        Assert.Equal("relative", modalRule["position"]);
        Assert.Equal(modal.ZOrder.ToString(System.Globalization.CultureInfo.InvariantCulture), modalRule["z-index"]);
        foreach ((ElementId id, Dictionary<string, string> rule) in rules)
        {
            if ((run.Model.Controls.FirstOrDefault(c => c.Id == id)?.VomId ?? run.Model.Containers.Single(c => c.Id == id).VomId) is not ElementId v)
            {
                Assert.False(rule.ContainsKey("z-index"));   // a row derived from layout has no paint order of its own
                continue;
            }

            VomElement vom = run.Vom[v];
            Assert.Equal(vom.Overlaps.Count > 0, rule.ContainsKey("z-index"));
            if (modal.Overlaps.Contains(vom.Id) && rule.TryGetValue("z-index", out string? z))
            {
                Assert.True(int.Parse(z, System.Globalization.CultureInfo.InvariantCulture) < modal.ZOrder, $"{vom.Id} z {z} is not below the modal");
            }
        }

        Assert.DoesNotContain(Login.Value.Css.Rules, r => r.Declarations.Any(d => d.Property == "z-index") != Login.Value.Vom.Elements.Any(e => e.Overlaps.Count > 0 && r.SourceMap.EndsWith(e.Id.ToString(), StringComparison.Ordinal)));
    }

    [Fact]
    public void Generation_is_deterministic()
    {
        Run run = Login.Value;

        string again = new CssGenerator().Generate(new CssInputs(run.Model, run.Vom, Targets(run.Model), run.Lines)).Emit();

        Assert.Equal(run.Text, again);
        Assert.DoesNotContain(((char)13).ToString(), run.Text, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\} /\* sem:\d{5}( vom:\d{5})? \*/\n")]
    private static partial Regex SourceMapComment();
}
