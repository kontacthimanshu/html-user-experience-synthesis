using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Semantic.Model;
using Uxc.Semantic.Text;

namespace Uxc.Semantic.Tests.Text;

// HeadingRanker and PageTitleSelector (tasks.md T136; FR-128): headings get h1–h6 by relative font size on the page, sizes
// within 8 % (or 1.5 px) being one level; the title is the most prominent recognised heading, else "Untitled".
public sealed class HeadingRankerTests
{
    private static readonly Confidence Sure = new(0.9, ConfidenceState.Confirmed);

    private static ElementId Sem(int n) => new(IdStage.Sem, n);

    private static SemanticControl Heading(int n, string? text, Box? box = null, bool recognized = true) => new()
    {
        Id = Sem(n), VomId = new ElementId(IdStage.Vom, n), Type = ControlType.Heading, Text = text,
        TextRecognized = text is not null && recognized, SourceGeometry = box, Confidence = Sure,
    };

    private static Dictionary<ElementId, double> Sizes(params (int Id, double Size)[] sizes) => sizes.ToDictionary(s => Sem(s.Id), s => s.Size);

    [Fact]
    public void The_font_size_follows_the_cap_height_else_the_x_height()
    {
        Assert.Equal(20, FontMetrics.FontSize(10.38, 14.32), 2);
        Assert.Equal(20, FontMetrics.FontSize(10.38, 0), 2);
    }

    [Fact]
    public void Headings_are_ranked_largest_first()
    {
        IReadOnlyDictionary<ElementId, int> levels = HeadingRanker.Rank(Sizes((1, 16), (2, 32), (3, 24)));
        Assert.Equal([1, 2, 3], new[] { 2, 3, 1 }.Select(n => levels[Sem(n)]));
    }

    [Fact]
    public void Near_equal_sizes_share_a_level()
    {
        // 30 is within 8 % of 32; 20 starts a new level, and 19 is within 1.5 px of it.
        IReadOnlyDictionary<ElementId, int> levels = HeadingRanker.Rank(Sizes((1, 32), (2, 30), (3, 20), (4, 19)));
        Assert.Equal([1, 1, 2, 2], new[] { 1, 2, 3, 4 }.Select(n => levels[Sem(n)]));
    }

    [Fact]
    public void Levels_stop_at_six()
    {
        IReadOnlyDictionary<ElementId, int> levels = HeadingRanker.Rank(Sizes((1, 60), (2, 50), (3, 40), (4, 32), (5, 26), (6, 21), (7, 17), (8, 14)));
        Assert.Equal([1, 2, 3, 4, 5, 6, 6, 6], Enumerable.Range(1, 8).Select(n => levels[Sem(n)]));
    }

    [Fact]
    public void A_heading_is_sized_by_its_largest_line_else_its_box()
    {
        SemanticControl[] controls = [Heading(1, "Two\nlines", new Box(0, 0, 100, 60)), Heading(2, "Boxed", new Box(0, 80, 100, 22))];
        TextContent[] text =
        [
            new() { SemanticId = Sem(1), VomId = new ElementId(IdStage.Vom, 10), Style = new TextStyle { FontSize = 18 } },
            new() { SemanticId = Sem(1), VomId = new ElementId(IdStage.Vom, 11), Style = new TextStyle { FontSize = 24 } },
        ];

        IReadOnlyDictionary<ElementId, double> sizes = HeadingRanker.Sizes(controls, text);
        Assert.Equal(24, sizes[Sem(1)]);
        Assert.Equal(22, sizes[Sem(2)]);
    }

    [Fact]
    public void The_title_is_the_largest_then_topmost_recognised_heading()
    {
        SemanticControl[] controls =
        [
            Heading(1, "Unread", new Box(0, 0, 100, 40), recognized: false),
            Heading(2, "Lower\nsecond line", new Box(0, 200, 100, 30)),
            Heading(3, "Upper", new Box(0, 100, 100, 30)),
            Heading(4, "Small", new Box(0, 10, 100, 12)),
        ];

        Assert.Equal("Upper", PageTitleSelector.Select(controls, Sizes((1, 40), (2, 30), (3, 30), (4, 12))));
        Assert.Equal("Lower", PageTitleSelector.Select(controls, Sizes((1, 40), (2, 31), (3, 30), (4, 12))));
    }

    [Fact]
    public void A_page_without_a_recognised_heading_is_untitled()
    {
        Assert.Equal(PageTitleSelector.Untitled, PageTitleSelector.Select([Heading(1, "x", recognized: false)], Sizes((1, 20))));
        Assert.Equal("Untitled", PageTitleSelector.Select([], Sizes()));
    }
}
