using Cssimg.Core.Pixels;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Semantic.Model;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Generation.Css.Tests;

// Layout realisation in uxc.css (tasks.md T123; contracts/generated-output.md §3) on synthetic scenes through the real
// pipeline: a grid on twelve columns is flex rows with zero gutters whose columns keep their gaps as margins; a grid with
// intentionally unequal gaps is a CSS grid whose tracks hold them; a flow is flex-wrap with its gap; an overlay alone is
// absolutely positioned, its parent the containing block, the page never.
public sealed partial class CssGeneratorTests
{
    private static readonly Box SceneFrame = new(20, 20, 500, 340);

    private static Run Scene(IEnumerable<Box> boxes, Action<MatrixBuilder>? extra = null)
    {
        MatrixStyle style = MatrixStyle.Default;
        MatrixBuilder b = MatrixBuilder.For(style, 600, 400).Border(SceneFrame.X, SceneFrame.Y, SceneFrame.Width, SceneFrame.Height, style.BorderColor);
        foreach (Box box in boxes)
        {
            b.Box(style with { FillEqualsParent = false }, box.X, box.Y, box.Width, box.Height);
        }

        extra?.Invoke(b);
        return Build(b.Build());
    }

    private static Dictionary<string, string> RuleOf(Run run, ElementId id) =>
        run.Css.Rules.First(r => r.SourceMap.Split(' ')[0] == id.ToString()).Declarations.ToDictionary(d => d.Property, d => d.Value);

    private static SemanticContainer GridContainer(Run run) =>
        run.Model.Containers.Single(c => run.Model.Layout.Any(n => n.ContainerId == c.Id && n.Kind == LayoutKind.Grid));

    private static SemanticContainer[] Rows(Run run, SemanticContainer grid) =>
        [.. grid.ChildIds.Select(id => run.Model.Containers.FirstOrDefault(c => c.Id == id)).OfType<SemanticContainer>().Where(c => c.Type == ContainerType.Row)];

    private static SemanticContainer ContainerOf(Run run, ElementId id) => run.Model.Containers.Single(c => c.Id == id);

    [Fact]
    public void A_grid_on_twelve_columns_is_flex_rows_without_gutters_whose_columns_keep_their_gaps()
    {
        Run run = Scene([new(40, 40, 120, 60), new(184, 40, 120, 60), new(328, 40, 120, 60), new(40, 124, 120, 60), new(184, 124, 120, 60), new(328, 124, 120, 60)]);
        SemanticContainer grid = GridContainer(run);
        Assert.Equal(LayoutRealisationKind.TwelveColumns, run.Model.Layout.Single(n => n.ContainerId == grid.Id).Realisation!.Kind);
        SemanticContainer[] rows = Rows(run, grid);

        Assert.Equal(2, rows.Length);
        Assert.All(rows, r =>
        {
            Dictionary<string, string> row = RuleOf(run, r.Id);
            Assert.Equal(("flex", "0", "nowrap"), (row["display"], row["--bs-gutter-x"], row["flex-wrap"]));
        });
        ElementId[] columns = [.. rows[0].ChildIds];
        Assert.Equal(Css.Px(120), RuleOf(run, columns[0])["width"]);
        Assert.Equal(Css.Box(0, 0, 0, 0), RuleOf(run, columns[0])["margin"]);
        Assert.Equal(Css.Box(0, 0, 0, 24), RuleOf(run, columns[1])["margin"]);   // the gap from the previous column
        Assert.Equal(Css.Box(24, 0, 0, 19), RuleOf(run, rows[1].Id)["margin"]);   // the row gap, and the offset from the frame's content edge
    }

    [Fact]
    public void A_grid_with_intentionally_unequal_gaps_is_a_css_grid_whose_tracks_hold_them()
    {
        Run run = Scene([new(40, 40, 120, 60), new(176, 40, 120, 60), new(344, 40, 120, 60), new(40, 124, 120, 60), new(176, 124, 120, 60), new(344, 124, 120, 60)]);
        SemanticContainer grid = GridContainer(run);
        Dictionary<string, string> rule = RuleOf(run, grid.Id);
        SemanticContainer[] rows = Rows(run, grid);

        Assert.Equal(LayoutRealisationKind.Tracks, run.Model.Layout.Single(n => n.ContainerId == grid.Id).Realisation!.Kind);
        Assert.Equal("grid", rule["display"]);
        Assert.Equal($"{Css.Px(120)} {Css.Px(136)} {Css.Px(168)}", rule["grid-template-columns"]);   // 16 + 120, 48 + 120
        Assert.Equal(("0", Css.Px(24)), (rule["column-gap"], rule["row-gap"]));
        Assert.All(rows, r => Assert.Equal("contents", RuleOf(run, r.Id)["display"]));
        Assert.Equal([Css.Box(0, 0, 0, 0), Css.Box(0, 0, 0, 16), Css.Box(0, 0, 0, 48)], rows[0].ChildIds.Select(c => RuleOf(run, c)["margin"]));
    }

    [Fact]
    public void A_flow_is_a_wrapping_flex_group_with_its_gap_and_unmargined_items()
    {
        Box[] chips = [new(40, 40, 80, 30), new(132, 40, 120, 30), new(264, 40, 60, 30), new(336, 40, 100, 30), new(40, 82, 140, 30), new(192, 82, 70, 30), new(274, 82, 90, 30)];
        Run run = Scene(chips);
        SemanticContainer flex = Assert.Single(run.Model.Containers, c => c.Type == ContainerType.FlexGroup);
        Dictionary<string, string> rule = RuleOf(run, flex.Id);

        Assert.Equal(("flex", "wrap"), (rule["display"], rule["flex-wrap"]));
        Assert.Equal((Css.Px(12), Css.Px(12)), (rule["column-gap"], rule["row-gap"]));
        Assert.All(flex.ChildIds, c => Assert.Equal("0", RuleOf(run, c)["margin"]));
    }

    [Fact]
    public void Only_an_overlay_is_positioned_absolutely_and_its_parent_contains_it()
    {
        Box badge = new(320, 30, 40, 20);
        Run run = Scene([new(40, 40, 300, 60), new(40, 120, 300, 60), new(40, 200, 300, 60)],
            b => b.Fill(badge.X, badge.Y, badge.Width, badge.Height, MatrixBuilder.Hex("#DC3545")));
        LayoutNode overlay = Assert.Single(run.Model.Layout, n => n.Kind == LayoutKind.AbsoluteOverlay);
        SemanticContainer parent = run.Model.Containers.Single(c => c.ChildIds.Contains(overlay.ContainerId));

        Assert.Equal("absolute", RuleOf(run, overlay.ContainerId)["position"]);
        Assert.Equal("relative", RuleOf(run, parent.Id)["position"]);
        Assert.Single(run.Css.Rules, r => r.Declarations.Any(d => d.Property == "position" && d.Value == "absolute"));
        Assert.DoesNotContain("position", RuleOf(run, run.Model.Page.Id).Keys);   // the page stays in flow (the frame holds the badge)
    }
}
