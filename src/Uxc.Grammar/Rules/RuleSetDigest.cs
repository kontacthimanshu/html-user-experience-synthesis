using Uxc.Core.Run;

namespace Uxc.Grammar.Rules;

/// <summary>
/// The canonical digest of an effective rule set (tasks.md T179; spec US13, FR-187): what the run manifest records as
/// <c>digests.rules</c>, so two runs with the same digest scored with the same rules.
/// </summary>
/// <remarks>
/// It covers the effective rules only — after precedence, a rule overridden by a later directory does not count — taken in
/// id order and serialised as canonical JSON of their parsed content. So it follows every value that can change a result
/// (ids, versions, targets, evidence, weights, thresholds, tolerances, states, propagation) and nothing that cannot: where
/// a file lives or what it is called, its comments, whitespace and key order, and its <c>description</c>.
/// </remarks>
public static class RuleSetDigest
{
    /// <summary>The digest of <paramref name="effective"/>: <c>sha256:</c> and 64 lower-case hex digits.</summary>
    public static string Of(IEnumerable<GrammarRule> effective)
    {
        ArgumentNullException.ThrowIfNull(effective);
        GrammarRule[] rules = [.. effective.OrderBy(r => r.Id, StringComparer.Ordinal).Select(r => r with { Description = null })];
        return Digest.OfCanonicalJson(rules);
    }
}
