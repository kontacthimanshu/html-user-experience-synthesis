using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Shapes;
using Uxc.Testing.Builders;

namespace Uxc.Primitives.Tests;

// The rule test matrix applied to the primitive stage (tasks.md T034, Conventions): one control box per style, at
// every combination of scale, border, radius, palette and fill-equals-parent (64 cases).
public sealed class RuleMatrixPrimitiveTests
{
    private const int X = 20, Y = 20, W = 160, H = 40;

    public static TheoryData<MatrixStyle> Styles() => [.. MatrixStyle.All()];

    private static (PrimitiveDetection Detection, Box Expected) Run(MatrixStyle style)
    {
        var m = MatrixBuilder.For(style, 200, 80).Box(style, X, Y, W, H).Build();
        RegionLedger ledger = new();
        PrimitiveDetection detection = new PrimitiveDetector(new SegmentationConfig(), style.Scale).Detect(m, ledger);
        ledger.AssertComplete("primitives");
        return (detection, new Box(X * style.Scale, Y * style.Scale, W * style.Scale, H * style.Scale));
    }

    private static bool Near(Box a, Box b) =>
        Math.Abs(a.X - b.X) <= 1 && Math.Abs(a.Y - b.Y) <= 1 && Math.Abs(a.Right - b.Right) <= 1 && Math.Abs(a.Bottom - b.Bottom) <= 1;

    private static Color ToColor(Cssimg.Core.Pixels.Rgba c) => new(c.R, c.G, c.B, c.A);

    [Theory]
    [MemberData(nameof(Styles))]
    public void A_visible_box_is_one_primitive_with_its_geometry_and_style(MatrixStyle style)
    {
        if (!style.Bordered && style.FillEqualsParent)
        {
            return;   // nothing visible to detect; covered by the next test
        }

        (PrimitiveDetection detection, Box expected) = Run(style);

        VisualPrimitive? box = detection.Primitives.FirstOrDefault(p => Near(p.Bounds, expected));
        Assert.True(box is not null, $"{style}: no primitive within ±1 px of {expected}: {string.Join("; ", detection.Primitives.Select(p => $"{p.PrimitiveType} {p.Bounds}"))}");

        double radius = style.RadiusPx(H);
        Assert.Equal(radius == 0 ? PrimitiveType.Rectangle : PrimitiveType.RoundedRectangle, box.PrimitiveType);
        Assert.All(box.Radius.All, r => Assert.InRange(r, radius - 1 - (0.1 * radius), radius + 1 + (0.1 * radius)));
        Assert.True(DeltaE.Ciede2000(box.Fill!.Value, ToColor(style.Fill)) <= 2.0, $"{style}: fill {box.Fill}");

        if (style.Bordered)
        {
            Assert.NotNull(box.Border);
            Assert.True(DeltaE.Ciede2000(box.Border.Color, ToColor(style.BorderColor)) <= 2.0, $"{style}: border {box.Border.Color}");
            Assert.Equal(new Sides(style.Scale, style.Scale, style.Scale, style.Scale), box.Border.Widths);
            Assert.Equal(style.FillEqualsParent, DeltaE.Ciede2000(box.Fill.Value, ToColor(style.Page)) <= 2.0);
        }
        else
        {
            Assert.Null(box.Border);
            Assert.Contains(EdgeKind.Contrast, box.Edges.Kinds);
        }
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void A_borderless_box_filled_like_its_parent_leaves_only_the_page(MatrixStyle style)
    {
        if (style.Bordered || !style.FillEqualsParent)
        {
            return;
        }

        // Nothing in the pixels separates it: the white-on-white case that latent-boundary inference (R-006) handles.
        (PrimitiveDetection detection, _) = Run(style);

        Assert.Single(detection.Primitives);
    }
}
