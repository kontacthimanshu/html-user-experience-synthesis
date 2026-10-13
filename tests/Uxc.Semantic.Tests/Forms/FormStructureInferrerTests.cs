using Cssimg.Core.Pixels;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Ledger;
using Uxc.Grammar.Features;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Primitives;
using Uxc.Semantic.Model;
using Uxc.Spatial;
using Uxc.Testing;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Semantic.Tests.Forms;

// FormStructureInferrer through the semantic builder (tasks.md T115; FR-104–FR-106), on a synthetic form at 1× and 2×: a
// field's help text under it, a red validation message under another, an add-on box touching a field's right edge (a suffix)
// and a button attached to a field's right edge become the fields' relations; a text no field claims, and text under two fields, stay
// unrelated; the label links of US1 are kept.
public sealed class FormStructureInferrerTests
{
    private static readonly Lazy<(FeatureRegistry Registry, RuleSet Rules)> Grammar = new(() =>
    {
        FeatureRegistry registry = new();
        foreach (Type t in typeof(IFeatureExtractor).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false, IsPublic: true } && typeof(IFeatureExtractor).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            registry.Register((IFeatureExtractor)Activator.CreateInstance(t)!);
        }

        return (registry, new RuleLoader().Load([Path.Combine(TestPaths.RepositoryRoot, "rules")]));
    });

    private static readonly Rgba Ink = MatrixBuilder.Hex("#212529"), Muted = MatrixBuilder.Hex("#6C757D"), Red = MatrixBuilder.Hex("#DC3545"),
        Edge = MatrixBuilder.Hex("#CED4DA"), Addon = MatrixBuilder.Hex("#E9ECEF"), Blue = MatrixBuilder.Hex("#0D6EFD");

    public static TheoryData<int> Scales => [1, 2];

    private static void Word(MatrixBuilder b, int s, int x, int baseline, string glyphs, Rgba ink)
    {
        void F(int fx, int fy, int w, int h) => b.Fill(fx * s, fy * s, w * s, h * s, ink);
        foreach (char g in glyphs)
        {
            switch (g)
            {
                case 'l':
                    F(x, baseline - 12, 2, 12);
                    x += 5;
                    break;
                case 'o':
                    b.Border(x * s, (baseline - 8) * s, 7 * s, 8 * s, ink, 2 * s);
                    x += 10;
                    break;
                case 'n':
                    F(x, baseline - 8, 2, 8);
                    F(x, baseline - 8, 7, 2);
                    F(x + 5, baseline - 8, 2, 8);
                    x += 10;
                    break;
                default:
                    x += 6;
                    break;
            }
        }
    }

    // A bordered field holding a value.
    private static void Input(MatrixBuilder b, int s, int x, int y, int w)
    {
        b.Fill(x * s, y * s, w * s, 36 * s, MatrixBuilder.White).Border(x * s, y * s, w * s, 36 * s, Edge, s);
        Word(b, s, x + 12, y + 23, "nolo", Ink);
    }

    // Four labelled fields in one column: help text under the first, a red message under the second, a suffix add-on box on
    // the third, an attached button on the fourth; and a stray line of text far from every field.
    private static (SemanticUiModel Model, Uxc.Vom.Vom Vom) Model(int s)
    {
        MatrixBuilder b = new(720 * s, 480 * s, MatrixBuilder.White);
        Word(b, s, 40, 40, "lono", Ink);
        Input(b, s, 40, 48, 300);
        Word(b, s, 40, 100, "nol lon on", Muted);          // help

        Word(b, s, 40, 150, "nol", Ink);
        Input(b, s, 40, 158, 300);
        Word(b, s, 40, 210, "lo nol", Red);               // validation message

        Word(b, s, 40, 260, "olon", Ink);
        Input(b, s, 40, 268, 260);
        b.Fill(300 * s, 268 * s, 40 * s, 36 * s, Addon);  // suffix add-on
        Word(b, s, 316, 290, "o", Ink);

        Word(b, s, 40, 370, "lon", Ink);
        Input(b, s, 40, 378, 220);
        b.Fill(260 * s, 378 * s, 80 * s, 36 * s, Blue);   // attached button
        Word(b, s, 292, 400, "lo", MatrixBuilder.White);

        Word(b, s, 400, 400, "nolo lon", Ink);            // stray text
        PixelMatrix m = b.Build();

        Uxc.Vom.Vom vom = new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig(), s).Detect(m, new RegionLedger()), s);
        SpatialGraph graph = new SpatialGraphBuilder().Build(vom);
        InferenceContext context = new(vom, graph, new RelationalGeometryBuilder().Build(vom, graph), pixels: m);
        CandidateScoring scoring = new CandidateScorer(Grammar.Value.Registry).Score(Grammar.Value.Rules, context);
        return (new SemanticModelBuilder().Build(new SemanticInputs(m.SourceDigest, context, scoring), Ledger(vom)), vom);
    }

    // A ledger with every region of the VOM registered and recognised, as the primitive stage leaves it.
    private static RegionLedger Ledger(Uxc.Vom.Vom vom)
    {
        RegionLedger ledger = new();
        foreach (VomElement e in vom.Elements)
        {
            foreach (ElementId px in e.SourceRegions)
            {
                ledger.Register(px);
                ledger.Recognize(px, e.Id, "primitives");
            }
        }

        return ledger;
    }

    private static Box Css(int s, int x, int y, int w, int h) => new(x * s, y * s, w * s, h * s);

    private sealed record Lookup(SemanticUiModel Model, Uxc.Vom.Vom Vom)
    {
        public SemanticControl Field(Box box) => Model.Controls.Single(c => Vom[c.VomId].Bounds.IoU(box) >= 0.8);

        public ElementId At(Box box) =>
            Model.Controls.Select(c => (c.Id, c.VomId)).Concat(Model.Containers.Where(c => c.VomId is not null).Select(c => (c.Id, c.VomId!.Value)))
                .Where(x => Vom[x.Item2].Bounds.IoU(box) >= 0.5).OrderByDescending(x => Vom[x.Item2].Bounds.IoU(box)).First().Id;
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Help_text_under_a_field_is_its_help_and_red_text_its_validation_message(int s)
    {
        Lookup l = Build(s);
        SemanticControl first = l.Field(Css(s, 40, 48, 300, 36)), second = l.Field(Css(s, 40, 158, 300, 36));

        Assert.Equal(l.At(Css(s, 40, 88, 75, 12)), first.Relations.HelpText);
        Assert.Null(first.Relations.ValidationMessage);
        Assert.Equal(l.At(Css(s, 40, 198, 45, 12)), second.Relations.ValidationMessage);
        Assert.Null(second.Relations.HelpText);
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void An_add_on_touching_a_field_is_its_suffix_and_a_touching_button_its_attached_button(int s)
    {
        Lookup l = Build(s);
        SemanticControl suffixed = l.Field(Css(s, 40, 268, 260, 36)), buttoned = l.Field(Css(s, 40, 378, 220, 36));

        Assert.Equal(l.At(Css(s, 300, 268, 40, 36)), suffixed.Relations.Suffix);
        Assert.Null(suffixed.Relations.Prefix);
        Assert.Equal(l.At(Css(s, 260, 378, 80, 36)), buttoned.Relations.AttachedButton);
        Assert.Null(buttoned.Relations.Suffix);   // a button is attached, not a suffix
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void Unclaimed_text_relates_to_nothing_and_each_text_serves_one_relation(int s)
    {
        Lookup l = Build(s);
        ElementId stray = l.At(Css(s, 400, 388, 70, 12));
        ElementId[] related = [.. l.Model.Controls.SelectMany(c => c.Relations.All())];

        Assert.DoesNotContain(stray, related);
        Assert.Equal(related.Length, related.Distinct().Count());
        Assert.DoesNotContain(related, id => l.Model.Controls.Any(c => c.LabelFor is not null && c.Id == id));   // labels are no help text
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void The_label_links_are_kept(int s)
    {
        Lookup l = Build(s);
        SemanticControl first = l.Field(Css(s, 40, 48, 300, 36));
        Assert.Contains(l.Model.Accessibility.LabelLinks, k => k.ControlId == first.Id);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, Lookup> Built = new();

    private static Lookup Build(int s) => Built.GetOrAdd(s, scale =>
    {
        (SemanticUiModel model, Uxc.Vom.Vom vom) = Model(scale);
        return new Lookup(model, vom);
    });
}


