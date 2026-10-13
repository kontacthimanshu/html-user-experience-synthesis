using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Grammar.Features;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Spatial;
using Uxc.Testing;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Grammar.Tests.Rules.Baseline;

/// <summary>
/// The baseline rules as production loads them (tasks.md T061): the built-in <c>rules/</c> folder, validated against every
/// built-in feature extractor, scored together so each rule meets its real competitors.
/// </summary>
internal static class BaselineRules
{
    /// <summary>The rule files under test and the tasks that add them.</summary>
    public static IReadOnlyDictionary<string, string> Files { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["controls/text-input.rule.json"] = "T063",
        ["controls/button.rule.json"] = "T064",
        ["text/label.rule.json"] = "T065",
        ["text/heading.rule.json"] = "T065",
        ["text/paragraph.rule.json"] = "T065",
    };

    public static string Directory { get; } = Path.Combine(TestPaths.RepositoryRoot, "rules");

    /// <summary>
    /// Every public feature extractor in <c>Uxc.Grammar</c> with a parameterless constructor: the built-in registry. Found by
    /// reflection so extractors added by later tasks (the text features of T065) are included without editing these tests.
    /// </summary>
    public static FeatureRegistry Registry()
    {
        FeatureRegistry registry = new();
        foreach (Type t in typeof(IFeatureExtractor).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false, IsPublic: true } && typeof(IFeatureExtractor).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            registry.Register((IFeatureExtractor)Activator.CreateInstance(t)!);
        }

