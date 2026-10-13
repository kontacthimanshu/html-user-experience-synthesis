using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Ledger;
using Uxc.Primitives.Background;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Content;
using Uxc.Primitives.Segmentation;
using Uxc.Testing.Builders;

namespace Uxc.Primitives.Tests.Background;

// BackgroundClassifier (tasks.md T105; constitution § Background Recognition; FR-040–FR-042), at 1× and 2×: large uniform
// regions are classified page background, container background, control interior or empty region; only the first two are
// suppressed, each with its reason; and the white page does not swallow the white panels and fields nested in it, which are
// reported as equal-fill structures with the latent separator that tells them apart (a soft shadow, a ΔE00 1.6 border).
public sealed class BackgroundClassifierTests
{
    private static readonly Rgba White = MatrixBuilder.White;
    internal static readonly Rgba Ink = MatrixBuilder.Hex("#212529");
    internal static readonly Rgba Faint = MatrixBuilder.Hex("#F7F7F7");   // ΔE00 1.6 from white: within the tolerance
    private static readonly Rgba Card = MatrixBuilder.Hex("#F1F3F5");
    private static readonly Rgba Grey = MatrixBuilder.Hex("#E9ECEF");
    private static readonly Rgba Edge = MatrixBuilder.Hex("#ADB5BD");
    private static readonly Rgba Blue = MatrixBuilder.Hex("#0D6EFD");

    // A soft drop shadow offset down, as Chrome renders `0 2px 8px rgba(0,0,0,.1)` (lightest first, from the low-contrast golden).
    private static readonly byte[] SideRamp = [254, 253, 252, 250, 248, 246, 244];
    private static readonly byte[] TopRamp = [254, 253, 252, 250, 248];
    private static readonly byte[] BottomRamp = [254, 253, 252, 250, 248, 246, 244, 241, 239];

    public static TheoryData<int> Scales => [1, 2];

    private static (PrimitiveDetection Detection, RegionLedger Ledger) Detect(PixelMatrix m, int scale)
    {
        RegionLedger ledger = new();
        return (new PrimitiveDetector(new SegmentationConfig(), scale).Detect(m, ledger), ledger);
    }

    // The classification before any split (T106 splits the region along the structures it reports): the first pass.
    private static (RegionMap Map, IReadOnlyList<BackgroundClassification> Backgrounds) FirstPass(PixelMatrix m, int scale)
    {
        RegionLedger ledger = new();
        SegmentationConfig config = new();
        SegmentationResult segments = new ToleranceSegmenter(config.DeltaE00Tolerance).Segment(m, ledger);
        RegionMap map = new AntiAliasResolver(config).Resolve(m, segments, ledger);
        IReadOnlyList<BoundaryAnalysis> boundaries = new BoundaryAnalyzer(config).Analyze(m, map);
        ContentClassification content = new ContentClassifier(config, scale).Classify(m, map, boundaries);
        return (map, new BackgroundClassifier(config, scale).Classify(m, map, boundaries, content));
    }

    private static BackgroundClassification At((RegionMap Map, IReadOnlyList<BackgroundClassification> Backgrounds) pass, int x, int y) =>
        pass.Backgrounds.Single(c => c.RegionId == pass.Map.RegionAt(x, y).Id);

    internal static Box B(int s, int x, int y, int w, int h) => new(x * s, y * s, w * s, h * s);

