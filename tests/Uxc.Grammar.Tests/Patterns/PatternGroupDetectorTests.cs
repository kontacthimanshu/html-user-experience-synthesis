using Cssimg.Core.Pixels;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Grammar.Features;
using Uxc.Grammar.Patterns;
using Uxc.Grammar.Tests.Features.Geometric;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Grammar.Tests.Patterns;

/// <summary>
/// <see cref="PatternGroupDetector"/> (tasks.md T165; FR-078): repeated sibling structures form one group with their common
/// size, look and spacing; a sibling of the same size with another look, or with the same look but other children, is an
/// outlier, never a member.
/// </summary>
public sealed class PatternGroupDetectorTests
{
    private static readonly Rgba Card = MatrixBuilder.Hex("#F8F9FA"), Amber = MatrixBuilder.Hex("#FFF3CD");

    // Six 120 x 100 cards 20 px apart on one row: 1–4 identical (a block and a bar inside), 5 amber with the same children,
    // 6 like 1–4 outside but with a single wide block inside.
    private static readonly Lazy<InferenceContext> Scene = new(() =>
    {
        MatrixBuilder b = new(880, 140, GeometricScene.White);
        for (int i = 0; i < 6; i++)
        {
            int x = 20 + (140 * i);
            b.Fill(x, 20, 120, 100, i == 4 ? Amber : Card).Border(x, 20, 120, 100, GeometricScene.Grey);
            if (i == 5)
            {
                b.Fill(x + 10, 30, 100, 60, GeometricScene.Accent);
            }
            else
            {
                b.Fill(x + 10, 30, 40, 10, GeometricScene.Accent).Fill(x + 10, 60, 80, 6, GeometricScene.Ink);
            }
        }

        return GeometricScene.Context(b.Build(), 1);
    });

    private static ElementId CardAt(InferenceContext c, int i) =>
        c.Vom.Elements.Single(e => e.Bounds.IoU(new Box(20 + (140 * i), 20, 120, 100)) >= 0.9).Id;

    [Fact]
    public void Identical_cards_form_one_group_with_their_common_size_look_and_spacing()
    {
        InferenceContext c = Scene.Value;

        DetectedPattern group = Assert.Single(new PatternGroupDetector().Detect(c.Vom, c.Graph), p => p.MemberIds.Contains(CardAt(c, 0)));

        Assert.Equal("pat-001", group.Id);
        Assert.Equal([CardAt(c, 0), CardAt(c, 1), CardAt(c, 2), CardAt(c, 3)], group.MemberIds);
        Assert.Contains(group.PrototypeId, group.MemberIds);
        Assert.Equal((120.0, 100.0), (group.Width, group.Height));
        Assert.Equal(20, group.Spacing);
        Assert.NotNull(group.Look.BorderColor);
        Assert.Equal(1, group.ClassificationConsistency);   // no scoring: every member alike
    }

    [Fact]
    public void A_sibling_with_another_look_or_other_children_is_an_outlier_never_a_member()
    {
        InferenceContext c = Scene.Value;

        DetectedPattern group = new PatternGroupDetector().Detect(c.Vom, c.Graph).Single(p => p.MemberIds.Contains(CardAt(c, 0)));

        Assert.Equal([CardAt(c, 4), CardAt(c, 5)], group.OutlierIds);
        Assert.DoesNotContain(CardAt(c, 4), group.MemberIds);
        Assert.DoesNotContain(CardAt(c, 5), group.MemberIds);
        Assert.Contains("built differently", group.Reason, StringComparison.Ordinal);   // card 6: same look, other children
        Assert.Contains("different look", group.Reason, StringComparison.Ordinal);      // card 5: same size, amber
    }

    [Fact]
    public void Detection_is_deterministic()
    {
        InferenceContext c = Scene.Value;
        PatternGroupDetector detector = new();

        Assert.Equal(detector.Detect(c.Vom, c.Graph).Select(p => p.ToString()), detector.Detect(c.Vom, c.Graph).Select(p => p.ToString()));
    }

    [Fact]
    public void A_lone_element_is_no_group()
    {
        MatrixBuilder b = new(300, 140, GeometricScene.White);
        b.Fill(20, 20, 120, 100, Card).Border(20, 20, 120, 100, GeometricScene.Grey);
        b.Fill(160, 20, 80, 50, Amber);
        InferenceContext c = GeometricScene.Context(b.Build(), 1);

        Assert.Empty(new PatternGroupDetector().Detect(c.Vom, c.Graph));
    }
}