        return registry;
    }

    private static readonly Lazy<(RuleSet Rules, FeatureRegistry Registry)> Loaded = new(() =>
    {
        FeatureRegistry registry = Registry();
        RuleSet set = new RuleLoader().Load([Directory]);
        new RuleValidator(registry.Names).ValidateOrThrow(set);
        return (set, registry);
    });

    /// <summary>The built-in rule set, loaded and validated once.</summary>
    public static RuleSet RuleSet => Loaded.Value.Rules;

    /// <summary>The built-in feature registry the rule set was validated against.</summary>
    public static FeatureRegistry Features => Loaded.Value.Registry;

    /// <summary>Requires <paramref name="file"/> to exist, naming the task that adds it otherwise.</summary>
    public static void RequireRule(string file) =>
        Assert.True(File.Exists(Path.Combine(Directory, file)), $"rules/{file} does not exist yet (tasks.md {Files[file]})");

    /// <summary>
    /// Scores every element of <paramref name="context"/> with the built-in rule set as it stands: each test requires only
    /// its own rule, and meets whichever competitors already exist, as production would.
    /// </summary>
    public static CandidateScoring Score(InferenceContext context) => new CandidateScorer(Loaded.Value.Registry).Score(Loaded.Value.Rules, context);

    /// <summary>The inference context of a matrix, with optional latent (white-on-white) elements inserted.</summary>
    public static InferenceContext Context(PixelMatrix m, int scale, IReadOnlyList<Box>? latent = null, Color? latentFill = null)
    {
        Uxc.Vom.Vom vom = new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(m, new RegionLedger()), scale);
        foreach (Box box in latent ?? [])
        {
            vom = new VomBuilder().AddInferred(vom, new InferredElement(PrimitiveType.Rectangle, box, latentFill ?? new Color(255, 255, 255),
                new Confidence(0.7, ConfidenceState.Probable)));
        }

        SpatialGraph graph = new SpatialGraphBuilder().Build(vom);
        return new InferenceContext(vom, graph, new RelationalGeometryBuilder().Build(vom, graph), pixels: m);
    }

    /// <summary>The element whose bounds best match <paramref name="box"/> (IoU ≥ 0.7), or a failure naming what was found.</summary>
    public static VomElement At(InferenceContext c, Box box, Func<VomElement, bool>? filter = null)
    {
        VomElement? best = c.Vom.Elements.Where(e => filter?.Invoke(e) ?? true).OrderByDescending(e => e.Bounds.IoU(box)).ThenBy(e => e.Id).FirstOrDefault();
        Assert.True(best is not null && best.Bounds.IoU(box) >= 0.7,
            $"no element at {box}; nearest: {best?.Id} {best?.PrimitiveType} {best?.Bounds} (IoU {best?.Bounds.IoU(box):0.##})");
        return best!;
    }

    /// <summary>A readable account of an element's scoring, for assertion messages.</summary>
    public static string Explain(ElementScoring s) =>
        $"{s.ElementId}: {s.Confidence} [" + string.Join("; ", s.Candidates.Select(c => $"{c.CandidateType} {c.Confidence}")) + "]";

    /// <summary>The winner's type, when the element is at least Probable.</summary>
    public static string? CredibleType(ElementScoring s) => s.Confidence.State >= ConfidenceState.Probable ? s.Winner?.CandidateType : null;

    /// <summary>Whether <paramref name="type"/> is credibly (≥ Probable) the winner.</summary>
    public static bool IsCredibly(ElementScoring s, string type) => CredibleType(s) == type;

    // ---- Drawing --------------------------------------------------------------------------------------------------

    /// <summary>
    /// Block-letter text (CSS px; stroke 2·k, x-height 8·k, cap height 12·k) on a baseline: l, o, n and spaces. k = 2 draws
    /// heading-sized, heavier text.
    /// </summary>
    public static void Word(MatrixBuilder b, int s, int x, int baseline, string glyphs, Rgba ink, int k = 1)
    {
        void F(int fx, int fy, int w, int h) => b.Fill(fx * s, fy * s, w * s, h * s, ink);
        int stroke = 2 * k;
        foreach (char g in glyphs)
        {
            switch (g)
            {
                case 'l':
                    F(x, baseline - (12 * k), stroke, 12 * k);
                    x += 5 * k;
                    break;
                case 'o':
                    b.Border(x * s, (baseline - (8 * k)) * s, 7 * k * s, 8 * k * s, ink, stroke * s);
                    x += 10 * k;
                    break;
                case 'n':
                    F(x, baseline - (8 * k), stroke, 8 * k);
                    F(x, baseline - (8 * k), 7 * k, stroke);
                    F(x + (5 * k), baseline - (8 * k), stroke, 8 * k);
                    x += 10 * k;
                    break;
                default:
                    x += 6 * k;
                    break;
            }
        }
    }

    /// <summary>The device-px ink box of <see cref="Word"/>'s glyphs: advances of all but the last glyph plus the last glyph's width.</summary>
    public static Box WordBox(int s, int x, int baseline, string glyphs, int k = 1)
    {
        static int Advance(char g) => g switch { 'l' => 5, 'o' or 'n' => 10, _ => 6 };
        static int Width(char g) => g switch { 'l' => 2, 'o' or 'n' => 7, _ => 0 };
        string trimmed = glyphs.TrimEnd();
        int width = (trimmed[..^1].Sum(Advance) + Width(trimmed[^1])) * k;
        int height = (trimmed.Contains('l') ? 12 : 8) * k;
        return new Box(x * s, (baseline - height) * s, width * s, height * s);
    }

    /// <summary>A control box in <paramref name="style"/>; returns the box in device px, or null when it is invisible (white-on-white, borderless).</summary>
    public static Box Control(MatrixBuilder b, MatrixStyle style, int x, int y, int w, int h, out bool latent)
    {
        latent = style.FillEqualsParent && !style.Bordered;
        b.Box(style, x, y, w, h);
        return new Box(x * style.Scale, y * style.Scale, w * style.Scale, h * style.Scale);
    }

    /// <summary>The matrix styles of the rule test matrix (tasks.md Conventions).</summary>
    public static TheoryData<MatrixStyle> AllStyles()
    {
        TheoryData<MatrixStyle> data = [];
        foreach (MatrixStyle style in MatrixStyle.All())
        {
            data.Add(style);
        }

        return data;
    }

    /// <summary>The styles where a box is drawn somehow (border or distinct fill), at both scales and palettes.</summary>
    public static TheoryData<MatrixStyle> VisibleStyles()
    {
        TheoryData<MatrixStyle> data = [];
        foreach (MatrixStyle style in MatrixStyle.All().Where(s => s.Bordered || !s.FillEqualsParent))
        {
            data.Add(style);
        }

        return data;
    }

    /// <summary>One style per scale × palette × border (radius 4, distinct fill): the axes for negative and ambiguous cases.</summary>
    public static TheoryData<MatrixStyle> CoreStyles()
    {
        TheoryData<MatrixStyle> data = [];
        foreach (int scale in new[] { 1, 2 })
        {
            foreach (Palette palette in Enum.GetValues<Palette>())
            {
                foreach (bool bordered in new[] { true, false })
                {
                    data.Add(new MatrixStyle(scale, bordered, RadiusStyle.Small, palette, FillEqualsParent: false));
                }
            }
        }

        return data;
    }
}
