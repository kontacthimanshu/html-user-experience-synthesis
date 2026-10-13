using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Semantic.Model;
using Uxc.Semantic.Overrides;

namespace Uxc.Semantic.Tests.Overrides;

/// <summary>
/// <see cref="OverrideApplier"/> (tasks.md T197; FR-194–FR-199; contracts/overrides.md): each kind applied at the semantic-model
/// layer (types Confirmed with source Override, the layout node replaced, the text replaced with the geometry kept, the
/// responsive hints replaced, a Probable reading accepted or kept generic), every applied override recorded by semantic id, and
/// every override not applied (unresolved, or finding no control or container of its kind) reported.
/// </summary>
public sealed class OverrideApplierTests
{
    private static readonly Confidence Probable = new(0.75, ConfidenceState.Probable);
    private static readonly Confidence Sure = new(0.95, ConfidenceState.Confirmed);

    private static ElementId Vom(int n) => new(IdStage.Vom, n);

    private static ElementId Sem(int n) => new(IdStage.Sem, n);

    // A page (vom 0) with a group (vom 7: a label vom 8 "Company" and a field vom 9) and a generic title (vom 1).
    private static SemanticUiModel Model()
    {
        SemanticContainer page = new() { Id = Sem(0), VomId = Vom(0), Type = ContainerType.Page, ChildIds = [Sem(1), Sem(7)], Confidence = Sure };
        SemanticContainer group = new() { Id = Sem(7), VomId = Vom(7), Type = ContainerType.FormGroup, ChildIds = [Sem(8), Sem(9)], Confidence = Sure };
        return new SemanticUiModel
        {
            Id = "model", MockupId = "sha256:" + new string('0', 64), Page = page, Containers = [page, group],
            Controls =
            [
                new SemanticControl { Id = Sem(1), VomId = Vom(1), Type = ControlType.Unknown, Text = "Create account", Confidence = Probable, SourceGeometry = new Box(10, 10, 200, 20) },
                new SemanticControl { Id = Sem(8), VomId = Vom(8), Type = ControlType.Label, Text = "Company", TextRecognized = true, Confidence = Sure, SourceGeometry = new Box(10, 50, 60, 12) },
                new SemanticControl { Id = Sem(9), VomId = Vom(9), Type = ControlType.TextInput, Confidence = Sure, SourceGeometry = new Box(10, 70, 300, 40) },
            ],
            TextContent = [new TextContent { SemanticId = Sem(8), VomId = Vom(8), Text = "Company" }],
            Layout = [new LayoutNode { Id = new ElementId(IdStage.Lay, 1), ContainerId = Sem(7), Kind = LayoutKind.Vertical, OrderedChildren = [Sem(8), Sem(9)], Confidence = Sure }],
        };
    }

    private static readonly (ElementId, Box)[] Elements =
        [(Vom(0), new Box(0, 0, 800, 600)), (Vom(1), new Box(10, 10, 200, 20)), (Vom(7), new Box(10, 50, 300, 60)), (Vom(8), new Box(10, 50, 60, 12)), (Vom(9), new Box(10, 70, 300, 40))];

    private static OverrideOutcome Apply(string entries, Func<ElementId, string?>? winner = null) =>
        OverrideApplier.Apply(Model(),
            OverrideResolver.Resolve(OverridesLoader.Parse($$"""{ "schema": "uxc/overrides@1", "overrides": [ {{entries}} ] }""", "t"), Elements),
            winner ?? (id => id == Vom(1) ? "Heading" : null), new ResponsiveConfig());

