using Uxc.Grammar.Rules;
using Uxc.Testing;

namespace Uxc.Grammar.Tests.Rules;

// RuleSetDigest (tasks.md T179; spec US13, FR-187): the canonical digest of the effective rule set. It follows every value
// that can change a result and nothing that cannot — file location, name, comments, whitespace, key order, description —
// and covers only the rules in effect after precedence.
public sealed class RuleSetDigestTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-rule-digest-" + Guid.NewGuid().ToString("N"));

    public RuleSetDigestTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Dir(string name, params (string File, string Json)[] files)
    {
        string dir = Path.Combine(_root, name);
        foreach ((string file, string json) in files)
        {
            string path = Path.Combine(dir, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, json);
        }

        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string Rule(string id, double weight = 0.5, double confirmed = 0.8, string extra = "") => $$"""
        {
          "id": "{{id}}", "version": "1.0.0", "target": "T{{id}}", {{extra}}
          "appliesTo": ["Rectangle"],
          "evidence": [{ "feature": "rectangleLike", "weight": {{weight.ToString(System.Globalization.CultureInfo.InvariantCulture)}} }],
          "thresholds": { "probable": 0.6, "confirmed": {{confirmed.ToString(System.Globalization.CultureInfo.InvariantCulture)}} }
        }
        """;

    private static string DigestOf(params string[] directories) => new RuleLoader().Load(directories).Digest;

    [Fact]
    public void It_is_a_sha256_and_stable_across_loads()
    {
        string dir = Dir("a", ("x.rule.json", Rule("x")), ("y.rule.json", Rule("y")));

        Assert.Matches("^sha256:[0-9a-f]{64}$", DigestOf(dir));
        Assert.Equal(DigestOf(dir), DigestOf(dir));
    }

    [Fact]
    public void Formatting_comments_key_order_location_and_description_do_not_change_it()
    {
        string plain = DigestOf(Dir("plain", ("x.rule.json", Rule("x"))));

        // The same rule: comments and trailing commas, keys reordered, nested in a folder, and a description added.
        string restyled = """
            {
              // a comment
              "thresholds": { "confirmed": 0.8, "probable": 0.6, },
              "evidence": [ { "weight": 0.5, "feature": "rectangleLike" } ],
              "appliesTo": [ "Rectangle" ],
              "target": "Tx", "version": "1.0.0", "id": "x",
              "description": "Documentation only.",
            }
            """;
        Assert.Equal(plain, DigestOf(Dir("restyled", (Path.Combine("deep", "nested", "x.rule.json"), restyled))));
    }

    [Theory]
    [InlineData(0.45, 0.8, "")]
    [InlineData(0.5, 0.85, "")]
    [InlineData(0.5, 0.8, "\"priority\": 1,")]
    [InlineData(0.5, 0.8, "\"tolerances\": { \"gap\": 2 },")]
    public void Any_value_that_can_change_a_result_changes_it(double weight, double confirmed, string extra)
    {
        string baseline = DigestOf(Dir("base", ("x.rule.json", Rule("x"))));

        Assert.NotEqual(baseline, DigestOf(Dir("changed", ("x.rule.json", Rule("x", weight, confirmed, extra)))));
    }

    [Fact]
    public void A_version_bump_alone_changes_it()
    {
        string baseline = DigestOf(Dir("base", ("x.rule.json", Rule("x"))));

        Assert.NotEqual(baseline, DigestOf(Dir("bumped", ("x.rule.json", Rule("x").Replace("\"1.0.0\"", "\"1.0.1\"", StringComparison.Ordinal)))));
    }

    [Fact]
    public void Only_the_effective_rules_count_after_precedence()
    {
        // x is overridden by the second directory: the set is { x (overriding), y }, whatever x was before.
        string first = Dir("first", ("x.rule.json", Rule("x", weight: 0.3)), ("y.rule.json", Rule("y")));
        string later = Dir("later", ("x.rule.json", Rule("x", weight: 0.7)));
        string otherFirst = Dir("other", ("x.rule.json", Rule("x", weight: 0.1)), ("y.rule.json", Rule("y")));
        string direct = Dir("direct", ("x.rule.json", Rule("x", weight: 0.7)), ("y.rule.json", Rule("y")));

        Assert.Equal(DigestOf(direct), DigestOf(first, later));
        Assert.Equal(DigestOf(first, later), DigestOf(otherFirst, later));
        Assert.NotEqual(DigestOf(first), DigestOf(first, later));
    }

    [Fact]
    public void The_built_in_rules_have_one_digest_and_an_extension_rule_changes_it()
    {
        string builtIn = Path.Combine(TestPaths.RepositoryRoot, "rules");
        string extension = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "rules");

        Assert.Equal(DigestOf(builtIn), RuleSetDigest.Of(new RuleLoader().Load([builtIn]).Rules.Select(r => r.Rule).Reverse()));   // order-independent
        Assert.NotEqual(DigestOf(builtIn), DigestOf(builtIn, extension));
    }
}
