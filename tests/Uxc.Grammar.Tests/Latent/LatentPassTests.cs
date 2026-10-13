using Uxc.Core.Geometry;
using Uxc.Grammar.Latent;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Primitives;
using Uxc.Testing.Builders;
using Uxc.Vom;
using static Uxc.Grammar.Tests.Latent.LatentScenes;

namespace Uxc.Grammar.Tests.Latent;

// The latent pass (tasks.md T104): on the white-on-white form, the hidden fields become latent elements that adopt the text
// they enclose and take part in the rebuilt spatial graph; proposals below Probable, or overlapping a kept one, stay
// evidence only; every proposal is accounted for; and the pass is deterministic.
[Trait("Story", "US3")]
public sealed class LatentPassTests
{
    private static LatentPassResult Run(int scale, Palette palette) => new LatentPass(BaselineRules.Registry()).Run(Form(scale, palette).Context, BaselineRules.RuleSet);

    private static VomElement? KeptAt(LatentPassResult r, Box truth) =>
        r.Context.Vom.Elements.Where(e => e.BoundaryKind == BoundaryKind.Latent && e.Bounds.IoU(truth) >= 0.7).OrderByDescending(e => e.Bounds.IoU(truth)).FirstOrDefault();

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void The_hidden_fields_become_latent_elements_and_nothing_else_does(int scale, Palette palette)
    {
        Scene scene = Form(scale, palette);
        LatentPassResult r = Run(scale, palette);

        foreach (string field in Hidden)
        {
            Assert.True(KeptAt(r, scene.Boxes[field]) is not null, $"{field} at {scene.Boxes[field]}: {string.Join("; ", r.Evidence.Select(e => $"{e.Bounds} {e.CandidateType} {e.Score:0.##} {e.Outcome}"))}");
        }

        Assert.Equal(Hidden.Length, r.Context.Vom.Elements.Count(e => e.BoundaryKind == BoundaryKind.Latent));
        Assert.Null(KeptAt(r, scene.Boxes["stray"]));
        Assert.Null(KeptAt(r, scene.Boxes["explicit"]));
    }

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void A_kept_field_adopts_its_value_and_joins_the_spatial_graph(int scale, Palette palette)
    {
        Scene scene = Form(scale, palette);
        LatentPassResult r = Run(scale, palette);
        VomElement value = KeptAt(r, scene.Boxes["value"])!;

        Assert.Contains(r.Context.Children(value), c => c.PrimitiveType == Uxc.Primitives.Shapes.PrimitiveType.TextRegion);
        Assert.NotEmpty(r.Context.Graph.EdgesFrom(value.Id));
    }

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void Every_proposal_has_evidence_and_an_element_exactly_when_kept(int scale, Palette palette)
    {
        LatentPassResult r = Run(scale, palette);
        HashSet<Uxc.Core.Ids.ElementId> latent = [.. r.Context.Vom.Elements.Where(e => e.BoundaryKind == BoundaryKind.Latent).Select(e => e.Id)];

        Assert.Equal(new LatentBoundaryProposer().Propose(Form(scale, palette).Context).Count, r.Evidence.Count);
        Assert.All(r.Evidence, e => Assert.Equal(BoundaryKind.Latent, e.Kind));
        Assert.Equal(latent, r.Evidence.Where(e => e.ElementId is not null).Select(e => e.ElementId!.Value).ToHashSet());
        Assert.All(r.Evidence.Where(e => e.ElementId is null), e => Assert.False(string.IsNullOrWhiteSpace(e.Outcome)));
        Assert.All(r.Evidence.Where(e => e.ElementId is not null), e => Assert.True(e.Score >= 0.6, $"{e.Bounds} kept at {e.Score}"));
    }

    [Fact]
    public void The_pass_is_deterministic()
    {
        LatentPassResult a = Run(1, Palette.BootstrapLike), b = Run(1, Palette.BootstrapLike);
        Assert.Equal(a.Evidence.Select(e => (e.Bounds, e.ElementId, e.Score, e.Outcome)), b.Evidence.Select(e => (e.Bounds, e.ElementId, e.Score, e.Outcome)));
        Assert.Equal(a.Context.Vom.Elements.Select(e => (e.Id, e.Bounds)), b.Context.Vom.Elements.Select(e => (e.Id, e.Bounds)));
    }
}
