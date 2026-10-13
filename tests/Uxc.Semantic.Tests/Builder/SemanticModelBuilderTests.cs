using System.Text;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Core.Run;
using Uxc.Primitives.Shapes;
using Uxc.Semantic.Forms;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;
using Uxc.Vom;
using static Uxc.Semantic.Tests.Builder.SemanticPipeline;

namespace Uxc.Semantic.Tests.Builder;

/// <summary>
/// <see cref="SemanticModelBuilder"/> (tasks.md T068) on the golden mock-ups, through the real US1 pipeline: built-in
/// rules, the text line detector and Tesseract (or <c>--ocr none</c>).
/// </summary>
public sealed class SemanticModelBuilderTests
{
    public static TheoryData<string> Mockups => [Login, Desktop, Projectmock];

    [Theory]
    [MemberData(nameof(Mockups))]
    public void The_model_is_consistent_and_rooted_in_the_page(string mockup)
    {
        Run run = For(mockup);
        Uxc.Vom.Vom vom = run.Inputs.Context.Vom;

        Assert.Empty(run.Model.Problems());
        Assert.Equal(ContainerType.Page, run.Model.Page.Type);
        Assert.Equal(vom.Root.Id, run.Model.Page.VomId);
        Assert.Equal(run.Inputs.MockupId, run.Model.MockupId);
        Assert.All(run.Model.Controls, c => Assert.Equal(c.VomId.Ordinal, c.Id.Ordinal));
        Assert.All(run.Model.Containers.Where(c => c.VomId is not null), c => Assert.Equal(c.VomId!.Value.Ordinal, c.Id.Ordinal));
        Assert.All(run.Model.Containers.Where(c => c.VomId is null), c => Assert.Equal(ContainerType.Row, c.Type));
    }

    [Theory]
    [MemberData(nameof(Mockups))]
    public void Every_element_appears_once_in_the_tree_under_the_page(string mockup)
    {
        SemanticUiModel model = For(mockup).Model;
        ElementId[] listed = [.. model.Containers.SelectMany(c => c.ChildIds)];
        HashSet<ElementId> all = [.. model.Controls.Select(c => c.Id), .. model.Containers.Select(c => c.Id)];

        Assert.Equal(listed.Length, listed.Distinct().Count());
        Assert.Equal(all.Where(id => id != model.Page.Id).Order(), listed.Order());
    }

    [Theory]
    [MemberData(nameof(Mockups))]
    public void Every_region_ends_classified_or_preserved_exactly_once(string mockup)
    {
        Run run = For(mockup);

        run.Ledger.AssertComplete(SemanticModelBuilder.Stage);
        run.Ledger.AssertFinal();
        LedgerEntry[] semantic = [.. run.Ledger.Entries.Where(e => e.Stage == SemanticModelBuilder.Stage)];
        Assert.NotEmpty(semantic);
        Assert.All(semantic, e => Assert.True(e.Disposition is Disposition.Classified or Disposition.GenericPreserved));
        Assert.All(semantic, e => Assert.Equal(IdStage.Sem, e.TargetId!.Value.Stage));
    }

    [Fact]
    public void Confirmed_winners_become_controls_of_their_type()
    {
        SemanticUiModel model = For(Login).Model;

        Assert.Equal(ControlType.Label, At(Login, 471, 327).Type);
        Assert.Equal(ControlType.Label, At(Login, 471, 409).Type);
        Assert.Equal(ControlType.TextInput, At(Login, 471, 347).Type);
        Assert.Equal(ControlType.TextInput, At(Login, 471, 429).Type);
        Assert.Equal(ControlType.Button, At(Login, 471, 507).Type);
        Assert.All(model.Controls.Where(c => c.Type != ControlType.Unknown), c => Assert.Equal(ConfidenceState.Confirmed, c.Confidence.State));
    }

    [Fact]
    public void A_probable_heading_under_a_confirmed_heading_and_over_smaller_text_is_a_heading()
    {
        // The typography golden's ladder: "Section heading" (Confirmed) over "Subsection title" (20 px semibold: a Probable
        // heading on its own pixels) over the smaller "Email address" label; the subsection title takes the next level.
        SemanticUiModel model = For(Typography).Model;
        SemanticControl Line(string text) => model.Controls.Single(c => c.Text == text);

        Assert.Equal(ControlType.Heading, Line("Section heading").Type);
        SemanticControl subsection = Line("Subsection title");
        Assert.Equal(ControlType.Heading, subsection.Type);
        Assert.Equal(ConfidenceState.Probable, subsection.Confidence.State);
        Assert.True(subsection.HeadingLevel > Line("Section heading").HeadingLevel);
    }

