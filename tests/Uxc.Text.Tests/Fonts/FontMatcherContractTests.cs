using System.Reflection;
using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Ingestion;
using Uxc.Primitives;
using Uxc.Testing;
using Uxc.Text.Lines;
using Uxc.Vom;

namespace Uxc.Text.Tests.Fonts;

// The font-matching score (tasks.md T156 for T157/T158; FR-093, FR-096), written first. FontMatcher does not exist yet, so the
// contract is reached by reflection and these tests fail until it lands: `new FontMatcher(metricsDirectory)` loading the
// committed tables `src/Uxc.Text/Fonts/metrics/<family>-<weight>.json`, and `Match(TextLineGeometry)` returning a result with
// `Family` (string), `Weight` (int), `Score` (double, higher is closer) and `Substitution` (string?, the reason when the line's
// face is not one uxc ships). Carries the trait Story=US9.
[Trait("Story", "US9")]
public sealed class FontMatcherContractTests
{
    private static readonly string Metrics = Path.Combine(TestPaths.RepositoryRoot, "src", "Uxc.Text", "Fonts", "metrics");

    private static readonly string Golden = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "typography");

    private static readonly Lazy<TextLayout> Layout = new(() =>
    {
        PixelMatrix matrix = new ImageIngestor().Ingest(Path.Combine(Golden, "mockup.png")).Matrix;
        PrimitiveDetection detection = new PrimitiveDetector(new SegmentationConfig()).Detect(matrix, new RegionLedger());
        return new TextLineDetector().Detect(new VomBuilder().Build(detection, 1), detection, matrix);
    });

    private sealed record Matched(string Family, int Weight, double Score, string? Substitution);

    private static Matched Match(Box at)
    {
        Type matcher = typeof(TextLineDetector).Assembly.GetType("Uxc.Text.Fonts.FontMatcher")
            ?? throw new InvalidOperationException("Uxc.Text.Fonts.FontMatcher does not exist yet (T158)");
        object instance = Activator.CreateInstance(matcher, Metrics)!;
        MethodInfo match = matcher.GetMethod("Match", [typeof(TextLineGeometry)]) ?? throw new InvalidOperationException("FontMatcher has no Match(TextLineGeometry)");
        // The line the probe overlaps most: probes are size × 8 wide, wider than short lines such as "Bold 700".
        TextLineGeometry line = Layout.Value.Lines.Where(l => l.Bounds.Intersect(at) is not null).OrderByDescending(l => l.Bounds.Intersect(at)!.Value.Area).First();
        object result = match.Invoke(instance, [line])!;
        T Get<T>(string name) => (T)result.GetType().GetProperty(name)!.GetValue(result)!;
        return new Matched(Get<string>("Family"), Get<int>("Weight"), Get<double>("Score"), (string?)result.GetType().GetProperty("Substitution")!.GetValue(result));
    }

    [Fact]
    public void A_metric_table_is_committed_for_every_vendored_family_and_weight()
    {
        // The latin-ext subsets carry no basic Latin glyphs and are not measured (T157): one table per family and weight.
        string[] fonts = [.. Directory.EnumerateFiles(Path.Combine(TestPaths.RepositoryRoot, "vendor", "fonts"), "*-latin-*-normal.woff2", SearchOption.AllDirectories)
            .Where(f => !Path.GetFileName(f).Contains("-latin-ext-", StringComparison.Ordinal))];
        Assert.Equal(20, fonts.Length);   // five families (Arimo since its vendoring) × four weights
        Assert.NotEmpty(fonts);
        Assert.All(fonts, f =>
        {
            string name = Path.GetFileNameWithoutExtension(f).Replace("-latin", string.Empty, StringComparison.Ordinal).Replace("-normal", string.Empty, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(Metrics, name + ".json")), $"no metric table for {name}");
        });
    }

    [Theory]
    [InlineData(121, 70, 40, 700)]     // h1, 40/700
    [InlineData(121, 143, 28, 600)]    // h2, 28/600
    [InlineData(121, 431, 18, 400)]    // Regular 400
    [InlineData(521, 431, 18, 700)]    // Bold 700
    public void Inter_lines_match_inter_at_their_weight_without_substitution(int x, int y, int size, int weight)
    {
        Matched m = Match(new Box(x, y, size * 8, size));

        Assert.Equal("Inter", m.Family);
        Assert.Equal(weight, m.Weight);
        Assert.Null(m.Substitution);
    }

    [Fact]
    public void A_face_uxc_does_not_ship_matches_the_nearest_vendored_one_with_a_lower_score_and_a_recorded_reason()
    {
        Matched courier = Match(new Box(121, 530, 377, 15)), inter = Match(new Box(121, 70, 320, 40));

        Assert.Equal("JetBrains Mono", courier.Family);   // the monospaced vendored face
        Assert.False(string.IsNullOrWhiteSpace(courier.Substitution));
        Assert.True(courier.Score < inter.Score, $"Courier {courier.Score} should match less well than Inter {inter.Score}");
    }
}
