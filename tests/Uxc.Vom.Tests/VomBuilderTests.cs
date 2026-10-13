using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Testing.Builders;

namespace Uxc.Vom.Tests;

// VomBuilder portion of tasks.md T038 (written first, for T035): nested containment, overlap, z-order.
public sealed class VomBuilderTests
{
    private static readonly Rgba White = MatrixBuilder.White;
    private static readonly Rgba Orange = MatrixBuilder.Hex("#FF6500");
    private static readonly Rgba Navy = MatrixBuilder.Hex("#1B1B34");
    private static readonly Rgba Grey = MatrixBuilder.Hex("#CECECE");

    private static Vom Build(PixelMatrix m)
    {
        PrimitiveDetection detection = new PrimitiveDetector(new SegmentationConfig()).Detect(m, new RegionLedger());
        return new VomBuilder().Build(detection, scaleFactor: 1);
    }

    private static VomElement At(Vom vom, int x, int y) =>
        vom.Elements.Where(e => e.Bounds.Contains(x, y)).OrderBy(e => e.Bounds.Area).ThenBy(e => e.Id).First();

    // A grey card holding a bordered input with a word in it, plus a label beside the card.
    private static PixelMatrix Form()
    {
        MatrixBuilder b = new(260, 120, White);
        b.Fill(10, 10, 160, 90, Grey);                                       // card
        b.Fill(20, 30, 140, 40, White).Border(20, 30, 140, 40, Orange, 2);   // input inside the card
        b.Fill(30, 42, 2, 14, Navy).Fill(35, 46, 7, 2, Navy).Fill(35, 46, 2, 10, Navy).Fill(40, 46, 2, 10, Navy);   // "ln" in the input
        b.Fill(190, 20, 2, 14, Navy).Fill(195, 24, 7, 2, Navy).Fill(195, 24, 2, 10, Navy).Fill(200, 24, 2, 10, Navy); // "ln" beside the card
        return b.Build();
    }

    [Fact]
    public void Containment_is_nested_page_card_input_text()
    {
        Vom vom = Build(Form());

        VomElement page = vom.Root;
        VomElement card = At(vom, 12, 12);
        VomElement input = vom.Elements.Single(e => e.Border is not null);
        VomElement inner = At(vom, 31, 50);
        VomElement outer = At(vom, 191, 30);

        Assert.Equal(new Box(0, 0, 260, 120), page.Bounds);
        Assert.Null(page.ParentId);
        Assert.Equal(page.Id, card.ParentId);
        Assert.Equal(card.Id, input.ParentId);
        Assert.Equal(PrimitiveType.TextRegion, inner.PrimitiveType);
        Assert.Equal(input.Id, inner.ParentId);
        Assert.Equal(page.Id, outer.ParentId);   // beside the card, not in it
        Assert.Contains(input.Id, card.ChildIds);
        Assert.Contains(inner.Id, input.ForegroundRegions);
    }

    [Fact]
    public void Siblings_are_ordered_by_y_then_x_and_exclude_self()
    {
        Vom vom = Build(Form());

        VomElement page = vom.Root;
        Assert.Equal(
            page.ChildIds.OrderBy(id => vom[id].Bounds.Y).ThenBy(id => vom[id].Bounds.X),
            page.ChildIds);
        foreach (ElementId child in page.ChildIds)
        {
            Assert.Equal(page.ChildIds.Where(id => id != child), vom[child].SiblingIds);
        }
    }

    [Fact]
    public void Pixel_set_enclosure_keeps_a_dot_outside_a_circle_out_of_it()
    {
        // The dot lies inside the circle's bounding box (its corner) but outside the circle itself.
        PixelMatrix m = new MatrixBuilder(80, 80, White).Ellipse(10, 10, 50, 50, Orange).Fill(12, 12, 3, 3, Navy).Build();

        Vom vom = Build(m);

        VomElement dot = At(vom, 13, 13);
        Assert.Equal(vom.Root.Id, dot.ParentId);
    }

    [Fact]
    public void Overlapping_boxes_are_recorded_and_the_one_on_top_has_the_higher_z_order()
    {
        // The navy box is painted over the orange one (both larger than glyph scale, so they stay structural).
        PixelMatrix m = new MatrixBuilder(200, 120, White).Fill(10, 10, 100, 60, Orange).Fill(60, 40, 100, 60, Navy).Build();

        Vom vom = Build(m);

        VomElement under = At(vom, 15, 15);
        VomElement over = At(vom, 150, 90);
        Assert.Contains(over.Id, under.Overlaps);
        Assert.Contains(under.Id, over.Overlaps);
        Assert.Equal(vom.Root.Id, under.ParentId);
        Assert.Equal(vom.Root.Id, over.ParentId);
        Assert.True(over.ZOrder > under.ZOrder);
    }

