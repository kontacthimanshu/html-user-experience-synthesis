using System.Collections.Concurrent;
using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Grammar.Features;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Spatial;
using Uxc.Testing.Builders;
using Uxc.Vom;
using static Uxc.Grammar.Tests.Rules.Baseline.BaselineRules;

namespace Uxc.Grammar.Tests.Rules.Containers;

/// <summary>
/// A detected container scene: its context, the device-px box of each named part, and the parts inserted as inferred
/// elements (structural groups, and containers the style leaves invisible).
/// </summary>
public sealed record ContainerScene(InferenceContext Context, IReadOnlyDictionary<string, Box> Boxes, IReadOnlyDictionary<string, PrimitiveType> InferredTypes)
{
    /// <summary>The parts inserted as inferred elements.</summary>
    public IReadOnlySet<string> Inferred { get; } = InferredTypes.Keys.ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The element of part <paramref name="key"/>: the inserted element for an inferred part, else the drawn (non-text)
    /// element at its box (IoU ≥ 0.7). A failure names what the detector made of those pixels instead.
    /// </summary>
    public VomElement Element(string key)
    {
        Box box = Boxes[key];
        if (Inferred.Contains(key))
        {
            return Context.Vom.Elements.Single(e => e.BoundaryKind == BoundaryKind.Latent && e.Bounds == box && e.PrimitiveType == InferredTypes[key]);
        }

        VomElement? best = Context.Vom.Elements.Where(e => e.PrimitiveType != PrimitiveType.TextRegion && e.BoundaryKind == BoundaryKind.Explicit)
            .OrderByDescending(e => e.Bounds.IoU(box)).ThenBy(e => e.Id).FirstOrDefault();
        Assert.True(best is not null && best.Bounds.IoU(box) >= 0.7,
            $"no drawn element for {key} at {box}; nearest: {best?.Id} {best?.PrimitiveType} {best?.Bounds} (IoU {best?.Bounds.IoU(box):0.##})");
        return best!;
    }
}

/// <summary>
/// Scenes for the US4 container rules (tasks.md T109), drawn in a matrix style (CSS px × scale) with the block letters of
/// <see cref="Word"/>. Each scene is detected once per (kind, style) and shared.
/// </summary>
/// <remarks>
/// <para>
/// <b>Drawn containers</b> (cards, panels, bars, alerts, dialogs) are boxes in the style: fill, border and radius. In a
/// white-on-white style (no border, the page's fill) they leave no pixels, and are inserted as inferred rectangles, as US3's
/// inference would. <b>Structural containers</b> (forms, form groups, sections, lists, tabs, toolbars, breadcrumbs,
/// pagination, accordions, tables, grids) are groups of drawn members with no box of their own: each is inserted as an
/// inferred <see cref="PrimitiveType.CompositeRegion"/> spanning its members, which is what the container inferrer
/// proposes (T114) for its rules to score. Inserted elements adopt what they enclose.
/// </para>
/// <para>Some marks are intrinsic, whatever the style: a fieldset's outline, a modal's backdrop, a tooltip's dark fill.</para>
/// </remarks>
internal static class ContainerScenes
{
    private static readonly ConcurrentDictionary<(string Kind, MatrixStyle Style), Lazy<ContainerScene>> Cache = new();

    private static ContainerScene Memo(string kind, MatrixStyle style, Action<Canvas> draw) =>
        Cache.GetOrAdd((kind, style), key => new Lazy<ContainerScene>(() =>
        {
            Canvas c = new(key.Style, Sizes[key.Kind]);
            draw(c);
            return c.Detect();
        })).Value;

    private static readonly Dictionary<string, (int W, int H)> Sizes = new(StringComparer.Ordinal)
    {
        [nameof(Boxes)] = (680, 560),
        [nameof(Sections)] = (680, 340),
        [nameof(Form)] = (680, 400),
        [nameof(Fieldsets)] = (680, 540),
        [nameof(Navigation)] = (800, 600),
        [nameof(Lists)] = (720, 540),
        [nameof(Modal)] = (800, 560),
        [nameof(Dialog)] = (800, 560),
        [nameof(Feedback)] = (720, 420),
        [nameof(Tables)] = (760, 680),
    };

