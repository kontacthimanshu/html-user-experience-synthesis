using Cssimg.Core.Pixels;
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

namespace Uxc.Grammar.Tests.Features.Geometric;

/// <summary>
/// Synthetic scenes for the geometric extractors, drawn in CSS px and multiplied by the device scale, so every scene
/// exists at 1× and 2× (rule test matrix: resolutions).
/// </summary>
internal static class GeometricScene
{
    public static readonly Rgba White = MatrixBuilder.White;
    public static readonly Rgba Ink = MatrixBuilder.Hex("#1B1B34");
    public static readonly Rgba Grey = MatrixBuilder.Hex("#DEE2E6");
    public static readonly Rgba Orange = MatrixBuilder.Hex("#FF6500");
    public static readonly Rgba Accent = MatrixBuilder.Hex("#0D6EFD");

    // Form scene boxes, in CSS px.
    public static readonly Box Label1 = new(20, 18, 32, 12);
    public static readonly Box Input1 = new(20, 38, 300, 36);
    public static readonly Box Label2 = new(20, 88, 32, 12);
    public static readonly Box Input2 = new(20, 108, 300, 36);
    public static readonly Box Label3 = new(20, 158, 32, 12);
    public static readonly Box TextArea = new(20, 178, 300, 96);
    public static readonly Box Checkbox = new(20, 290, 18, 18);
    public static readonly Box CheckboxLabel = new(46, 293, 22, 12);
    public static readonly Box Button = new(220, 286, 100, 34);

    // Shape scene boxes, in CSS px.
    public static readonly Box Circle = new(20, 20, 16, 16);
    public static readonly Box Pill = new(60, 18, 48, 20);
    public static readonly Box Square = new(140, 14, 60, 30);
    public static readonly Box Rounded = new(230, 14, 60, 30);

    /// <summary>A labelled form: two inputs (the first holding a value), a text area, a checked checkbox with its label, and a button.</summary>
    public static InferenceContext Form(int s, Rgba? border = null, Rgba? boxFill = null)
    {
        Rgba edge = border ?? Grey, fill = boxFill ?? White;
        MatrixBuilder b = new(400 * s, 330 * s, White);
        Word(b, s, 20, 30, "lono");
        Input(b, s, Input1, edge, fill);
        Word(b, s, 32, 61, "nol");
        Word(b, s, 20, 100, "nolo");
        Input(b, s, Input2, edge, fill);
        Word(b, s, 20, 170, "lono");
        Input(b, s, TextArea, edge, fill);
        b.RoundedRect(Checkbox.X * s, Checkbox.Y * s, Checkbox.Width * s, Checkbox.Height * s, 3 * s, Accent);
        Word(b, s, 46, 305, "lon");
        b.RoundedRect(Button.X * s, Button.Y * s, Button.Width * s, Button.Height * s, 4 * s, Accent);
        Word(b, s, 257, 307, "non", White);
        return Context(b.Build(), s);
    }

    /// <summary>Shapes: a circle, a pill, a square-cornered and a 6 px-rounded rectangle.</summary>
    public static InferenceContext Shapes(int s)
    {
        MatrixBuilder b = new(320 * s, 60 * s, White);
        b.Ellipse(Circle.X * s, Circle.Y * s, Circle.Width * s, Circle.Height * s, Orange);
        b.RoundedRect(Pill.X * s, Pill.Y * s, Pill.Width * s, Pill.Height * s, Pill.Height * s / 2.0, Accent);
        b.Fill(Square.X * s, Square.Y * s, Square.Width * s, Square.Height * s, Accent);
        b.RoundedRect(Rounded.X * s, Rounded.Y * s, Rounded.Width * s, Rounded.Height * s, 6 * s, Accent);
        return Context(b.Build(), s);
    }

    /// <summary>An inline field: a label to the left of a bordered input.</summary>
    public static InferenceContext InlineField(int s)
    {
        MatrixBuilder b = new(320 * s, 60 * s, White);
        Word(b, s, 20, 36, "lono");
        Input(b, s, InlineInput, Grey, White);
        return Context(b.Build(), s);
    }

