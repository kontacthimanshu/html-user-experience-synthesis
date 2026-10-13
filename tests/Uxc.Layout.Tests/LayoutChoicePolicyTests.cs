using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;

namespace Uxc.Layout.Tests;

// LayoutChoicePolicy (tasks.md T119 → T121; research R-013): a grid whose columns fit the 12-column grid within ±1 px (left
// edges and widths) is Bootstrap columns, otherwise a CSS grid; rows and stacks are flex; the choice is deterministic and
// independent of item order, and says why. Written first: these fail until T121 (the policy is a declared stub). Story=US5.
[Trait("Story", "US5")]
public sealed class LayoutChoicePolicyTests
{
    private static readonly Confidence Sure = new(0.9, ConfidenceState.Confirmed);

    // A one-row grid at y 0, 40 px tall: columns of the given widths separated by the given gaps.
    private static LayoutGroup Grid(double[] widths, double[] gaps, int rows = 2)
    {
        List<LayoutItem> items = [];
        int n = 0;
        for (int r = 0; r < rows; r++)
        {
            double x = 0;
            for (int c = 0; c < widths.Length; c++)
            {
                items.Add(new LayoutItem(new ElementId(IdStage.Vom, ++n), null, new Box((int)x, r * 64, (int)widths[c], 40)));
                x += widths[c] + (c < gaps.Length ? gaps[c] : 0);
            }
        }

        int width = (int)(widths.Sum() + gaps.Sum());
        return new LayoutGroup(new ElementId(IdStage.Lay, 0), new ElementId(IdStage.Vom, 0), null, LayoutDirection.Vertical, items, 24, (0, 0, 0, 0),
            CrossAlignment.Start, new Box(0, 0, width, (rows * 64) - 24), Sure)
        {
            Kind = LayoutGroupKind.Grid,
            Grid = new GridTracks(widths, [.. Enumerable.Repeat(40.0, rows)], gaps, [.. Enumerable.Repeat(24.0, rows - 1)]),
        };
    }

    public static TheoryData<double[], double[], int[]> Fitting => new()
    {
        { [384, 384, 384], [24, 24], [4, 4, 4] },
        { [588, 588], [24], [6, 6] },
        { [180, 384, 588], [24, 24], [2, 4, 6] },
        { [385, 383, 384], [24, 24], [4, 4, 4] },   // within ±1 px
        { [120, 120, 120], [24, 24], [4, 4, 4] },
    };

    [Theory]
    [MemberData(nameof(Fitting))]
    public void Columns_that_fit_twelve_spans_within_a_pixel_are_bootstrap_columns(double[] widths, double[] gaps, int[] spans)
    {
        LayoutChoice choice = new LayoutChoicePolicy().Choose(Grid(widths, gaps));

        Assert.Equal(LayoutRealisation.BootstrapColumns, choice.Realisation);
        Assert.Equal(spans, choice.Spans);
        Assert.Equal(12, choice.Spans.Sum());
        Assert.False(string.IsNullOrWhiteSpace(choice.Reason));
    }

    public static TheoryData<double[], double[]> NotFitting => new()
    {
        { [386, 382, 384], [24, 24] },   // 2 px off
        { [300, 500, 352], [24, 24] },   // no spans near these widths
        { [120, 120, 120], [16, 48] },   // intentionally unequal gaps: uniform gutters cannot keep them
    };

    [Theory]
    [MemberData(nameof(NotFitting))]
    public void Columns_that_do_not_fit_are_a_css_grid_that_keeps_the_tracks(double[] widths, double[] gaps)
    {
        LayoutChoice choice = new LayoutChoicePolicy().Choose(Grid(widths, gaps));

        Assert.Equal(LayoutRealisation.CssGrid, choice.Realisation);
        Assert.Empty(choice.Spans);
        Assert.False(string.IsNullOrWhiteSpace(choice.Reason));
    }

    [Theory]
    [InlineData(LayoutDirection.Horizontal)]
    [InlineData(LayoutDirection.Vertical)]
    public void Rows_and_stacks_are_flex(LayoutDirection direction)
    {
        LayoutGroup g = Grid([120, 120, 120], [24, 24], rows: 1) with { Direction = direction, Grid = null };
        g = g with { Kind = direction == LayoutDirection.Horizontal ? LayoutGroupKind.Horizontal : LayoutGroupKind.Vertical };

        LayoutChoice choice = new LayoutChoicePolicy().Choose(g);
        Assert.Equal(LayoutRealisation.Flex, choice.Realisation);
        Assert.Empty(choice.Spans);
    }

    [Fact]
    public void The_choice_is_deterministic_and_independent_of_item_order()
    {
        LayoutChoicePolicy policy = new();
        LayoutGroup g = Grid([180, 384, 588], [24, 24]);
        LayoutGroup reversed = g with { Items = [.. g.Items.Reverse()] };

        LayoutChoice first = policy.Choose(g);
        Assert.Equal(first, policy.Choose(g) with { Spans = first.Spans });
        Assert.Equal(first.Spans, policy.Choose(g).Spans);
        Assert.Equal((first.Realisation, first.Reason), (policy.Choose(reversed).Realisation, policy.Choose(reversed).Reason));
        Assert.Equal(first.Spans, policy.Choose(reversed).Spans);
        Assert.Equal((first.Realisation, first.Reason), (new LayoutChoicePolicy().Choose(g).Realisation, new LayoutChoicePolicy().Choose(g).Reason));
    }
}
