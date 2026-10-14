using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Primitives.Boundaries;
using Uxc.Semantic.Model;
using Uxc.Testing.Builders;

namespace Uxc.Semantic.Tests;

// ScrollTracks: a list box's scrollbar track read from the pixels. The track is too close to the list's white to be a region of
// its own (projectmock's is #FCFCFC), so it is read here for generation to paint under the scrollbar's marks.
public sealed class ScrollTrackTests
{
    private static readonly Rgba Pale = MatrixBuilder.Hex("#FCFCFC"), Arrow = MatrixBuilder.Hex("#8B8B8B"), Edge = MatrixBuilder.Hex("#FF6500");
    private static readonly Box Bounds = new(20, 20, 300, 160);
    private static readonly Sides Border = new(3, 3, 3, 3);
    private static readonly Color White = new(255, 255, 255);

    // A 300 × 160 list box at (20, 20) with a 3 px border and a white fill; a track of `trackWidth` px in `track` at its inner
    // right edge (x 317), the full inner height; and, when asked, 15 × 12 arrows near its top and bottom.
    private static (PixelMatrix Matrix, Box[] Marks) List(Rgba track, int trackWidth = 23, bool arrows = true)
    {
        MatrixBuilder b = new MatrixBuilder(360, 220, MatrixBuilder.White).Fill(20, 20, 300, 160, Edge).Fill(23, 23, 294, 154, MatrixBuilder.White);
        int x = 317 - trackWidth;
        b.Fill(x, 23, trackWidth, 154, track);
        Box[] marks = [];
        if (arrows)
        {
            b.Fill(x + 4, 29, 15, 12, Arrow).Fill(x + 4, 159, 15, 12, Arrow);
            marks = [new Box(x + 4, 29, 15, 12), new Box(x + 4, 159, 15, 12)];
        }

        return (b.Build(), marks);
    }

    [Fact]
    public void The_track_is_the_column_of_one_colour_at_the_inner_right_edge_the_full_inner_height()
    {
        (PixelMatrix m, Box[] marks) = List(Pale);

        Assert.Equal(new ScrollTrack(new Box(294, 23, 23, 154), new Color(0xFC, 0xFC, 0xFC)), ScrollTracks.Read(m, Bounds, Border, White, marks));
    }

    [Fact]
    public void A_column_in_the_lists_own_fill_is_no_track()
    {
        (PixelMatrix m, Box[] marks) = List(MatrixBuilder.White);

        Assert.Null(ScrollTracks.Read(m, Bounds, Border, White, marks));
    }

    [Fact]
    public void Without_scrollbar_marks_there_is_no_track()
    {
        (PixelMatrix m, _) = List(Pale, arrows: false);

        Assert.Null(ScrollTracks.Read(m, Bounds, Border, White, []));
    }

    [Fact]
    public void A_column_wider_than_a_quarter_of_the_list_is_no_track()
    {
        (PixelMatrix m, Box[] marks) = List(Pale, trackWidth: 100);   // 100 px of 294: a panel of the list, not its scrollbar

        Assert.Null(ScrollTracks.Read(m, Bounds, Border, White, marks));
    }

    [Fact]
    public void A_list_off_the_image_has_no_track()
    {
        (PixelMatrix m, Box[] marks) = List(Pale);

        Assert.Null(ScrollTracks.Read(m, new Box(200, 20, 300, 160), Border, White, marks));
    }
}
