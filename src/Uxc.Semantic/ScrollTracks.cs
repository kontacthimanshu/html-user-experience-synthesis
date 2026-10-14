using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Primitives.Boundaries;
using Uxc.Semantic.Model;

namespace Uxc.Semantic;

/// <summary>
/// A list box's scrollbar track, read from the pixels (<see cref="SemanticControl.Track"/>): a column of one colour at the inner
/// right edge, too close to the list's fill (#FCFCFC on white) to be a region of its own, so generation paints it from here.
/// </summary>
public static class ScrollTracks
{
    /// <summary>
    /// The track of the list box at <paramref name="bounds"/>: the column at its inner right edge (inside
    /// <paramref name="border"/>) holding one colour, other than <paramref name="fill"/>, on the rows a quarter, half and three
    /// quarters down, at least 4 px and at most a quarter of the inner width wide; its height where that colour runs, on a
    /// column of it left of the <paramref name="marks"/> (the scrollbar's arrows and thumb). Null without marks or such a column.
    /// </summary>
    public static ScrollTrack? Read(PixelMatrix matrix, Box bounds, Sides border, Color fill, IReadOnlyList<Box> marks)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(marks);
        Box inner = new((int)(bounds.X + border.Left), (int)(bounds.Y + border.Top),
            (int)(bounds.Width - border.Left - border.Right), (int)(bounds.Height - border.Top - border.Bottom));
        if (marks.Count == 0 || inner.Width < 8 || inner.Height < 8 || inner.X < 0 || inner.Y < 0 || inner.Right > matrix.Width || inner.Bottom > matrix.Height)
        {
            return null;
        }

        int[] rows = [inner.Y + (inner.Height / 4), inner.Y + (inner.Height / 2), inner.Y + (3 * inner.Height / 4)];
        Rgba colour = matrix[inner.Right - 1, rows[0]];
        bool Track(int x, int y) => matrix[x, y] is var p && p.R == colour.R && p.G == colour.G && p.B == colour.B;
        if ((colour.R, colour.G, colour.B) == (fill.R, fill.G, fill.B) || !rows.All(y => Track(inner.Right - 1, y)))
        {
            return null;
        }

        int left = inner.Right - 1;
        while (left > inner.X && rows.All(y => Track(left - 1, y)))
        {
            left--;
        }

        int width = inner.Right - left;
        int clear = Math.Min(left + 1, marks.Min(m => m.X) - 1);   // a column of track beside the marks
        if (width < 4 || width > inner.Width / 4 || clear < left)
        {
            return null;
        }

        int top = rows[1], bottom = rows[1];
        while (top > inner.Y && Track(clear, top - 1))
        {
            top--;
        }

        while (bottom < inner.Bottom - 1 && Track(clear, bottom + 1))
        {
            bottom++;
        }

        return new ScrollTrack(new Box(left, top, width, bottom - top + 1), new Color(colour.R, colour.G, colour.B));
    }
}
