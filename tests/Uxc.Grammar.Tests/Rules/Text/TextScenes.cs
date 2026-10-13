using System.Collections.Concurrent;
using Cssimg.Core.Pixels;
using Uxc.Core.Geometry;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Baseline.BaselineRules;

namespace Uxc.Grammar.Tests.Rules.Text;

/// <summary>
/// Scenes for the US15 styled-text rules (tasks.md T183), drawn in a matrix style (CSS px × scale) with the block letters of
/// <see cref="BaselineRules.Word"/>. Each scene is detected once per (kind, style) and shared. Box keys name the parts the tests
/// look up; all boxes are device px.
/// </summary>
internal static class TextScenes
{
    private static readonly ConcurrentDictionary<(string Kind, MatrixStyle Style), Lazy<Scene>> Cache = new();

    private static readonly Rgba Muted = MatrixBuilder.Hex("#6C757D"), Danger = MatrixBuilder.Hex("#DC3545");

    private static Scene Memo(string kind, MatrixStyle style, Func<MatrixStyle, Scene> draw) =>
        Cache.GetOrAdd((kind, style), key => new Lazy<Scene>(() => draw(key.Style))).Value;

    private static Box Css(int s, double x, double y, double w, double h) => new((int)(x * s), (int)(y * s), (int)(w * s), (int)(h * s));

    /// <summary>A straight stroke of <paramref name="width"/> CSS px from (x1, y1) to (x2, y2).</summary>
    private static void Line(MatrixBuilder b, int s, double x1, double y1, double x2, double y2, double width, Rgba color)
    {
        double dx = x2 - x1, dy = y2 - y1, len = Math.Sqrt((dx * dx) + (dy * dy)), nx = -dy / len * width / 2, ny = dx / len * width / 2;
        b.Polygon(color, ((x1 + nx) * s, (y1 + ny) * s), ((x2 + nx) * s, (y2 + ny) * s), ((x2 - nx) * s, (y2 - ny) * s), ((x1 - nx) * s, (y1 - ny) * s));
    }

    /// <summary>A card: page-coloured, with the style's border when bordered.</summary>
    private static Box Card(MatrixBuilder b, MatrixStyle style, int x, int y, int w, int h)
    {
        int s = style.Scale;
        b.RoundedRect(x * s, y * s, w * s, h * s, 4 * s, style.Page);
        if (style.Bordered)
        {
            b.RoundedOutline(x * s, y * s, w * s, h * s, 4 * s, s, style.BorderColor);
        }

        return Css(s, x, y, w, h);
    }

    /// <summary>A pill: the style's tinted fill and radius, a border when bordered, and a centred caption in the accent.</summary>
    private static Box Pill(MatrixBuilder b, MatrixStyle style, int x, int y, int w, string caption, Rgba? fill = null, Rgba? ink = null, int? captionX = null)
    {
        // A radius larger than half the height is clamped to it, as browsers do (border-radius 12px on a 20 px pill).
        int s = style.Scale, h = 20;
        double radius = Math.Min(style.RadiusPx(h), h * s / 2.0);
        b.RoundedRect(x * s, y * s, w * s, h * s, radius, fill ?? style.Fill);
        if (style.Bordered)
        {
            b.RoundedOutline(x * s, y * s, w * s, h * s, radius, s, style.BorderColor);
        }

        Box text = WordBox(1, 0, 0, caption);
        Word(b, s, captionX ?? x + ((w - text.Width) / 2), y + 14, caption, ink ?? style.Accent);
        return Css(s, x, y, w, h);
    }

    // ---- Scenes ---------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A card (canvas 460×240 CSS px): a heading; a row of three tags with varied short words; a dismissible chip (a word and a
    /// × glyph); and a metadata row (a date-like word and a status pill beside it).
    /// </summary>
    public static Scene CardTags(MatrixStyle style) => Memo(nameof(CardTags), style, DrawCardTags);

