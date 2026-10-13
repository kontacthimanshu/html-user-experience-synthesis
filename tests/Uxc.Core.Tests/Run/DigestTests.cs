using System.Text;
using Uxc.Core.Run;

namespace Uxc.Core.Tests.Run;

// Digest portion of tasks.md T024 (written first, for T023).
public sealed class DigestTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-digest-" + Guid.NewGuid().ToString("N"));

    public DigestTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string relative, string content)
    {
        string path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(content));
        return path;
    }

    [Fact]
    public void Bytes_digest_matches_the_published_sha256_vectors()
    {
        Assert.Equal("sha256:e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", Digest.Of([]));
        Assert.Equal("sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", Digest.Of("abc"u8));
    }

    [Fact]
    public void File_digest_equals_the_digest_of_its_bytes()
    {
        string path = Write("a.txt", "abc");

        Assert.Equal(Digest.Of("abc"u8), Digest.OfFile(path));
    }

    [Fact]
    public void Canonical_json_digest_ignores_declaration_order_and_hashes_the_canonical_bytes()
    {
        var first = new Dictionary<string, int> { ["b"] = 2, ["a"] = 1 };
        var second = new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 };

        Assert.Equal(Digest.OfCanonicalJson(first), Digest.OfCanonicalJson(second));
        Assert.Equal(Digest.Of("{\n  \"a\": 1,\n  \"b\": 2\n}\n"u8), Digest.OfCanonicalJson(first));
    }

    [Fact]
    public void Directory_digest_covers_relative_paths_and_contents_in_ordinal_order()
    {
        Write("b.json", "2");
        Write("A/x.json", "1");
        string tree = Digest.OfDirectory(_root);

        // The listing is "<hex>  <relative/path>\n" per file, ordinal by path, '/' separators.
        string listing =
            $"{Hex("1")}  A/x.json\n" +
            $"{Hex("2")}  b.json\n";
        Assert.Equal(Digest.Of(Encoding.UTF8.GetBytes(listing)), tree);
    }

    [Fact]
    public void Directory_digest_changes_with_content_and_with_names_but_not_with_creation_order()
    {
        Write("one.txt", "1");
        Write("two.txt", "2");
        string original = Digest.OfDirectory(_root);

        string other = Path.Combine(Path.GetTempPath(), "uxc-digest-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(other, "two.txt"), "2");
            File.WriteAllText(Path.Combine(other, "one.txt"), "1");
            Assert.Equal(original, Digest.OfDirectory(other));

            File.Move(Path.Combine(other, "two.txt"), Path.Combine(other, "three.txt"));
            Assert.NotEqual(original, Digest.OfDirectory(other));
        }
        finally
        {
            Directory.Delete(other, recursive: true);
        }

        Write("one.txt", "changed");
        Assert.NotEqual(original, Digest.OfDirectory(_root));
    }

    [Fact]
    public void Directory_digest_honours_the_include_filter_on_relative_paths()
    {
        Write("rules/a.rule.json", "{}");
        Write("rules/README.md", "notes");
        string onlyRules = Digest.OfDirectory(_root, p => p.EndsWith(".rule.json", StringComparison.Ordinal));

        Write("rules/README.md", "edited notes");

        Assert.Equal(onlyRules, Digest.OfDirectory(_root, p => p.EndsWith(".rule.json", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_missing_directory_is_reported_not_hashed_as_empty()
    {
        Assert.Throws<DirectoryNotFoundException>(() => Digest.OfDirectory(Path.Combine(_root, "absent")));
    }

    [Theory]
    [InlineData("sha256:e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", true)]
    [InlineData("sha256:E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855", false)]
    [InlineData("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", false)]
    [InlineData("sha256:e3b0", false)]
    [InlineData("", false)]
    public void IsValid_accepts_only_prefixed_lower_case_sha256(string text, bool valid)
    {
        Assert.Equal(valid, Digest.IsValid(text));
    }

    private static string Hex(string content) => Digest.Of(Encoding.UTF8.GetBytes(content))["sha256:".Length..];
}
