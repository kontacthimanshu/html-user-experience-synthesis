using Uxc.Core.Errors;

namespace Uxc.Cli.Pipeline;

/// <summary>
/// The uxc installation: the directory holding the built-in <c>rules/</c>, <c>vendor/</c> (with its
/// <c>manifest.json</c>) and <c>tools/</c>. It is found by walking up from the executable, the same search the pinned
/// browser uses, so a build in the repository and an installed copy both work.
/// </summary>
public sealed class UxcHome
{
    private UxcHome(string root) => Root = root;

    /// <summary>The installation directory.</summary>
    public string Root { get; }

    /// <summary>The built-in rules directory.</summary>
    public string Rules => Path.Combine(Root, "rules");

    /// <summary>The vendored assets directory.</summary>
    public string Vendor => Path.Combine(Root, "vendor");

    /// <summary>A path from the configuration: absolute as given, otherwise relative to <see cref="Root"/>.</summary>
    public string Resolve(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(Root, path));
    }

    /// <summary>Uses <paramref name="root"/> as the installation.</summary>
    public static UxcHome At(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        return new UxcHome(Path.GetFullPath(root));
    }

    /// <summary>Finds the installation from the executable's directory upwards.</summary>
    /// <exception cref="UxcRefusal">Exit 5: no directory above the executable holds <c>rules/</c> and <c>vendor/manifest.json</c>.</exception>
    public static UxcHome Locate()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "rules")) && File.Exists(Path.Combine(dir.FullName, "vendor", "manifest.json")))
            {
                return new UxcHome(dir.FullName);
            }
        }

        throw new UxcRefusal(ExitCode.EnvironmentUnavailable,
            $"no uxc installation (rules/ and vendor/manifest.json) at or above {AppContext.BaseDirectory}",
            "the built-in rules and vendored assets beside the uxc executable or in a parent directory",
            "run uxc from its repository build or a complete installation");
    }
}