    [Fact]
    public void Type_overrides_replace_the_winner_confirmed_with_source_override_and_are_recorded()
    {
        OverrideOutcome o = Apply("""
            { "target": "vom:00009", "kind": "controlType", "value": "SearchInput", "note": "a search box" },
            { "target": "vom:00007", "kind": "containerType", "value": "Fieldset", "author": "rk" }
            """);

        SemanticControl field = o.Model.Controls.Single(c => c.Id == Sem(9));
        Assert.Equal((ControlType.SearchInput, ConfidenceState.Confirmed, ConfidenceSource.Override), (field.Type, field.Confidence.State, field.Confidence.Source));
        Assert.Equal(new Box(10, 70, 300, 40), field.SourceGeometry);   // geometry untouched
        Assert.Equal(ContainerType.Fieldset, o.Model.Containers.Single(c => c.Id == Sem(7)).Type);
        Assert.Equal(
            [new AppliedOverride(Sem(9), OverrideKind.ControlType, "SearchInput", null, "a search box"), new AppliedOverride(Sem(7), OverrideKind.ContainerType, "Fieldset", "rk", null)],
            o.Model.OverridesApplied);
        Assert.Empty(o.Notes);
    }

    [Fact]
    public void A_layout_override_replaces_the_node_and_a_responsive_one_its_hints()
    {
        OverrideOutcome o = Apply("""
            { "target": "vom:00007", "kind": "layout", "value": { "kind": "GridLayout", "columns": 2, "gap": 16 } },
            { "target": "vom:00007", "kind": "responsive", "value": { "stackBelow": "lg", "spans": [4, 8] } }
            """);

        LayoutNode node = Assert.Single(o.Model.Layout);
        Assert.Equal((LayoutKind.Grid, 2, 16.0, ConfidenceSource.Override), (node.Kind, node.Grid!.Columns, node.Gaps.Column, node.Confidence.Source));
        Assert.Null(node.Realisation);
        Assert.Equal(992, node.ResponsiveHints.StackBelow);
        Assert.Equal([new ResponsiveSpan(992, 4), new ResponsiveSpan(992, 8)], node.ResponsiveHints.Spans);
    }

    [Fact]
    public void A_text_override_replaces_the_text_and_its_line_and_keeps_the_geometry()
    {
        OverrideOutcome o = Apply("""{ "target": "vom:00008", "kind": "text", "value": "Company name" }""");

        SemanticControl label = o.Model.Controls.Single(c => c.Id == Sem(8));
        Assert.Equal(("Company name", true, new Box(10, 50, 60, 12)), (label.Text, label.TextRecognized, label.SourceGeometry!.Value));
        Assert.Equal("Company name", Assert.Single(o.Model.TextContent).Text);
    }

    [Fact]
    public void A_confidence_decision_accepts_the_probable_reading_or_keeps_the_element_generic()
    {
        SemanticControl title = Apply("""{ "target": "vom:00001", "kind": "confidenceDecision", "value": "acceptProbable" }""").Model.Controls.Single(c => c.Id == Sem(1));
        Assert.Equal((ControlType.Heading, ConfidenceSource.Override), (title.Type, title.Confidence.Source));

        SemanticControl field = Apply("""{ "target": "vom:00009", "kind": "confidenceDecision", "value": "keepGeneric" }""").Model.Controls.Single(c => c.Id == Sem(9));
        Assert.Equal((ControlType.Unknown, ConfidenceState.Confirmed), (field.Type, field.Confidence.State));
    }

    [Fact]
    public void Overrides_not_applied_are_reported_and_change_nothing()
    {
        OverrideOutcome o = Apply("""
            { "target": "vom:00009", "kind": "containerType", "value": "Fieldset" },
            { "target": "vom:00009", "kind": "confidenceDecision", "value": "acceptProbable" },
            { "target": "vom:09999", "kind": "text", "value": "lost" }
            """, winner: _ => null);

        Assert.Empty(o.Model.OverridesApplied);
        Assert.Equal(ControlType.TextInput, o.Model.Controls.Single(c => c.Id == Sem(9)).Type);
        Assert.Equal(3, o.Notes.Count);
        Assert.Contains(o.Notes, n => n.StartsWith("unresolved override overrides[2]", StringComparison.Ordinal));
        Assert.Contains(o.Notes, n => n.Contains("overrides[0] (containerType on vom:00009) not applied: vom:00009 holds no container", StringComparison.Ordinal));
        Assert.Contains(o.Notes, n => n.Contains("no Probable control candidate", StringComparison.Ordinal));
    }

