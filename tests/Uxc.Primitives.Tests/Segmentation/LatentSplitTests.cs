using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Ledger;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Segmentation;
using Uxc.Primitives.Shapes;
using Uxc.Testing.Builders;
using static Uxc.Primitives.Tests.Background.BackgroundClassifierTests;

namespace Uxc.Primitives.Tests.Segmentation;

// Splitting along latent separators (tasks.md T106; constitution § Background Recognition: nested white regions MUST remain
// detectable). A white panel chained into the white page through its soft shadow, a panel nested in it, and a white field
// chained in through a ΔE00 1.6 border are cut out of the page component once the background classification (T105) finds
// them: each becomes a primitive of its own with its box, the field keeps its faint border, and the ledger records every
// new part as split from the page with the reason, besides the merges computed on the split result.
public sealed class LatentSplitTests
{
    public static TheoryData<int> Scales => [1, 2];

    private static (PrimitiveDetection Detection, RegionLedger Ledger) Detect(PixelMatrix m, int scale)
    {
        RegionLedger ledger = new();
        return (new PrimitiveDetector(new SegmentationConfig(), scale).Detect(m, ledger), ledger);
    }

    private static VisualPrimitive Exactly(PrimitiveDetection d, Box box) => Assert.Single(d.Primitives, p => p.Bounds == box);

    [Theory]
    [MemberData(nameof(Scales))]
    public void Nested_white_panels_become_primitives_of_their_own_with_their_shadows(int s)
    {
        (PrimitiveDetection d, _) = Detect(Panels(s), s);
        VisualPrimitive page = Exactly(d, new Box(0, 0, 400 * s, 300 * s));
        VisualPrimitive outer = Exactly(d, B(s, 40, 30, 320, 240)), inner = Exactly(d, B(s, 200, 80, 140, 120));

        Assert.Equal(3, new[] { page.Id, outer.Id, inner.Id }.Distinct().Count());
        Assert.NotEmpty(outer.Shadow);
        Assert.NotEmpty(inner.Shadow);
        Assert.NotEqual(d.Regions.RegionAt(100 * s, 200 * s).Id, d.Regions.RegionAt(2, 2).Id);   // no longer the page's pixels
        Assert.NotEqual(d.Regions.RegionAt(300 * s, 180 * s).Id, d.Regions.RegionAt(100 * s, 200 * s).Id);
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void A_field_bordered_within_the_tolerance_keeps_its_faint_border(int s)
    {
        (PrimitiveDetection d, _) = Detect(Panels(s), s);
        VisualPrimitive field = Exactly(d, B(s, 60, 140, 120, 30));

        Assert.Equal(PrimitiveType.Rectangle, field.PrimitiveType);
        Assert.NotNull(field.Border);
        Assert.Equal(new Uxc.Core.Colors.Color(Faint.R, Faint.G, Faint.B), field.Border!.Color);
        Assert.Equal(new Sides(s, s, s, s), field.Border.Widths);
        Assert.Equal(2, field.SourceRegions.Count);   // its interior and its ring
        Assert.True(d.Regions.IsSeparator(field.Border.RingId));
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Every_new_part_is_recorded_as_split_from_the_page_with_its_reason(int s)
    {
        (PrimitiveDetection d, RegionLedger ledger) = Detect(Panels(s), s);
        ElementId page = d.Regions.RegionAt(2, 2).Id;
        LedgerEntry[] splits = [.. ledger.Entries.Where(e => e.Disposition == Disposition.Split)];

        Assert.Equal(4, splits.Length);   // the two panels, the field's interior and its ring
        Assert.All(splits, e => Assert.Equal(page, e.TargetId));
        Assert.All(splits, e => Assert.Contains("nested equal-fill structure", e.Reason));
        Assert.Contains(splits, e => e.Reason!.StartsWith("the faint border of ", StringComparison.Ordinal));
        Assert.All(splits, e => Assert.Contains(ledger.Entries, r => r.RegionId == e.RegionId && r.Disposition != Disposition.Split));   // then accounted for
        ledger.AssertComplete("primitives");
    }

    [Fact]
    public void Nothing_is_split_without_nested_structures_and_the_first_pass_merges_are_kept()
    {
        PixelMatrix m = new MatrixBuilder(200, 120, MatrixBuilder.White).RoundedOutline(20, 20, 120, 40, 8, 2, MatrixBuilder.Hex("#FF6500")).Build();
        (PrimitiveDetection d, RegionLedger ledger) = Detect(m, 1);

        Assert.DoesNotContain(ledger.Entries, e => e.Disposition == Disposition.Split);
        Assert.Contains(ledger.Entries, e => e.Disposition == Disposition.Merged);   // the rounded corners' anti-aliasing
        Assert.All(d.Regions.Regions, r => Assert.False(d.Regions.IsSeparator(r.Id)));
        ledger.AssertComplete("primitives");
    }

    [Fact]
    public void The_split_is_deterministic()
    {
        PixelMatrix m = Panels(1);
        (PrimitiveDetection a, RegionLedger la) = Detect(m, 1);
        (PrimitiveDetection b, RegionLedger lb) = Detect(m, 1);

        Assert.Equal(la.Entries, lb.Entries);
        Assert.Equal(a.Primitives.Select(p => (p.Id, p.Bounds, p.PixelSetDigest)), b.Primitives.Select(p => (p.Id, p.Bounds, p.PixelSetDigest)));
    }

    [Fact]
    public void Split_keeps_every_pixel_and_appends_the_new_ids()
    {
        // A white page with a white box inside it marked only by a 1 px faint border: one component before the split.
        PixelMatrix m = new MatrixBuilder(60, 40, MatrixBuilder.White).Border(10, 10, 30, 20, Faint).Build();
        RegionLedger ledger = new();
        SegmentationResult before = new ToleranceSegmenter(2).Segment(m, ledger);
        Assert.Single(before.Components);

        SegmentationResult after = ToleranceSegmenter.Split(m, before, [new LatentCut(before.Components[0].Id, new Box(10, 10, 30, 20), 1, "a test structure")], ledger, "primitives");

        Assert.Equal(3, after.Components.Count);   // the page, the box's interior, its ring
        Assert.Equal(60 * 40, after.Components.Sum(c => c.PixelCount));
        Assert.Equal(new ElementId(IdStage.Px, 0), after.ComponentAt(0, 0).Id);   // the page keeps its id
        Assert.Equal(new Box(11, 11, 28, 18), after.ComponentAt(20, 20).Bounds);
        Assert.Equal(new Box(10, 10, 30, 20), after.ComponentAt(10, 10).Bounds);
        Assert.Equal([new ElementId(IdStage.Px, 1), new ElementId(IdStage.Px, 2)], after.Components.Skip(1).Select(c => c.Id));
        Assert.Equal([after.ComponentAt(10, 10).Id], after.Separators);
        for (int i = 0; i < after.Components.Count; i++)
        {
            Assert.All(after.Components[i].Runs, r => Assert.Equal(i, after.ComponentAt(r.X, r.Y).Id.Ordinal));
        }

        Assert.Equal(2, ledger.Entries.Count(e => e.Disposition == Disposition.Split && e.TargetId == new ElementId(IdStage.Px, 0)));
    }
}
