using System.Security.Cryptography;
using System.Text;
using Uxc.Core.Errors;
using Uxc.Semantic.Serialization;

namespace Uxc.Generation.Html;

/// <summary>A generated file: its path relative to the output directory and its bytes.</summary>
public sealed record OutputFile(string Path, byte[] Content);

/// <summary>A written file and its digest (data-model §11, <c>GeneratedUI.files</c>).</summary>
public sealed record WrittenFile(string Path, string Sha256);

/// <summary>Everything one compile writes (contracts/cli.md §9).</summary>
public sealed record OutputBundle
{
    /// <summary>The page (<c>&lt;html&gt;</c>), whose stylesheet and script references come from the vendor manifest.</summary>
    public required HtmlElement Document { get; init; }

    /// <summary>The text of <c>styles/uxc.css</c>.</summary>
    public required string Css { get; init; }

    /// <summary>Raster region crops (<c>assets/regions/…</c>) and any other generated asset.</summary>
    public IReadOnlyList<OutputFile> Assets { get; init; } = [];

    /// <summary>Whether the page links the Bootstrap bundle (<c>--interactive</c> and needed): only then is it copied.</summary>
    public bool Interactive { get; init; }

    /// <summary>The vendored font files the page uses (paths under <c>vendor/</c>); only these are copied.</summary>
    public IReadOnlyList<string> Fonts { get; init; } = [];

    /// <summary>Whether an icon is drawn by a Bootstrap Icons glyph: the icon stylesheet, font and licence are copied (T160).</summary>
    public bool Icons { get; init; }

    /// <summary>The source map, written to <c>artifacts/source-map.json</c>.</summary>
    public required SourceMapPayload SourceMap { get; init; }

    /// <summary>
    /// The bytes written to <c>artifacts/source-map.json</c> instead of serialising <see cref="SourceMap"/> (a trimmed,
    /// published source map); null to serialise it.
    /// </summary>
    public byte[]? SourceMapContent { get; init; }

    /// <summary>The artefact envelope header.</summary>
    public required ArtifactHeader Header { get; init; }

    /// <summary>Other artefacts, already serialised, written under <c>artifacts/</c> (for example <c>vom.json</c>).</summary>
    public IReadOnlyList<OutputFile> Artifacts { get; init; } = [];

    /// <summary>
    /// Diagnostic overlays (<c>--diagnostics</c>; contracts/run-artifacts.md §7), written under <c>diagnostics/</c> apart from
    /// the production files (FR-183); empty otherwise.
    /// </summary>
    public IReadOnlyList<OutputFile> Diagnostics { get; init; } = [];
}