    [Fact]
    public void A_control_type_on_a_generic_region_promotes_it_to_that_control()
    {
        // The spec's own case (US14): an UnknownControl region (a probable field kept generic, holding one text line) → TextInput.
        SemanticContainer page = new() { Id = Sem(0), VomId = Vom(0), Type = ContainerType.Page, ChildIds = [Sem(19)], Confidence = Sure };
        SemanticContainer region = new() { Id = Sem(19), VomId = Vom(19), Type = ContainerType.Unknown, ChildIds = [Sem(20)], Confidence = Probable, SourceGeometry = new Box(80, 220, 420, 38) };
        SemanticUiModel model = new()
        {
            Id = "model", MockupId = "sha256:" + new string('0', 64), Page = page, Containers = [page, region],
            Controls = [new SemanticControl { Id = Sem(20), VomId = Vom(20), Type = ControlType.Unknown, Text = "you@example.com", TextRecognized = true, Confidence = Probable }],
            TextContent = [new TextContent { SemanticId = Sem(20), VomId = Vom(20), Text = "you@example.com" }],
            Layout = [new LayoutNode { Id = new ElementId(IdStage.Lay, 1), ContainerId = Sem(19), Kind = LayoutKind.Vertical, OrderedChildren = [Sem(20)], Confidence = Probable }],
            UnknownRegions = [new UnknownRegion(Vom(19), new Box(80, 220, 420, 38), [], "probable TextInput (0.7763), below the confirmed threshold")],
            StyleRefs = [new StyleRef(Sem(20), Vom(20))],
        };
        (ElementId, Box)[] elements = [(Vom(0), new Box(0, 0, 800, 600)), (Vom(19), new Box(80, 220, 420, 38)), (Vom(20), new Box(92, 231, 120, 14))];
        OverrideResolution r = OverrideResolver.Resolve(OverridesLoader.Parse("""
            { "schema": "uxc/overrides@1", "overrides": [ { "target": "vom:00019", "kind": "controlType", "value": "TextInput" } ] }
            """, "t"), elements);

        SemanticUiModel o = OverrideApplier.Apply(model, r, _ => null, new ResponsiveConfig()).Model;

        SemanticControl field = Assert.Single(o.Controls);
        Assert.Equal((Sem(19), Vom(19), ControlType.TextInput, "you@example.com"), (field.Id, field.VomId, field.Type, field.Text));
        Assert.Equal((new Box(80, 220, 420, 38), ConfidenceSource.Override), (field.SourceGeometry!.Value, field.Confidence.Source));
        Assert.Equal([Sem(0)], o.Containers.Select(c => c.Id));            // the region is a control now; the page still lists sem:00019
        Assert.Equal([Sem(19)], o.Page.ChildIds);
        Assert.Equal(Sem(19), Assert.Single(o.TextContent).SemanticId);    // its line belongs to the field
        Assert.Empty(o.Layout);
        Assert.Empty(o.UnknownRegions);
        Assert.Empty(o.StyleRefs);
        Assert.Empty(o.Problems());   // a consistent model
    }

    [Fact]
    public void A_conflicting_resolution_is_refused()
    {
        OverrideResolution conflicting = OverrideResolver.Resolve(OverridesLoader.Parse("""
            { "schema": "uxc/overrides@1", "overrides": [
              { "target": "vom:00009", "kind": "text", "value": "a" }, { "target": "vom:00009", "kind": "text", "value": "b" } ] }
            """, "t"), Elements);
        Assert.Throws<OverrideConflictException>(() => OverrideApplier.Apply(Model(), conflicting, _ => null, new ResponsiveConfig()));
    }
}
