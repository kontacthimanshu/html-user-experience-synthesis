using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Uxc.Core.Serialization;

namespace Uxc.Core.Run;

/// <summary>
/// SHA-256 digests in the <c>sha256:&lt;64 lower-case hex&gt;</c> form used by every artefact envelope and
/// by the run manifest (contracts/run-artifacts.md §1, §5; research R-014).
/// </summary>
public static partial class Digest
{
    /// <summary>The prefix of every digest string.</summary>
    public const string Prefix = "sha256:";

    /// <summary>The digest of <paramref name="bytes"/>.</summary>
    public static string Of(ReadOnlySpan<byte> bytes) => Format(SHA256.HashData(bytes));

    /// <summary>The digest of the file's bytes, read as a stream (no line-ending or encoding normalisation).</summary>
    public static string OfFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1 << 16, FileOptions.SequentialScan);
        return Format(SHA256.HashData(stream));
    }

    /// <summary>The digest of <paramref name="value"/>'s canonical JSON bytes (<see cref="CanonicalJson.SerializeToUtf8Bytes{T}"/>).</summary>
    public static string OfCanonicalJson<T>(T value) => Of(CanonicalJson.SerializeToUtf8Bytes(value));

    /// <summary>
    /// The digest of a directory tree: every file below <paramref name="root"/> (optionally filtered by
    /// <paramref name="include"/>, which receives the relative path) contributes the line
    /// <c>&lt;hex&gt;␠␠&lt;relative/path&gt;\n</c>; lines are in ordinal path order with <c>/</c> separators,
    /// and the digest is taken over the UTF-8 listing. Names and contents count; timestamps, creation
    /// order and empty directories do not.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">The directory does not exist; it is never hashed as empty.</exception>
    public static string OfDirectory(string root, Func<string, bool>? include = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"Cannot digest '{root}': the directory does not exist.");
        }

        string fullRoot = Path.GetFullPath(root);
        IEnumerable<(string Relative, string Full)> files = Directory
            .EnumerateFiles(fullRoot, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
            .Select(full => (Relative: Path.GetRelativePath(fullRoot, full).Replace('\\', '/'), Full: full))
            .Where(f => include is null || include(f.Relative))
            .OrderBy(f => f.Relative, StringComparer.Ordinal);

        StringBuilder listing = new();
        foreach ((string relative, string full) in files)
        {
            listing.Append(OfFile(full).AsSpan(Prefix.Length)).Append("  ").Append(relative).Append('\n');
        }

        return Of(Encoding.UTF8.GetBytes(listing.ToString()));
    }

    /// <summary>True when <paramref name="text"/> is <c>sha256:</c> followed by exactly 64 lower-case hex digits.</summary>
    public static bool IsValid(string? text) => text is not null && Pattern().IsMatch(text);

    private static string Format(byte[] hash) => Prefix + Convert.ToHexStringLower(hash);

    [GeneratedRegex("^sha256:[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
