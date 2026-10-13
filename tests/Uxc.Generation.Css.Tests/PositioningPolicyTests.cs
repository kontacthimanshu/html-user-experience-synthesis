using System.Text.RegularExpressions;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Primitives.Shapes;
using Uxc.Semantic.Model;
using Uxc.Testing;
using Uxc.Testing.Builders;
using Uxc.Vom;

namespace Uxc.Generation.Css.Tests;

// PositioningPolicy (tasks.md T128; FR-154–FR-156): the single gate for position:absolute. On the overlay scene (a stack of
// three boxes and a red badge straddling the first): an overlay is granted, flow content and the page are refused, a badge,
// floating icon or decorative shape only when it is one and overlaps something, and a fidelity fallback only with a reason,
// recorded (made safe) in the source-map comment. No other generator source writes the value.
public sealed partial class CssGeneratorTests
{
    private static readonly Lazy<Run> Overlay = new(() => Scene([new(40, 40, 300, 60), new(40, 120, 300, 60), new(40, 200, 300, 60)],
        b => b.Fill(320, 30, 40, 20, MatrixBuilder.Hex("#DC3545"))));

    private static (Run Run, ElementId Badge, ElementId Box) OverlayScene()
    {
        Run run = Overlay.Value;
        ElementId badge = Assert.Single(run.Model.Layout, n => n.Kind == LayoutKind.AbsoluteOverlay).ContainerId;
        ElementId box = run.Model.Controls.Concat<object>(run.Model.Containers).Select(Id).First(id => Bounds(run, id) is Box b && b.IoU(new Box(40, 120, 300, 60)) >= 0.8);
        return (run, badge, box);
    }

    private static ElementId Id(object element) => element is SemanticControl c ? c.Id : ((SemanticContainer)element).Id;

    private static Box? Bounds(Run run, ElementId id) =>
        run.Model.Controls.FirstOrDefault(c => c.Id == id) is SemanticControl c ? run.Vom[c.VomId].Bounds
        : run.Model.Containers.FirstOrDefault(c => c.Id == id)?.VomId is ElementId v ? run.Vom[v].Bounds : null;

    private static VomElement VomElementOf(Run run, ElementId id) =>
        run.Model.Controls.FirstOrDefault(c => c.Id == id) is SemanticControl c ? run.Vom[c.VomId] : run.Vom[run.Model.Containers.Single(c => c.Id == id).VomId!.Value];

    [Fact]
    public void An_overlay_is_granted_and_flow_content_and_the_page_are_refused()
    {
        (Run run, ElementId badge, ElementId box) = OverlayScene();
        PositioningPolicy policy = new(run.Model, run.Vom);

        Assert.True(policy.Decide(new(badge, AbsoluteReason.Overlay)).Absolute);
        Assert.False(policy.Decide(new(box, AbsoluteReason.Overlay)).Absolute);
        foreach (AbsoluteReason reason in Enum.GetValues<AbsoluteReason>())
        {
            Assert.False(policy.Decide(new(run.Model.Page.Id, reason, "anything")).Absolute);   // FR-154: never the page
        }
    }