    [Fact]
    public void Short_standalone_body_text_is_a_paragraph()
    {
        // The typography golden's weight specimens: short single lines of body-sized text, labelling nothing and inside
        // nothing, which no rule confirms (they are neither long nor stacked): loose body text is a paragraph.
        SemanticUiModel model = For(Typography).Model;

        Assert.All(new[] { "Regular 400", "Semibold 600", "Bold 700" }, text =>
            Assert.Equal(ControlType.Paragraph, model.Controls.Single(c => c.Text == text).Type));
    }

    [Fact]
    public void A_merely_probable_winner_is_preserved_generically_with_its_hint()
    {
        // The curated mock-up's heading scores Heading at the probable level only: generic output with a semantic hint.
        Run run = For(Projectmock);
        SemanticControl heading = At(Projectmock, 10, 10);

        Assert.Equal(ControlType.Unknown, heading.Type);
        Assert.Equal(ConfidenceState.Probable, heading.Confidence.State);
        Assert.Equal("Create Project", heading.Text);
        UnknownRegion region = Assert.Single(run.Model.UnknownRegions, u => u.VomId == heading.VomId);
        Assert.StartsWith("probable Heading", region.Reason, StringComparison.Ordinal);
        Assert.All(region.SourceRegions, r => Assert.Equal(Disposition.GenericPreserved, run.Ledger.CurrentDisposition(r)));
    }

    [Fact]
    public void Unknown_regions_say_whether_they_look_like_a_control()
    {
        // T095 (FR-110): an unclassified element is an UnknownControl when an interactive control rule found evidence for
        // it and it is control-sized, otherwise an UnknownVisualRegion: text with a probable hint, specks.
        Run run = For(Projectmock);
        UnknownRegion Region(int x, int y) => run.Model.UnknownRegions.Single(u => u.Bounds.Contains(x, y) && u.Bounds.Width > 1);

        Assert.Equal(UnknownKind.VisualRegion, Region(10, 10).Kind);   // the heading: a probable Heading, a text reading
        Assert.All(run.Model.UnknownRegions.Where(u => u.Bounds.Width < 8 || u.Bounds.Height < 8), u => Assert.Equal(UnknownKind.VisualRegion, u.Kind));
        Assert.Contains(run.Model.UnknownRegions, u => u.Kind == UnknownKind.Control);   // the list box's highlight band (a TextArea reading)
        Assert.All(run.Model.UnknownRegions.Where(u => u.Kind == UnknownKind.Control),
            u => Assert.Contains(run.Model.Controls, c => c.VomId == u.VomId && c.Type == ControlType.Unknown));
    }

    [Fact]
    public void A_controls_caption_belongs_to_it_and_has_no_element_of_its_own()
    {
        Run run = For(Login);
        SemanticControl button = At(Login, 471, 507);
        VomElement caption = run.Inputs.Context.Vom.Elements.Single(e => e.PrimitiveType == PrimitiveType.TextRegion && e.Bounds.X == 616 && e.Bounds.Y == 522);

        Assert.Equal("Sign in", button.Text);
        Assert.True(button.TextRecognized);
        Assert.DoesNotContain(run.Model.Controls, c => c.VomId == caption.Id);
        Assert.Contains(run.Model.TextContent, t => t.VomId == caption.Id && t.SemanticId == button.Id && t.Text == "Sign in");
        Assert.All(caption.SourceRegions, r => Assert.Contains(run.Ledger.Entries,
            e => e.RegionId == r && e.Disposition == Disposition.Classified && e.TargetId == button.Id));
    }