    /// <summary>A canvas in one style, recording named parts and the parts to insert.</summary>
    private sealed class Canvas
    {
        private int _members;

        public Canvas(MatrixStyle style, (int W, int H) size)
        {
            Style = style;
            B = MatrixBuilder.For(style, size.W, size.H);
        }

        public MatrixStyle Style { get; }

        public int S => Style.Scale;

        public MatrixBuilder B { get; }

        public Dictionary<string, Box> Boxes { get; } = new(StringComparer.Ordinal);

        public List<(string Key, PrimitiveType Type)> Insert { get; } = [];

        public bool Invisible => Style.FillEqualsParent && !Style.Bordered;

        public Box Css(double x, double y, double w, double h) => new((int)(x * S), (int)(y * S), (int)(w * S), (int)(h * S));

        /// <summary>
        /// The style's radius for a w × h CSS px box, in device px, at most half its shorter side. A pill on a box over 128 px
        /// both ways is drawn with 32 px corners: a stadium-shaped panel or sidebar is no container shape, and detection breaks
        /// the long 1 px anti-aliased arc of such an end into specks, or chains it into the page (a detection limit, not a
        /// rule's concern).
        /// </summary>
        public double Radius(int w, int h) => Math.Min(Math.Min(Style.RadiusPx(h), Math.Min(w, h) * S / 2.0), Math.Min(w, h) > 128 ? 32 * S : double.MaxValue);

        /// <summary>
        /// The left inset that keeps content inside a w × h CSS px box in the style: 16 px, or clear of its rounded end (a
        /// pill-shaped card's content sits in its straight middle, as a designer would place it).
        /// </summary>
        public int Inset(int w, int h) => Math.Max(16, (int)Math.Ceiling(Radius(w, h) / S) + 8);

        /// <summary>A box in the style (fill, radius, 1 px border when bordered), its radius clamped to fit.</summary>
        public void Draw(int x, int y, int w, int h)
        {
            B.RoundedRect(x * S, y * S, w * S, h * S, Radius(w, h), Style.Fill);
            if (Style.Bordered)
            {
                B.RoundedOutline(x * S, y * S, w * S, h * S, Radius(w, h), S, Style.BorderColor);
            }
        }

        /// <summary>A container box in the style; inserted as an inferred rectangle when the style leaves it invisible.</summary>
        public Box Box(string key, int x, int y, int w, int h)
        {
            Draw(x, y, w, h);
            Box b = Css(x, y, w, h);
            Boxes[key] = b;
            if (Invisible)
            {
                Insert.Add((key, PrimitiveType.Rectangle));
            }

            return b;
        }

        /// <summary>
        /// A member box in the style (a list row, a page button, a grid card); inserted as an inferred rectangle when the style
        /// leaves it invisible, as US3's inference would.
        /// </summary>
        public void Member(int x, int y, int w, int h)
        {
            Draw(x, y, w, h);
            if (Invisible)
            {
                string key = $"member-{_members++}";
                Boxes[key] = Css(x, y, w, h);
                Insert.Add((key, PrimitiveType.Rectangle));
            }
        }

        /// <summary>A structural group spanning CSS (x, y, w, h): no pixels, inserted as an inferred composite region.</summary>
        public Box Group(string key, int x, int y, int w, int h)
        {
            Box b = Css(x, y, w, h);
            Boxes[key] = b;
            Insert.Add((key, PrimitiveType.CompositeRegion));
            return b;
        }

        public void Text(int x, int baseline, string glyphs, Rgba? ink = null, int k = 1) => Word(B, S, x, baseline, glyphs, ink ?? Style.Ink, k);

        public void Fill(int x, int y, int w, int h, Rgba color) => B.Fill(x * S, y * S, w * S, h * S, color);

        /// <summary>A filled button with a white caption.</summary>
        public void Button(int x, int y, int w, int h, Rgba? fill = null)
        {
            B.RoundedRect(x * S, y * S, w * S, h * S, Math.Min(Style.RadiusPx(h), h * S / 2.0), fill ?? Style.Accent);
            Text(x + (w / 2) - 7, y + (h / 2) + 4, "lo", MatrixBuilder.White);
        }

