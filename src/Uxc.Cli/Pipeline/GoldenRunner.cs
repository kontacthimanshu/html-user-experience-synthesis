using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Uxc.Core.Errors;
using Uxc.Core.Run;
using Uxc.Core.Serialization;
using Uxc.Validation;

namespace Uxc.Cli.Pipeline;

/// <summary>What <c>uxc golden run</c> reads.</summary>
public sealed record GoldenRunOptions
{
    /// <summary>The suite: a directory searched for goldens (every directory holding <c>expected.json</c> and <c>mockup.png</c>).</summary>
    public required string Suite { get; init; }

    /// <summary>Only goldens whose suite-relative name (or last segment) matches this glob (<c>*</c>, <c>?</c>).</summary>
    public string? Filter { get; init; }

    /// <summary>Compile every golden twice and compare the hashes of everything the two runs wrote (<c>--twice</c>).</summary>
    public bool Twice { get; init; }
}

/// <summary>One golden's outcome.</summary>
/// <param name="Name">Its suite-relative name, with forward slashes (<c>synthetic/login-basic</c>).</param>
/// <param name="Exit">The compile's exit code: 0 accepted, 1 not accepted, or the failure's code.</param>
/// <param name="Error">The failure's message, when the compile failed.</param>
/// <param name="VisualSimilarity">The measured visual similarity, when measured.</param>
/// <param name="Threshold">The acceptance threshold.</param>
/// <param name="Accuracy">Precision and recall per type against <c>expected.json</c>.</param>
/// <param name="LedgerComplete">Whether every region is accounted for.</param>
/// <param name="DurationMs">The compile's wall time (the first run's, with <c>--twice</c>).</param>
/// <param name="Differences">With <c>--twice</c>: the output files whose hashes differ between the runs (empty: deterministic); null without.</param>
public sealed record GoldenOutcome(
    string Name, ExitCode Exit, string? Error, double? VisualSimilarity, double Threshold, SemanticAccuracyReport? Accuracy, bool LedgerComplete,
    long DurationMs, IReadOnlyList<string>? Differences)
{
    /// <summary>Precision over every expected type (true positives over produced items), when measured.</summary>
    public double? Precision => Accuracy is { } a && a.PerType.Sum(t => t.Actual) is int actual and > 0 ? (double)a.PerType.Sum(t => t.TruePositives) / actual : null;

    /// <summary>Recall over every expected type (true positives over expected items), when measured.</summary>
    public double? Recall => Accuracy is { } a && a.PerType.Sum(t => t.Expected) is int expected and > 0 ? (double)a.PerType.Sum(t => t.TruePositives) / expected : null;

    /// <summary>Whether two runs wrote identical output (true without <c>--twice</c>).</summary>
    public bool Deterministic => Differences is not { Count: > 0 };
}

/// <summary>
/// <c>uxc golden run</c> (contracts/cli.md §7; tasks.md T201): compiles every golden of a suite with its <c>expected.json</c>, and
/// reports per golden the visual similarity, the semantic precision and recall per type, ledger completeness and the time taken;
/// with <c>--twice</c> each golden is compiled again and every output file compared by SHA-256, the run manifest without its
/// stage durations (the only field exempt from byte-identical output, FR-185).
/// </summary>
/// <remarks>
/// A golden is a directory holding <c>expected.json</c> and <c>mockup.png</c>; its scale is the expectations'
/// <c>source.scaleFactor</c> (1 when absent). One golden failing does not stop the suite: its exit code and message are reported
/// and the next one runs. Outputs go to a temporary directory, removed afterwards.
/// </remarks>
public sealed class GoldenRunner
{
    private readonly Func<CompilePipeline> _pipeline;

    /// <summary>Creates the runner over <paramref name="pipeline"/> (the default pipeline when null).</summary>
    public GoldenRunner(Func<CompilePipeline>? pipeline = null) => _pipeline = pipeline ?? (() => new CompilePipeline());

    /// <summary>The goldens of <paramref name="suite"/> matching <paramref name="filter"/>, by suite-relative name, in ordinal order.</summary>
    /// <exception cref="UxcRefusal">Exit 4: the suite does not exist, or no golden matches.</exception>
    public static IReadOnlyList<(string Name, string Directory)> Discover(string suite, string? filter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(suite);
        string root = Path.GetFullPath(suite);
        if (!Directory.Exists(root))
        {
            throw new UxcRefusal(ExitCode.InvalidRequest, $"no suite directory at '{root}'", "a directory of goldens (each with expected.json and mockup.png)",
                "pass the suite directory, for example tests/golden");
        }

        Regex? glob = filter is null ? null : new Regex("^" + Regex.Escape(filter).Replace("\\*", ".*", StringComparison.Ordinal).Replace("\\?", ".", StringComparison.Ordinal) + "$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        List<(string, string)> goldens = [.. Directory.EnumerateFiles(root, "expected.json", SearchOption.AllDirectories)
            .Select(Path.GetDirectoryName)
            .Where(d => File.Exists(Path.Combine(d!, "mockup.png")))
            .Select(d => (Name: Path.GetRelativePath(root, d!).Replace('\\', '/'), Directory: d!))
            .Select(g => g.Name == "." ? (Name: Path.GetFileName(root), g.Directory) : g)
            .Where(g => glob is null || glob.IsMatch(g.Name) || glob.IsMatch(g.Name[(g.Name.LastIndexOf('/') + 1)..]))
            .OrderBy(g => g.Name, StringComparer.Ordinal)];
        if (goldens.Count == 0)
        {
            throw new UxcRefusal(ExitCode.InvalidRequest, filter is null ? $"no goldens under '{root}'" : $"no golden under '{root}' matches '{filter}'",
                "at least one directory holding expected.json and mockup.png", filter is null ? "pass the suite directory, for example tests/golden" : "check the --filter glob");
        }

        return goldens;
    }