    /// <summary>The inline field's input, in CSS px.</summary>
    public static readonly Box InlineInput = new(70, 14, 200, 30);

    /// <summary>Builds the inference context for <paramref name="m"/> at device scale <paramref name="s"/>.</summary>
    public static InferenceContext Context(PixelMatrix m, int s, Func<Uxc.Vom.Vom, Uxc.Vom.Vom>? amend = null)
    {
        Uxc.Vom.Vom vom = new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(m, new RegionLedger()), s);
        vom = amend?.Invoke(vom) ?? vom;
        SpatialGraph graph = new SpatialGraphBuilder().Build(vom);
        return new InferenceContext(vom, graph, new RelationalGeometryBuilder().Build(vom, graph));
    }

    /// <summary>A white-on-white field: a label over an undrawn input holding a value; the input is inferred as a latent element.</summary>
    public static (InferenceContext Context, VomElement Latent) LatentField(int s)
    {
        MatrixBuilder b = new(400 * s, 120 * s, White);
        Word(b, s, 20, 30, "lono");
        Word(b, s, 32, 61, "nol");
        InferenceContext context = Context(b.Build(), s, vom => new VomBuilder().AddInferred(vom,
            new InferredElement(PrimitiveType.Rectangle, Scaled(Input1, s), new Uxc.Core.Colors.Color(255, 255, 255), new Confidence(0.7, ConfidenceState.Probable))));
        return (context, context.Vom.Elements.Single(e => e.BoundaryKind == BoundaryKind.Latent));
    }

    /// <summary>The element (of <paramref name="type"/>, if given) whose bounds match the CSS-px <paramref name="box"/> at scale <paramref name="s"/> within <paramref name="slack"/> CSS px.</summary>
    public static VomElement At(InferenceContext context, Box box, int s, PrimitiveType? type = null, int slack = 2) =>
        context.Vom.Elements.Single(e => (type is null || e.PrimitiveType == type)
            && Math.Abs(e.Bounds.X - (box.X * s)) <= slack * s && Math.Abs(e.Bounds.Y - (box.Y * s)) <= slack * s
            && Math.Abs(e.Bounds.Right - (box.Right * s)) <= slack * s && Math.Abs(e.Bounds.Bottom - (box.Bottom * s)) <= slack * s);

    /// <summary><paramref name="b"/> in device px at scale <paramref name="s"/>.</summary>
    public static Box Scaled(Box b, int s) => new(b.X * s, b.Y * s, b.Width * s, b.Height * s);

    // A 1 CSS px bordered, 4 px-rounded box: the edge colour, with the fill inset by one pixel.
    private static void Input(MatrixBuilder b, int s, Box box, Rgba edge, Rgba fill)
    {
        b.RoundedRect(box.X * s, box.Y * s, box.Width * s, box.Height * s, 4 * s, edge);
        b.RoundedRect((box.X + 1) * s, (box.Y + 1) * s, (box.Width - 2) * s, (box.Height - 2) * s, 3 * s, fill);
    }

    // Block letters (2 px strokes, cap height 12, x-height 8, in CSS px) on a baseline, as in ContentClassifierTests.
    private static void Word(MatrixBuilder b, int s, int x, int baseline, string glyphs, Rgba? ink = null)
    {
        Rgba c = ink ?? Ink;
        void F(int fx, int fy, int w, int h) => b.Fill(fx * s, fy * s, w * s, h * s, c);
        foreach (char g in glyphs)
        {
            switch (g)
            {
                case 'l':
                    F(x, baseline - 12, 2, 12);
                    x += 5;
                    break;
                case 'o':
                    b.Border(x * s, (baseline - 8) * s, 7 * s, 8 * s, c, 2 * s);
                    x += 10;
                    break;
                case 'n':
                    F(x, baseline - 8, 2, 8);
                    F(x, baseline - 8, 7, 2);
                    F(x + 5, baseline - 8, 2, 8);
                    x += 10;
                    break;
            }
        }
    }
}
