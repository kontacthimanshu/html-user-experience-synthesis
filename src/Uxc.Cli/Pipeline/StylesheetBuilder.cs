using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Ids;
using Uxc.Generation.Bootstrap;
using Uxc.Generation.Css;
using Uxc.Generation.Html;
using Uxc.Semantic.Model;
using Uxc.Text.Lines;

namespace Uxc.Cli.Pipeline;

/// <summary>
/// The page's mapping and stylesheet, shared by <c>uxc generate</c> and <c>uxc validate</c> (tasks.md T152), so a correction made
/// by either regenerates exactly the CSS the other would: the Bootstrap mapping, the unknown regions' crops (T142), the generated
/// rules, the crops' rules and the responsive overrides below the home breakpoint (T134).
/// </summary>
internal static class StylesheetBuilder
{
    /// <summary>
    /// The mapped page with its raster crops and icon glyphs applied, and the crops (whose rules include the glyphs' rules).
    /// Without <paramref name="icons"/> no icon is substituted: every recognised icon keeps its crop.
    /// </summary>
    public static (MappedPage Mapped, RasterExport Raster) Map(UxcConfig config, SemanticUiModel model, Uxc.Vom.Vom vom, PixelMatrix matrix, IconSubstitution? icons = null)
    {
        (MappedPage mapped, RasterExport raster, _) = MapWithIcons(config, model, vom, matrix, icons);
        return (mapped, raster);
    }

    /// <summary>
    /// <see cref="Map"/>, also returning the icon decisions made from the pixels (the substituted ones), which a compile keeps in
    /// <c>generation-inputs.json</c> so <c>uxc regenerate</c> can regenerate without pixels (T198).
    /// </summary>
    public static (MappedPage Mapped, RasterExport Raster, IReadOnlyDictionary<ElementId, IconDecision> Icons) MapWithIcons(
        UxcConfig config, SemanticUiModel model, Uxc.Vom.Vom vom, PixelMatrix matrix, IconSubstitution? icons = null)
    {
        MappedPage mapped = new BootstrapMapper(new ResponsivePolicy(config.Responsive)).Map(model);
        // Icons a Bootstrap Icons glyph reproduces are drawn by it; every other image, avatar or icon keeps its pixels (T160).
        Dictionary<ElementId, IconDecision> decisions = icons is null ? [] : IconGlyphs.Candidates(model)
            .ToDictionary(c => c.Id, c => icons.Decide(matrix, vom[c.VomId].Bounds));
        HashSet<ElementId> substituted = [.. decisions.Where(d => d.Value.Substituted).Select(d => d.Key)];
        // Unknown regions: CSS when representable, else a crop with their live descendants masked out (T142).
        RasterExport raster = new UnknownRegionEmitter().Emit(new RasterInputs(model, vom, matrix, mapped.Elements) { Substituted = substituted }).Raster;
        (MappedPage page, RasterExport export) = Finish(model, mapped, raster, decisions);
        return (page, export, decisions.Where(d => d.Value.Substituted).ToDictionary(d => d.Key, d => d.Value));
    }

    /// <summary>
    /// The mapping of <paramref name="model"/> from decisions an earlier compile made from the pixels (its crops and icon
    /// substitutions, <c>generation-inputs.json</c>): <c>uxc regenerate</c> reads no pixels (T198; FR-122, SC-009).
    /// </summary>
    public static (MappedPage Mapped, RasterExport Raster) MapRestored(UxcConfig config, SemanticUiModel model, Uxc.Vom.Vom vom,
        IReadOnlyList<RasterAsset> crops, IReadOnlySet<ElementId> covered, IReadOnlyDictionary<ElementId, IconDecision> icons)
    {
        MappedPage mapped = new BootstrapMapper(new ResponsivePolicy(config.Responsive)).Map(model);
        RasterExport raster = RasterRegionExporter.Restore(crops, covered, model, vom, mapped.Elements);
        return Finish(model, mapped, raster, icons);
    }

    private static (MappedPage Mapped, RasterExport Raster) Finish(SemanticUiModel model, MappedPage mapped, RasterExport raster, IReadOnlyDictionary<ElementId, IconDecision> decisions)
    {
        (MappedPage glyphs, IReadOnlyList<CssRule> rules) = IconGlyphs.Apply(RasterRegions.Apply(mapped, raster), decisions);
        // Pattern-group members carry their group's shared class, which consolidation styles (T168).
        return (PatternClasses.Apply(glyphs, CssConsolidator.SharedClasses(model)), raster with { Rules = [.. raster.Rules, .. rules] });
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, IconSubstitution?> Indexes = new(StringComparer.Ordinal);

    /// <summary>
    /// The icon substitution over the raster index in <paramref name="vendorRoot"/> (built by <c>tools/build-icon-index.ps1</c>),
    /// read once per process; null when the index is absent, so every icon keeps its crop.
    /// </summary>
    public static IconSubstitution? Icons(string vendorRoot) => Indexes.GetOrAdd(Path.GetFullPath(vendorRoot), root =>
    {
        string index = Path.Combine(root, IconRasterIndex.VendorPath);
        return File.Exists(index) ? new IconSubstitution(IconRasterIndex.Load(index)) : null;
    });

    /// <summary>Whether the page draws an icon with a Bootstrap Icons glyph (so it links and ships Bootstrap Icons).</summary>
    public static bool UsesIcons(MappedPage mapped) => mapped.Elements.Any(e => e.Tag == "i");

    /// <summary>The text of <c>styles/uxc.css</c>, with <paramref name="adjustments"/> (corrections) applied.</summary>
    public static string Css(
        UxcConfig config, SemanticUiModel model, Uxc.Vom.Vom vom, IReadOnlyList<StyleTarget> elements, RasterExport raster, TextLayout? text,
        IReadOnlyDictionary<ElementId, StyleAdjustment>? adjustments, bool minify)
    {
        CssStylesheet css = new CssGenerator().Generate(new CssInputs(model, vom, elements, text, adjustments));
        CssMediaBlock? responsive = new ResponsivePolicy(config.Responsive).Overrides(model, elements, vom.Width);   // below the home breakpoint (T134)
        CssStylesheet sheet = new([.. css.Rules, .. raster.Rules], responsive is null ? null : [responsive])
        {
            FontFaces = BundledFonts.Faces(model),   // the bundled fonts the text styles use (T161)
        };
        return CssConsolidator.Consolidate(sheet, model, elements).Emit(minify);   // shared classes and --pxr-* properties (T168)
    }
}
