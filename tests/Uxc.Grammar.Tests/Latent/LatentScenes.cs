using System.Collections.Concurrent;
using Cssimg.Core.Pixels;
using Uxc.Core.Geometry;
using Uxc.Grammar.Features;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Baseline.BaselineRules;

namespace Uxc.Grammar.Tests.Latent;

/// <summary>
/// The white-on-white form the latent tests draw (tasks.md T100; spec US3): what a minimalist form shows, at 1× or 2×, in
/// either palette, on a white page (canvas 480×560 CSS px). Only text and two boxes are drawn; every other field is white on
/// white, and its true box is known so the proposer and the features can be checked against it.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>explicit</c>: a drawn 300×36 input under the label "lono" (the sibling that gives fields their width);</item>
/// <item><c>value</c>: a white field under "nol" holding the value "non";</item>
/// <item><c>empty</c>: a white field under "olo", empty: nothing drawn but its label;</item>
/// <item><c>placeholder</c>: a white field with no label holding muted placeholder text;</item>
/// <item><c>area</c>: a 300×90 white text area under "nolo", empty;</item>
/// <item><c>button</c>: a drawn accent button closing the column;</item>
/// <item><c>blank</c>: a field-sized gap at the column's foot with no label and no text (ambiguous: US3 scenario 5);</item>
/// <item><c>stray</c>: a 100×36 box in the empty right half, beside nothing (no context at all);</item>
/// <item><c>cut</c>: a field-sized box whose top edge runs through the label "nol" (not bounded by whitespace).</item>
/// </list>
/// The labels' boxes are in <see cref="Scene.Boxes"/> as <c>label-…</c>.
/// </remarks>
internal static class LatentScenes
{
    /// <summary>The fields a white-on-white form hides (inserted as latent elements by <see cref="WithLatent"/>).</summary>
    public static readonly string[] Hidden = ["value", "empty", "placeholder", "area"];

    private static readonly Rgba Muted = MatrixBuilder.Hex("#8A9099"), Accent = MatrixBuilder.Hex("#0D6EFD"), Border = MatrixBuilder.Hex("#CED4DA");

    private static readonly ConcurrentDictionary<(int, Palette), (Cssimg.Core.Pixels.PixelMatrix, Dictionary<string, Box>)> Drawn = new();

    /// <summary>The styles of the matrix for white-on-white scenes: 1× and 2×, each palette (borders and fills do not apply).</summary>
    public static TheoryData<int, Palette> Styles()
    {
        TheoryData<int, Palette> data = [];
        foreach (int scale in new[] { 1, 2 })
        {
            foreach (Palette palette in Enum.GetValues<Palette>())
            {
                data.Add(scale, palette);
            }
        }

        return data;
    }

    /// <summary>The scene as detected: no latent element inserted (what the proposer sees).</summary>
    public static Scene Form(int scale, Palette palette)
    {
        (Cssimg.Core.Pixels.PixelMatrix m, Dictionary<string, Box> boxes) = Draw(scale, palette);
        return new Scene(Context(m, scale), boxes, Latent: false);
    }

    /// <summary>The scene with latent elements inserted at the named true boxes (what the features and rules score).</summary>
    public static Scene WithLatent(int scale, Palette palette, params string[] keys)
    {
        (Cssimg.Core.Pixels.PixelMatrix m, Dictionary<string, Box> boxes) = Draw(scale, palette);
        return new Scene(Context(m, scale, [.. keys.Select(k => boxes[k])]), boxes, Latent: true);
    }

    /// <summary>The latent element inserted at <paramref name="key"/>'s true box.</summary>
    public static Uxc.Vom.VomElement Element(Scene scene, string key) =>
        scene.Context.Vom.Elements.Single(e => e.BoundaryKind == Uxc.Primitives.BoundaryKind.Latent && e.Bounds == scene.Boxes[key]);

    private static (Cssimg.Core.Pixels.PixelMatrix, Dictionary<string, Box>) Draw(int s, Palette palette) => Drawn.GetOrAdd((s, palette), _ =>
    {
        MatrixStyle style = new(s, false, RadiusStyle.Small, palette, true);
        MatrixBuilder b = MatrixBuilder.For(style, 480, 560);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal);
        Box Css(int x, int y, int w, int h) => new(x * s, y * s, w * s, h * s);

        Word(b, s, 24, 40, "lono", style.Ink);
        boxes["label-explicit"] = WordBox(s, 24, 40, "lono");
        b.RoundedOutline(24 * s, 48 * s, 300 * s, 36 * s, 4 * s, s, Border);
        Word(b, s, 36, 71, "lon", style.Ink);
        boxes["explicit"] = Css(24, 48, 300, 36);

        Word(b, s, 24, 110, "nol", style.Ink);
        boxes["label-value"] = WordBox(s, 24, 110, "nol");
        Word(b, s, 36, 141, "non", style.Ink);
        boxes["value"] = Css(24, 118, 300, 36);

        Word(b, s, 24, 180, "olo", style.Ink);
        boxes["label-empty"] = WordBox(s, 24, 180, "olo");
        boxes["empty"] = Css(24, 188, 300, 36);

        Word(b, s, 36, 281, "nolo lon", Muted);
        boxes["placeholder"] = Css(24, 258, 300, 36);

        Word(b, s, 24, 320, "nolo", style.Ink);
        boxes["label-area"] = WordBox(s, 24, 320, "nolo");
        boxes["area"] = Css(24, 328, 300, 90);

        b.RoundedRect(24 * s, 446 * s, 300 * s, 38 * s, 4 * s, Accent);
        Word(b, s, 160, 470, "no", MatrixBuilder.White);
        boxes["button"] = Css(24, 446, 300, 38);

        boxes["blank"] = Css(24, 494, 300, 36);
        boxes["stray"] = Css(360, 188, 100, 36);
        boxes["cut"] = Css(24, 104, 300, 36);   // its top edge runs through the label "nol"
        return (b.Build(), boxes);
    });

    /// <summary>A feature value on a latent element, by name (the T102 features are looked up in the built-in registry).</summary>
    public static FeatureValue Feature(string feature, Scene scene, string key) =>
        BaselineRules.Features.Evaluate(feature, Element(scene, key), scene.Context, FeatureParameters.Empty);
}
