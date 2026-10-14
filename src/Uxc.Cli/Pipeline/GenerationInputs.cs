using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Serialization;
using Uxc.Generation.Css;
using Uxc.Generation.Html;
using Uxc.Semantic.Serialization;
using Uxc.Text.Lines;

namespace Uxc.Cli.Pipeline;

/// <summary>A text line's measurements, as generation reads them (no glyph mask, no words).</summary>
public sealed record GenerationTextLine(ElementId ElementId, Box Bounds, int Baseline, double XHeight, double CapHeight, double StrokeWidth,
    double WordSpacing, TextAlignment Alignment, Color Color, Color Background);

/// <summary>A raster crop the compile made: where its file is, what it shows and how the page uses it.</summary>
public sealed record GenerationCrop(ElementId SemanticId, ElementId VomId, string Path, Box Source, RasterUsage Usage, string Reason, IReadOnlyList<CropMask> Masks);

/// <summary>An icon the compile drew with a Bootstrap Icons glyph.</summary>
public sealed record GenerationIcon(ElementId SemanticId, string Glyph, string Codepoint, double FontSize, double OffsetX, double OffsetY, Color Ink);

/// <summary>
/// <c>artifacts/generation-inputs.json</c> (tasks.md T198; FR-122, SC-009): every input of HTML/CSS generation a compile took
/// from the pixels (text-line measurements, raster crops and the elements they cover, icon substitutions), so that
/// <c>uxc regenerate</c> regenerates the page from the serialized model alone, without reading or reinterpreting any pixel.
/// </summary>
public sealed record GenerationInputs(
    IReadOnlyList<GenerationTextLine> TextLines, IReadOnlyList<GenerationCrop> Crops, IReadOnlyList<ElementId> Covered, IReadOnlyList<GenerationIcon> Icons)
{
    /// <summary>The artefact's file name under <c>artifacts/</c>.</summary>
    public const string FileName = "generation-inputs.json";

    /// <summary>The artefact's schema id.</summary>
    public const string SchemaId = "uxc/generation-inputs@1";

    /// <summary>The inputs of a compile's generation.</summary>
    public static GenerationInputs From(TextLayout text, RasterExport raster, IReadOnlyDictionary<ElementId, IconDecision> icons)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(raster);
        ArgumentNullException.ThrowIfNull(icons);
        return new(
            [.. text.Lines.OrderBy(l => l.ElementId).Select(l => new GenerationTextLine(l.ElementId, l.Bounds, l.Baseline, l.XHeight, l.CapHeight, l.StrokeWidth, l.WordSpacing, l.Alignment, l.Color, l.Background))],
            [.. raster.Assets.OrderBy(a => a.SemanticId).ThenBy(a => a.VomId).Select(a => new GenerationCrop(a.SemanticId, a.VomId, a.Path, a.Source, a.Usage, a.Reason, a.Masks))],
            [.. raster.Covered.Order()],
            [.. icons.Where(i => i.Value is { Substituted: true, Glyph: not null }).OrderBy(i => i.Key)
                .Select(i => new GenerationIcon(i.Key, i.Value.Glyph!.Name, i.Value.Glyph.Codepoint, i.Value.FontSize, i.Value.Offset.X, i.Value.Offset.Y, i.Value.Ink))]);
    }

    /// <summary>The text layout these measurements describe (blank masks: generation never reads them).</summary>
    public TextLayout Text() => TextLayout.Restore(TextLines.Select(l =>
        new TextLineGeometry(l.ElementId, l.Bounds, l.Baseline, l.XHeight, l.CapHeight, l.StrokeWidth, [], l.WordSpacing, l.Alignment, l.Color, l.Background, InkMask.Blank(l.Bounds))));

    /// <summary>The icon decisions, for the icons drawn by their glyph.</summary>
    public IReadOnlyDictionary<ElementId, IconDecision> IconDecisions() => Icons.ToDictionary(i => i.SemanticId,
        i => new IconDecision(true, new IconGlyph(i.Glyph, i.Codepoint, default, []), 1, 0, i.FontSize, (i.OffsetX, i.OffsetY), i.Ink, "restored from generation-inputs.json"));

    /// <summary>The serialized artefact.</summary>
    public byte[] Serialize(ArtifactHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        return CanonicalJson.SerializeToUtf8Bytes(new ArtifactEnvelope<GenerationInputs>
        {
            Schema = SchemaId, RunId = header.RunId, ProducedBy = header.ProducedBy, InputDigest = header.InputDigest, Payload = this,
        });
    }

    /// <summary>Reads the artefact from a run's <c>artifacts/</c> directory.</summary>
    public static GenerationInputs Read(string artifacts) =>
        CanonicalJson.ReadArtifact<GenerationInputs>(File.ReadAllText(System.IO.Path.Combine(artifacts, FileName)), SchemaId).Payload;
}