    [Fact]
    public void Specks_inside_a_text_line_go_with_the_line()
    {
        // The placeholder's period is two single-pixel colour regions, VOM children of the placeholder line: they belong
        // to the input that owns the line, not to elements of their own.
        Run run = For(Login);
        Uxc.Vom.Vom vom = run.Inputs.Context.Vom;
        SemanticControl email = At(Login, 471, 347);
        VomElement placeholder = vom.Elements.Single(e => e.PrimitiveType == PrimitiveType.TextRegion && e.Bounds.X == 484 && e.Bounds.Y == 359);
        VomElement[] specks = [.. vom.Elements.Where(e => e.ParentId == placeholder.Id)];

        Assert.NotEmpty(specks);
        Assert.All(specks, s => Assert.DoesNotContain(run.Model.Controls, c => c.VomId == s.Id));
        Assert.All(specks.SelectMany(s => s.SourceRegions), r => Assert.Contains(run.Ledger.Entries,
            e => e.RegionId == r && e.Disposition == Disposition.Classified && e.TargetId == email.Id));
    }

    [Fact]
    public void Recognised_text_is_attached_with_its_confidence_and_style()
    {
        Run run = For(Login);
        SemanticControl email = At(Login, 471, 327);
        TextContent content = Assert.Single(run.Model.TextContent, t => t.SemanticId == email.Id);

        Assert.Equal("Email", email.Text);
        Assert.True(email.TextRecognized);
        Assert.Equal("Email", content.Text);
        Assert.InRange(content.RecognitionConfidence, 0.8, 1);
        Assert.Equal(Alignment.Start, content.Style.Alignment);
        Assert.NotNull(content.Style.Color);
    }

    [Fact]
    public void Text_below_the_acceptance_level_is_kept_as_a_raster_and_flagged()
    {
        // The curated mock-up's "USD" value reads at 0.57: the input keeps it as a raster span (FR-095).
        Run run = For(Projectmock);
        SemanticControl currency = At(Projectmock, 10, 393);
        TextContent usd = Assert.Single(run.Model.TextContent, t => t.SemanticId == currency.Id);

        Assert.Equal(ControlType.TextInput, currency.Type);
        Assert.Null(currency.Text);
        Assert.False(currency.TextRecognized);
        Assert.Null(usd.Text);
        Assert.InRange(usd.RecognitionConfidence, 0.01, 0.7999);
    }

    [Fact]
    public void Without_ocr_no_text_is_recognised_and_every_line_is_a_raster()
    {
        Run run = For(Login, ocr: false);

        Assert.All(run.Model.Controls, c =>
        {
            Assert.Null(c.Text);
            Assert.False(c.TextRecognized);
        });
        Assert.NotEmpty(run.Model.TextContent);
        Assert.All(run.Model.TextContent, t => Assert.True(t.Text is null && t.RecognitionConfidence == 0));
        run.Ledger.AssertFinal();
    }

    [Fact]
    public void Interactivity_follows_the_type()
    {
        Assert.False(At(Login, 471, 327).Interactive);
        Assert.True(At(Login, 471, 347).Interactive);
        Assert.True(At(Login, 471, 507).Interactive);
        Assert.All(For(Login).Model.Controls.Where(c => c.Type == ControlType.Unknown), c => Assert.False(c.Interactive));
    }

    [Theory]
    [InlineData(Login, 471, 327, 471, 347)]
    [InlineData(Login, 471, 409, 471, 429)]
    [InlineData(Projectmock, 11, 60, 10, 88)]
    [InlineData(Projectmock, 10, 365, 10, 393)]
    public void A_label_directly_above_its_field_is_linked_to_it(string mockup, int lx, int ly, int fx, int fy)
    {
        SemanticControl label = At(mockup, lx, ly), field = At(mockup, fx, fy);

        Assert.Equal(field.Id, label.LabelFor);
        Assert.Contains(new LabelLink(label.Id, field.Id), For(mockup).Model.Accessibility.LabelLinks);
    }

    [Theory]
    [MemberData(nameof(Mockups))]
    public void Links_are_one_to_one_from_labels_to_text_entry_controls(string mockup)
    {
        SemanticUiModel model = For(mockup).Model;
        Dictionary<ElementId, SemanticControl> byId = model.Controls.ToDictionary(c => c.Id);

        Assert.Equal(model.Accessibility.LabelLinks.Count, model.Accessibility.LabelLinks.Select(l => l.ControlId).Distinct().Count());
        Assert.All(model.Accessibility.LabelLinks, l =>
        {
            Assert.Equal(ControlType.Label, byId[l.LabelId].Type);
            Assert.Contains(byId[l.ControlId].Type, SemanticModelBuilder.Labellable);
            Assert.Equal(l.ControlId, byId[l.LabelId].LabelFor);
        });
        Assert.All(model.Controls.Where(c => c.Type != ControlType.Label), c => Assert.Null(c.LabelFor));
    }