/// <summary>
/// Writes a compile's output directory (tasks.md T074; contracts/cli.md §9, contracts/generated-output.md §1).
/// </summary>
/// <remarks>
/// <para>
/// <b>Atomic.</b> Everything is written to a staging directory beside <c>--out</c> and then moved into place with one
/// rename, so <c>--out</c> is never left half-written. An existing <c>--out</c> that is empty or an earlier uxc output is
/// replaced; anything else is refused (exit 4) unless <c>--force</c>. Replacing renames the old directory aside, moves the
/// new one in, and deletes the old one.
/// A failure while staging deletes the staging directory and leaves <c>--out</c> as it was.
/// </para>
/// <para>
/// <b>Contents.</b> <c>index.html</c>, <c>styles/uxc.css</c> (UTF-8 without BOM, LF), the vendored Bootstrap stylesheet
/// and licence (the bundle only for interactive pages, and only the fonts used), each verified against its
/// <c>vendor/manifest.json</c> integrity before copying, the assets, and <c>artifacts/source-map.json</c> with the other
/// artefacts. Paths are checked to stay inside the output directory. Every vendored file the page references must carry
/// the manifest's <c>integrity</c> value and be among the files copied.
/// </para>
/// </remarks>
public sealed class OutputWriter
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly VendorManifest _vendor;

    /// <summary>Creates a writer copying vendored files from <paramref name="vendor"/>.</summary>
    public OutputWriter(VendorManifest vendor)
    {
        ArgumentNullException.ThrowIfNull(vendor);
        _vendor = vendor;
    }

    /// <summary>
    /// Whether <paramref name="target"/> may be written: it does not exist, <paramref name="force"/> is on, or it is a directory
    /// that is empty or holds an earlier uxc output (<c>artifacts/run-manifest.json</c>, or <c>artifacts/source-map.json</c> for an
    /// output written without the analysis artefacts), which a new run replaces as a whole.
    /// Anything else (a file, or a directory of other content) is refused, so a mistyped <c>--out</c> never deletes it.
    /// </summary>
    /// <exception cref="UxcRefusal">Exit 4: <paramref name="target"/> exists, is not an earlier output and <paramref name="force"/> is off.</exception>
    public static void RefuseUnlessReplaceable(string target, bool force)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        if (force || (!Directory.Exists(target) && !File.Exists(target)) || IsEarlierOutput(target))
        {
            return;
        }

        throw new UxcRefusal(ExitCode.InvalidRequest, $"the output directory {target} already exists and is not an earlier uxc output",
            "a new --out directory, an earlier uxc output (replaced automatically), or --force to replace it",
            "choose another --out, or pass --force");
    }

    private static bool IsEarlierOutput(string target) =>
        Directory.Exists(target)
        && (!Directory.EnumerateFileSystemEntries(target).Any() || File.Exists(Path.Combine(target, "artifacts", "run-manifest.json"))
            || File.Exists(Path.Combine(target, "artifacts", Semantic.Serialization.Artifacts.SourceMap.FileName)));

    /// <summary>Writes <paramref name="bundle"/> to <paramref name="outDirectory"/>; returns the files written, in path order.</summary>
    /// <exception cref="UxcRefusal">Exit 4: <paramref name="outDirectory"/> exists, is not an earlier output and <paramref name="force"/> is off. Exit 5: a vendored file fails its integrity check.</exception>
    public IReadOnlyList<WrittenFile> Write(OutputBundle bundle, string outDirectory, bool force)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentException.ThrowIfNullOrWhiteSpace(outDirectory);
        string target = Path.GetFullPath(outDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        RefuseUnlessReplaceable(target, force);

        return WriteFiles(Files(bundle), outDirectory, force);
    }

    /// <summary>
    /// Writes <paramref name="files"/> (paths relative to the directory) to <paramref name="outDirectory"/> with the same atomic
    /// replace and path checks as <see cref="Write"/>, for an output without a page (<c>uxc analyze</c>, T174).
    /// </summary>
    /// <exception cref="UxcRefusal">Exit 4: <paramref name="outDirectory"/> exists, is not an earlier output and <paramref name="force"/> is off.</exception>
    public static IReadOnlyList<WrittenFile> WriteFiles(IReadOnlyList<OutputFile> files, string outDirectory, bool force)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentException.ThrowIfNullOrWhiteSpace(outDirectory);
        string target = Path.GetFullPath(outDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        RefuseUnlessReplaceable(target, force);

        if (files.Select(f => f.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != files.Count)
        {
            throw new ArgumentException("A path would be written twice.", nameof(files));
        }

        string parent = Path.GetDirectoryName(target) ?? throw new ArgumentException($"{target} has no parent directory.", nameof(outDirectory));
        Directory.CreateDirectory(parent);
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
        string staging = Path.Combine(parent, $".{Path.GetFileName(target)}.uxc-staging-{token}");

        try
        {
            foreach (OutputFile file in files)
            {
                string path = Inside(staging, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, file.Content);
            }

            Replace(staging, target, parent, token);
        }
        catch
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }

            throw;
        }

        return [.. files.Select(f => new WrittenFile(f.Path, "sha256:" + Convert.ToHexStringLower(SHA256.HashData(f.Content)))).OrderBy(f => f.Path, StringComparer.Ordinal)];
    }

    // Every vendored file the page references must carry the manifest's integrity, and must be one the writer copies.
    private void CheckReferences(HtmlElement element, ICollection<string> copied)
    {
        string? url = element.Attributes.FirstOrDefault(a => a.Name is "href" or "src")?.Value;
        VendorFile? file = url is null ? null : _vendor.Files.Values.FirstOrDefault(f => f.OutputPath == url);
        if (file is not null)
        {
            string? integrity = element.Attributes.FirstOrDefault(a => a.Name == "integrity")?.Value;
            if (integrity != file.Sha384)
            {
                throw new ArgumentException($"<{element.Name}> references {url} with integrity '{integrity}', not {file.Sha384} from vendor/manifest.json.", nameof(element));
            }

            if (!copied.Contains(file.Path))
            {
                throw new ArgumentException($"The page references {url}, which this output does not include (interactive or font use not declared).", nameof(element));
            }
        }

        foreach (HtmlElement child in element.Children.OfType<HtmlElement>())
        {
            CheckReferences(child, copied);
        }
    }

    private List<OutputFile> Files(OutputBundle bundle)
    {
        List<OutputFile> files =
        [
            new("index.html", Utf8.GetBytes(HtmlEmitter.Document(bundle.Document))),
            new(HtmlDocumentBuilder.StylesheetPath, Utf8.GetBytes(bundle.Css)),
        ];

        List<string> vendored = [VendorManifest.BootstrapCss, VendorManifest.BootstrapLicense];
        if (bundle.Interactive)
        {
            vendored.Add(VendorManifest.BootstrapBundle);
        }

        if (bundle.Icons)
        {
            vendored.AddRange([VendorManifest.BootstrapIconsCss, VendorManifest.BootstrapIconsFont, VendorManifest.BootstrapIconsLicense]);
        }

        foreach (string font in bundle.Fonts.Order(StringComparer.Ordinal))
        {
            vendored.Add(font);
            string license = font[..(font.LastIndexOf('/') + 1)] + "LICENSE";
            if (_vendor.Files.ContainsKey(license) && !vendored.Contains(license))
            {
                vendored.Add(license);
            }
        }

        CheckReferences(bundle.Document, vendored);
        foreach (string path in vendored)
        {
            VendorFile file = _vendor[path];
            files.Add(new OutputFile(file.OutputPath, _vendor.ReadVerified(file)));
        }

        files.AddRange(bundle.Assets);
        files.Add(new OutputFile("artifacts/" + Semantic.Serialization.Artifacts.SourceMap.FileName,
            bundle.SourceMapContent ?? ArtifactSerializer.Serialize(Semantic.Serialization.Artifacts.SourceMap, bundle.Header, bundle.SourceMap)));
        files.AddRange(bundle.Artifacts.Select(a => a with { Path = "artifacts/" + a.Path }));
        files.AddRange(bundle.Diagnostics.Select(d => d with { Path = "diagnostics/" + d.Path }));

        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (OutputFile file in files)
        {
            if (!seen.Add(file.Path))
            {
                throw new ArgumentException($"{file.Path} would be written twice.", nameof(bundle));
            }
        }

        return files;
    }

    // The full path of a relative output path, refusing anything that leaves the directory.
    private static string Inside(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains('\\', StringComparison.Ordinal)
            || relative.Split('/').Any(part => part is "" or "." or ".."))
        {
            throw new ArgumentException($"'{relative}' is not a relative output path.", nameof(relative));
        }

        string full = Path.GetFullPath(Path.Combine(root, relative));
        if (!full.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException($"'{relative}' leaves the output directory.", nameof(relative));
        }

        return full;
    }

    // Moves the staged directory into place, replacing an existing target.
    private static void Replace(string staging, string target, string parent, string token)
    {
        if (File.Exists(target))
        {
            File.Delete(target);
        }

        if (!Directory.Exists(target))
        {
            Directory.Move(staging, target);
            return;
        }

        string old = Path.Combine(parent, $".{Path.GetFileName(target)}.uxc-old-{token}");
        try
        {
            Directory.Move(target, old);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Windows will not rename a directory another program holds open (a file browser, an editor, a server rooted there).
            // The caller deletes the staging directory; the target is as it was.
            throw new UxcRefusal(ExitCode.InvalidRequest, $"the output directory {target} could not be replaced ({e.Message})",
                "--out not in use by another program", "close whatever has it open (a file browser, an editor, a running server), then run again");
        }

        try
        {
            Directory.Move(staging, target);
        }
        catch
        {
            Directory.Move(old, target);
            throw;
        }

        Directory.Delete(old, recursive: true);
    }
}
