using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ledger;
using Uxc.Ingestion;
using Uxc.Primitives;
using Uxc.Testing;
using Uxc.Text.Fonts;
using Uxc.Text.Lines;
using Uxc.Vom;

namespace Uxc.Text.Tests.Fonts;

// FontMatcher (tasks.md T158; FR-093, FR-096) beyond the T156 contract: the embedded tables, paragraph line height, letter
// spacing, the fallback set and its order, and the recorded substitution, on the typography golden's measured lines.
public sealed class FontMatcherTests
{
    private static readonly string Metrics = Path.Combine(TestPaths.RepositoryRoot, "src", "Uxc.Text", "Fonts", "metrics");

    private static readonly Lazy<TextLayout> Layout = new(() =>
    {
        PixelMatrix matrix = new ImageIngestor().Ingest(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "typography", "mockup.png")).Matrix;
        PrimitiveDetection detection = new PrimitiveDetector(new SegmentationConfig()).Detect(matrix, new RegionLedger());
        return new TextLineDetector().Detect(new VomBuilder().Build(detection, 1), detection, matrix);
    });

    private static TextLineGeometry[] In(Box area) => [.. Layout.Value.Lines.Where(l => area.Contains(l.Bounds)).OrderBy(l => l.Baseline).ThenBy(l => l.Bounds.X)];

    private static readonly Box H1 = new(110, 60, 460, 60), Body = new(110, 345, 520, 55), Spaced = new(110, 475, 270, 25), Typed = new(110, 525, 400, 25);

    [Fact]
    public void The_embedded_tables_are_the_committed_ones()
    {
        IReadOnlyList<FontMetricTable> embedded = FontMetricTable.Embedded(), committed = FontMetricTable.Load(Metrics);

        Assert.Equal(20, embedded.Count);
        Assert.Equal(committed.Select(t => (t.Family, t.Weight, t.Sha256)), embedded.Select(t => (t.Family, t.Weight, t.Sha256)));
        Assert.Equal(["Arimo", "Inter", "JetBrains Mono", "Roboto", "Source Serif 4"], embedded.Select(t => t.Family).Distinct());
        Assert.All(embedded, t => Assert.Equal(96, t.Advances.Count));   // printable ASCII and the bullet
        Assert.All(embedded, t => Assert.True(t.Advances.ContainsKey('•') && t.Bullet is { } b && b.Top > b.Bottom, $"{t.Family} {t.Weight}: no bullet"));
    }

    [Fact]
    public void A_paragraph_is_matched_once_with_its_baseline_pitch_as_line_height()
    {
        TextLineGeometry[] body = In(Body);
        Assert.Equal(2, body.Length);

        FontMatch m = new FontMatcher().Match(body);

        Assert.Equal(("Inter", 400), (m.Family, m.Weight));
        Assert.Equal(26, m.LineHeight);                     // line-height 26px
        Assert.InRange(m.Size, 15, 17);                     // 16px
        Assert.Null(new FontMatcher().Match(body[0]).LineHeight);
    }

    [Fact]
    public void Letter_spacing_is_reported_only_where_letters_are_spaced_out()
    {
        FontMatcher matcher = new();
        FontMatch spaced = matcher.Match(Assert.Single(In(Spaced))), h1 = matcher.Match(Assert.Single(In(H1)));

        Assert.InRange(spaced.LetterSpacing ?? 0, 2, 4);    // letter-spacing 3px
        Assert.Null(h1.LetterSpacing);
        Assert.InRange(h1.Size, 38, 42);                    // 40px
        Assert.False(h1.Italic);
    }

    [Fact]
    public void Only_configured_fallbacks_are_chosen_and_their_order_settles_faces_the_evidence_cannot_tell_apart()
    {
        IReadOnlyList<FontMetricTable> tables = FontMetricTable.Embedded();
        TextLineGeometry h1 = Assert.Single(In(H1));

        Assert.Equal("Roboto", new FontMatcher(tables, ["Roboto"]).Match(h1).Family);
        Assert.Equal("Roboto", new FontMatcher(tables, ["Roboto", "Inter"]).Match(h1).Family);
        Assert.Equal("Inter", new FontMatcher(tables, ["Inter", "Roboto"]).Match(h1).Family);
        Assert.Throws<ArgumentException>(() => new FontMatcher(tables, ["Comic Sans MS"]));
    }

    [Fact]
    public void A_face_uxc_does_not_ship_is_substituted_with_the_reason_recorded()
    {
        FontMatcher matcher = new();
        FontMatch[] typed = [.. In(Typed).Select(matcher.Match)];
        Assert.NotEmpty(typed);

        Assert.All(typed, m =>
        {
            Assert.Equal("JetBrains Mono", m.Family);
            Assert.True(m.Score < FontMatcher.MinScore, $"score {m.Score}");
            Assert.Contains("nearest is JetBrains Mono 400", m.Substitution, StringComparison.Ordinal);
        });

        // Without the monospaced face the nearest is still a vendored one, and still a substitution.
        FontMatch withoutMono = new FontMatcher(FontMetricTable.Embedded(), ["Inter", "Roboto"]).Match(In(Typed)[0]);
        Assert.Contains(withoutMono.Family, (string[])["Inter", "Roboto"]);
        Assert.NotNull(withoutMono.Substitution);
        Assert.True(withoutMono.Score < typed[0].Score);
    }

    [Fact]
    public void Matching_is_deterministic()
    {
        TextLineGeometry[] all = [.. Layout.Value.Lines];
        static object Key(FontMatch m) => (m.Family, m.Weight, m.Size, m.LineHeight, m.LetterSpacing, m.Score, m.Substitution, m.Table.Sha256);
        Assert.Equal(all.Select(new FontMatcher().Match).Select(Key), all.Select(new FontMatcher(Metrics).Match).Select(Key));
    }
}
