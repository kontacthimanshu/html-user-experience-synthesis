using Cssimg.Core.Pixels;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Primitives.Shapes;
using Uxc.Semantic.Model;
using Uxc.Vom;

namespace Uxc.Generation.Css;

/// <summary>How a crop appears in the page.</summary>
public enum RasterUsage
{
    /// <summary>As the element itself: an <c>&lt;img&gt;</c> (meaningful media, alt text required).</summary>
    Image,

    /// <summary>As a CSS <c>background-image</c> layer on the element (decorative pixels, unrecognised text).</summary>
    Background,
}

/// <summary>One cropped region of the source.</summary>
/// <param name="SemanticId">The element the crop belongs to.</param>
/// <param name="VomId">The VOM element cropped (the element itself, or one of its text lines).</param>
/// <param name="Path">The output path, <c>assets/regions/&lt;name&gt;.png</c>.</param>
/// <param name="Source">The cropped source box, in source pixels.</param>
/// <param name="Usage">How the page shows it.</param>
/// <param name="Reason">Why it is a raster (for the run report).</param>
/// <param name="Png">The PNG bytes: exact source pixels, deterministic encoding.</param>
public sealed record RasterAsset(ElementId SemanticId, ElementId VomId, string Path, Box Source, RasterUsage Usage, string Reason, byte[] Png)
{
    /// <summary>The boxes blanked out of the crop (its live descendants; T142). Empty: the crop is the exact source pixels.</summary>
    public IReadOnlyList<CropMask> Masks { get; init; } = [];
}

/// <summary>The exporter's result.</summary>
/// <param name="Assets">The crops, in semantic id order (then VOM id).</param>
/// <param name="Rules">The CSS rules referencing the background crops (appended after the generator's rules).</param>
/// <param name="AreaRatio">The share of the page area covered by crops (the run report's <c>rasterFallbackAreaRatio</c>), rounded to 4 decimals.</param>
public sealed record RasterExport(IReadOnlyList<RasterAsset> Assets, IReadOnlyList<CssRule> Rules, double AreaRatio)
{
    /// <summary>The generic elements a whole crop covers (drawn transparent over it); kept so a run can be regenerated (T198).</summary>
    public IReadOnlySet<ElementId> Covered { get; init; } = new HashSet<ElementId>();
}

/// <summary>What the exporter reads.</summary>
/// <param name="Model">The Semantic UI Model.</param>
/// <param name="Vom">The VOM.</param>
/// <param name="Matrix">The source pixels (the PXR matrix).</param>
/// <param name="Targets">The generated elements and their classes (from the mapper).</param>
public sealed record RasterInputs(SemanticUiModel Model, Uxc.Vom.Vom Vom, PixelMatrix Matrix, IReadOnlyList<StyleTarget> Targets)
{
    /// <summary>The icon controls a Bootstrap Icons glyph draws instead of a crop (tasks.md T160); none by default.</summary>
    public IReadOnlySet<ElementId>? Substituted { get; init; }
}

/// <summary>
/// Preserves what CSS cannot reproduce as exact source pixels (research R-016; tasks.md T073).
/// </summary>
/// <remarks>
/// <para>
/// <b>What is cropped.</b> The generic elements <see cref="UnknownRegionEmitter"/> decides CSS cannot represent: each whole
/// box, once, with its live descendants masked out (T142). An image region holding nothing live is meaningful media and becomes
/// an <c>&lt;img&gt;</c> (alt "Image", flagged for review); the others are background layers. Generic elements a crop covers
/// are drawn transparent (geometry only). Text that OCR did not accept (or every line under <c>--ocr none</c>): each line's
/// box, as a background layer of the element that owns it, positioned where the line is (FR-095), unless a crop already shows
/// it. Text whose FR-214 effects CSS cannot reproduce (a raster-preserved TextEffectSet, T190): each of its lines with the
/// detection margin, or a ribbon's band, the reason recorded; its text stays real, transparent over the crop. Shapes CSS can
/// draw faithfully (fills, borders, radii, shadows, gradients) are never cropped.
/// </para>
/// <para>
/// <b>Files.</b> <c>assets/regions/sem-NNNNN.png</c> for a whole element, <c>sem-NNNNN-vom-MMMMM.png</c> for a text
/// line. The PNG is the matrix's pixels verbatim, RGBA at 8 bits, adaptive filtering, compression level 6 and no
/// ancillary chunks, so the bytes are the same on every run and platform (cssimg's encoder settings).
/// </para>
/// <para>
/// <b>CSS.</b> One rule per element with background crops: the images as layers, not repeated, at their offsets from
/// the element's border edge and at their source size (<c>background-origin: border-box</c>), over the element's own
/// fill. <b>Ratio.</b> The union of all crop boxes over the page area: the raster-fallback ratio the run report states
/// and warns about above <c>output.rasterFallbackWarnRatio</c>.
/// </para>
/// </remarks>
public sealed class RasterRegionExporter
{
    /// <summary>The output folder of the crops.</summary>
    public const string Folder = "assets/regions";

