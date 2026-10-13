using Uxc.Core.Geometry;
using Uxc.Grammar.Features;
using Uxc.Grammar.Latent;
using Uxc.Grammar.Tests.Rules.Baseline;
using Uxc.Testing.Builders;
using static Uxc.Grammar.Tests.Latent.LatentScenes;

namespace Uxc.Grammar.Tests.Latent;

// Latent boundaries (tasks.md T100; research R-006; constitution § White-on-White Control Recognition): each proposal
// generator of LatentBoundaryProposer (T101) and each scoring feature (T102), on the white-on-white form of LatentScenes at
// 1× and 2× in both palettes. Proposals are checked against the true boxes (IoU ≥ 0.7 unless stated); features against
// latent elements inserted at the true boxes, high ≥ 0.9 and low ≤ 0.1 as for the control features.
//
// Height of a label-anchored box: R-006 says "≈ 2.0–2.8 × label x-height", but a real single-line field is about 4.5
// x-heights tall (a 38 px input under a 14–16 px label). These tests take the field's height from a sibling explicit input
// when there is one, as R-006's first clause ("the modal single-line control height") does, and otherwise only require a
// single-line height (2.5–7.5 x-heights, the singleLineHeight band).
//
// Written first: the proposer throws and the features are unregistered until T101 and T102. Story=US3.
[Trait("Story", "US3")]
public sealed class LatentBoundaryTests
{
    private static readonly LatentBoundaryProposer Proposer = new();

    private static IReadOnlyList<LatentProposal> Proposals(Scene scene) => Proposer.Propose(scene.Context);

    private static string Describe(IEnumerable<LatentProposal> proposals) =>
        string.Join("; ", proposals.Select(p => $"{p.Generator} {p.Bounds} ({p.Detail})"));

    private static void High(string feature, Scene scene, string key)
    {
        FeatureValue v = Feature(feature, scene, key);
        Assert.True(v.Value >= 0.9, $"{feature} on {key}: {v.Value:0.##} ({v.Detail})");
    }

    private static void Low(string feature, Scene scene, string key)
    {
        FeatureValue v = Feature(feature, scene, key);
        Assert.True(v.Value <= 0.1, $"{feature} on {key}: {v.Value:0.##} ({v.Detail})");
    }

    // ---- Label-anchored -----------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void Below_each_label_without_a_field_a_box_is_proposed_with_the_sibling_inputs_width_and_height(int scale, Palette palette)
    {
        Scene scene = Form(scale, palette);
        LatentProposal[] anchored = [.. Proposals(scene).Where(p => p.Generator == LatentGenerator.LabelAnchored)];
        Box sibling = scene.Boxes["explicit"];

        foreach (string field in new[] { "value", "empty" })
        {
            Box truth = scene.Boxes[field];
            Assert.True(anchored.Any(p => p.Bounds.IoU(truth) >= 0.7), $"{field} at {truth}: {Describe(anchored)}");
        }

        // Under the text area's label too: at its top-left, the sibling's width and a single line tall (the whitespace-gap
        // generator finds its full height).
        Box area = scene.Boxes["area"];
        Assert.Contains(anchored, p => Math.Abs(p.Bounds.X - area.X) <= 2 * scale && Math.Abs(p.Bounds.Y - area.Y) <= 4 * scale
            && Math.Abs(p.Bounds.Width - sibling.Width) <= 4 * scale && Math.Abs(p.Bounds.Height - sibling.Height) <= 4 * scale);
    }

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void A_label_over_a_drawn_input_gets_no_proposal(int scale, Palette palette)
    {
        // The explicit input already is the field: a latent box there would duplicate it.
        Scene scene = Form(scale, palette);
        Assert.DoesNotContain(Proposals(scene), p => p.Bounds.IoU(scene.Boxes["explicit"]) >= 0.5);
    }

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void Label_anchored_proposals_name_their_label_and_how_they_were_sized(int scale, Palette palette)
    {
        Scene scene = Form(scale, palette);
        LatentProposal value = Proposals(scene).Where(p => p.Generator == LatentGenerator.LabelAnchored).OrderByDescending(p => p.Bounds.IoU(scene.Boxes["value"])).First();

        Assert.NotNull(value.Anchor);
        Assert.Equal(scene.Boxes["label-value"], scene.Context.Vom[value.Anchor!.Value].Bounds, BoxNear(2 * scale));
        Assert.False(string.IsNullOrWhiteSpace(value.Detail));
    }

    // ---- Placeholder-anchored -----------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void Muted_text_with_a_fields_inset_is_enclosed_by_a_proposal(int scale, Palette palette)
    {
        Scene scene = Form(scale, palette);
        LatentProposal[] placeholder = [.. Proposals(scene).Where(p => p.Generator == LatentGenerator.PlaceholderAnchored)];

        Assert.True(placeholder.Any(p => p.Bounds.IoU(scene.Boxes["placeholder"]) >= 0.7), Describe(placeholder));
        Assert.All(placeholder, p => Assert.NotNull(p.Anchor));
    }

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void Ink_coloured_values_and_labels_are_not_placeholders(int scale, Palette palette)
    {
        Scene scene = Form(scale, palette);
        LatentProposal[] placeholder = [.. Proposals(scene).Where(p => p.Generator == LatentGenerator.PlaceholderAnchored)];

        Assert.DoesNotContain(placeholder, p => p.Bounds.IoU(scene.Boxes["value"]) >= 0.5);
        Assert.DoesNotContain(placeholder, p => p.Bounds.Contains(scene.Boxes["label-empty"]));
    }

