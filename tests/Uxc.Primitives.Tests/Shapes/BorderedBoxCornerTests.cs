using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Primitives.Shapes;
using Uxc.Testing.Builders;

namespace Uxc.Primitives.Tests.Shapes;

/// <summary>
/// The corners of a bordered box (tasks.md T167 follow-up): a one-pixel ring around a large card fits no shape of its own, so
/// the radius is measured on ring and interior together, from the outer edge in; the content inside does not count. Before,
/// such cards came out with square corners, and the stat cards' 12 px radius never became a design token.
/// </summary>
public sealed class BorderedBoxCornerTests
{
    private static readonly Rgba Page = MatrixBuilder.Hex("#F4F6F8"), Border = MatrixBuilder.Hex("#DEE2E6"), Ink = MatrixBuilder.Hex("#212529");

    [Theory]
    [InlineData(12)]
    [InlineData(8)]
    public void A_large_card_with_a_thin_border_keeps_its_corner_radius(int radius)
    {
        MatrixBuilder b = new(460, 200, Page);
        b.RoundedRect(20, 20, 384, 152, radius, MatrixBuilder.White).RoundedOutline(20, 20, 384, 152, radius, 1, Border);
        b.Fill(44, 44, 120, 14, Ink).Fill(44, 76, 200, 28, Ink);   // content inside, near the corner
        PixelMatrix m = b.Build();

        VisualPrimitive card = new PrimitiveDetector(new SegmentationConfig()).Detect(m, new RegionLedger()).Primitives
            .Single(p => p.Bounds.IoU(new Box(20, 20, 384, 152)) >= 0.95);

        Assert.Equal(PrimitiveType.RoundedRectangle, card.PrimitiveType);
        Assert.NotNull(card.Border);
        Assert.All(card.Radius.All, r => Assert.InRange(r, radius - 0.5, radius + 0.5));
    }
}