    private static readonly PngEncoder Encoder = new()
    {
        CompressionLevel = PngCompressionLevel.Level6,
        FilterMethod = PngFilterMethod.Adaptive,
        ColorType = PngColorType.RgbWithAlpha,
        BitDepth = PngBitDepth.Bit8,
        InterlaceMethod = PngInterlaceMode.None,
        ChunkFilter = PngChunkFilter.ExcludeAll,
        SkipMetadata = true,
    };

    /// <summary>Crops every region that needs it, as <see cref="UnknownRegionEmitter"/> decides.</summary>
    public RasterExport Export(RasterInputs inputs) => Export(inputs, new UnknownRegionEmitter().Plan(inputs));

    /// <summary>Crops the regions of <paramref name="plan"/> and every unrecognised text line it does not already show.</summary>
    public RasterExport Export(RasterInputs inputs, UnknownRegionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(plan);
        SemanticUiModel model = inputs.Model;
        Uxc.Vom.Vom vom = inputs.Vom;
        if (inputs.Matrix.Width != vom.Width || inputs.Matrix.Height != vom.Height)
        {
            throw new ArgumentException($"The matrix is {inputs.Matrix.Width}×{inputs.Matrix.Height}, the VOM {vom.Width}×{vom.Height}.", nameof(inputs));
        }

        // Whole-element crops, as planned: their live descendants masked out.
        HashSet<ElementId> whole = [.. plan.Crops.Select(c => c.SemanticId)];
        List<RasterAsset> assets = [];
        foreach (WholeCrop crop in plan.Crops.OrderBy(c => c.SemanticId))
        {
            assets.Add(Crop(inputs.Matrix, crop.SemanticId, crop.VomId, vom[crop.VomId].Bounds, crop.Usage, crop.Reason, $"{StyleNames.IdOf(crop.SemanticId)}.png", crop.Masks));
        }

        // Text whose effects CSS cannot reproduce (T190; FR-214, SC-027): each of its lines with the margin the effect was
        // detected in (an underline, a shadow), or a ribbon's band; the text stays real, transparent over the crop (CssGenerator).
        Dictionary<(ElementId Sem, ElementId Vom), (Box Box, string Reason)> effects = EffectCrops(model, vom, whole, plan.Covered);
        foreach (((ElementId sem, ElementId line), (Box box, string reason)) in effects.OrderBy(e => e.Key.Sem).ThenBy(e => e.Key.Vom))
        {
            assets.Add(Crop(inputs.Matrix, sem, line, box, RasterUsage.Background, reason, $"{StyleNames.IdOf(sem)}-{line.ToString().Replace(':', '-')}.png"));
        }

        // Unrecognised text lines, on the element that owns them, unless a crop already shows them (the cropped element's own
        // lines, a covered element's, or an effect crop).
        foreach (TextContent text in model.TextContent.Where(t => t.Text is null).OrderBy(t => t.SemanticId).ThenBy(t => t.VomId))
        {
            if (whole.Contains(text.SemanticId) || plan.Covered.Contains(text.SemanticId) || effects.ContainsKey((text.SemanticId, text.VomId)))
            {
                continue;
            }

            assets.Add(Crop(inputs.Matrix, text.SemanticId, text.VomId, vom[text.VomId].Bounds, RasterUsage.Background,
                "text not recognised", $"{StyleNames.IdOf(text.SemanticId)}-{text.VomId.ToString().Replace(':', '-')}.png"));
        }

        assets = [.. assets.OrderBy(a => a.SemanticId).ThenBy(a => a.VomId)];
        return new RasterExport(assets, [.. Rules(assets, inputs.Targets, model, vom), .. CoveredRules(plan.Covered, inputs.Targets)], AreaRatio(assets, vom))
        {
            Covered = plan.Covered,
        };
    }

