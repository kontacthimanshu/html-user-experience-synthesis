namespace Uxc.Testing;

/// <summary>Locates repository files from a test's output directory.</summary>
public static class TestPaths
{
    private static readonly Lazy<string> Root = new(FindRoot);

    /// <summary>The repository root (the directory holding <c>Uxc.slnx</c>).</summary>
    public static string RepositoryRoot => Root.Value;

    /// <summary>The directory of the curated mock-up <paramref name="name"/> under <c>tests/golden/curated/</c>.</summary>
    public static string Curated(string name) => Path.Combine(RepositoryRoot, "tests", "golden", "curated", name);

    private static string FindRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Uxc.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root (Uxc.slnx) not found above the test output directory.");
    }
}
