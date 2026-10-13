using Cssimg.Core.Pixels;
using Uxc.Core.Geometry;

namespace Uxc.Golden.Tests.Goldens;

/// <summary>Pixel assertions shared by the synthetic-golden tests: measured boxes must agree with the committed mock-up.</summary>
internal static class GoldenPixels
{
    /// <summary>An opaque colour from <c>RRGGBB</c>.</summary>
    public static Rgba Hex(string rrggbb) =>
        new(Convert.ToByte(rrggbb[..2], 16), Convert.ToByte(rrggbb[2..4], 16), Convert.ToByte(rrggbb[4..], 16), 255);

    /// <summary>
    /// Asserts that <paramref name="box"/> is the exact ink bounds on <paramref name="background"/>: each of its four edges
    /// touches ink, and the one-pixel ring around it is all background.
    /// </summary>
    public static void AssertTightInk(PixelMatrix m, Box box, Rgba background, string what)
    {
        bool Ink(int x, int y) => m[x, y] != background;
        Assert.True(Enumerable.Range(box.X, box.Width).Any(x => Ink(x, box.Y)), $"{what}: top edge has no ink");
        Assert.True(Enumerable.Range(box.X, box.Width).Any(x => Ink(x, box.MaxY)), $"{what}: bottom edge has no ink");
        Assert.True(Enumerable.Range(box.Y, box.Height).Any(y => Ink(box.X, y)), $"{what}: left edge has no ink");
        Assert.True(Enumerable.Range(box.Y, box.Height).Any(y => Ink(box.MaxX, y)), $"{what}: right edge has no ink");
        for (int x = box.X - 1; x <= box.Right; x++)
        {
            Assert.False(Ink(x, box.Y - 1) || Ink(x, box.Bottom), $"{what}: ink outside the box at x={x}");
        }

        for (int y = box.Y - 1; y <= box.Bottom; y++)
        {
            Assert.False(Ink(box.X - 1, y) || Ink(box.Right, y), $"{what}: ink outside the box at y={y}");
        }
    }

    /// <summary>
    /// Asserts that <paramref name="box"/>'s outermost row and column at mid-side are <paramref name="edge"/> (or, when
    /// null, simply not <paramref name="outside"/>), and the pixels just outside are <paramref name="outside"/>.
    /// </summary>
    public static void AssertEdges(PixelMatrix m, Box box, Rgba? edge, Rgba outside, string what)
    {
        int cx = box.X + (box.Width / 2), cy = box.Y + (box.Height / 2);
        foreach ((int x, int y, int ox, int oy) in new[] { (cx, box.Y, cx, box.Y - 1), (cx, box.MaxY, cx, box.Bottom), (box.X, cy, box.X - 1, cy), (box.MaxX, cy, box.Right, cy) })
        {
            Assert.True(edge is Rgba e ? m[x, y] == e : m[x, y] != outside, $"{what}: ({x}, {y}) is {m[x, y]}, not its edge");
            Assert.True(m[ox, oy] == outside, $"{what}: ({ox}, {oy}) just outside is {m[ox, oy]}, expected {outside}");
        }
    }
}