    // A white box on white told apart only by its shadow, in CSS px at scale `s`.
    internal static void Shadowed(MatrixBuilder b, int s, int x, int y, int w, int h)
    {
        Box box = B(s, x, y, w, h);
        int side = SideRamp.Length * s, top = TopRamp.Length * s, bottom = BottomRamp.Length * s;
        static byte Ramp(byte[] ramp, int s, int d) => ramp[ramp.Length - 1 - ((d - 1) / s)];   // d ≥ 1 px from the box
        for (int py = box.Y - top; py < box.Bottom + bottom; py++)
        {
            for (int px = box.X - side; px < box.Right + side; px++)
            {
                if (box.Contains(px, py) || px < 0 || py < 0 || px >= b.Width || py >= b.Height)
                {
                    continue;
                }

                int dx = px < box.X ? box.X - px : px >= box.Right ? px - box.Right + 1 : 0;
                int dy = py < box.Y ? box.Y - py : py >= box.Bottom ? py - box.Bottom + 1 : 0;
                byte vx = dx == 0 ? (byte)0 : Ramp(SideRamp, s, dx);
                byte vy = dy == 0 ? (byte)0 : Ramp(py < box.Y ? TopRamp : BottomRamp, s, dy);
                byte v = Math.Max(vx, vy);   // corners fade with the lighter of the two ramps
                b.Pixel(px, py, new Rgba(v, v, v, 255));
            }
        }

        b.Fill(box.X, box.Y, box.Width, box.Height, White);
    }

    // A white page holding a shadowed white panel that holds a second, nested one and a white field bordered at ΔE00 1.6.
    internal static PixelMatrix Panels(int s)
    {
        MatrixBuilder b = new(400 * s, 300 * s, White);
        Shadowed(b, s, 40, 30, 320, 240);
        b.Fill(60 * s, 60 * s, 100 * s, 12 * s, Ink).Fill(60 * s, 90 * s, 100 * s, 12 * s, Ink);
        Shadowed(b, s, 200, 80, 140, 120);
        b.Fill(215 * s, 100 * s, 60 * s, 10 * s, Ink).Fill(215 * s, 120 * s, 60 * s, 10 * s, Ink);
        b.Border(60 * s, 140 * s, 120 * s, 30 * s, Faint, s).Fill(70 * s, 150 * s, 40 * s, 10 * s, Ink);
        return b.Build();
    }

    // A white page holding a grey card (a heading-like bar, a bordered empty input, a blue button with a label) and, apart,
    // a large empty grey rectangle.
    private static PixelMatrix Cards(int s) =>
        new MatrixBuilder(400 * s, 300 * s, White)
            .Fill(40 * s, 30 * s, 320 * s, 170 * s, Card)
            .Fill(60 * s, 50 * s, 120 * s, 14 * s, Ink)
            .Fill(60 * s, 80 * s, 200 * s, 32 * s, White).Border(60 * s, 80 * s, 200 * s, 32 * s, Edge, s)
            .Fill(60 * s, 130 * s, 120 * s, 36 * s, Blue).Fill(100 * s, 143 * s, 40 * s, 10 * s, White)
            .Fill(40 * s, 220 * s, 320 * s, 60 * s, Grey)
            .Build();

    private static BackgroundClassification At(PrimitiveDetection d, int x, int y) =>
        d.Backgrounds.Single(c => c.RegionId == d.Regions.RegionAt(x, y).Id);

