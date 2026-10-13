using System.Collections.Concurrent;
using Cssimg.Core.Pixels;
using Uxc.Core.Geometry;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Baseline.BaselineRules;

namespace Uxc.Grammar.Tests.Rules.Controls;

/// <summary>
/// Scenes for the US2 control rules (tasks.md T081), drawn in a matrix style (CSS px × scale) with the block letters of
/// <see cref="BaselineRules.Word"/>. Each scene is detected once per (kind, style) and shared. Box keys name the parts the
/// tests look up; all boxes are device px.
/// </summary>
internal static class ControlScenes
{
    private static readonly ConcurrentDictionary<(string Kind, MatrixStyle Style), Lazy<Scene>> Cache = new();

    private static readonly Rgba Grey = MatrixBuilder.Hex("#6C757D"), Danger = MatrixBuilder.Hex("#DC3545"), Muted = MatrixBuilder.Hex("#ADB5BD"),
        Track = MatrixBuilder.Hex("#F1F3F5");

    private static Scene Memo(string kind, MatrixStyle style, Func<MatrixStyle, Scene> draw) =>
        Cache.GetOrAdd((kind, style), key => new Lazy<Scene>(() => draw(key.Style))).Value;

    private static Box Css(int s, double x, double y, double w, double h) => new((int)(x * s), (int)(y * s), (int)(w * s), (int)(h * s));

    // ---- Glyphs (CSS px, scaled) -----------------------------------------------------------------------------------

    /// <summary>A straight stroke of <paramref name="width"/> CSS px from (x1, y1) to (x2, y2).</summary>
    private static void Line(MatrixBuilder b, int s, double x1, double y1, double x2, double y2, double width, Rgba color)
    {
        double dx = x2 - x1, dy = y2 - y1, len = Math.Sqrt((dx * dx) + (dy * dy)), nx = -dy / len * width / 2, ny = dx / len * width / 2;
        b.Polygon(color, ((x1 + nx) * s, (y1 + ny) * s), ((x2 + nx) * s, (y2 + ny) * s), ((x2 - nx) * s, (y2 - ny) * s), ((x1 - nx) * s, (y1 - ny) * s));
    }

    private static void Magnifier(MatrixBuilder b, int s, double x, double y, Rgba color)
    {
        b.RoundedOutline(x * s, y * s, 11 * s, 11 * s, 5.5 * s, 2 * s, color);
        Line(b, s, x + 9, y + 9, x + 15, y + 15, 2, color);
    }

    private static void Check(MatrixBuilder b, int s, double x, double y, Rgba color)
    {
        Line(b, s, x + 4, y + 8.5, x + 7, y + 11.5, 2, color);
        Line(b, s, x + 7, y + 11.5, x + 12.5, y + 5, 2, color);
    }

    private static void Chevron(MatrixBuilder b, int s, double x, double y, Rgba color)
    {
        Line(b, s, x + 3, y + 6, x + 8, y + 11, 2, color);
        Line(b, s, x + 8, y + 11, x + 13, y + 6, 2, color);
    }

    private static void Plus(MatrixBuilder b, int s, double x, double y, Rgba color)
    {
        b.Fill((int)((x + 1) * s), (int)((y + 7) * s), 14 * s, 2 * s, color);
        b.Fill((int)((x + 7) * s), (int)((y + 1) * s), 2 * s, 14 * s, color);
    }