    [Fact]
    public void A_badge_a_floating_icon_or_a_decorative_shape_is_granted_only_when_it_is_one_and_overlaps_something()
    {
        (Run run, ElementId badge, ElementId box) = OverlayScene();
        VomElement badgeVom = VomElementOf(run, badge);
        Assert.NotEmpty(badgeVom.Overlaps);   // the scene: the badge straddles the first box
        PositioningPolicy policy = new(run.Model, run.Vom);

        // The red region is a plain rectangle: no floating icon, but a decorative shape (generic, over the first box).
        Assert.Equal(PrimitiveType.Rectangle, badgeVom.PrimitiveType);
        Assert.False(policy.Decide(new(badge, AbsoluteReason.FloatingIcon)).Absolute);
        Assert.True(policy.Decide(new(badge, AbsoluteReason.DecorativeShape)).Absolute);
        Assert.False(policy.Decide(new(box, AbsoluteReason.FloatingIcon)).Absolute);

        // A badge: only once the model calls it one (the scene's model leaves the red region generic).
        Assert.DoesNotContain(run.Model.Controls, c => c.Id == badge && c.Type == ControlType.Badge);
        Assert.False(policy.Decide(new(badge, AbsoluteReason.Badge)).Absolute);
        SemanticUiModel typed = run.Model with { Controls = [.. run.Model.Controls.Select(c => c.Id == badge || c.Id == box ? c with { Type = ControlType.Badge } : c)] };
        PositioningPolicy badges = new(typed, run.Vom);
        Assert.True(badges.Decide(new(badge, AbsoluteReason.Badge)).Absolute);
        Assert.False(badges.Decide(new(box, AbsoluteReason.Badge)).Absolute);   // a badge that overlaps nothing stays in flow

        // A decorative shape: a generic shape overlapping something; the stack box is generic but overlaps nothing.
        Assert.False(policy.Decide(new(box, AbsoluteReason.DecorativeShape)).Absolute);
    }

    [Fact]
    public void A_floating_icon_over_other_content_is_granted()
    {
        // overlay-heavy's floating action button: an icon region over the last row's divider.
        Run run = Build(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "overlay-heavy", "mockup.png"));
        SemanticControl fab = run.Model.Controls.Single(c => run.Vom[c.VomId].Bounds.IoU(new Box(1176, 600, 56, 56)) >= 0.8);

        Assert.Equal(PrimitiveType.IconRegion, run.Vom[fab.VomId].PrimitiveType);
        Assert.True(new PositioningPolicy(run.Model, run.Vom).Decide(new(fab.Id, AbsoluteReason.FloatingIcon)).Absolute);
    }

    [Fact]
    public void A_fidelity_fallback_needs_a_reason_which_is_recorded_safely_in_the_source_map()
    {
        (Run run, _, ElementId box) = OverlayScene();
        PositioningPolicy policy = new(run.Model, run.Vom);

        Assert.False(policy.Decide(new(box, AbsoluteReason.FidelityFallback)).Absolute);
        Assert.False(policy.Decide(new(box, AbsoluteReason.FidelityFallback, " */ ")).Absolute);
        PositioningDecision granted = policy.Decide(new(box, AbsoluteReason.FidelityFallback, "Rotated text */ cannot flow; see T999"));

        Assert.True(granted.Absolute);
        Assert.Equal("absolute: rotated text cannot flow see t999", granted.SourceMapNote);
        CssRule rule = new(".uxc-region-1", [.. PositioningPolicy.Declarations(granted)], $"{box} {granted.SourceMapNote}");
        rule.Validate();   // the note is a valid source-map comment: nothing can close it
        Assert.Contains("/* " + box + " absolute: rotated text cannot flow see t999 */", new CssStylesheet([rule]).Emit(), StringComparison.Ordinal);
    }

    [Fact]
    public void Only_a_granted_decision_writes_position_absolute()
    {
        Assert.Equal([new CssDeclaration("position", "absolute")], PositioningPolicy.Declarations(new(true, "granted")));
        Assert.Empty(PositioningPolicy.Declarations(new(false, "refused")));
    }

    [Fact]
    public void No_generator_source_but_the_policy_writes_the_absolute_value()
    {
        // FR-154–FR-156: the policy is the single gate. Comments may mention the word; code may not.
        string[] files = [.. Directory.EnumerateFiles(Path.Combine(TestPaths.RepositoryRoot, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => Path.GetFileName(Path.GetDirectoryName(f)!).StartsWith("Uxc.Generation", StringComparison.Ordinal) || f.Contains("Uxc.Generation", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))];
        Assert.NotEmpty(files);
        string[] offenders = [.. files.Where(f => Path.GetFileName(f) != "PositioningPolicy.cs"
            && File.ReadAllLines(f).Any(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && AbsoluteLiteral().IsMatch(line)))];
        Assert.Empty(offenders);
    }

    [GeneratedRegex("\"absolute\"|position:\\s*absolute")]
    private static partial Regex AbsoluteLiteral();
}