        /// <summary>A downward chevron 12 CSS px wide.</summary>
        public void Chevron(int x, int y, Rgba color)
        {
            Stroke(x, y, x + 6, y + 6, color);
            Stroke(x + 6, y + 6, x + 12, y, color);
        }

        /// <summary>A slash 10 CSS px tall (a breadcrumb separator).</summary>
        public void Slash(int x, int baseline, Rgba color) => Stroke(x + 6, baseline - 10, x, baseline, color);

        private void Stroke(double x1, double y1, double x2, double y2, Rgba color)
        {
            double dx = x2 - x1, dy = y2 - y1, len = Math.Sqrt((dx * dx) + (dy * dy)), nx = -dy / len, ny = dx / len;
            B.Polygon(color, ((x1 + nx) * S, (y1 + ny) * S), ((x2 + nx) * S, (y2 + ny) * S), ((x2 - nx) * S, (y2 - ny) * S), ((x1 - nx) * S, (y1 - ny) * S));
        }

        public ContainerScene Detect()
        {
            PixelMatrix m = B.Build();
            Uxc.Vom.Vom vom = new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(m, new RegionLedger()), S);
            Color page = new(Style.Page.R, Style.Page.G, Style.Page.B);
            foreach ((string key, PrimitiveType type) in Insert)
            {
                vom = new VomBuilder().AddInferred(vom, new InferredElement(type, Boxes[key], page, new Confidence(0.7, ConfidenceState.Probable)));
            }