    // A photograph-like patch: a smooth two-axis gradient with deterministic grain, optionally clipped to a circle.
    private static void Photo(MatrixBuilder b, Box box, bool circle = false)
    {
        double cx = box.X + (box.Width / 2.0), cy = box.Y + (box.Height / 2.0), r = Math.Min(box.Width, box.Height) / 2.0;
        for (int y = box.Y; y < box.Bottom; y++)
        {
            for (int x = box.X; x < box.Right; x++)
            {
                if (circle && Math.Pow(x + 0.5 - cx, 2) + Math.Pow(y + 0.5 - cy, 2) > r * r)
                {
                    continue;
                }

                double u = (x - box.X) / (double)box.Width, v = (y - box.Y) / (double)box.Height;
                int grain = (int)((((uint)(x * 73856093) ^ (uint)(y * 19349663)) % 41) - 20);
                b.Pixel(x, y, new Rgba(Byte((70 * (1 - v)) + (40 * v) + grain), Byte((110 * (1 - v)) + (130 * v) + grain), Byte((200 * (1 - v)) + (60 * v) + (40 * u) + grain), 255));
            }
        }

        static byte Byte(double v) => (byte)Math.Clamp((int)Math.Round(v), 0, 255);
    }

    // ---- Small controls ---------------------------------------------------------------------------------------------

    /// <summary>The state of a small control.</summary>
    public enum Mark
    {
        /// <summary>Unchecked, unselected or off.</summary>
        Off,

        /// <summary>Checked, selected or on.</summary>
        On,

        /// <summary>Indeterminate (checkbox only).</summary>
        Mixed,
    }

    private static double SmallRadius(MatrixStyle style) => Math.Min(style.RadiusPx(16), 8 * style.Scale);

    private static Box Checkbox(MatrixBuilder b, MatrixStyle style, int x, int y, Mark mark, double? radius = null)
    {
        int s = style.Scale;
        double r = radius ?? SmallRadius(style);
        if (mark == Mark.Off)
        {
            b.RoundedRect(x * s, y * s, 16 * s, 16 * s, r, style.Bordered ? style.Page : style.Fill);
            if (style.Bordered)
            {
                b.RoundedOutline(x * s, y * s, 16 * s, 16 * s, r, s, style.BorderColor);
            }
        }
        else
        {
            b.RoundedRect(x * s, y * s, 16 * s, 16 * s, r, style.Accent);
            if (mark == Mark.On)
            {
                Check(b, s, x, y, MatrixBuilder.White);
            }
            else
            {
                b.Fill((x + 4) * s, (y + 7) * s, 8 * s, 2 * s, MatrixBuilder.White);
            }
        }

        return Css(s, x, y, 16, 16);
    }

    private static Box Radio(MatrixBuilder b, MatrixStyle style, int x, int y, Mark mark)
    {
        int s = style.Scale;
        if (mark == Mark.On)
        {
            b.Ellipse(x * s, y * s, 16 * s, 16 * s, style.Accent);
            b.Ellipse((x + 2) * s, (y + 2) * s, 12 * s, 12 * s, style.Page);
            b.Ellipse((x + 5) * s, (y + 5) * s, 6 * s, 6 * s, style.Accent);
        }
        else if (style.Bordered)
        {
            b.Ellipse(x * s, y * s, 16 * s, 16 * s, style.BorderColor);
            b.Ellipse((x + 1) * s, (y + 1) * s, 14 * s, 14 * s, style.Page);
        }
        else
        {
            b.Ellipse(x * s, y * s, 16 * s, 16 * s, style.Fill);
        }

        return Css(s, x, y, 16, 16);
    }

    private static Box Toggle(MatrixBuilder b, MatrixStyle style, int x, int y, Mark mark)
    {
        int s = style.Scale;
        if (mark == Mark.On)
        {
            b.RoundedRect(x * s, y * s, 34 * s, 18 * s, 9 * s, style.Accent);
            b.Ellipse((x + 19) * s, (y + 3) * s, 12 * s, 12 * s, MatrixBuilder.White);
        }
        else
        {
            b.RoundedRect(x * s, y * s, 34 * s, 18 * s, 9 * s, style.Bordered ? style.Page : style.Fill);
            if (style.Bordered)
            {
                b.RoundedOutline(x * s, y * s, 34 * s, 18 * s, 9 * s, s, style.BorderColor);
            }

            b.Ellipse((x + 3) * s, (y + 3) * s, 12 * s, 12 * s, Muted);
        }

        return Css(s, x, y, 34, 18);
    }

