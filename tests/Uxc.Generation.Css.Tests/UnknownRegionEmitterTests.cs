using Cssimg.Core.Pixels;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Semantic.Model;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Generation.Css.Tests;

// UnknownRegionEmitter (tasks.md T142; spec US8 scenario 2; FR-110–FR-113): an unknown region whose appearance CSS reproduces
// stays a CSS-only region; one it cannot (here a notched polygon) is cropped as a background layer, its recognised children
// masked out of the crop (they stay semantic and draw themselves) and its unrecognised parts covered by the crop.
public sealed class UnknownRegionEmitterTests
{
    private static readonly Confidence Sure = new(1, ConfidenceState.Confirmed);

    private static readonly Rgba Page = new(255, 255, 255, 255), Panel = new(0xF1, 0xFB, 0xF6, 255), Blue = new(0x0D, 0x6E, 0xFD, 255), Ink = new(0x21, 0x25, 0x29, 255);

    private sealed record Scene(PixelMatrix Matrix, Uxc.Vom.Vom Vom);

    private static Scene Detect(MatrixBuilder builder)
    {
        PixelMatrix matrix = builder.Build();
        return new(matrix, new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(matrix, new RegionLedger()), 1));
    }

    private static ElementId Sem(VomElement e) => e.Id.WithStage(IdStage.Sem);

    private static VomElement At(Scene s, Box box) =>
        s.Vom.Elements.Where(e => e.ParentId is not null && e.Bounds.IoU(box) >= 0.8).OrderByDescending(e => e.Bounds.IoU(box)).First();

    private static SemanticUiModel Model(Scene s, IReadOnlyList<SemanticContainer> containers, IReadOnlyList<SemanticControl> controls)
    {
        SemanticContainer page = new()
        {
            Id = Sem(s.Vom.Root), VomId = s.Vom.Root.Id, Type = ContainerType.Page, Confidence = Sure,
            ChildIds = [.. containers.Select(c => c.Id), .. controls.Where(c => !containers.Any(k => k.ChildIds.Contains(c.Id))).Select(c => c.Id)],
        };
        return new() { Id = "m", MockupId = "x", Page = page, Containers = [page, .. containers], Controls = controls };
    }

    private static List<StyleTarget> Targets(SemanticUiModel model) =>
        [.. model.Controls.Select(c => new StyleTarget(c.Id, StyleNames.ClassOf(c.Type.ToString(), c.Id), "div")),
         .. model.Containers.Select(c => new StyleTarget(c.Id, StyleNames.ClassOf(c.Type == ContainerType.Page ? "page" : "region", c.Id), "div"))];

    [Fact]
    public void A_box_css_reproduces_stays_a_css_only_region()
    {
        MatrixStyle style = MatrixStyle.Default;
        Scene s = Detect(MatrixBuilder.For(style, 300, 200).Box(style, 40, 40, 160, 60));
        VomElement box = s.Vom.Elements.Single(e => e.ParentId is not null && e.ChildIds.Count == 0 && e.Bounds.Area > 1000);
        SemanticUiModel model = Model(s, [], [new SemanticControl { Id = Sem(box), VomId = box.Id, Type = ControlType.Unknown, Confidence = Sure }]);

        UnknownRegionEmission e = new UnknownRegionEmitter().Emit(new RasterInputs(model, s.Vom, s.Matrix, Targets(model)));

        UnknownRegionDecision d = Assert.Single(e.Plan.Decisions);
        Assert.Equal(UnknownRendering.Css, d.Rendering);
        Assert.StartsWith("CSS reproduces", d.Reason, StringComparison.Ordinal);
        Assert.Empty(e.Raster.Assets);
    }

    // A notched panel (a polygon: its top-right corner cut) holding a blue button and a small unrecognised mark.
    private static (Scene Scene, VomElement Panel, VomElement Button, VomElement Mark) Notched()
    {
        Scene s = Detect(new MatrixBuilder(400, 300, Page)
            .Polygon(Panel, (40, 40), (300, 40), (340, 80), (340, 240), (40, 240))
            .RoundedRect(70, 150, 120, 36, 6, Blue)
            .Fill(260, 180, 12, 12, Ink));
        return (s, At(s, new Box(40, 40, 300, 200)), At(s, new Box(70, 150, 120, 36)), At(s, new Box(260, 180, 12, 12)));
    }

    [Fact]
    public void A_shape_css_cannot_draw_is_cropped_with_its_recognised_children_masked_and_its_unknown_parts_covered()
    {
        (Scene s, VomElement panel, VomElement button, VomElement mark) = Notched();
        Assert.Equal(PrimitiveType.Polygon, panel.PrimitiveType);
        SemanticControl live = new() { Id = Sem(button), VomId = button.Id, Type = ControlType.Button, Confidence = Sure };
        SemanticControl part = new() { Id = Sem(mark), VomId = mark.Id, Type = ControlType.Unknown, Confidence = Sure };
        SemanticContainer region = new() { Id = Sem(panel), VomId = panel.Id, Type = ContainerType.Unknown, ChildIds = [live.Id, part.Id], Confidence = Sure };
        SemanticUiModel model = Model(s, [region], [live, part]);

        UnknownRegionEmission e = new UnknownRegionEmitter().Emit(new RasterInputs(model, s.Vom, s.Matrix, Targets(model)));

        // The panel: a background crop (it keeps its element, place and children), not an <img>.
        UnknownRegionDecision d = e.Plan.Decisions.Single(x => x.SemanticId == region.Id);
        Assert.Equal(UnknownRendering.Raster, d.Rendering);
        Assert.Contains("Polygon", d.Reason, StringComparison.Ordinal);
        RasterAsset crop = Assert.Single(e.Raster.Assets, a => a.SemanticId == region.Id);
        Assert.Equal(RasterUsage.Background, crop.Usage);

        // The button stays semantic: masked out of the crop with the panel's colour, never covered.
        CropMask mask = Assert.Single(crop.Masks);
        Assert.Equal(button.Bounds, mask.Box);
        using Image<Rgba32> png = Image.Load<Rgba32>(crop.Png);
        Rgba32 inside = png[button.Bounds.X + 10 - crop.Source.X, button.Bounds.Y + 10 - crop.Source.Y];
        Assert.Equal(new Rgba32(Panel.R, Panel.G, Panel.B, 255), inside);
        Assert.DoesNotContain(live.Id, e.Plan.Covered);

        // The unrecognised mark is shown by the crop: covered, and its own box drawn transparent.
        Assert.Contains(part.Id, e.Plan.Covered);
        Assert.Equal(UnknownRendering.Covered, e.Plan.Decisions.Single(x => x.SemanticId == part.Id).Rendering);
        CssRule transparent = Assert.Single(e.Raster.Rules, r => r.Selector == "." + StyleNames.ClassOf("Unknown", part.Id));
        Assert.Contains(transparent.Declarations, x => x.Property == "background-color" && x.Value == "transparent");
        Assert.DoesNotContain(e.Raster.Assets, a => a.SemanticId == part.Id);   // not cropped twice

        // Outside the masks, the crop is the exact source pixels (the cut corner included).
        Rgba corner = s.Matrix[335, 45];
        Assert.Equal(new Rgba32(corner.R, corner.G, corner.B, corner.A), png[335 - crop.Source.X, 45 - crop.Source.Y]);
    }

    [Fact]
    public void Generic_elements_inside_a_css_region_are_decided_on_their_own()
    {
        // A CSS-drawn box does not crop its unknown child: the child gets its own decision.
        MatrixStyle style = MatrixStyle.Default;
        Scene s = Detect(MatrixBuilder.For(style, 300, 200).Box(style, 40, 40, 200, 120).Polygon(Blue, (80, 70), (140, 70), (110, 120)));
        VomElement outer = At(s, new Box(40, 40, 200, 120));
        VomElement inner = s.Vom.Elements.Single(e => e.ParentId == outer.Id && e.Bounds.Area > 400);
        SemanticControl child = new() { Id = Sem(inner), VomId = inner.Id, Type = ControlType.Unknown, Confidence = Sure };
        SemanticContainer box = new() { Id = Sem(outer), VomId = outer.Id, Type = ContainerType.Unknown, ChildIds = [child.Id], Confidence = Sure };
        SemanticUiModel model = Model(s, [box], [child]);

        UnknownRegionPlan plan = new UnknownRegionEmitter().Plan(new RasterInputs(model, s.Vom, s.Matrix, Targets(model)));

        Assert.Equal(UnknownRendering.Css, plan.Decisions.Single(x => x.SemanticId == box.Id).Rendering);
        Assert.NotEqual(UnknownRendering.Covered, plan.Decisions.Single(x => x.SemanticId == child.Id).Rendering);
        Assert.Empty(plan.Covered);
    }
}
