using System.Reflection;
using Uxc.Core.Colors;
using Uxc.Semantic.Model;

namespace Uxc.Semantic.Tests;

// Design-token inference (tasks.md T164 for T167; data-model §10; FR-159), written first. DesignTokenInferrer does not exist
// yet, so its contract is reached by reflection and these tests fail until it lands:
//
//   Uxc.Semantic.Tokens.DesignTokenInferrer (static)
//     IReadOnlyList<DesignToken<double>> Lengths(IEnumerable<double> values, string prefix)   — spacing, radii, heights, sizes
//     IReadOnlyList<DesignToken<Color>>  Colors(IEnumerable<Color> values)
//     string? TokenFor(IReadOnlyList<DesignToken<double>> tokens, double value)               — the token a source value may use
//     const double LengthTolerance (0.5 px), const double ColorTolerance (ΔE00 0.5)
//
// A value becomes a token only when used at least three times with exact equality after tolerance clustering (≤ 0.5 px or
// ΔE00 ≤ 0.5). A cluster is never wider than the tolerance (no chaining), and the token's value is a value the source actually
// uses (its most frequent, then the smallest), so a source value either is the token's value within the tolerance or keeps its
// own: a token never replaces a differing source value. Carries the trait Story=US10.
[Trait("Story", "US10")]
public sealed class DesignTokenTests
{
    private static Type Inferrer => typeof(SemanticUiModel).Assembly.GetType("Uxc.Semantic.Tokens.DesignTokenInferrer")
        ?? throw new InvalidOperationException("Uxc.Semantic.Tokens.DesignTokenInferrer does not exist yet (T167)");

    private static T Invoke<T>(string name, params object[] args)
    {
        MethodInfo method = Inferrer.GetMethod(name, BindingFlags.Public | BindingFlags.Static)
            ?? throw new InvalidOperationException($"DesignTokenInferrer has no static {name}");
        return (T)method.Invoke(null, args)!;
    }

    private static IReadOnlyList<DesignToken<double>> Lengths(params double[] values) => Invoke<IReadOnlyList<DesignToken<double>>>("Lengths", values.AsEnumerable(), "radius");

    private static IReadOnlyList<DesignToken<Color>> Colors(params string[] values) => Invoke<IReadOnlyList<DesignToken<Color>>>("Colors", values.Select(Color.Parse));

    private static string? TokenFor(IReadOnlyList<DesignToken<double>> tokens, double value) => Invoke<string?>("TokenFor", tokens, value);

    private static double Constant(string name) => (double)Inferrer.GetField(name, BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

    [Fact]
    public void The_tolerances_are_half_a_pixel_and_half_a_delta_e()
    {
        Assert.Equal(0.5, Constant("LengthTolerance"));
        Assert.Equal(0.5, Constant("ColorTolerance"));
    }

    [Fact]
    public void A_value_needs_three_uses_to_become_a_token()
    {
        Assert.Empty(Lengths(12, 12, 8, 8, 4));                        // nothing used three times
        DesignToken<double> token = Assert.Single(Lengths(12, 12, 12, 8, 8));
        Assert.Equal((12.0, 3), (token.Value, token.UsageCount));
        Assert.StartsWith("radius", token.Name, StringComparison.Ordinal);
    }

    [Fact]
    public void Values_within_half_a_pixel_cluster_and_the_token_is_a_value_the_source_uses()
    {
        DesignToken<double> token = Assert.Single(Lengths(12, 12.25, 12, 11.75, 20));
        Assert.Equal((12.0, 4), (token.Value, token.UsageCount));       // the most frequent value, not an average

        Assert.Empty(Lengths(12, 12, 12.75));                           // 12.75 is beyond the tolerance: two uses of 12
    }

    [Fact]
    public void Clusters_never_chain_beyond_the_tolerance()
    {
        // Each neighbour is within 0.4 px, but the run spans 1.2 px: no cluster may cover it all.
        IReadOnlyList<DesignToken<double>> tokens = Lengths(12, 12.4, 12.8, 13.2, 12, 12.4, 12.8, 13.2);

        Assert.All(tokens, t => Assert.True(t.UsageCount <= 6, $"{t.Name} = {t.Value} absorbs {t.UsageCount} values across more than 0.5 px"));
        Assert.DoesNotContain(tokens, t => t.UsageCount == 8);
    }

    [Fact]
    public void Deliberately_inconsistent_values_never_become_tokens()
    {
        Assert.Empty(Lengths(5, 8, 11, 15));                            // the inconsistent-design golden's radii
        Assert.Empty(Lengths(14, 21, 29));                              // its gaps
        Assert.Empty(Lengths(36, 39, 43, 37));                          // its field heights
    }

    [Fact]
    public void Colours_cluster_within_half_a_delta_e_and_differing_colours_stay_apart()
    {
        DesignToken<Color> border = Assert.Single(Colors("#DEE2E6", "#DEE2E6", "#DFE2E6", "#0D6EFD"));
        Assert.Equal((Color.Parse("#DEE2E6"), 3), (border.Value, border.UsageCount));

        Assert.Empty(Colors("#DEE2E6", "#DEE2E6", "#CED4DA", "#CED4DA"));   // two greys, twice each: no token
    }

    [Theory]
    [InlineData(12, true)]
    [InlineData(12.25, true)]
    [InlineData(12.75, false)]
    [InlineData(8, false)]
    public void A_source_value_uses_a_token_only_within_the_tolerance(double value, bool uses)
    {
        IReadOnlyList<DesignToken<double>> tokens = Lengths(12, 12, 12);
        string? token = TokenFor(tokens, value);

        Assert.Equal(uses, token is not null);
        if (token is not null)
        {
            Assert.True(Math.Abs(tokens.Single(t => t.Name == token).Value - value) <= 0.5, "a token never replaces a differing value");
        }
    }
}