    /// <summary>
    /// The export of crops made by an earlier run (their PNG bytes as written), rebuilt without pixels for <c>uxc regenerate</c>
    /// (tasks.md T198; FR-122): the same CSS rules and raster-fallback ratio, for the generated elements of the regenerated page.
    /// </summary>
    public static RasterExport Restore(IReadOnlyList<RasterAsset> assets, IReadOnlySet<ElementId> covered, SemanticUiModel model, Uxc.Vom.Vom vom, IReadOnlyList<StyleTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(covered);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(vom);
        ArgumentNullException.ThrowIfNull(targets);
        List<RasterAsset> ordered = [.. assets.OrderBy(a => a.SemanticId).ThenBy(a => a.VomId)];
        return new RasterExport(ordered, [.. Rules(ordered, targets, model, vom), .. CoveredRules(covered, targets)], AreaRatio(ordered, vom)) { Covered = covered };
    }

    // The raster-preserved text-effect regions of controls not already cropped whole or covered: each text line inflated by
    // 0.3 of its height (at least 2 px; the detection margin, TextEffectStages), or a control without text lines (a ribbon) whole.
    private static Dictionary<(ElementId Sem, ElementId Vom), (Box Box, string Reason)> EffectCrops(
        SemanticUiModel model, Uxc.Vom.Vom vom, HashSet<ElementId> whole, IReadOnlySet<ElementId> covered)
    {
        Box page = new(0, 0, vom.Width, vom.Height);
        Dictionary<(ElementId, ElementId), (Box, string)> crops = [];
        foreach (SemanticControl control in model.Controls.Where(c => c.TextEffects.RasterPreserved && !whole.Contains(c.Id) && !covered.Contains(c.Id)))
        {
            string reason = "text effect not reproducible in CSS: " + (control.TextEffects.FallbackReason ?? "verification failed");
            ElementId[] lines = [.. model.TextContent.Where(t => t.SemanticId == control.Id).Select(t => t.VomId).Distinct()];
            if (lines.Length == 0 || control.Type == ControlType.Ribbon)
            {
                crops[(control.Id, control.VomId)] = (vom[control.VomId].Bounds, reason);
                continue;
            }

            foreach (ElementId line in lines)
            {
                Box b = vom[line].Bounds;
                int pad = Math.Max(2, (int)Math.Round(0.3 * b.Height));
                if (new Box(b.X - pad, b.Y - pad, b.Width + (2 * pad), b.Height + (2 * pad)).Intersect(page) is Box box)
                {
                    crops[(control.Id, line)] = (box, reason);
                }
            }
        }

        return crops;
    }

    // A covered element keeps its box (geometry, relationships) but paints nothing: the crop behind it shows it.
    private static IEnumerable<CssRule> CoveredRules(IReadOnlySet<ElementId> covered, IReadOnlyList<StyleTarget> all)
    {
        Dictionary<ElementId, StyleTarget> targets = all.ToDictionary(t => t.SemanticId);
        foreach (ElementId id in covered.Order())
        {
            if (targets.TryGetValue(id, out StyleTarget? target))
            {
                yield return new CssRule("." + target.ClassName,
                [
                    new("background-color", "transparent"),
                    new("background-image", "none"),
                    new("border-color", "transparent"),
                    new("box-shadow", "none"),
                ], id.ToString());
            }
        }
    }