    /// <summary>
    /// A tall control box (textarea, list box) in <paramref name="style"/>, its radius capped at 12 CSS px: at "pill" a tall box
    /// would become a stadium whose rows and text stick out of its rounded ends, which no design does. Pill therefore draws
    /// these boxes like the large radius. White-on-white boxes are left undrawn, as by <see cref="BaselineRules.Control"/>.
    /// </summary>
    private static Box TallBox(MatrixBuilder b, MatrixStyle style, int x, int y, int w, int h)
    {
        int s = style.Scale;
        double r = Math.Min(style.RadiusPx(h), 12 * s);
        b.RoundedRect(x * s, y * s, w * s, h * s, r, style.Fill);
        if (style.Bordered)
        {
            b.RoundedOutline(x * s, y * s, w * s, h * s, r, s, style.BorderColor);
        }

        return Css(s, x, y, w, h);
    }

    private static Box Filled(MatrixBuilder b, MatrixStyle style, int x, int y, int w, int h, Rgba fill, Rgba ink, string caption)
    {
        int s = style.Scale;
        b.RoundedRect(x * s, y * s, w * s, h * s, style.RadiusPx(h), fill);
        Box text = WordBox(1, 0, 0, caption);
        Word(b, s, x + ((w - text.Width) / 2), y + (h / 2) + 5, caption, ink);
        return Css(s, x, y, w, h);
    }

    // ---- Scenes -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// Labelled inputs (canvas 360×440 CSS px): a text input holding a value, a password input with masked dots, a search
    /// input with a magnifier and muted placeholder, a numeric input with a value and an up/down spinner, and a textarea
    /// with two lines and a resize grip. White-on-white styles leave the boxes undrawn; they are inserted as latent elements.
    /// </summary>
    public static Scene Inputs(MatrixStyle style) => Memo(nameof(Inputs), style, DrawInputs);