    private static Scene DrawCardTags(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 460, 240);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal) { ["card"] = Card(b, style, 16, 16, 420, 200) };
        Word(b, s, 36, 56, "lono nol", style.Ink, k: 2);
        boxes["heading"] = WordBox(s, 36, 56, "lono nol", k: 2);
        boxes["tag-1"] = Pill(b, style, 36, 76, 48, "lon");
        boxes["tag-2"] = Pill(b, style, 92, 76, 40, "no");
        boxes["tag-3"] = Pill(b, style, 140, 76, 60, "lo on");

        // The chip's caption starts at its left, leaving room for the dismiss glyph: × at its right end.
        boxes["chip"] = Pill(b, style, 36, 112, 64, "nol", captionX: 46);
        Line(b, s, 84, 117, 93, 126, 2, style.Accent);
        Line(b, s, 93, 117, 84, 126, 2, style.Accent);
        boxes["chip-dismiss"] = Css(s, 83, 116, 11, 11);

        Word(b, s, 36, 170, "lono nl", Muted);
        boxes["meta-pill"] = Pill(b, style, 100, 156, 44, "nol");
        return new Scene(Context(b.Build(), s), boxes, Latent: false);
    }

    /// <summary>
    /// A table (canvas 480×220 CSS px): a header row and three rows of two text cells and a status pill in the last column,
    /// each pill with a different short word.
    /// </summary>
    public static Scene StatusTable(MatrixStyle style) => Memo(nameof(StatusTable), style, DrawStatusTable);

    private static Scene DrawStatusTable(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 480, 220);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal) { ["table"] = Card(b, style, 16, 16, 448, 180) };
        foreach ((int x, string head) in new[] { (32, "nol"), (140, "lono"), (330, "nolo") })
        {
            Word(b, s, x, 40, head, Muted);
        }

        b.Fill(17 * s, 50 * s, 446 * s, s, style.Bordered ? style.BorderColor : MatrixBuilder.Hex("#DEE2E6"));
        string[] words = ["lon", "no ol", "nolo"];
        for (int i = 0; i < 3; i++)
        {
            int y = 62 + (i * 40);
            Word(b, s, 32, y + 14, "nlo", style.Ink);
            Word(b, s, 140, y + 14, "lono nol", style.Ink);
            boxes[$"status-{i + 1}"] = Pill(b, style, 330, y, 64, words[i]);
        }

        return new Scene(Context(b.Build(), s), boxes, Latent: false);
    }

    /// <summary>
    /// A form footer (canvas 420×220 CSS px): two labelled inputs, then under them, right-aligned, a primary pill and a
    /// secondary pill shaped exactly like tags: real buttons.
    /// </summary>
    public static Scene FormFooter(MatrixStyle style) => Memo(nameof(FormFooter), style, DrawFormFooter);

    private static Scene DrawFormFooter(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 420, 220);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal);
        Word(b, s, 24, 36, "lono", style.Ink);
        boxes["input-1"] = Control(b, style with { Bordered = true }, 24, 44, 360, 36, out _);
        Word(b, s, 24, 104, "nol", style.Ink);
        boxes["input-2"] = Control(b, style with { Bordered = true }, 24, 112, 360, 36, out _);
        boxes["footer-secondary"] = Pill(b, style, 248, 172, 64, "nol");
        boxes["footer-primary"] = Pill(b, style, 320, 172, 64, "non", style.Accent, MatrixBuilder.White);
        return new Scene(Context(b.Build(), s), boxes, Latent: false);
    }

    /// <summary>
    /// A lone pill in a card body (canvas 360×160 CSS px), shaped and coloured like a primary button, with no data column,
    /// metadata row, footer or toolbar: the interactive and non-interactive readings are close (the FR-212 tie).
    /// </summary>
    public static Scene LonePill(MatrixStyle style) => Memo(nameof(LonePill), style, DrawLonePill);

    private static Scene DrawLonePill(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 360, 160);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal) { ["card"] = Card(b, style, 16, 16, 320, 120) };
        Word(b, s, 36, 52, "lono nol", style.Ink, k: 2);
        boxes["pill"] = Pill(b, style, 36, 80, 64, "non", style.Accent, MatrixBuilder.White);
        return new Scene(Context(b.Build(), s), boxes, Latent: false);
    }

    /// <summary>
    /// Corners (canvas 640×200 CSS px): a card with a red band rotated 45° across its top-right corner carrying three glyph
    /// marks along it (a ribbon); a card with the same band and no marks (a decorative stripe); and a card with an unrotated
    /// pill in its top-right corner.
    /// </summary>
    public static Scene Corners(MatrixStyle style) => Memo(nameof(Corners), style, DrawCorners);

    private static Scene DrawCorners(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 640, 200);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal);
        Box Band(int left, int top, int width, bool marks)
        {
            int r = left + width;
            b.Polygon(Danger, ((r - 80) * s, top * s), ((r - 52) * s, top * s), (r * s, (top + 52) * s), (r * s, (top + 80) * s));
            if (marks)
            {
                // Three short white strokes across the band's axis, along the 45° baseline: rotated glyphs.
                for (int i = 0; i < 3; i++)
                {
                    double cx = r - 42 + (i * 7), cy = top + 24 + (i * 7);
                    Line(b, s, cx - 3, cy + 3, cx + 3, cy - 3, 2, MatrixBuilder.White);
                }
            }

            return Css(s, r - 80, top, 80, 80);
        }

        boxes["ribbon-card"] = Card(b, style, 16, 16, 180, 160);
        Word(b, s, 32, 52, "lono", style.Ink, k: 2);
        boxes["ribbon"] = Band(16, 17, 179, marks: true);

        boxes["stripe-card"] = Card(b, style, 220, 16, 180, 160);
        Word(b, s, 236, 52, "nol", style.Ink, k: 2);
        boxes["stripe"] = Band(220, 17, 179, marks: false);

        boxes["corner-card"] = Card(b, style, 424, 16, 180, 160);
        Word(b, s, 440, 52, "lon", style.Ink, k: 2);
        boxes["corner-pill"] = Pill(b, style, 540, 24, 52, "non", Danger, MatrixBuilder.White);
        return new Scene(Context(b.Build(), s), boxes, Latent: false);
    }

    /// <summary>
    /// Text roles (canvas 480×260 CSS px): small spaced text directly above a heading (an eyebrow); a caption below the heading;
    /// and a label directly above an input.
    /// </summary>
    public static Scene Eyebrow(MatrixStyle style) => Memo(nameof(Eyebrow), style, DrawEyebrow);

    private static Scene DrawEyebrow(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 480, 260);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal);
        Word(b, s, 24, 40, "l o n o", style.Accent);
        boxes["eyebrow"] = WordBox(s, 24, 40, "l o n o");
        Word(b, s, 24, 72, "nol lono", style.Ink, k: 2);
        boxes["heading"] = WordBox(s, 24, 72, "nol lono", k: 2);
        Word(b, s, 24, 96, "lono nol no lon", Muted);
        boxes["caption"] = WordBox(s, 24, 96, "lono nol no lon");

        Word(b, s, 24, 168, "lono", style.Ink);
        boxes["label"] = WordBox(s, 24, 168, "lono");
        boxes["input"] = Control(b, style with { Bordered = true }, 24, 176, 300, 36, out _);
        return new Scene(Context(b.Build(), s), boxes, Latent: false);
    }

    /// <summary>
    /// Decorative text (canvas 560×300 CSS px): oversized letters at very low contrast behind nothing (a watermark); an
    /// equally large word in the ink colour (a display heading); and a large mid-grey word (the ambiguous case); with four
    /// lines of body text that set the page's text scale.
    /// </summary>
    public static Scene Watermark(MatrixStyle style) => Memo(nameof(Watermark), style, DrawWatermark);

    private static Scene DrawWatermark(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 560, 300);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal);
        foreach (int baseline in new[] { 24, 40, 56, 72 })   // body text, so the page's text scale is set by it
        {
            Word(b, s, 300, baseline, "lono nol lon", style.Ink);
        }

        Rgba faint = style.Palette == Palette.BootstrapLike ? MatrixBuilder.Hex("#EEF0F2") : MatrixBuilder.Hex("#F6EEE6");
        Word(b, s, 24, 150, "non", faint, k: 4);
        boxes["watermark"] = WordBox(s, 24, 150, "non", k: 4);
        Word(b, s, 300, 150, "non", style.Ink, k: 4);
        boxes["display"] = WordBox(s, 300, 150, "non", k: 4);
        Word(b, s, 24, 270, "non", MatrixBuilder.Hex("#ADB5BD"), k: 3);   // "non": a heavy l stands apart from the rest at 2×
        boxes["grey"] = WordBox(s, 24, 270, "non", k: 3);
        return new Scene(Context(b.Build(), s), boxes, Latent: false);
    }
}