    /// <summary>Runs the suite.</summary>
    public async Task<IReadOnlyList<GoldenOutcome>> RunAsync(GoldenRunOptions options, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        IReadOnlyList<(string Name, string Directory)> goldens = Discover(options.Suite, options.Filter);
        string work = Path.Combine(Path.GetTempPath(), "uxc-golden-" + Guid.NewGuid().ToString("N"));
        List<GoldenOutcome> outcomes = [];
        try
        {
            for (int i = 0; i < goldens.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                (string name, string dir) = goldens[i];
                string first = Path.Combine(work, i.ToString(System.Globalization.CultureInfo.InvariantCulture), "a");
                (GoldenOutcome outcome, bool compiled) = await CompileAsync(name, dir, first, cancellation).ConfigureAwait(false);
                if (options.Twice && compiled)
                {
                    string second = Path.Combine(work, i.ToString(System.Globalization.CultureInfo.InvariantCulture), "b");
                    (GoldenOutcome again, bool recompiled) = await CompileAsync(name, dir, second, cancellation).ConfigureAwait(false);
                    outcome = recompiled ? outcome with { Differences = Compare(first, second) } : outcome with { Exit = again.Exit, Error = "second run: " + again.Error };
                }

                outcomes.Add(outcome);
            }
        }
        finally
        {
            if (Directory.Exists(work))
            {
                Directory.Delete(work, recursive: true);
            }
        }

        return outcomes;
    }

    private async Task<(GoldenOutcome Outcome, bool Compiled)> CompileAsync(string name, string dir, string output, CancellationToken cancellation)
    {
        string expected = Path.Combine(dir, "expected.json");
        Stopwatch clock = Stopwatch.StartNew();
        try
        {
            CompileResult r = await _pipeline().RunAsync(new CompileOptions
            {
                Input = Path.Combine(dir, "mockup.png"),
                Out = output,
                Scale = Scale(expected),
                Expectations = expected,
                Internals = true,   // every artefact, so --twice hashes the whole run
                Force = true,
            }, cancellation).ConfigureAwait(false);
            return (new GoldenOutcome(name, r.Accepted ? ExitCode.Success : ExitCode.NotAccepted, null, r.Report.VisualSimilarity, r.Report.Threshold,
                r.Report.SemanticAccuracy, r.Ledger.Complete, clock.ElapsedMilliseconds, null), true);
        }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException)
        {
            return (new GoldenOutcome(name, CliApp.Classify(e), e.Message, null, 0, null, false, clock.ElapsedMilliseconds, null), false);
        }
    }

    // The expectations' source.scaleFactor (1 when absent or unreadable: the compile then reports what it finds).
    private static double Scale(string expected)
    {
        try
        {
            using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(expected));
            return doc.RootElement.TryGetProperty("source", out System.Text.Json.JsonElement source) && source.TryGetProperty("scaleFactor", out System.Text.Json.JsonElement s)
                && s.TryGetDouble(out double scale) && scale > 0 ? scale : 1;
        }
        catch (System.Text.Json.JsonException)
        {
            return 1;
        }
    }

    /// <summary>The files (relative paths, forward slashes) present in only one of two output directories or differing by SHA-256;
    /// the run manifest is compared without its stage durations.</summary>
    public static IReadOnlyList<string> Compare(string first, string second)
    {
        Dictionary<string, string> a = Hashes(first), b = Hashes(second);
        return [.. a.Keys.Union(b.Keys).Where(k => !a.TryGetValue(k, out string? x) || !b.TryGetValue(k, out string? y) || x != y).Order(StringComparer.Ordinal)];
    }

    private static Dictionary<string, string> Hashes(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToDictionary(
            f => Path.GetRelativePath(root, f).Replace('\\', '/'),
            f => Convert.ToHexString(SHA256.HashData(Path.GetFileName(f) == "run-manifest.json" ? WithoutTimings(f) : File.ReadAllBytes(f))),
            StringComparer.Ordinal);

    private static byte[] WithoutTimings(string manifest)
    {
        ArtifactEnvelope<RunManifest> envelope = RunManifest.Read(File.ReadAllText(manifest));
        return CanonicalJson.SerializeToUtf8Bytes(envelope with { Payload = envelope.Payload.WithoutTimings() });
    }
}
