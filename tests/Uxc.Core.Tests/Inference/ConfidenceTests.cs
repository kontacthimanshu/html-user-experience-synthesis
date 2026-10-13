using Uxc.Core.Inference;

namespace Uxc.Core.Tests.Inference;

// Confidence/EvidenceItem portion of tasks.md T024 (written first, for T018).
public sealed class ConfidenceTests
{
    private static readonly ConfidenceThresholds Default = new(Probable: 0.60, Confirmed: 0.80);

    [Theory]
    [InlineData(0.80, ConfidenceState.Confirmed)]
    [InlineData(0.95, ConfidenceState.Confirmed)]
    [InlineData(1.00, ConfidenceState.Confirmed)]
    [InlineData(0.60, ConfidenceState.Probable)]
    [InlineData(0.7999, ConfidenceState.Probable)]
    [InlineData(0.5999, ConfidenceState.Unknown)]
    [InlineData(0.00, ConfidenceState.Unknown)]
    public void Classifies_a_single_candidate_by_thresholds(double score, ConfidenceState expected)
    {
        // data-model §7: score >= confirmed -> Confirmed; >= probable -> Probable; otherwise Unknown.
        Confidence c = Confidence.Classify(score, Default);

        Assert.Equal(expected, c.State);
        Assert.Equal(score, c.Score);
        Assert.Equal(ConfidenceSource.Inferred, c.Source);
    }

    [Fact]
    public void Ambiguity_is_marked_by_the_scorer_and_keeps_the_score()
    {
        // Ambiguity needs the competing candidates, which only the scorer (T043) sees.
        Confidence c = Confidence.Classify(0.72, Default).AsAmbiguous();

        Assert.Equal(ConfidenceState.Ambiguous, c.State);
        Assert.Equal(0.72, c.Score);
    }

    [Fact]
    public void Manual_override_is_confirmed_with_override_source()
    {
        // data-model §7: ManualOverride (any state) -> Confirmed (source = override).
        Confidence c = Confidence.FromOverride();

        Assert.Equal(ConfidenceState.Confirmed, c.State);
        Assert.Equal(ConfidenceSource.Override, c.Source);
        Assert.Equal(1.0, c.Score);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Score_must_be_a_finite_value_in_zero_to_one(double score)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Confidence.Classify(score, Default));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Confidence(score, ConfidenceState.Unknown));
    }

    [Theory]
    [InlineData(0.0, 0.8)]   // probable must be > 0
    [InlineData(0.8, 0.8)]   // probable must be < confirmed
    [InlineData(0.9, 0.8)]
    [InlineData(0.6, 1.01)]  // confirmed must be <= 1
    public void Thresholds_require_zero_below_probable_below_confirmed_at_most_one(double probable, double confirmed)
    {
        // Same constraint as the rule schema and RuleValidator (T040): 0 < probable < confirmed <= 1.
        Assert.Throws<ArgumentOutOfRangeException>(() => new ConfidenceThresholds(probable, confirmed));
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(0.51)]
    public void Ambiguity_margin_follows_the_rule_schema_range(double margin)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ConfidenceThresholds(0.6, 0.8, margin));
    }

    [Fact]
    public void Default_ambiguity_margin_matches_the_contract()
    {
        Assert.Equal(0.05, Default.AmbiguityMargin);   // contracts/run-artifacts.md §6 grammar.ambiguityMargin
    }

    [Fact]
    public void Evidence_contribution_is_value_times_weight()
    {
        EvidenceItem e = EvidenceItem.Evidence("labelAbove", value: 0.5, weight: 0.15, "\"Email\" 6px above");

        Assert.Equal(0.075, e.Contribution, 12);
        Assert.False(e.IsCounterEvidence);
    }

    [Fact]
    public void Counter_evidence_contributes_negatively()
    {
        EvidenceItem e = EvidenceItem.CounterEvidence("explicitBorderAbsent", value: 1.0, weight: 0.05, "no border ring detected");

        Assert.Equal(-0.05, e.Contribution, 12);
        Assert.True(e.IsCounterEvidence);
    }

    [Theory]
    [InlineData("", 0.5, 0.1)]
    [InlineData("1abc", 0.5, 0.1)]
    [InlineData("label-above", 0.5, 0.1)]
    [InlineData("labelAbove", -0.1, 0.1)]
    [InlineData("labelAbove", 1.1, 0.1)]
    [InlineData("labelAbove", 0.5, -0.1)]
    [InlineData("labelAbove", 0.5, 1.1)]
    [InlineData("labelAbove", double.NaN, 0.1)]
    public void Evidence_is_validated_like_the_rule_schema(string feature, double value, double weight)
    {
        // Feature names follow grammar-rule.schema.json (^[a-zA-Z][a-zA-Z0-9]*$); value and weight are in [0, 1].
        Assert.ThrowsAny<ArgumentException>(() => EvidenceItem.Evidence(feature, value, weight, "detail"));
    }

    [Fact]
    public void Evidence_items_with_equal_content_are_equal()
    {
        Assert.Equal(
            EvidenceItem.Evidence("labelAbove", 0.5, 0.15, "d"),
            EvidenceItem.Evidence("labelAbove", 0.5, 0.15, "d"));
    }
}