    [Fact]
    public void A_shadowed_element_is_raised_above_the_siblings_it_overlaps()
    {
        // A card with a soft shadow overlapping a grey panel: the shadow says it floats above it.
        MatrixBuilder b = new(160, 120, White);
        b.Fill(10, 10, 70, 70, Grey);
        for (int k = 6; k >= 1; k--)
        {
            byte v = (byte)(255 - ((7 - k) * 6));
            b.Fill(60 - Math.Max(0, k - 2), 40 - Math.Max(0, k - 4), 60 + (2 * Math.Max(0, k - 2)), 40 + Math.Max(0, k - 4) + k, new Rgba(v, v, v, 255));
        }

        b.Fill(60, 40, 60, 40, Orange);
        Vom vom = Build(b.Build());

        VomElement card = At(vom, 100, 60);
        VomElement panel = At(vom, 15, 15);
        Assert.NotEmpty(card.Shadow);
        Assert.Contains(panel.Id, card.Overlaps);
        Assert.True(card.ZOrder > panel.ZOrder);
    }

    [Fact]
    public void When_occlusion_cannot_decide_the_shadow_raises_an_element()
    {
        // Two 80 px circles whose bounding boxes meet only in a corner square that lies outside both circles, so
        // neither owns a pixel of the overlap. The top-left circle has a soft drop shadow; by (y, x) alone it would
        // paint first, but the shadow says it floats.
        // The shadow is painted as a browser paints box-shadow: a smooth falloff with distance from the shape, offset
        // 3 px down (blur ≈ 8 px, darkest 22 % at the edge), so it chains into the page and is read from raw pixels.
        MatrixBuilder b = new(200, 200, White);
        b.Paint((x, y) =>
        {
            double d = Math.Sqrt(Math.Pow(x + 0.5 - 60, 2) + Math.Pow(y + 0.5 - 63, 2)) - 40;
            double alpha = d <= 0 ? 0.22 : 0.22 * Math.Exp(-(d * d) / 18.0);
            byte v = (byte)Math.Round(255 * (1 - alpha));
            return new Rgba(v, v, v, 255);
        });
        b.Ellipse(20, 20, 80, 80, Orange);
        b.Ellipse(92, 92, 80, 80, Navy);
        Vom vom = Build(b.Build());

        VomElement floating = At(vom, 60, 60), plain = At(vom, 132, 132);
        Assert.Equal(PrimitiveType.Circle, floating.PrimitiveType);
        Assert.NotEmpty(floating.Shadow);
        Assert.Empty(plain.Shadow);
        Assert.Contains(plain.Id, floating.Overlaps);
        Assert.True(floating.ZOrder > plain.ZOrder, $"shadowed z={floating.ZOrder}, plain z={plain.ZOrder}");
    }

    [Fact]
    public void Children_paint_above_their_parent_and_z_orders_are_a_permutation()
    {
        Vom vom = Build(Form());

        Assert.All(vom.Elements.Where(e => e.ParentId is not null), e => Assert.True(e.ZOrder > vom[e.ParentId!.Value].ZOrder));
        Assert.Equal(Enumerable.Range(0, vom.Elements.Count), vom.Elements.Select(e => e.ZOrder).Order());
    }

    [Fact]
    public void Primitive_ids_sources_and_digests_are_kept()
    {
        PixelMatrix m = Form();
        PrimitiveDetection detection = new PrimitiveDetector(new SegmentationConfig()).Detect(m, new RegionLedger());

        Vom vom = new VomBuilder().Build(detection, 1);

        Assert.Equal(detection.Primitives.Select(p => p.Id), vom.Elements.Select(e => e.Id));
        Assert.Equal(detection.Primitives.Select(p => p.PixelSetDigest), vom.Elements.Select(e => e.PixelSetDigest));
        Assert.Equal(detection.Primitives.Select(p => string.Join(",", p.SourceRegions)), vom.Elements.Select(e => string.Join(",", e.SourceRegions)));
        Assert.All(vom.Elements, e => Assert.Equal(BoundaryKind.Explicit, e.BoundaryKind));
    }

    [Fact]
    public void An_inferred_element_gets_the_next_id_adopts_what_it_encloses_and_is_latent()
    {
        Vom vom = Build(Form());
        VomElement outer = At(vom, 191, 30);
        Confidence confidence = new(0.82, ConfidenceState.Probable);

        Vom with = new VomBuilder().AddInferred(vom, new InferredElement(PrimitiveType.RoundedRectangle, new Box(180, 12, 40, 30), null, confidence));

        VomElement latent = with.Elements[^1];
        Assert.Equal(new ElementId(IdStage.Vom, vom.Elements.Count), latent.Id);
        Assert.Equal(BoundaryKind.Latent, latent.BoundaryKind);
        Assert.Equal(confidence, latent.Confidence);
        Assert.Empty(latent.SourceRegions);
        Assert.Equal(with.Root.Id, latent.ParentId);
        Assert.Equal(latent.Id, with[outer.Id].ParentId);   // the text it encloses is re-parented
        Assert.Equal(vom.Elements.Count + 1, with.Elements.Count);
        Assert.Equal(vom.Root.Id, vom[outer.Id].ParentId);   // the original VOM is unchanged
    }

    [Fact]
    public void Building_is_deterministic()
    {
        PixelMatrix m = Form();

        Vom a = Build(m), b = Build(m);

        Assert.Equal(
            a.Elements.Select(e => (e.Id, e.ParentId, string.Join(",", e.ChildIds), e.ZOrder, string.Join(",", e.Overlaps))),
            b.Elements.Select(e => (e.Id, e.ParentId, string.Join(",", e.ChildIds), e.ZOrder, string.Join(",", e.Overlaps))));
    }
}