    private static RasterAsset Crop(PixelMatrix matrix, ElementId sem, ElementId vomId, Box box, RasterUsage usage, string reason, string file, IReadOnlyList<CropMask>? masks = null)
    {
        using Image<Rgba32> image = new(box.Width, box.Height);
        for (int y = 0; y < box.Height; y++)
        {
            ReadOnlySpan<Rgba> row = matrix.GetRow(box.Y + y);
            for (int x = 0; x < box.Width; x++)
            {
                Rgba p = row[box.X + x];
                image[x, y] = new Rgba32(p.R, p.G, p.B, p.A);
            }
        }

        foreach (CropMask mask in masks ?? [])
        {
            Rgba32 fill = new(mask.Fill.R, mask.Fill.G, mask.Fill.B, 255);
            for (int y = Math.Max(box.Y, mask.Box.Y); y < Math.Min(box.Bottom, mask.Box.Bottom); y++)
            {
                for (int x = Math.Max(box.X, mask.Box.X); x < Math.Min(box.Right, mask.Box.Right); x++)
                {
                    image[x - box.X, y - box.Y] = fill;
                }
            }
        }

        using MemoryStream png = new();
        image.Save(png, Encoder);
        return new RasterAsset(sem, vomId, $"{Folder}/{file}", box, usage, reason, png.ToArray()) { Masks = masks ?? [] };
    }

    private static IReadOnlyList<CssRule> Rules(List<RasterAsset> assets, IReadOnlyList<StyleTarget> all, SemanticUiModel model, Uxc.Vom.Vom vom)
    {
        Dictionary<ElementId, StyleTarget> targets = all.ToDictionary(t => t.SemanticId);
        List<CssRule> rules = [];
        foreach (IGrouping<ElementId, RasterAsset> group in assets.Where(a => a.Usage == RasterUsage.Background).GroupBy(a => a.SemanticId).OrderBy(g => g.Key))
        {
            if (!targets.TryGetValue(group.Key, out StyleTarget? target))
            {
                throw new InvalidOperationException($"{group.Key} has a raster crop but no generated element.");
            }

            Box box = BoxOf(group.Key, model, vom);
            RasterAsset[] layers = [.. group];
            rules.Add(new CssRule("." + target.ClassName,
            [
                new("background-image", string.Join(", ", layers.Select(a => Css.AssetUrl(a.Path)))),
                new("background-repeat", "no-repeat"),
                new("background-origin", "border-box"),
                new("background-position", string.Join(", ", layers.Select(a => $"{Css.Px(a.Source.X - box.X)} {Css.Px(a.Source.Y - box.Y)}"))),
                new("background-size", string.Join(", ", layers.Select(a => $"{Css.Px(a.Source.Width)} {Css.Px(a.Source.Height)}"))),
            ], string.Join(' ', new[] { group.Key.ToString() }.Concat(layers.Select(a => a.VomId.ToString())).Distinct())));
        }

        return rules;
    }

    private static Box BoxOf(ElementId sem, SemanticUiModel model, Uxc.Vom.Vom vom)
    {
        SemanticControl? control = model.Controls.FirstOrDefault(c => c.Id == sem);
        if (control is not null)
        {
            return vom[control.VomId].Bounds;
        }

        SemanticContainer container = model.Containers.Single(c => c.Id == sem);
        return container.VomId is ElementId v ? vom[v].Bounds : container.SourceGeometry!.Value;
    }

    private static double AreaRatio(List<RasterAsset> assets, Uxc.Vom.Vom vom)
    {
        if (assets.Count == 0)
        {
            return 0;
        }

        bool[] covered = new bool[vom.Width * vom.Height];
        long count = 0;
        foreach (RasterAsset asset in assets)
        {
            Box b = asset.Source;
            for (int y = b.Y; y < b.Bottom; y++)
            {
                for (int x = b.X; x < b.Right; x++)
                {
                    int i = (y * vom.Width) + x;
                    if (!covered[i])
                    {
                        covered[i] = true;
                        count++;
                    }
                }
            }
        }

        return Math.Round(count / (double)((long)vom.Width * vom.Height), 4, MidpointRounding.AwayFromZero);
    }
}
