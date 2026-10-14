using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Generation.Css;
using Uxc.Generation.Html;
using Uxc.Semantic.Model;

namespace Uxc.Generation.Bootstrap.Tests;

// ResponsivePolicy (tasks.md T134; research R-013): breakpoints and stackBelow from config, 12/N for equal columns and the
// nearest spans for unequal ones, the home breakpoint of the source, and a single max-width media block of synthesised
// overrides that releases the exact source widths of rows and their columns below it (and nothing else).
public sealed class ResponsivePolicyTests
{
    private static readonly Confidence Sure = new(0.9, ConfidenceState.Confirmed);

    private static ElementId Sem(int n) => new(IdStage.Sem, n);

    [Theory]
    [InlineData(new double[] { 420, 420 }, new[] { "6", "6" })]
    [InlineData(new double[] { 300, 300, 300 }, new[] { "4", "4", "4" })]
    [InlineData(new double[] { 300, 600 }, new[] { "4", "8" })]
    [InlineData(new double[] { 400, 410 }, new[] { "6", "6" })]                // within 5 %: equal
    [InlineData(new double[] { 100, 100, 100, 100, 100 }, new[] { "2", "2", "2", "2", "2" })]   // 12 ∤ 5: nearest spans
    [InlineData(new double[] { 10, 1000 }, new[] { "1", "11" })]               // at least one each, at most twelve in total
    public void Columns_take_twelve_over_n_when_equal_else_the_nearest_spans(double[] widths, string[] spans) =>
        Assert.Equal(spans, ResponsivePolicy.Default.Spans(widths));

    [Fact]
    public void More_than_twelve_children_are_auto_columns() =>
        Assert.All(ResponsivePolicy.Default.Spans([.. Enumerable.Repeat(50.0, 13)]), s => Assert.Equal("auto", s));

    [Theory]
    [InlineData("md", "col-12 col-md-6")]
    [InlineData("lg", "col-12 col-lg-6")]
    [InlineData("sm", "col-12 col-sm-6")]
    public void The_stack_breakpoint_comes_from_config(string stackBelow, string expected) =>
        Assert.Equal(expected, new ResponsivePolicy(new ResponsiveConfig { StackBelow = stackBelow }).ColumnClass("6"));

    [Theory]
    [InlineData(1280, "xl")]
    [InlineData(1440, "xxl")]
    [InlineData(800, "md")]
    [InlineData(576, "sm")]
    [InlineData(500, null)]
    public void The_home_breakpoint_is_the_widest_not_wider_than_the_source(double width, string? name) =>
        Assert.Equal(name, ResponsivePolicy.Default.HomeBreakpoint(width)?.Name);

    [Fact]
    public void Configured_breakpoints_move_the_home_breakpoint()
    {
        ResponsivePolicy policy = new(new ResponsiveConfig { Breakpoints = new Breakpoints(400, 700, 1000, 1300, 1600) });
        Assert.Equal(("lg", 1000), policy.HomeBreakpoint(1280));
    }

    // A page with a horizontal row of two groups and a vertical stack beside them.
    private static (SemanticUiModel Model, IReadOnlyList<StyleTarget> Targets) TwoColumns()
    {
        SemanticContainer page = new() { Id = Sem(0), Type = ContainerType.Page, ChildIds = [Sem(1), Sem(4)], Confidence = Sure };
        SemanticContainer row = new() { Id = Sem(1), VomId = new ElementId(IdStage.Vom, 1), Type = ContainerType.Unknown, ChildIds = [Sem(2), Sem(3)], Confidence = Sure };
        SemanticContainer stack = new() { Id = Sem(4), VomId = new ElementId(IdStage.Vom, 4), Type = ContainerType.Unknown, ChildIds = [Sem(5)], Confidence = Sure };
        SemanticControl Field(int n) => new() { Id = Sem(n), VomId = new ElementId(IdStage.Vom, n), Type = ControlType.TextInput, Text = "x", TextRecognized = true, Confidence = Sure };
        LayoutNode Node(int lay, int container, LayoutKind kind, params int[] children) => new()
        {
            Id = new ElementId(IdStage.Lay, lay), ContainerId = Sem(container), Kind = kind, OrderedChildren = [.. children.Select(Sem)],
            SourceGeometry = [.. children.Select(c => new ChildGeometry(Sem(c), new Box(c * 100, 0, 420, 38)))], Confidence = Sure,
        };

        SemanticUiModel model = new()
        {
            Id = "model", MockupId = "sha256:" + new string('0', 64), Page = page, Controls = [Field(2), Field(3), Field(5)],
            Containers = [page, row, stack], Layout = [Node(1, 1, LayoutKind.Horizontal, 2, 3), Node(2, 4, LayoutKind.Vertical, 5)],
        };
        return (model, new BootstrapMapper().Map(model).Elements);
    }

