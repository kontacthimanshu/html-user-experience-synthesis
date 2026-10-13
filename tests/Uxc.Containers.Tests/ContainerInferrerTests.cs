using Cssimg.Core.Pixels;
using Uxc.Containers.Model;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Grammar.Features;
using Uxc.Grammar.Rules;
using Uxc.Primitives;
using Uxc.Spatial;
using Uxc.Testing;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Containers.Tests;

// ContainerInferrer and GroupProposer (tasks.md T114; spec US4 scenarios 1–4; FR-074–FR-077): structural groups are proposed
// and inserted only where a container rule finds them credible; the hierarchy keeps the VOM's parent–child links, types
// confirmed containers, makes Unknown Containers of unconfirmed groups of elements, never makes a container of a large empty
// rectangle, and leaves the controls inside the groups classified as they were. 1× and 2×.
public sealed class ContainerInferrerTests
{
    private static readonly Lazy<(RuleSet Rules, FeatureRegistry Features)> Loaded = new(() =>
    {
        FeatureRegistry registry = new();
        foreach (Type t in typeof(IFeatureExtractor).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false, IsPublic: true } && typeof(IFeatureExtractor).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            registry.Register((IFeatureExtractor)Activator.CreateInstance(t)!);
        }

        return (new RuleLoader().Load([Path.Combine(TestPaths.RepositoryRoot, "rules")]), registry);
    });

    private static readonly Rgba Ink = MatrixBuilder.Hex("#212529"), Edge = MatrixBuilder.Hex("#CED4DA"), Blue = MatrixBuilder.Hex("#0D6EFD");

    public static TheoryData<int> Scales => [1, 2];

    // Block letters (CSS px, x-height 8, cap 12, stroke 2): l, o, n and spaces.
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

    // Three labelled inputs (label 8 px above), a primary button below them, and a large empty rectangle apart.
    private static PixelMatrix Form(int s)
    {
        MatrixBuilder b = new(640 * s, 400 * s, MatrixBuilder.White);
        string[] labels = ["lono", "nol", "olon"];
        for (int i = 0; i < 3; i++)
        {
            int y = 40 + (72 * i);
            Word(b, s, 40, y, labels[i], Ink);
            b.Fill(40 * s, (y + 8) * s, 300 * s, 36 * s, MatrixBuilder.White).Border(40 * s, (y + 8) * s, 300 * s, 36 * s, Edge, s);
        }

        b.Fill(40 * s, 256 * s, 120 * s, 36 * s, Blue);
        Word(b, s, 86, 278, "lo", MatrixBuilder.White);
        b.Fill(400 * s, 40 * s, 200 * s, 200 * s, MatrixBuilder.Hex("#E9ECEF"));
        return b.Build();
    }

    private static InferenceContext Context(PixelMatrix m, int s)
    {
        Uxc.Vom.Vom vom = new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig(), s).Detect(m, new RegionLedger()), s);
        SpatialGraph graph = new SpatialGraphBuilder().Build(vom);
        return new InferenceContext(vom, graph, new RelationalGeometryBuilder().Build(vom, graph), pixels: m);
    }

    private static ContainerHierarchy Infer(int s) => new ContainerInferrer(Loaded.Value.Features).Run(Context(Form(s), s), Loaded.Value.Rules);

    private static Box Css(int s, int x, int y, int w, int h) => new(x * s, y * s, w * s, h * s);

    [Theory]
    [MemberData(nameof(Scales))]
    public void Each_label_and_its_input_become_an_inferred_form_group_inside_an_inferred_form(int s)
    {
        ContainerHierarchy h = Infer(s);
        ContainerNode[] groups = [.. h.Nodes.Where(n => n.Type == "FormGroup")];
        ContainerNode form = Assert.Single(h.Nodes, n => n.Type == "Form");

        Assert.Equal(3, groups.Length);
        Assert.All(groups, g => Assert.True(g.Inferred));
        Assert.True(form.Inferred);
        Assert.Equal(groups.Select(g => g.Id).Order(), form.ChildIds.Order());   // the groups nest in the form
        for (int i = 0; i < 3; i++)
        {
            Box expected = Css(s, 40, 28 + (72 * i), 300, 56);   // label top to input bottom
            Assert.Contains(groups, g => h.Context.Vom[g.VomId].Bounds.IoU(expected) >= 0.9);
        }
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void The_page_is_the_root_node_and_node_children_follow_the_vom(int s)
    {
        ContainerHierarchy h = Infer(s);
        ContainerNode page = h.Nodes[0];
        Assert.Equal(("Page", h.Context.Vom.Root.Id), (page.Type, page.VomId));
        Assert.Equal(Enumerable.Range(0, h.Nodes.Count).Select(i => new ElementId(IdStage.Ctr, i)), h.Nodes.Select(n => n.Id));

        // Every child node's element lies below its parent node's element in the VOM.
        Dictionary<ElementId, ContainerNode> byId = h.Nodes.ToDictionary(n => n.Id);
        foreach (ContainerNode n in h.Nodes)
        {
            foreach (ElementId c in n.ChildIds)
            {
                List<ElementId> ancestors = [];
                for (ElementId? p = h.Context.Vom[byId[c].VomId].ParentId; p is ElementId id; p = h.Context.Vom[id].ParentId)
                {
                    ancestors.Add(id);
                }

                Assert.Contains(n.VomId, ancestors);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void A_large_empty_rectangle_is_no_container(int s)
    {
        ContainerHierarchy h = Infer(s);
        Box empty = Css(s, 400, 40, 200, 200);
        Assert.DoesNotContain(h.Nodes, n => h.Context.Vom[n.VomId].Bounds.IoU(empty) >= 0.7);
    }

    [Theory]
    [MemberData(nameof(Scales))]
    public void The_inputs_keep_their_classification_inside_the_groups(int s)
    {
        InferenceContext before = Context(Form(s), s);
        ContainerHierarchy h = Infer(s);
        Grammar.Scoring.CandidateScoring alone = new Grammar.Scoring.CandidateScorer(Loaded.Value.Features).Score(Loaded.Value.Rules, before);
        foreach (VomElement input in before.Vom.Elements.Where(e => e.Bounds.Width == 300 * s && e.Bounds.Height == 36 * s))
        {
            Assert.Equal(alone[input.Id].Winner?.CandidateType, h.Scoring[input.Id].Winner?.CandidateType);
            Assert.Equal("TextInput", h.Scoring[input.Id].Winner?.CandidateType);
        }
    }

    [Fact]
    public void Every_proposal_leaves_evidence_and_inference_is_deterministic()
    {
        ContainerHierarchy a = Infer(1), b = Infer(1);
        Assert.Equal(new GroupProposer().Propose(Context(Form(1), 1)).Count, a.Groups.Count);
        Assert.All(a.Groups, g => Assert.False(string.IsNullOrWhiteSpace(g.Outcome)));
        Assert.Equal(a.Groups.Where(g => g.VomId is not null).Select(g => g.VomId!.Value).Order(), a.Nodes.Where(n => n.Inferred).Select(n => n.VomId).Order());
        Assert.Equal(a.Groups, b.Groups);
        Assert.Equal(a.Nodes.Select(n => (n.Id, n.VomId, n.Type)), b.Nodes.Select(n => (n.Id, n.VomId, n.Type)));
    }
}
