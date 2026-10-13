using Uxc.Core.Geometry;
using Uxc.Testing;

namespace Uxc.Validation.Tests;

// SemanticAccuracy (tasks.md T153; SC-017): per-type precision and recall of the produced items against a golden's
// expectations, matched one-to-one at IoU ≥ 0.7 (highest first, regardless of type); reported apart from visual similarity.
public sealed class SemanticAccuracyTests
{
    private static SemanticItem Item(string type, int x, int y, int w = 100, int h = 40) => new(type, new Box(x, y, w, h));

    [Fact]
    public void Matching_items_of_the_same_type_are_true_positives()
    {
        SemanticAccuracyReport r = SemanticAccuracy.Measure("e.json",
            [Item("TextInput", 0, 0), Item("TextInput", 0, 100), Item("Button", 0, 200)],
            [Item("TextInput", 1, 1), Item("TextInput", 0, 101), Item("Button", 0, 200)]);

        Assert.All(r.PerType, t => Assert.Equal((1.0, 1.0), (t.Precision, t.Recall)));
        Assert.Equal(["Button", "TextInput"], r.PerType.Select(t => t.Type));
        Assert.Equal("e.json", r.Expectations);
    }

    [Fact]
    public void A_wrong_type_costs_recall_for_the_expected_type_and_precision_for_the_produced_one()
    {
        // The button was read as a link: matched in place, but the types differ.
        SemanticAccuracyReport r = SemanticAccuracy.Measure("e.json", [Item("Button", 0, 0), Item("Label", 0, 100)], [Item("Link", 0, 0), Item("Label", 0, 100)]);
        Dictionary<string, TypeAccuracy> t = r.PerType.ToDictionary(x => x.Type);

        Assert.Equal((0, 1, 0, 1.0, 0.0), (t["Button"].TruePositives, t["Button"].Expected, t["Button"].Actual, t["Button"].Precision, t["Button"].Recall));
        Assert.Equal((0, 0, 1, 0.0, 1.0), (t["Link"].TruePositives, t["Link"].Expected, t["Link"].Actual, t["Link"].Precision, t["Link"].Recall));
        Assert.Equal((1.0, 1.0), (t["Label"].Precision, t["Label"].Recall));
    }

    [Fact]
    public void Missing_and_extra_items_lower_recall_and_precision()
    {
        SemanticAccuracyReport r = SemanticAccuracy.Measure("e.json",
            [Item("Checkbox", 0, 0, 20, 20), Item("Checkbox", 0, 40, 20, 20)],
            [Item("Checkbox", 0, 0, 20, 20), Item("Checkbox", 200, 200, 20, 20), Item("Checkbox", 300, 300, 20, 20)]);
        TypeAccuracy c = Assert.Single(r.PerType);

        Assert.Equal((1, 2, 3), (c.TruePositives, c.Expected, c.Actual));
        Assert.Equal(1.0 / 3, c.Precision, 12);
        Assert.Equal(0.5, c.Recall, 12);
    }

    [Fact]
    public void An_overlap_below_the_iou_floor_is_no_match()
    {
        SemanticAccuracyReport r = SemanticAccuracy.Measure("e.json", [Item("Button", 0, 0)], [Item("Button", 50, 0)]);   // IoU 1/3

        Assert.Equal(0, Assert.Single(r.PerType).TruePositives);
    }

    [Fact]
    public void Each_item_matches_at_most_once()
    {
        // Two expected inputs over one produced input: only one is matched.
        SemanticAccuracyReport r = SemanticAccuracy.Measure("e.json", [Item("TextInput", 0, 0), Item("TextInput", 0, 2)], [Item("TextInput", 0, 1)]);
        TypeAccuracy t = Assert.Single(r.PerType);

        Assert.Equal((1, 2, 1), (t.TruePositives, t.Expected, t.Actual));
    }

    [Fact]
    public void A_golden_expected_json_yields_its_controls_and_boxed_containers()
    {
        IReadOnlyList<SemanticItem> items = SemanticAccuracy.LoadExpectations(Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic", "expected.json"));

        Assert.Contains(items, i => i.Type == "TextInput" && i.Box == new Box(471, 347, 340, 38));
        Assert.Contains(items, i => i.Type == "Card" && i.Box == new Box(430, 150, 420, 480));
        Assert.DoesNotContain(items, i => i.Type == "Form");   // listed without a box: nothing to match against
    }
}
