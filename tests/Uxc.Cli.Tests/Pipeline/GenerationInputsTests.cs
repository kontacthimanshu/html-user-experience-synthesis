using Uxc.Cli.Pipeline;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Generation.Css;
using Uxc.Generation.Html;
using Uxc.Semantic.Serialization;
using Uxc.Text.Lines;

namespace Uxc.Cli.Tests.Pipeline;

/// <summary>
/// <see cref="GenerationInputs"/> (tasks.md T198; FR-122, SC-009): what generation took from the pixels survives the artefact
/// round trip — text-line measurements (masks blank), crops and their masks, the elements they cover, substituted icons — and
/// the artefact is strict.
/// </summary>
public sealed class GenerationInputsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-geninputs-" + Guid.NewGuid().ToString("N"));

    public GenerationInputsTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static ElementId Vom(int n) => new(IdStage.Vom, n);

    private static ElementId Sem(int n) => new(IdStage.Sem, n);

    private static readonly ArtifactHeader Header = new("r-1", "uxc test", "sha256:" + new string('0', 64));

    private static GenerationInputs Sample()
    {
        TextLayout text = TextLayout.Restore([new TextLineGeometry(Vom(4), new Box(10, 20, 80, 14), 31, 7.5, 10.25, 1.5, [], 3.5,
            TextAlignment.Start, new Color(17, 34, 51), new Color(255, 255, 255), InkMask.Blank(new Box(10, 20, 80, 14)))]);
        RasterExport raster = new([new RasterAsset(Sem(9), Vom(9), "assets/regions/sem-00009.png", new Box(100, 100, 40, 30), RasterUsage.Image, "generic region", [1, 2, 3])
        {
            Masks = [new CropMask(new Box(105, 105, 10, 10), new Color(240, 240, 240))],
        }], [], 0.01) { Covered = new HashSet<ElementId> { Sem(11), Sem(10) } };
        Dictionary<ElementId, IconDecision> icons = new()
        {
            [Sem(5)] = new(true, new IconGlyph("search", "F52A", new Box(0, 0, 10, 10), []), 0.9, 2, 16, (0.5, -1), new Color(0, 0, 0), "matched"),
            [Sem(6)] = new(false, null, 0.2, 30, 0, (0, 0), new Color(0, 0, 0), "no glyph"),   // not substituted: not kept
        };
        return GenerationInputs.From(text, raster, icons);
    }

    [Fact]
    public void Round_trips_through_the_artefact()
    {
        GenerationInputs inputs = Sample();
        File.WriteAllBytes(Path.Combine(_root, GenerationInputs.FileName), inputs.Serialize(Header));
        GenerationInputs read = GenerationInputs.Read(_root);

        Assert.Equal(inputs.TextLines, read.TextLines);
        Assert.Equal([Sem(10), Sem(11)], read.Covered);
        GenerationCrop crop = Assert.Single(read.Crops);
        Assert.Equal(("assets/regions/sem-00009.png", RasterUsage.Image, new Box(100, 100, 40, 30)), (crop.Path, crop.Usage, crop.Source));
        Assert.Equal([new CropMask(new Box(105, 105, 10, 10), new Color(240, 240, 240))], crop.Masks);

        IconDecision icon = Assert.Single(read.IconDecisions()).Value;
        Assert.Equal(("search", "F52A", 16.0, (0.5, -1.0), true), (icon.Glyph!.Name, icon.Glyph.Codepoint, icon.FontSize, icon.Offset, icon.Substituted));

        TextLineGeometry line = Assert.Single(read.Text().Lines);
        Assert.Equal((31, 10.25, TextAlignment.Start), (line.Baseline, line.CapHeight, line.Alignment));
        Assert.Equal(inputs.Serialize(Header), read.Serialize(Header));   // stable
    }

    [Fact]
    public void The_artefact_is_strict()
    {
        string json = System.Text.Encoding.UTF8.GetString(Sample().Serialize(Header)).Replace("\"covered\"", "\"coveredX\"", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(_root, GenerationInputs.FileName), json);
        Assert.ThrowsAny<Exception>(() => GenerationInputs.Read(_root));
    }
}
