using System.Collections.Concurrent;
using Uxc.Core.Geometry;
using Uxc.Grammar.Features;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Rules.Baseline.BaselineRules;

namespace Uxc.Grammar.Tests.Rules.Baseline;

/// <summary>A drawn scene with the device-pixel boxes of its parts.</summary>
internal sealed record Scene(InferenceContext Context, IReadOnlyDictionary<string, Box> Boxes, bool Latent);

/// <summary>
/// Scenes for the baseline rules, drawn in a matrix style (CSS px × scale). Each scene is detected once per (kind, style)
/// and shared, since primitive detection dominates the cost and the scenes are immutable.
/// </summary>
internal static class BaselineScenes
{
    private static readonly ConcurrentDictionary<(string Kind, MatrixStyle Style), Lazy<Scene>> Cache = new();

    private static Scene Memo(string kind, MatrixStyle style, Func<MatrixStyle, Scene> draw) =>
        Cache.GetOrAdd((kind, style), key => new Lazy<Scene>(() => draw(key.Style))).Value;

    /// <summary>
    /// A small form (canvas 360×240 CSS px): two labelled inputs (the first holding a value), and a filled primary button
    /// with a centred caption below them. White-on-white styles (no border, page fill) leave the inputs undrawn; they are
    /// then inserted as latent elements, as US3's inference would.
    /// </summary>
    public static Scene Form(MatrixStyle style) => Memo(nameof(Form), style, DrawForm);

    private static Scene DrawForm(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 360, 240);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal);

        Word(b, s, 24, 40, "lono", style.Ink);
        boxes["label1"] = WordBox(s, 24, 40, "lono");
        boxes["input1"] = Control(b, style, 24, 48, 300, 36, out bool latent);
        Word(b, s, 36, 71, "nol", style.Ink);
        boxes["value1"] = WordBox(s, 36, 71, "nol");

        Word(b, s, 24, 110, "nolo", style.Ink);
        boxes["label2"] = WordBox(s, 24, 110, "nolo");
        boxes["input2"] = Control(b, style, 24, 118, 300, 36, out _);

        MatrixStyle accent = style with { Bordered = false, FillEqualsParent = false };
        b.RoundedRect(24 * s, 180 * s, 120 * s, 36 * s, accent.RadiusPx(36), style.Accent);
        boxes["button"] = new Box(24 * s, 180 * s, 120 * s, 36 * s);
        Word(b, s, 70, 202, "non", MatrixBuilder.White);

        InferenceContext context = Context(b.Build(), s, latent ? [boxes["input1"], boxes["input2"]] : null);
        return new Scene(context, boxes, latent);
    }

    /// <summary>An isolated bare rectangle (no label, no text, no siblings): the negative for input-like and button rules.</summary>
    public static Scene BareRectangle(MatrixStyle style) => Memo(nameof(BareRectangle), style, DrawBareRectangle);

    private static Scene DrawBareRectangle(MatrixStyle style)
    {
        MatrixBuilder b = MatrixBuilder.For(style, 360, 240);
        Box box = Control(b, style, 80, 100, 200, 40, out bool latent);
        return new Scene(Context(b.Build(), style.Scale, latent ? [box] : null), new Dictionary<string, Box> { ["rect"] = box }, latent);
    }

    /// <summary>
    /// A labelled box with a short centred caption: evidence for both an input (label above, form context) and a button
    /// (centred content). The ambiguous case for the control rules.
    /// </summary>
    public static Scene LabelledCentredBox(MatrixStyle style) => Memo(nameof(LabelledCentredBox), style, DrawLabelledCentredBox);

    private static Scene DrawLabelledCentredBox(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 360, 240);
        Word(b, s, 24, 40, "lono", style.Ink);
        Box box = Control(b, style, 24, 48, 160, 36, out bool latent);
        Word(b, s, 90, 71, "non", style.Ink);
        return new Scene(Context(b.Build(), s, latent ? [box] : null), new Dictionary<string, Box> { ["box"] = box }, latent);
    }

    /// <summary>
    /// A page of text roles (canvas 360×280 CSS px): a heading (twice the size, heavier), a label directly above an input,
    /// a help line below the input (body text, longer, not attached above a control), and a short stray line far from
    /// any control.
    /// </summary>
    public static Scene Text(MatrixStyle style) => Memo(nameof(Text), style, DrawText);

    private static Scene DrawText(MatrixStyle style)
    {
        int s = style.Scale;
        MatrixBuilder b = MatrixBuilder.For(style, 360, 280);
        Dictionary<string, Box> boxes = new(StringComparer.Ordinal);

        Word(b, s, 24, 48, "lono nol", style.Ink, k: 2);
        boxes["heading"] = WordBox(s, 24, 48, "lono nol", k: 2);

        Word(b, s, 24, 92, "lono", style.Ink);
        boxes["label"] = WordBox(s, 24, 92, "lono");
        boxes["input"] = Control(b, style, 24, 100, 300, 36, out bool latent);

        Word(b, s, 24, 160, "nol lono nol lono nolo", style.Ink);
        boxes["help"] = WordBox(s, 24, 160, "nol lono nol lono nolo");

        Word(b, s, 300, 256, "nolo", style.Ink);
        boxes["stray"] = WordBox(s, 300, 256, "nolo");

        return new Scene(Context(b.Build(), s, latent ? [boxes["input"]] : null), boxes, latent);
    }
}
