using System.Security.Cryptography;
using System.Text.Json;
using Uxc.Core.Errors;

namespace Uxc.Generation.Html;

/// <summary>One vendored file: its path under <c>vendor/</c>, its Subresource-Integrity value and size.</summary>
/// <param name="Package">The package it belongs to (for example <c>bootstrap</c>).</param>
/// <param name="Version">The package version.</param>
/// <param name="Path">The path relative to <c>vendor/</c>, for example <c>bootstrap/bootstrap.min.css</c>.</param>
/// <param name="Sha384">The SRI value, <c>sha384-…</c>.</param>
/// <param name="Bytes">The file size.</param>
public sealed record VendorFile(string Package, string Version, string Path, string Sha384, long Bytes)
{
    /// <summary>
    /// Where the file goes in the output: fonts under <c>fonts/</c>, everything else under <c>vendor/</c>
    /// (contracts/cli.md §9).
    /// </summary>
    public string OutputPath => Path.StartsWith("fonts/", StringComparison.Ordinal) ? Path : "vendor/" + Path;
}

/// <summary>
/// The vendored third-party assets (<c>vendor/manifest.json</c>, schema <c>uxc/vendor-manifest@1</c>; research R-010):
/// the only source of the <c>integrity</c> values written into generated pages, and the reference every copied file is
/// verified against.
/// </summary>
public sealed class VendorManifest
{
    /// <summary>The Bootstrap stylesheet.</summary>
    public const string BootstrapCss = "bootstrap/bootstrap.min.css";

    /// <summary>The Bootstrap script bundle.</summary>
    public const string BootstrapBundle = "bootstrap/bootstrap.bundle.min.js";

    /// <summary>The Bootstrap licence, copied with its files.</summary>
    public const string BootstrapLicense = "bootstrap/LICENSE";

    /// <summary>The Bootstrap Icons stylesheet (tasks.md T160).</summary>
    public const string BootstrapIconsCss = "bootstrap-icons/bootstrap-icons.min.css";

    /// <summary>The Bootstrap Icons font the stylesheet loads.</summary>
    public const string BootstrapIconsFont = "bootstrap-icons/fonts/bootstrap-icons.woff2";

    /// <summary>The Bootstrap Icons licence, copied with its files.</summary>
    public const string BootstrapIconsLicense = "bootstrap-icons/LICENSE";

    private readonly Dictionary<string, VendorFile> _files;

    private VendorManifest(string root, Dictionary<string, VendorFile> files)
    {
        Root = root;
        _files = files;
    }

    /// <summary>The <c>vendor/</c> directory.</summary>
    public string Root { get; }

    /// <summary>Every file, by its path under <c>vendor/</c>.</summary>
    public IReadOnlyDictionary<string, VendorFile> Files => _files;

    /// <summary>The Bootstrap release.</summary>
    public string BootstrapVersion => this[BootstrapCss].Version;

    /// <summary>The file at <paramref name="path"/> (relative to <c>vendor/</c>).</summary>
    public VendorFile this[string path] => _files.TryGetValue(path, out VendorFile? file)
        ? file
        : throw new KeyNotFoundException($"vendor/manifest.json lists no {path}.");

    /// <summary>The page's reference to a vendored file: its output path and integrity value.</summary>
    public VendoredAsset Asset(string path) => new(this[path].OutputPath, this[path].Sha384);

    /// <summary>Reads <c>manifest.json</c> in <paramref name="vendorRoot"/>.</summary>
    /// <exception cref="UxcRefusal">Exit 5: the manifest is missing or unreadable.</exception>
    public static VendorManifest Load(string vendorRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vendorRoot);
        string path = System.IO.Path.Combine(vendorRoot, "manifest.json");
        if (!File.Exists(path))
        {
            throw new UxcRefusal(ExitCode.EnvironmentUnavailable, $"no vendor manifest at {path}",
                "the vendored assets of this uxc build (vendor/manifest.json)", "reinstall uxc or restore the vendor/ directory");
        }

        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(path));
        Dictionary<string, VendorFile> files = new(StringComparer.Ordinal);
        foreach (JsonElement package in manifest.RootElement.GetProperty("packages").EnumerateArray())
        {
            string name = package.GetProperty("name").GetString()!, version = package.GetProperty("version").GetString()!;
            foreach (JsonElement file in package.GetProperty("files").EnumerateArray())
            {
                VendorFile entry = new(name, version, file.GetProperty("path").GetString()!, file.GetProperty("sha384").GetString()!, file.GetProperty("bytes").GetInt64());
                files.Add(entry.Path, entry);
            }
        }

        return new VendorManifest(vendorRoot, files);
    }

    /// <summary>The bytes of <paramref name="file"/>, after checking them against its integrity value.</summary>
    /// <exception cref="UxcRefusal">Exit 5: the file is missing or its contents differ from the manifest.</exception>
    public byte[] ReadVerified(VendorFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        string path = System.IO.Path.Combine(Root, file.Path);
        if (!File.Exists(path))
        {
            throw new UxcRefusal(ExitCode.EnvironmentUnavailable, $"the vendored file {path} is missing", $"{file.Package} {file.Version} as listed in vendor/manifest.json",
                "reinstall uxc or restore the vendor/ directory");
        }

        byte[] bytes = File.ReadAllBytes(path);
        string actual = "sha384-" + Convert.ToBase64String(SHA384.HashData(bytes));
        if (actual != file.Sha384 || bytes.LongLength != file.Bytes)
        {
            throw new UxcRefusal(ExitCode.EnvironmentUnavailable, $"{path} has integrity {actual} ({bytes.LongLength} bytes)",
                $"{file.Sha384} ({file.Bytes} bytes) from vendor/manifest.json; vendored files are never edited",
                "restore the file from the upstream release named in vendor/manifest.json");
        }

        return bytes;
    }
}