    // Down to the stacking breakpoint the exact source layout stands (a narrower window scrolls); below it each row stacks:
    // it wraps, every column takes the whole width, and each child fills its column.
    [Fact]
    public void Below_the_stacking_breakpoint_rows_stack_and_their_columns_fill()
    {
        (SemanticUiModel model, IReadOnlyList<StyleTarget> targets) = TwoColumns();
        CssMediaBlock block = ResponsivePolicy.Default.Overrides(model, targets, 1280)!;
        string Class(int n) => "." + targets.Single(t => t.SemanticId == Sem(n)).ClassName;

        Assert.Equal("(max-width: 767.98px)", block.Query);   // md, not the source's own (xl) breakpoint
        Assert.Equal([Class(1), Class(1) + " > *", Class(2), Class(3)], block.Rules.Select(r => r.Selector));   // the row, its columns and its two children only
        Assert.Equal([("width", "auto"), ("max-width", "100%"), ("flex-wrap", "wrap")], block.Rules[0].Declarations.Select(d => (d.Property, d.Value)));
        Assert.Equal([("flex", "0 0 auto"), ("width", "100%")], block.Rules[1].Declarations.Select(d => (d.Property, d.Value)));
        Assert.All(block.Rules.Skip(2), r => Assert.Equal([("width", "100%"), ("max-width", "100%"), ("margin-left", "0")], r.Declarations.Select(d => (d.Property, d.Value))));
        Assert.DoesNotContain(block.Rules, r => r.Selector == Class(5));   // the vertical stack is not reflowed

        Assert.Equal("(max-width: 991.98px)", new ResponsivePolicy(new ResponsiveConfig { StackBelow = "lg" }).Overrides(model, targets, 1280)!.Query);
        Assert.Null(ResponsivePolicy.Default.Overrides(model, targets, 700));   // narrower than md: nothing to stack
    }

    [Fact]
    public void Nothing_to_release_or_no_breakpoint_below_the_source_means_no_block()
    {
        (SemanticUiModel model, IReadOnlyList<StyleTarget> targets) = TwoColumns();
        SemanticUiModel stacked = model with { Layout = [.. model.Layout.Select(n => n with { Kind = LayoutKind.Vertical })] };

        Assert.Null(ResponsivePolicy.Default.Overrides(stacked, targets, 1280));
        Assert.Null(ResponsivePolicy.Default.Overrides(model, targets, 500));
    }

    [Fact]
    public void The_mapper_uses_the_configured_stack_breakpoint()
    {
        (SemanticUiModel model, _) = TwoColumns();
        string html = string.Concat(new BootstrapMapper(new ResponsivePolicy(new ResponsiveConfig { StackBelow = "lg" })).Map(model).Body.Select(HtmlEmitter.Fragment));

        Assert.Equal(2, html.Split("class=\"col-12 col-lg-6\"").Length - 1);
        Assert.DoesNotContain("col-md", html, StringComparison.Ordinal);
    }

    [Fact]
    public void The_stylesheet_writes_the_block_after_the_rules_and_refuses_other_queries()
    {
        CssRule rule = new(".uxc-row-1", [new("width", "auto")], "sem:00001");
        string css = new CssStylesheet([rule], [new CssMediaBlock("(max-width: 1199.98px)", [rule])]).Emit();

        Assert.EndsWith("@media (max-width: 1199.98px) {\n  .uxc-row-1 {\n    width: auto;\n  } /* sem:00001 */\n}\n", css, StringComparison.Ordinal);
        Assert.EndsWith("@media (max-width: 1199.98px){.uxc-row-1{width:auto}}\n", new CssStylesheet([rule], [new CssMediaBlock("(max-width: 1199.98px)", [rule])]).Emit(minify: true), StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => new CssStylesheet([], [new CssMediaBlock("screen and (min-width: 1px)", [rule])]).Emit());
    }
}