            SpatialGraph graph = new SpatialGraphBuilder().Build(vom);
            InferenceContext context = new(vom, graph, new RelationalGeometryBuilder().Build(vom, graph), pixels: m);
            return new ContainerScene(context, Boxes, Insert.ToDictionary(i => i.Key, i => i.Type, StringComparer.Ordinal));
        }
    }

    private static Rgba Header(MatrixStyle s) => s.Palette == Palette.BootstrapLike ? MatrixBuilder.Hex("#E9ECEF") : MatrixBuilder.Hex("#FFC9A3");

    private static Rgba Dark(MatrixStyle s) => s.Palette == Palette.BootstrapLike ? MatrixBuilder.Hex("#212529") : MatrixBuilder.Hex("#1B1B34");

    // ---- Cards and panels ------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>card</c>: a box holding a heading, two lines and a button, padded 16 px. <c>panel</c>: a box whose top 40 px are a
    /// distinct header band holding its title, two lines below. <c>empty</c>: a large box holding nothing (FR-077: size alone).
    /// <c>lone</c>: a large box holding one short word. <c>headed</c>: a header band with its title over an empty body.
    /// </summary>
    public static ContainerScene Boxes(MatrixStyle style) => Memo(nameof(Boxes), style, c =>
    {
        c.Box("card", 24, 24, 300, 184);
        int cx = 24 + c.Inset(300, 184);
        c.Text(cx, 64, "lono", k: 2);
        c.Text(cx, 100, "nolo n");
        c.Text(cx, 124, "lon on");
        c.Button(cx, 148, 96, 32);

        Panel(c, "panel", 352, 24, 300, 184, body: true);
        c.Box("empty", 24, 232, 300, 160);
        c.Box("lone", 352, 232, 300, 160);
        c.Text(352 + c.Inset(300, 160), 264, "lo");
        Panel(c, "headed", 24, 416, 300, 120, body: false);
    });

    private static void Panel(Canvas c, string key, int x, int y, int w, int h, bool body)
    {
        c.Box(key, x, y, w, h);
        int inset = Math.Max(1, (int)Math.Ceiling(c.Radius(w, h) / c.S));   // clear of the corners
        c.Fill(x + inset, y + 2, w - (2 * inset), 40, Header(c.Style));   // 1 px clear of the border, so the ring stays whole
        c.Text(x + Math.Max(16, inset + 8), y + 28, "lono");
        if (body)
        {
            c.Text(x + c.Inset(w, h), y + 76, "nol non");
            c.Text(x + c.Inset(w, h), y + 100, "lono l");
        }
    }

    /// <summary>
    /// <c>section</c>: a heading, three lines and a box below it, on the page with nothing drawn around them.
    /// <c>loose</c>: three words scattered with no heading or alignment. <c>heading-only</c>: a heading with nothing under it.
    /// </summary>
    public static ContainerScene Sections(MatrixStyle style) => Memo(nameof(Sections), style, c =>
    {
        c.Group("section", 16, 16, 320, 200);
        c.Text(24, 48, "nolon", k: 2);
        c.Text(24, 80, "lon nol on");
        c.Text(24, 100, "no lo nol");
        c.Text(24, 120, "lon lo");
        c.Member(24, 140, 200, 60);

        c.Group("loose", 360, 16, 300, 200);
        c.Text(380, 40, "lo");
        c.Text(560, 120, "nol");
        c.Text(420, 196, "on");

        c.Group("heading-only", 16, 240, 320, 80);
        c.Text(24, 276, "nolon", k: 2);
    });

    // ---- Forms ----------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>form</c>: three label–input groups (<c>g1</c>–<c>g3</c>, the label 8 px above its input) and a button row
    /// (<c>actions</c>). <c>words</c>: two stacked lines and no control. <c>bare-input</c>: an input with no label.
    /// <c>far</c>: a label 56 px above its input. <c>single</c>: one labelled input on its own.
    /// </summary>
    public static ContainerScene Form(MatrixStyle style) => Memo(nameof(Form), style, c =>
    {
        int[] labels = [40, 112, 184];
        for (int i = 0; i < 3; i++)
        {
            c.Text(24, labels[i], i switch { 0 => "lono", 1 => "nol", _ => "olon" });
            Input(c, $"g{i + 1}-input", 24, labels[i] + 8);
            c.Group($"g{i + 1}", 24, labels[i] - 12, 300, 56);
        }

        c.Button(24, 252, 96, 36);
        c.B.RoundedOutline(132 * c.S, 252 * c.S, 96 * c.S, 36 * c.S, Math.Min(c.Style.RadiusPx(36), 18 * c.S), c.S, c.Style.Accent);
        c.Text(166, 274, "no", c.Style.Accent);
        c.Group("actions", 24, 252, 204, 36);
        c.Group("form", 16, 20, 320, 276);

        c.Text(360, 40, "lono nol");
        c.Text(360, 64, "nol lo");
        c.Group("words", 360, 28, 300, 40);

        Input(c, "bare-input", 360, 100);
        c.Group("bare", 352, 92, 316, 52);

        c.Text(360, 180, "nolo");
        Input(c, "far-input", 360, 236);
        c.Group("far", 360, 168, 300, 104);

        c.Text(360, 316, "lon");
        Input(c, "single-input", 360, 324);
        c.Group("single", 360, 304, 300, 56);
    });

    // An input in the style; inserted as a latent rectangle when the style leaves it invisible (US3).
    private static void Input(Canvas c, string key, int x, int y, int w = 300) => c.Box(key, x, y, w, 36);

    /// <summary>
    /// <c>fieldset</c>: an outline (always drawn) with its legend on the top edge and two label–input groups inside.
    /// <c>titled</c>: an outlined box with its title inside, not on the edge. <c>legend-only</c>: an outline with a legend
    /// holding one line and no fields.
    /// </summary>
    public static ContainerScene Fieldsets(MatrixStyle style) => Memo(nameof(Fieldsets), style, c =>
    {
        Rgba edge = c.Style.Bordered ? c.Style.BorderColor : MatrixBuilder.Hex("#ADB5BD");
        void Outline(string key, int x, int y, int w, int h, bool legend)
        {
            c.B.RoundedOutline(x * c.S, y * c.S, w * c.S, h * c.S, Math.Min(c.Style.RadiusPx(h), 12 * c.S), c.S, edge);
            c.Boxes[key] = c.Css(x, y, w, h);
            if (legend)
            {
                c.Fill(x + 12, y - 8, 52, 16, c.Style.Page);
                c.Text(x + 16, y + 6, "lono");
            }
        }

        Outline("fieldset", 24, 40, 300, 220, legend: true);
        c.Text(40, 80, "nol");
        Input(c, "fs-input1", 40, 88, 268);
        c.Text(40, 152, "lon");
        Input(c, "fs-input2", 40, 160, 268);

        Outline("titled", 352, 40, 300, 220, legend: false);
        c.Text(368, 72, "lono");
        c.Text(368, 112, "nol lon");
        c.Text(368, 136, "on nol");

        Outline("legend-only", 24, 300, 300, 120, legend: true);
        c.Text(40, 344, "nol lon on");
    });

    // ---- Navigation -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>navbar</c>: a full-width bar at the top (8 px in from the page's edges: a rounded box pressed into a corner of the
    /// image leaks its interior into the page through its anti-aliased corner) (brand, three links, the first active: accent and underlined).
    /// <c>sidebar</c>: a full-height column on the left, 8 px under the navbar and in from the page's edges (four items, the first highlighted). In the main area:
    /// <c>tabs</c> (three labels on a rule, the first active), <c>toolbar</c> (three icon buttons 24 px apart), <c>breadcrumb</c> (three
    /// items separated by slashes, the last current), <c>pagination</c> (five page boxes, the second active). Negatives and
    /// ambiguous cases (<c>crumb2</c>'s items are both links: none is current): <c>footer</c> (a bar at the bottom), <c>column</c> (a short narrow box), <c>linkrow</c> (words in a
    /// row, nothing else), <c>flat-tabs</c> (labels on a rule, none active), <c>pair</c> (two icon buttons),
    /// <c>pages-flat</c> (page boxes, none active), <c>crumb2</c> (two items, one slash).
    /// </summary>
    public static ContainerScene Navigation(MatrixStyle style) => Memo(nameof(Navigation), style, c =>
    {
        Rgba accent = c.Style.Accent, rule = c.Style.Bordered ? c.Style.BorderColor : MatrixBuilder.Hex("#ADB5BD");

        c.Box("navbar", 8, 8, 784, 48);   // off the page's edges, as the sidebar
        c.Text(8 + c.Inset(784, 48), 40, "lon", k: 2);
        c.Text(140, 34, "lono", accent);
        c.Fill(140, 42, 37, 2, accent);
        c.Text(220, 34, "nol");
        c.Text(290, 34, "olon");

        c.Box("sidebar", 8, 64, 172, 528);   // 8 px off the page's edges: a rounded box pressed into a corner of the image leaks into the page
        int top = 64 + c.Inset(172, 528);   // the items start below the sidebar's rounded top
        c.B.RoundedRect(16 * c.S, top * c.S, 148 * c.S, 32 * c.S, Math.Min(c.Style.RadiusPx(32), 16 * c.S), accent);   // inside the sidebar
        c.Text(28, top + 22, "nolo", MatrixBuilder.White);
        c.Text(28, top + 62, "lon");
        c.Text(28, top + 102, "olo");
        c.Text(28, top + 142, "nol");

        // Tabs: the first active (accent, a 3 px underline), on a 1 px rule.
        c.Text(220, 104, "lono", accent);
        c.Fill(212, 113, 56, 3, accent);
        c.Text(300, 104, "nol");
        c.Text(380, 104, "olon");
        c.Fill(204, 116, 560, 1, rule);
        c.Group("tabs", 204, 80, 560, 37);

        // Buttons 24 px apart: closer, outlined white squares holding a glyph are read as one line of large text (a ring
        // looks like an "o"), a detection limit for outlined icon buttons.
        // Each holds a glyph (as an icon font would draw it). Outlined squares holding plain marks are read as one line of large
        // text (a ring looks like an "o"); holding text, each ring is a box around its content.
        string[] icons = ["l", "n", "lo", "ln"];
        void IconButton(int x, int icon)
        {
            c.Member(x, 140, 32, 32);
            c.Text(x + 10, 162, icons[icon]);
        }

        for (int i = 0; i < 3; i++)   // three: four identical rings evenly spaced in a row are read as a word
        {
            IconButton(204 + (i * 56), i);
        }

        c.Group("toolbar", 204, 140, 144, 32);
        IconButton(460, 0);
        IconButton(516, 1);
        c.Group("pair", 460, 140, 88, 32);

        // Separators 20 px from the words (closer, text-line detection reads "lon / nol" as one line of text).
        c.Text(204, 220, "lon", accent);
        c.Slash(250, 220, rule);
        c.Text(276, 220, "nol", accent);
        c.Slash(322, 220, rule);
        c.Text(348, 220, "olo");
        c.Group("breadcrumb", 204, 206, 176, 16);

        Pages(c, "pagination", 204, 250, active: 1);
        Pages(c, "pages-flat", 204, 420, active: -1);

        c.Text(204, 340, "lono");
        c.Text(260, 340, "nol");
        c.Text(316, 340, "olon");
        c.Group("linkrow", 204, 326, 160, 16);

        c.Text(220, 394, "lono");
        c.Text(300, 394, "nol");
        c.Text(380, 394, "olon");
        c.Fill(204, 406, 560, 1, rule);
        c.Group("flat-tabs", 204, 370, 560, 37);

        c.Text(204, 490, "lon", accent);
        c.Slash(250, 490, rule);
        c.Text(276, 490, "nol", accent);
        c.Group("crumb2", 204, 476, 104, 16);

        c.Box("column", 680, 140, 100, 160);
        c.Text(696, 176, "nol");
        c.Text(696, 204, "lon");

        c.Box("footer", 188, 540, 612, 60);
        c.Text(208, 576, "lon");
    });

    // Page boxes 32 × 32, or 40 × 32 when pill-shaped (a pill-shaped square is a circle, and outlined circles holding glyphs
    // read as a line of large "O"s; outlined 40 × 32 rectangles holding glyphs merge into a line of text too).
    private static void Pages(Canvas c, string key, int x, int y, int active)
    {
        string[] glyphs = ["l", "o", "n", "lo", "ln"];
        int w = c.Style.Radius == RadiusStyle.Pill ? 40 : 32, inset = (w / 2) - 6, step = w + 24;   // 24 px apart, as the toolbar
        for (int i = 0; i < 5; i++)
        {
            if (i == active)
            {
                c.B.RoundedRect((x + (i * step)) * c.S, y * c.S, w * c.S, 32 * c.S, Math.Min(c.Style.RadiusPx(32), 16 * c.S), c.Style.Accent);
                c.Text(x + (i * step) + inset, y + 22, glyphs[i], MatrixBuilder.White);
            }
            else
            {
                c.Member(x + (i * step), y, w, 32);
                c.Text(x + (i * step) + inset, y + 22, glyphs[i]);
            }
        }

        c.Group(key, x, y, (4 * step) + w, 32);
    }

    // ---- Lists and accordions -------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>list</c>: four equal rows, each a bullet and a word. <c>mixed</c>: a heading, a line and a button (no repetition).
    /// <c>pair</c>: two rows only. <c>accordion</c>: three headers with chevrons, the second open (a body under it).
    /// <c>accordion-closed</c>: three headers, all collapsed. <c>one-header</c>: a single header with a chevron.
    /// </summary>
    public static ContainerScene Lists(MatrixStyle style) => Memo(nameof(Lists), style, c =>
    {
        void Row(int x, int y)
        {
            c.Member(x, y, 300, 40);
            c.B.Ellipse((x + 12) * c.S, (y + 15) * c.S, 10 * c.S, 10 * c.S, c.Style.Accent);
            c.Text(x + 32, y + 26, "nolo");
        }

        for (int i = 0; i < 4; i++)
        {
            Row(24, 24 + (44 * i));
        }

        c.Group("list", 24, 24, 300, 172);

        c.Text(360, 56, "nolon", k: 2);
        c.Text(360, 90, "lon nol on");
        c.Button(360, 110, 96, 36);
        c.Group("mixed", 360, 24, 300, 122);

        Row(360, 170);
        Row(360, 214);
        c.Group("pair", 360, 170, 300, 84);

        void Header(int x, int y)
        {
            c.Member(x, y, 300, 40);
            c.Text(x + 16, y + 26, "lono");
            c.Chevron(x + 272, y + 17, c.Style.Ink);
        }

        Header(24, 240);
        Header(24, 284);
        c.Member(24, 325, 300, 71);   // the open body, 1 px under its header (touching 1 px borders merge into one region)
        c.Text(40, 352, "nol lon");
        c.Text(40, 376, "on nol");
        Header(24, 400);
        c.Group("accordion", 24, 240, 300, 200);

        Header(360, 300);
        Header(360, 344);
        Header(360, 388);
        c.Group("accordion-closed", 360, 300, 300, 128);

        Header(24, 470);
        c.Group("one-header", 24, 470, 300, 40);
    });

    // ---- Overlays and feedback ------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>modal</c>: a box over a page dimmed by a backdrop (everything behind at half lightness), holding a heading, a line
    /// and two buttons, overlapping the dimmed content. <c>empty-modal</c>: a box over the same backdrop holding nothing but
    /// one word. <c>dim-card</c>: a card in the page under the backdrop, dimmed with it.
    /// </summary>
    public static ContainerScene Modal(MatrixStyle style) => Memo(nameof(Modal), style, c =>
    {
        Rgba dim = MatrixBuilder.Hex("#7F7F7F"), dimInk = new((byte)(c.Style.Ink.R / 2), (byte)(c.Style.Ink.G / 2), (byte)(c.Style.Ink.B / 2), 255);
        c.Fill(0, 0, 800, 560, dim);
        for (int i = 0; i < 4; i++)
        {
            c.Text(24, 40 + (48 * i), "nolo lon nol", dimInk);
        }

        MatrixStyle white = c.Style with { FillEqualsParent = true };
        c.B.Box(white, 240, 120, 320, 200);
        c.Boxes["modal"] = c.Css(240, 120, 320, 200);
        c.Text(264, 164, "lono", k: 2);
        c.Text(264, 200, "nol lon on");
        c.Button(352, 264, 88, 36);
        c.Button(452, 264, 88, 36, MatrixBuilder.Hex("#6C757D"));

        c.B.Box(white, 600, 360, 160, 120);
        c.Boxes["empty-modal"] = c.Css(600, 360, 160, 120);
        c.Text(616, 392, "lo");

        // An in-page card under the backdrop, dimmed with everything else: content, not an overlay.
        Rgba fill = Header(c.Style), dimFill = new((byte)(fill.R / 2), (byte)(fill.G / 2), (byte)(fill.B / 2), 255);
        c.B.RoundedRect(24 * c.S, 260 * c.S, 180 * c.S, 140 * c.S, Math.Min(c.Style.RadiusPx(140), 12 * c.S), dimFill);
        c.Boxes["dim-card"] = c.Css(24, 260, 180, 140);
        c.Text(40, 296, "lono", dimInk, k: 2);
        c.Text(40, 330, "nol lon", dimInk);
    });

    /// <summary>
    /// <c>dialog</c>: a box floating over page content (overlapping a line of it, no backdrop), holding a heading, a line and
    /// two buttons. <c>card</c>: an in-flow card overlapping nothing. <c>floating-word</c>: a floating box over content
    /// holding one word.
    /// </summary>
    public static ContainerScene Dialog(MatrixStyle style) => Memo(nameof(Dialog), style, c =>
    {
        for (int i = 0; i < 6; i++)
        {
            c.Text(24, 40 + (40 * i), "nolo lon nol on lono nol lon");
        }

        c.Box("dialog", 160, 60, 320, 200);
        c.Text(184, 104, "lono", k: 2);
        c.Text(184, 140, "nol lon on");
        c.Button(272, 204, 88, 36);
        c.Button(372, 204, 88, 36, MatrixBuilder.Hex("#6C757D"));

        c.Box("card", 24, 320, 300, 184);
        c.Text(40, 360, "lono", k: 2);
        c.Text(40, 396, "nolo n");
        c.Button(40, 440, 96, 32);

        c.Text(520, 160, "nolo lon nol on");
        c.Text(520, 200, "lon nol on lono");
        c.Box("floating-word", 540, 170, 160, 60);
        c.Text(556, 206, "lo");
    });

    /// <summary>
    /// <c>alert</c>: a wide tinted bar holding an icon mark and a line of text. <c>card</c>: a card (heading, lines,
    /// button). <c>bar</c>: a wide bar holding a short word and no icon. <c>tooltip</c>: a small dark box with a white word
    /// and a pointer under it, pointing at a button. <c>dark-button</c>: a dark box with a white word and no pointer.
    /// <c>light-tip</c>: a light box with a word and a pointer.
    /// </summary>
    public static ContainerScene Feedback(MatrixStyle style) => Memo(nameof(Feedback), style, c =>
    {
        c.Box("alert", 24, 24, 600, 52);
        c.B.Ellipse(40 * c.S, 38 * c.S, 24 * c.S, 24 * c.S, c.Style.Accent);
        c.Text(48, 56, "l", MatrixBuilder.White);
        c.Text(80, 56, "nol lon on lono nol");

        c.Box("card", 24, 100, 280, 160);
        c.Text(40, 140, "lono", k: 2);
        c.Text(40, 176, "nolo n");
        c.Button(40, 200, 96, 32);

        c.Box("bar", 24, 284, 600, 52);
        c.Text(40, 316, "lo");

        Tip(c, "tooltip", 360, 120, Dark(c.Style), MatrixBuilder.White);
        c.Button(380, 176, 80, 32);
        c.B.RoundedRect(500 * c.S, 120 * c.S, 120 * c.S, 32 * c.S, 4 * c.S, Dark(c.Style));
        c.Boxes["dark-button"] = c.Css(500, 120, 120, 32);
        c.Text(540, 141, "lo", MatrixBuilder.White);
        Tip(c, "light-tip", 360, 360, Header(c.Style), c.Style.Ink);
    });

    private static void Tip(Canvas c, string key, int x, int y, Rgba fill, Rgba ink)
    {
        c.B.RoundedRect(x * c.S, y * c.S, 120 * c.S, 32 * c.S, 4 * c.S, fill);
        c.B.Polygon(fill, ((x + 52) * c.S, (y + 32) * c.S), ((x + 68) * c.S, (y + 32) * c.S), ((x + 60) * c.S, (y + 40) * c.S));
        c.Boxes[key] = c.Css(x, y, 120, 32);
        c.Text(x + 40, y + 21, "lon", ink);
    }

    // ---- Tables and grids -----------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>table</c>: a header row (header fill) and four body rows on 1 px rules, odd rows in the style's fill, four
    /// aligned columns. <c>ragged</c>: four rows whose cells start at different x row to row. <c>short</c>: a header row and
    /// one body row. <c>grid</c>: two rows of three equal cards with gaps.
    /// </summary>
    public static ContainerScene Tables(MatrixStyle style) => Memo(nameof(Tables), style, c =>
    {
        Rgba rule = c.Style.Bordered ? c.Style.BorderColor : MatrixBuilder.Hex("#ADB5BD");
        int[] cols = [36, 140, 244, 348];
        void TableRows(int x, int y, int rows, Func<int, int, int> cellX)
        {
            c.Fill(x, y, 440, 36, Header(c.Style));
            for (int k = 0; k < 4; k++)
            {
                c.Text(cellX(0, k), y + 24, "lono");
            }

            c.Fill(x, y + 36, 440, 2, rule);
            for (int r = 1; r <= rows; r++)
            {
                int top = y + 38 + (40 * (r - 1));
                if (r % 2 == 1)
                {
                    c.Fill(x, top, 440, 39, c.Style.Fill);
                }

                c.Fill(x, top + 39, 440, 1, rule);
                for (int k = 0; k < 4; k++)
                {
                    c.Text(cellX(r, k), top + 25, k == 0 ? "lo" : "nol");
                }
            }
        }

        TableRows(24, 24, 4, (_, k) => cols[k]);
        c.Group("table", 24, 24, 440, 198);

        TableRows(24, 250, 4, (r, k) => cols[k] - 12 + (((r * 7) + (k * 13)) % 4 * 14));
        c.Group("ragged", 24, 250, 440, 198);

        Rgba ruleShort = rule;
        c.Fill(492, 24, 244, 36, Header(c.Style));
        c.Text(504, 48, "lono");
        c.Text(612, 48, "nol");
        c.Fill(492, 60, 244, 2, ruleShort);
        c.Text(504, 87, "lo");
        c.Text(612, 87, "nol");
        c.Fill(492, 101, 244, 1, ruleShort);
        c.Group("short", 492, 24, 244, 78);

        for (int r = 0; r < 2; r++)
        {
            for (int k = 0; k < 3; k++)
            {
                int x = 24 + (k * 236), y = 470 + (r * 104);
                c.Member(x, y, 220, 96);
                c.Text(x + 16, y + 36, "lono");
                c.Text(x + 16, y + 64, "nol lon");
            }
        }

        c.Group("grid", 24, 470, 692, 200);
    });
}