    [Fact]
    public void A_label_names_a_field_or_nothing_and_a_photograph_holds_no_labels()
    {
        // Desktop-mixed: the photograph's texture once yielded tiny text-like regions that the label rule confirmed; since T159
        // the photograph is one image region, so it holds no label. Every label on the page names a field or stays plain text.
        Run run = For(Desktop);
        Uxc.Vom.Vom vom = run.Inputs.Context.Vom;
        Dictionary<ElementId, SemanticControl> byId = run.Model.Controls.ToDictionary(c => c.Id);

        Assert.DoesNotContain(run.Model.Controls, c => c.Type == ControlType.Label && vom[c.VomId].Bounds.X > 960 && vom[c.VomId].Bounds.Y is > 220 and < 470);
        Assert.All(run.Model.Controls.Where(c => c.LabelFor is not null), c => Assert.Contains(byId[c.LabelFor!.Value].Type, FormStructureInferrer.Fields));
    }

    [Fact]
    public void The_layout_is_projected_onto_the_containers()
    {
        // Login: the card stacks its content vertically; each laid-out container lists its children in layout order.
        Run run = For(Login);
        Uxc.Vom.Vom vom = run.Inputs.Context.Vom;
        SemanticContainer card = run.Model.Containers.Single(c => c.VomId is ElementId v && vom[v].Bounds.IoU(new Uxc.Core.Geometry.Box(430, 150, 420, 480)) >= 0.9);
        LayoutNode node = Assert.Single(run.Model.Layout, n => n.ContainerId == card.Id);

        Assert.Equal(node.Id, card.LayoutNodeId);
        Assert.Equal(LayoutKind.Vertical, node.Kind);
        Assert.Equal(node.OrderedChildren, card.ChildIds.Take(node.OrderedChildren.Count));
        Assert.Equal(node.OrderedChildren, node.SourceGeometry.Select(g => g.Id));
        Assert.All(node.SourceGeometry.Where(g => g.Id.Ordinal < vom.Elements.Count), g => Assert.Equal(vom[g.Id.WithStage(IdStage.Vom)].Bounds, g.Box));
    }

    [Fact]
    public void A_row_derived_from_the_layout_is_a_row_container_with_its_own_node()
    {
        // Desktop-mixed: the profile panel's two-column fields become rows.
        SemanticUiModel model = For(Desktop).Model;
        SemanticContainer[] rows = [.. model.Containers.Where(c => c.Type == ContainerType.Row)];

        Assert.NotEmpty(rows);
        Assert.All(rows, r =>
        {
            Assert.Null(r.VomId);
            LayoutNode node = Assert.Single(model.Layout, n => n.Id == r.LayoutNodeId);
            Assert.Equal(LayoutKind.Horizontal, node.Kind);
            Assert.Equal(r.Id, node.ContainerId);
            Assert.Equal(node.OrderedChildren, r.ChildIds);
            Assert.NotNull(r.SourceGeometry);
        });
        Assert.Contains(rows, r => r.SourceGeometry!.Value.Y == 217 && r.ChildIds.Count == 2);
    }

    [Fact]
    public void Building_the_same_inputs_again_gives_the_same_model_bytes()
    {
        ArtifactHeader header = new("r-0", "uxc test", "sha256:" + new string('0', 64));

        byte[] first = ArtifactSerializer.Serialize(Artifacts.SemanticModel, header, For(Projectmock).Model);
        byte[] second = ArtifactSerializer.Serialize(Artifacts.SemanticModel, header, For(Projectmock, run: "again").Model);

        Assert.Equal(Encoding.UTF8.GetString(first), Encoding.UTF8.GetString(second));
    }

    // The control whose VOM element starts at (x, y), within 2 px; the smallest when several do.
    private static SemanticControl At(string mockup, int x, int y)
    {
        Run run = For(mockup);
        Uxc.Vom.Vom vom = run.Inputs.Context.Vom;
        SemanticControl? control = run.Model.Controls
            .Where(c => Math.Abs(vom[c.VomId].Bounds.X - x) <= 2 && Math.Abs(vom[c.VomId].Bounds.Y - y) <= 2)
            .OrderBy(c => vom[c.VomId].Bounds.Area).FirstOrDefault();
        Assert.True(control is not null, $"no control at ({x}, {y})");
        return control;
    }
}