    private static Scene DrawInputs(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 360, 440);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal);

        Word(b, s, 24, 40, "lono", style.Ink);
        boxes["label"] = WordBox(s, 24, 40, "lono");
        boxes["text"] = Control(b, style, 24, 48, 300, 36, out bool latent);
        Word(b, s, 36, 71, "nol", style.Ink);

        Word(b, s, 24, 110, "nolo", style.Ink);
        boxes["password"] = Control(b, style, 24, 118, 300, 36, out _);
        for (int i = 0; i < 8; i++)
        {
            b.Ellipse((36 + (i * 12)) * s, 133 * s, 6 * s, 6 * s, style.Ink);
        }

        Word(b, s, 24, 180, "lol", style.Ink);
        boxes["search"] = Control(b, style, 24, 188, 300, 36, out _);
        Magnifier(b, s, 34, 200, Grey);
        Word(b, s, 56, 211, "nolo nol", Grey);

        Word(b, s, 24, 250, "noon", style.Ink);
        boxes["numeric"] = Control(b, style, 24, 258, 300, 36, out _);
        Word(b, s, 36, 281, "lo", style.Ink);
        b.Fill(298 * s, 259 * s, s, 34 * s, style.Bordered ? style.BorderColor : Muted);
        b.Polygon(style.Ink, (304 * s, 271 * s), (316 * s, 271 * s), (310 * s, 265 * s));
        b.Polygon(style.Ink, (304 * s, 281 * s), (310 * s, 287 * s), (316 * s, 281 * s));
        boxes["spinner"] = Css(s, 304, 265, 12, 22);

        Word(b, s, 24, 320, "olo", style.Ink);
        boxes["textarea"] = TallBox(b, style, 24, 328, 300, 90);
        Word(b, s, 36, 352, "nol lono nol", style.Ink);
        Word(b, s, 36, 372, "lono nol", style.Ink);
        Line(b, s, 312, 414, 320, 406, 1, Grey);
        Line(b, s, 316, 414, 320, 410, 1, Grey);

        string[] fields = ["text", "password", "search", "numeric", "textarea"];
        return new Scene(Context(b.Build(), s, latent ? [.. fields.Select(f => boxes[f])] : null), boxes, latent);
    }

    /// <summary>
    /// Small choice controls (canvas 360×320 CSS px), each with a label to its right: checked, unchecked and indeterminate
    /// checkboxes stacked; a vertical radio pair (selected, unselected); a horizontal radio pair (selected, unselected);
    /// and an on and an off toggle.
    /// </summary>
    public static Scene Choices(MatrixStyle style) => Memo(nameof(Choices), style, DrawChoices);

    private static Scene DrawChoices(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 360, 320);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal)
        {
            ["checked"] = Checkbox(b, style, 24, 24, Mark.On),
            ["unchecked"] = Checkbox(b, style, 24, 54, Mark.Off),
            ["mixed"] = Checkbox(b, style, 24, 84, Mark.Mixed),
            ["radio-on"] = Radio(b, style, 24, 132, Mark.On),
            ["radio-off"] = Radio(b, style, 24, 162, Mark.Off),
            ["radio-h-on"] = Radio(b, style, 24, 210, Mark.On),
            ["radio-h-off"] = Radio(b, style, 120, 210, Mark.Off),
            ["toggle-on"] = Toggle(b, style, 24, 250, Mark.On),
            ["toggle-off"] = Toggle(b, style, 24, 284, Mark.Off),
        };

        foreach ((int x, int y, string word) in new[] { (50, 37, "lono"), (50, 67, "nol"), (50, 97, "lonol"), (50, 145, "nolo"), (50, 175, "lol"), (50, 223, "non"), (146, 223, "olo"), (68, 264, "nolo"), (68, 298, "lono") })
        {
            Word(b, s, x, y, word, style.Ink);
        }

        return new Scene(Context(b.Build(), s), boxes, Latent: false);
    }

    /// <summary>
    /// Selection controls (canvas 400×280 CSS px): a labelled select holding a value with a chevron at its right; a labelled
    /// single-select list box (4 rows, row 2 highlighted, scrollbar); and a labelled multi-select list box (rows 2 and 3
    /// highlighted, scrollbar).
    /// </summary>
    public static Scene Selection(MatrixStyle style) => Memo(nameof(Selection), style, DrawSelection);

    private static Scene DrawSelection(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 400, 280);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal);

        Word(b, s, 24, 40, "lono", style.Ink);
        boxes["select"] = Control(b, style, 24, 48, 300, 36, out bool latent);
        Word(b, s, 36, 71, "nol", style.Ink);
        Chevron(b, s, 300, 58, style.Ink);

        Word(b, s, 24, 112, "nol", style.Ink);
        boxes["single"] = ListBox(b, style, 24, 120, [1]);
        Word(b, s, 200, 112, "lol", style.Ink);
        boxes["multi"] = ListBox(b, style, 200, 120, [1, 2]);

        return new Scene(Context(b.Build(), s, latent ? [boxes["select"], boxes["single"], boxes["multi"]] : null), boxes, latent);
    }

    private static Box ListBox(MatrixBuilder b, MatrixStyle style, int x, int y, int[] highlighted, bool scrollbar = true)
    {
        int s = style.Scale;
        Box box = TallBox(b, style, x, y, 160, 116);
        string[] rows = ["nol", "lono", "non", "olo"];
        for (int i = 0; i < rows.Length; i++)
        {
            int top = y + 1 + (28 * i);
            bool on = highlighted.Contains(i);
            if (on)
            {
                b.Fill((x + 1) * s, top * s, 148 * s, 28 * s, style.Accent);
            }

            Word(b, s, x + 10, top + 19, rows[i], on ? MatrixBuilder.White : style.Ink);
        }

        if (scrollbar)
        {
            b.Fill((x + 149) * s, (y + 1) * s, 10 * s, 114 * s, Track);
            b.RoundedRect((x + 151.5) * s, (y + 5) * s, 5 * s, 48 * s, 2.5 * s, Muted);
        }

        return box;
    }

    /// <summary>
    /// Range controls (canvas 360×220 CSS px): a labelled slider (pill track, accent fill to 60 %, round thumb), a labelled
    /// progress bar (track in the style's radius, 40 % accent fill, no thumb), and a labelled plain 2 px line with no thumb.
    /// </summary>
    public static Scene Ranges(MatrixStyle style) => Memo(nameof(Ranges), style, DrawRanges);

    private static Scene DrawRanges(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 360, 220);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal);

        Word(b, s, 24, 40, "lono", style.Ink);
        b.RoundedRect(24 * s, 57 * s, 240 * s, 6 * s, 3 * s, style.BorderColor);
        b.RoundedRect(24 * s, 57 * s, 144 * s, 6 * s, 3 * s, style.Accent);
        b.Ellipse(159 * s, 51 * s, 18 * s, 18 * s, style.Accent);
        boxes["slider"] = Css(s, 24, 51, 240, 18);
        boxes["thumb"] = Css(s, 159, 51, 18, 18);

        Word(b, s, 24, 100, "nolo", style.Ink);
        double r = Math.Min(style.RadiusPx(12), 6 * s);
        b.RoundedRect(24 * s, 112 * s, 240 * s, 12 * s, r, style.Fill);
        b.RoundedRect(24 * s, 112 * s, 96 * s, 12 * s, r, style.Accent);
        boxes["progress"] = Css(s, 24, 112, 240, 12);

        Word(b, s, 24, 160, "nol", style.Ink);
        b.Fill(24 * s, 170 * s, 240 * s, 2 * s, style.Ink);
        boxes["line"] = Css(s, 24, 170, 240, 2);

        return new Scene(Context(b.Build(), s), boxes, Latent: false);
    }

    /// <summary>
    /// Buttons, a badge and a link (canvas 420×220 CSS px): primary (accent), secondary (grey) and danger (red) filled
    /// buttons with white captions; an outlined button (accent border and caption); an icon-only square with a plus; a
    /// link-style button (accent caption, no box) in the same row; a pill badge beside a line of text; and an underlined
    /// accent link.
    /// </summary>
    public static Scene Buttons(MatrixStyle style) => Memo(nameof(Buttons), style, DrawButtons);

    private static Scene DrawButtons(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 420, 220);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal)
        {
            ["primary"] = Filled(b, style, 24, 40, 96, 38, style.Accent, MatrixBuilder.White, "non"),
            ["secondary"] = Filled(b, style, 132, 40, 108, 38, Grey, MatrixBuilder.White, "lono"),
            ["danger"] = Filled(b, style, 252, 40, 88, 38, Danger, MatrixBuilder.White, "nol"),
        };

        b.RoundedRect(24 * s, 100 * s, 104 * s, 38 * s, style.RadiusPx(38), style.Page);
        b.RoundedOutline(24 * s, 100 * s, 104 * s, 38 * s, style.RadiusPx(38), s, style.Accent);
        Word(b, s, 24 + ((104 - WordBox(1, 0, 0, "lolo").Width) / 2), 124, "lolo", style.Accent);   // centred, as Filled's captions (T093)
        boxes["outlined"] = Css(s, 24, 100, 104, 38);

        b.RoundedRect(140 * s, 100 * s, 38 * s, 38 * s, style.RadiusPx(38), style.Page);
        b.RoundedOutline(140 * s, 100 * s, 38 * s, 38 * s, style.RadiusPx(38), s, Muted);
        Plus(b, s, 151, 111, style.Ink);
        boxes["icon-only"] = Css(s, 140, 100, 38, 38);

        Word(b, s, 196, 124, "lono", style.Accent);
        boxes["link-style"] = WordBox(s, 196, 124, "lono");

        b.RoundedRect(24 * s, 160 * s, 40 * s, 20 * s, 10 * s, style.Accent);
        Word(b, s, 35, 174, "no", MatrixBuilder.White);
        boxes["badge"] = Css(s, 24, 160, 40, 20);
        Word(b, s, 72, 175, "lono nol", style.Ink);

        Word(b, s, 200, 175, "nolo lon", style.Accent);
        Box link = WordBox(s, 200, 175, "nolo lon");
        b.Fill(link.X, 177 * s, link.Width, s, style.Accent);
        boxes["link"] = new Box(link.X, link.Y, link.Width, (178 * s) - link.Y);

        return new Scene(Context(b.Build(), s), boxes, Latent: false);
    }

    /// <summary>
    /// Media (canvas 360×220 CSS px): a 160×100 photograph-like patch; two 16 px icons side by side (a magnifier and a plus);
    /// and a 48 px avatar (a textured circle) with a name beside it.
    /// </summary>
    public static Scene Media(MatrixStyle style) => Memo(nameof(Media), style, DrawMedia);

    private static Scene DrawMedia(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 360, 220);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal);

        boxes["image"] = Css(s, 24, 24, 160, 100);
        Photo(b, boxes["image"]);

        Magnifier(b, s, 220, 30, style.Ink);
        boxes["icon"] = Css(s, 220, 30, 16, 16);
        Plus(b, s, 248, 30, style.Ink);

        boxes["avatar"] = Css(s, 220, 90, 48, 48);
        Photo(b, boxes["avatar"], circle: true);
        Word(b, s, 278, 120, "lono nol", style.Ink);

        return new Scene(Context(b.Build(), s), boxes, Latent: false);
    }


    /// <summary>
    /// Small choice controls with no labels, spaced apart so the detector keeps each one separate (canvas 480×120 CSS px):
    /// checked, unchecked and indeterminate checkboxes; a selected radio drawn as a ring with a dot, a selected radio drawn
    /// filled with a white dot, an unselected radio; an on and an off toggle. For the control features' own tests (T083).
    /// </summary>
    public static Scene LoneChoices(MatrixStyle style) => Memo(nameof(LoneChoices), style, DrawLoneChoices);

    private static Scene DrawLoneChoices(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 480, 120);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal)
        {
            ["checked"] = Checkbox(b, style, 24, 24, Mark.On),
            ["unchecked"] = Checkbox(b, style, 84, 24, Mark.Off),
            ["mixed"] = Checkbox(b, style, 144, 24, Mark.Mixed),
            ["radio-on"] = Radio(b, style, 204, 24, Mark.On),
            ["radio-off"] = Radio(b, style, 324, 24, Mark.Off),
            ["toggle-on"] = Toggle(b, style, 24, 80, Mark.On),
            ["toggle-off"] = Toggle(b, style, 104, 80, Mark.Off),
        };

        // A selected radio in the filled style: an accent disc with a white dot.
        b.Ellipse(264 * s, 24 * s, 16 * s, 16 * s, style.Accent);
        b.Ellipse(269 * s, 29 * s, 6 * s, 6 * s, MatrixBuilder.White);
        boxes["radio-filled"] = Css(s, 264, 24, 16, 16);

        return new Scene(Context(b.Build(), s), boxes, Latent: false);
    }
    // ---- Ambiguous cases: one object each ---------------------------------------------------------------------------

    /// <summary>A single-object scene for an ambiguous case, by name (canvas 360×200 CSS px).</summary>
    public static Scene Ambiguous(string kind, MatrixStyle style) => Memo("ambiguous:" + kind, style, st => DrawAmbiguous(kind, st));

    private static Scene DrawAmbiguous(string kind, MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 360, 200);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal);
        bool latent = false;
        switch (kind)
        {
            case "tall-centred":   // a labelled tall box with one centred word: textarea or a large button
                Word(b, s, 24, 40, "lono", style.Ink);
                boxes["box"] = Control(b, style, 24, 48, 300, 90, out latent);
                Word(b, s, 160, 98, "non", style.Ink);
                break;
            case "dots-unlabelled":   // masked dots with no label or form context
                boxes["box"] = Control(b, style, 24, 48, 300, 36, out latent);
                for (int i = 0; i < 8; i++)
                {
                    b.Ellipse((36 + (i * 12)) * s, 63 * s, 6 * s, 6 * s, style.Ink);
                }

                break;
            case "magnifier-right":   // a labelled field with a magnifier at the right and no placeholder
                Word(b, s, 24, 40, "lono", style.Ink);
                boxes["box"] = Control(b, style, 24, 48, 300, 36, out latent);
                Magnifier(b, s, 300, 60, Grey);
                break;
            case "spinner-unlabelled":   // an empty field with a spinner and no label
                boxes["box"] = Control(b, style, 24, 48, 300, 36, out latent);
                b.Polygon(style.Ink, (304 * s, 61 * s), (316 * s, 61 * s), (310 * s, 55 * s));
                b.Polygon(style.Ink, (304 * s, 71 * s), (310 * s, 77 * s), (316 * s, 71 * s));
                break;
            case "lone-radio":   // one selected circle with no label and no siblings
                boxes["box"] = Radio(b, style, 24, 48, Mark.On);
                break;
            case "round-check":   // a fully rounded box with a check and a label: checkbox or radio
                boxes["box"] = Checkbox(b, style, 24, 48, Mark.On, radius: 8 * s);
                Word(b, s, 50, 61, "lono", style.Ink);
                break;
            case "chevron-centred":   // a box with a centred caption and a chevron, no label: select or dropdown button
                boxes["box"] = Control(b, style, 24, 48, 160, 36, out latent);
                Word(b, s, 80, 71, "non", style.Ink);
                Chevron(b, s, 160, 58, style.Ink);
                break;
            case "lone-capsule":   // an on toggle with no label
                boxes["box"] = Toggle(b, style, 24, 48, Mark.On);
                break;
            case "square-marker":   // a labelled filled track with a square marker: slider or progress
                Word(b, s, 24, 40, "lono", style.Ink);
                b.RoundedRect(24 * s, 57 * s, 240 * s, 6 * s, 3 * s, style.BorderColor);
                b.RoundedRect(24 * s, 57 * s, 144 * s, 6 * s, 3 * s, style.Accent);
                b.Fill(163 * s, 55 * s, 10 * s, 10 * s, style.Accent);
                boxes["box"] = Css(s, 24, 55, 240, 10);
                break;
            case "lone-pill":   // a small accent pill with a caption and nothing around it: badge or small button
                b.RoundedRect(24 * s, 48 * s, 40 * s, 20 * s, 10 * s, style.Accent);
                Word(b, s, 35, 62, "no", MatrixBuilder.White);
                boxes["box"] = Css(s, 24, 48, 40, 20);
                break;
            case "plain-rows":   // a labelled box of stacked rows with no highlight and no scrollbar: list box or textarea
                Word(b, s, 24, 40, "lono", style.Ink);
                boxes["box"] = ListBox(b, style, 24, 48, [], scrollbar: false);
                latent = style.FillEqualsParent && !style.Bordered;
                break;
            case "mid-patch":   // a 40 px photographic square alone: icon or image
                boxes["box"] = Css(s, 24, 48, 40, 40);
                Photo(b, boxes["box"]);
                break;
            case "small-textured-circle":   // a 24 px textured circle beside a name: avatar or icon
                boxes["box"] = Css(s, 24, 48, 24, 24);
                Photo(b, boxes["box"], circle: true);
                Word(b, s, 56, 66, "lono", style.Ink);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "unknown ambiguous scene");
        }

        return new Scene(Context(b.Build(), s, latent ? [boxes["box"]] : null), boxes, latent);
    }
}