    // ---- Whitespace-gap -----------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void The_hole_between_a_label_and_the_next_element_is_proposed_aligned_with_the_column(int scale, Palette palette)
    {
        // Under the text area's label, the whitespace runs down to the button: a tall hole in the column.
        Scene scene = Form(scale, palette);
        LatentProposal[] gaps = [.. Proposals(scene).Where(p => p.Generator == LatentGenerator.WhitespaceGap)];
        Box area = scene.Boxes["area"];

        Assert.True(gaps.Any(p => p.Bounds.IoU(area) >= 0.6 && Math.Abs(p.Bounds.X - area.X) <= 2 * scale && Math.Abs(p.Bounds.Width - area.Width) <= 4 * scale), Describe(gaps));
    }

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void No_proposal_cuts_through_drawn_ink(int scale, Palette palette)
    {
        // A proposal holds text or nothing: it never crosses a label, a value or the button.
        Scene scene = Form(scale, palette);
        string[] ink = ["label-explicit", "label-value", "label-empty", "label-area", "button"];

        foreach (LatentProposal p in Proposals(scene))
        {
            foreach (string key in ink)
            {
                Box mark = scene.Boxes[key];
                Assert.False(mark.IoU(p.Bounds) > 0 && !p.Bounds.Contains(mark), $"{p.Generator} {p.Bounds} cuts {key} {mark}");
            }
        }
    }

    // ---- All generators -----------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void Proposals_are_deterministic_and_scale_with_the_image(int scale, Palette palette)
    {
        IReadOnlyList<LatentProposal> once = Proposals(Form(scale, palette)), again = Proposer.Propose(Form(scale, palette).Context);
        Assert.Equal(once, again);

        if (scale == 2)
        {
            IReadOnlyList<LatentProposal> at1 = Proposals(Form(1, palette));
            Assert.Equal(at1.Count, once.Count);
            foreach ((LatentProposal small, LatentProposal large) in at1.Zip(once))
            {
                Assert.Equal(small.Generator, large.Generator);
                Assert.True(Math.Abs((2 * small.Bounds.X) - large.Bounds.X) <= 2 && Math.Abs((2 * small.Bounds.Width) - large.Bounds.Width) <= 4,
                    $"{small.Bounds} at 1× vs {large.Bounds} at 2×");
            }
        }
    }

    // ---- Scoring features (T102) --------------------------------------------------------------------------------------

    private static Scene Scored(int scale, Palette palette) => WithLatent(scale, palette, [.. Hidden, "stray", "blank"]);

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void Label_above_weight_needs_a_label_directly_above(int scale, Palette palette)
    {
        Scene s = Scored(scale, palette);
        High("labelAboveWeight", s, "value");
        High("labelAboveWeight", s, "empty");
        High("labelAboveWeight", s, "area");
        Low("labelAboveWeight", s, "placeholder");
        Low("labelAboveWeight", s, "stray");
    }

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void Left_alignment_weight_needs_the_columns_left_edge(int scale, Palette palette)
    {
        Scene s = Scored(scale, palette);
        foreach (string key in new[] { "value", "empty", "placeholder", "area" })
        {
            High("leftAlignmentWeight", s, key);
        }

        Low("leftAlignmentWeight", s, "stray");
    }

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void Standard_height_weight_needs_a_single_line_fields_height(int scale, Palette palette)
    {
        Scene s = Scored(scale, palette);
        High("standardHeightWeight", s, "value");
        High("standardHeightWeight", s, "empty");
        High("standardHeightWeight", s, "placeholder");
        Low("standardHeightWeight", s, "area");   // a text area is several lines tall
    }

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void Sibling_width_weight_needs_the_width_of_the_other_fields(int scale, Palette palette)
    {
        Scene s = Scored(scale, palette);
        foreach (string key in new[] { "value", "empty", "placeholder", "area" })
        {
            High("siblingWidthWeight", s, key);   // 300 px, as the drawn input
        }

        Low("siblingWidthWeight", s, "stray");   // 100 px
    }

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void Repetition_weight_needs_fields_like_it(int scale, Palette palette)
    {
        Scene s = Scored(scale, palette);
        High("repetitionWeight", s, "value");   // the drawn input, empty and placeholder fields: the same size, stacked
        Low("repetitionWeight", s, "stray");
    }

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void Inner_text_weight_needs_text_inside(int scale, Palette palette)
    {
        Scene s = Scored(scale, palette);
        High("innerTextWeight", s, "value");
        High("innerTextWeight", s, "placeholder");
        Low("innerTextWeight", s, "empty");
        Low("innerTextWeight", s, "area");
    }

    [Theory]
    [MemberData(nameof(Styles), MemberType = typeof(LatentScenes))]
    public void Whitespace_boundary_weight_needs_clear_edges(int scale, Palette palette)
    {
        Scene s = Scored(scale, palette);
        foreach (string key in new[] { "value", "empty", "placeholder", "area" })
        {
            High("whitespaceBoundaryWeight", s, key);
        }

        // A box whose edge runs through a label is not bounded by whitespace.
        Scene cut = WithLatent(scale, palette, "cut");
        Low("whitespaceBoundaryWeight", cut, "cut");
    }

    [Fact]
    public void Every_scoring_feature_is_registered_in_the_built_in_registry()
    {
        string[] features = ["labelAboveWeight", "leftAlignmentWeight", "standardHeightWeight", "siblingWidthWeight", "repetitionWeight", "innerTextWeight", "whitespaceBoundaryWeight"];
        Assert.All(features, f => Assert.Contains(f, BaselineRules.Registry().Names));
    }

    private static IEqualityComparer<Box> BoxNear(int tolerance) => EqualityComparer<Box>.Create(
        (a, b) => Math.Abs(a.X - b.X) <= tolerance && Math.Abs(a.Y - b.Y) <= tolerance && Math.Abs(a.Width - b.Width) <= tolerance && Math.Abs(a.Height - b.Height) <= tolerance,
        b => 0);
}
