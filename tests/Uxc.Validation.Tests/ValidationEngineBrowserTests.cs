using System.Globalization;
using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Ledger;
using Uxc.Primitives;
using Uxc.Rendering;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Validation.Tests;

/// <summary>Launches the pinned browser once for the class; a missing browser fails loudly (research R-010).</summary>
public sealed class RendererFixture : IAsyncLifetime
{
    private PageRenderer? _renderer;

    public PageRenderer Renderer => _renderer ?? throw new InvalidOperationException("The renderer was not launched.");

    public string Directory { get; } = Path.Combine(Path.GetTempPath(), "uxc-validation-tests-" + Guid.NewGuid().ToString("N"));

    public async Task InitializeAsync()
    {
        System.IO.Directory.CreateDirectory(Directory);
        _renderer = await PageRenderer.LaunchAsync();
    }

    public async Task DisposeAsync()
    {
        if (_renderer is not null)
        {
            await _renderer.DisposeAsync();
        }

        System.IO.Directory.Delete(Directory, recursive: true);
    }
}

// Baseline validation through the real pinned browser (tasks.md T075): a page that draws exactly the source scores 1
// and passes; the same page with the block moved 4 px reports a position difference on that block.
public sealed class ValidationEngineBrowserTests(RendererFixture fixture) : IClassFixture<RendererFixture>
{
    private static readonly Rgba Blue = MatrixBuilder.Hex("#336699");

    private static PixelMatrix Source(int dsf) => new MatrixBuilder(160 * dsf, 80 * dsf, MatrixBuilder.White).Fill(20 * dsf, 10 * dsf, 100 * dsf, 50 * dsf, Blue).Build();

    private string Page(int left)
    {
        string path = Path.Combine(fixture.Directory, string.Create(CultureInfo.InvariantCulture, $"block-{left}.html"));
        File.WriteAllText(path, string.Create(CultureInfo.InvariantCulture, $"""
            <!doctype html><html lang="en"><head><meta charset="utf-8"><title>block</title>
            <style>html, body {"{"} margin: 0; padding: 0; background: #ffffff; {"}"}
            #b {"{"} position: absolute; left: {left}px; top: 10px; width: 100px; height: 50px; background: #336699; {"}"}</style>
            </head><body><div id="b"></div></body></html>
            """));
        return path;
    }

    private static Uxc.Vom.Vom VomOf(PixelMatrix m, double scale) =>
        new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig(), scale).Detect(m, new RegionLedger()), scale);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_faithful_page_scores_one_and_passes(int dsf)
    {
        ValidationEngine engine = new(UxcConfig.Default);
        PixelMatrix source = Source(dsf);
        ValidationRun run = await engine.ValidateAsync(fixture.Renderer, Page(20), source, VomOf(source, dsf));

        Assert.Equal((160.0, 80.0, (double)dsf), (run.Render.Render.Viewport.Width, run.Render.Render.Viewport.Height, run.Render.Render.Viewport.DeviceScaleFactor));
        ValidationReport report = engine.Report(run.Evaluation.Measurement, "artifacts/source.pxr", "artifacts/render/page-at-source-width.pxr");
        Assert.Equal(1, report.VisualSimilarity);
        Assert.True(report.Passed);
        Assert.Empty(report.UnresolvedDifferences);
    }

    [Fact]
    public async Task A_moved_block_is_reported_as_a_position_difference()
    {
        ValidationEngine engine = new(UxcConfig.Default);
        PixelMatrix source = Source(1);
        ValidationRun run = await engine.ValidateAsync(fixture.Renderer, Page(24), source, VomOf(source, 1));

        ErrorMeasurement m = run.Evaluation.Measurement;
        Assert.Empty(m.HardGateFailures);
        VisualDifference d = Assert.Single(m.Differences);
        Assert.Equal((DifferenceCategory.Position, "x=20 y=10", "x=24 y=10"), (d.Category, d.SourceValue, d.GeneratedValue));
        Assert.True(m.VisualSimilarity < 1);
    }
}