    [Theory]
    [MemberData(nameof(Scales))]
    public void The_page_is_a_background_and_is_suppressed_with_its_reason(int s)
    {
        (PrimitiveDetection d, RegionLedger ledger) = Detect(Cards(s), s);
        BackgroundClassification page = At(d, 2, 2);

        Assert.Equal(BackgroundRole.PageBackground, page.Role);
        LedgerEntry entry = ledger.Entries.Last(e => e.RegionId == page.RegionId);
        Assert.Equal(Disposition.SuppressedBackground, entry.Disposition);
        Assert.Equal(page.Reason, entry.Reason);
        Assert.StartsWith("page-background: ", entry.Reason);
        Assert.Contains(d.Primitives, p => p.SourceRegions.Contains(page.RegionId));   // the page keeps its primitive (the VOM root)
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void A_padded_card_holding_several_things_is_a_container_background(int s)
    {
        (PrimitiveDetection d, RegionLedger ledger) = Detect(Cards(s), s);
        BackgroundClassification card = At(d, 50 * s, 40 * s);

        Assert.Equal(BackgroundRole.ContainerBackground, card.Role);
        Assert.StartsWith("container-background: holds 3 items", card.Reason);
        Assert.Equal(Disposition.SuppressedBackground, ledger.CurrentDisposition(card.RegionId));
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Control_interiors_and_empty_regions_are_classified_but_never_suppressed(int s)
    {
        (PrimitiveDetection d, RegionLedger ledger) = Detect(Cards(s), s);
        BackgroundClassification input = At(d, 150 * s, 95 * s), button = At(d, 70 * s, 140 * s), empty = At(d, 200 * s, 250 * s);

        Assert.Equal(BackgroundRole.ControlInterior, input.Role);    // bordered, control-sized, holding nothing
        Assert.Equal(BackgroundRole.ControlInterior, button.Role);   // control-sized, holding its label
        Assert.Equal(BackgroundRole.EmptyRegion, empty.Role);        // holding nothing, unbordered, alone: maybe a text area
        foreach (BackgroundClassification c in new[] { input, button, empty })
        {
            Assert.False(c.Suppressed);
            Assert.NotEqual(Disposition.SuppressedBackground, ledger.CurrentDisposition(c.RegionId));
        }

        // Exactly the page and the card are suppressed.
        Assert.Equal(2, ledger.Entries.Count(e => e.Disposition == Disposition.SuppressedBackground));
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void The_largest_white_region_does_not_swallow_the_white_structures_nested_in_it(int s)
    {
        var d = FirstPass(Panels(s), s);
        BackgroundClassification page = At(d, 2, 2);

        // The premise: segmentation chained the panels and the field into the page (one white region).
        Assert.Equal(page.RegionId, d.Map.RegionAt(100 * s, 200 * s).Id);   // inside the outer panel
        Assert.Equal(page.RegionId, d.Map.RegionAt(300 * s, 180 * s).Id);   // inside the nested one

        Assert.Equal(BackgroundRole.PageBackground, page.Role);
        Assert.Collection(page.Nested,
            outer => Assert.Equal((B(s, 40, 30, 320, 240), SeparatorKind.Shadow), (outer.Bounds, outer.Separator)),
            inner => Assert.Equal((B(s, 200, 80, 140, 120), SeparatorKind.Shadow), (inner.Bounds, inner.Separator)),
            field => Assert.Equal((B(s, 60, 140, 120, 30), SeparatorKind.FaintBorder), (field.Bounds, field.Separator)));
        Assert.Equal(4, page.Nested[1].Sides);
        Assert.Contains("3 nested equal-fill structures", page.Reason);
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Structures_hold_what_is_inside_them(int s)
    {
        NestedStructure[] nested = [.. At(FirstPass(Panels(s), s), 2, 2).Nested];

        Assert.Equal(5, nested[0].Items);   // the outer panel: its two bars, the field's bar, the nested panel's two bars
        Assert.Equal(2, nested[1].Items);
        Assert.Equal(1, nested[2].Items);
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void A_password_field_with_its_mask_dots_is_a_control_interior_not_a_container(int s)
    {
        MatrixBuilder b = new MatrixBuilder(400 * s, 200 * s, White).Fill(40 * s, 40 * s, 300 * s, 38 * s, White).Border(40 * s, 40 * s, 300 * s, 38 * s, Edge, s);
        for (int k = 0; k < 8; k++)
        {
            b.Fill((56 + (12 * k)) * s, 55 * s, 8 * s, 8 * s, Ink);   // eight identical dots: one run, one item
        }

        (PrimitiveDetection d, _) = Detect(b.Build(), s);
        Assert.Equal(BackgroundRole.ControlInterior, At(d, 300 * s, 50 * s).Role);
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void A_list_box_whose_scroll_marks_touch_its_edge_is_not_a_container(int s)
    {
        // Tall and bordered, holding rows and scroll marks 3 px from its right edge: no container padding.
        PixelMatrix m = new MatrixBuilder(400 * s, 260 * s, White)
            .Fill(40 * s, 40 * s, 300 * s, 160 * s, White).Border(40 * s, 40 * s, 300 * s, 160 * s, Edge, 3 * s)
            .Fill(56 * s, 60 * s, 120 * s, 12 * s, Ink).Fill(56 * s, 90 * s, 100 * s, 12 * s, Ink).Fill(56 * s, 120 * s, 140 * s, 12 * s, Ink)
            .Fill(322 * s, 46 * s, 12 * s, 10 * s, Ink).Fill(322 * s, 184 * s, 12 * s, 10 * s, Ink)
            .Build();
        (PrimitiveDetection d, RegionLedger ledger) = Detect(m, s);
        BackgroundClassification list = At(d, 250 * s, 160 * s);

        Assert.NotEqual(BackgroundRole.ContainerBackground, list.Role);
        Assert.NotEqual(Disposition.SuppressedBackground, ledger.CurrentDisposition(list.RegionId));
    }

    [Fact]
    public void A_page_mostly_covered_by_cards_is_still_the_page()
    {
        // Three cards cover 85 % of the page; the page shows all round the frame.
        PixelMatrix m = new MatrixBuilder(400, 300, White)
            .Fill(10, 10, 120, 280, Card).Fill(140, 10, 120, 280, Card).Fill(270, 10, 120, 280, Card)
            .Fill(30, 30, 60, 12, Ink).Fill(30, 60, 60, 12, Ink).Fill(160, 30, 60, 12, Ink).Fill(160, 60, 60, 12, Ink).Fill(290, 30, 60, 12, Ink).Fill(290, 60, 60, 12, Ink)
            .Build();
        (PrimitiveDetection d, _) = Detect(m, 1);

        Assert.Equal(BackgroundRole.PageBackground, At(d, 2, 2).Role);
        Assert.All(new[] { At(d, 20, 200), At(d, 150, 200), At(d, 280, 200) }, c => Assert.Equal(BackgroundRole.ContainerBackground, c.Role));
    }

    [Fact]
    public void A_shadowed_card_that_is_already_a_region_of_its_own_is_not_a_nested_structure()
    {
        // The card's fill (#CFE2FF) is far from the shadow's greys: segmentation keeps it apart; only its shadow fades into
        // the page.
        MatrixBuilder b = new(400, 300, White);
        Shadowed(b, 1, 40, 30, 320, 240);
        b.Fill(40, 30, 320, 240, MatrixBuilder.Hex("#CFE2FF")).Fill(60, 60, 100, 12, Ink).Fill(60, 90, 100, 12, Ink);
        var d = FirstPass(b.Build(), 1);

        Assert.NotEqual(d.Map.RegionAt(2, 2).Id, d.Map.RegionAt(200, 200).Id);   // the premise
        Assert.Empty(At(d, 2, 2).Nested);
    }

    [Fact]
    public void A_shadowed_box_holding_nothing_is_not_reported()
    {
        MatrixBuilder b = new(300, 200, White);
        Shadowed(b, 1, 40, 30, 200, 120);

        Assert.Empty(At(FirstPass(b.Build(), 1), 2, 2).Nested);
    }

    [Fact]
    public void Classification_is_deterministic()
    {
        PixelMatrix m = Panels(1);
        (PrimitiveDetection a, RegionLedger la) = Detect(m, 1);
        (PrimitiveDetection b, RegionLedger lb) = Detect(m, 1);

        Assert.Equal(a.Backgrounds.Select(c => (c.RegionId, c.Role, c.Reason)), b.Backgrounds.Select(c => (c.RegionId, c.Role, c.Reason)));
        Assert.Equal(a.Backgrounds.SelectMany(c => c.Nested), b.Backgrounds.SelectMany(c => c.Nested));
        Assert.Equal(la.Entries, lb.Entries);
    }
}
