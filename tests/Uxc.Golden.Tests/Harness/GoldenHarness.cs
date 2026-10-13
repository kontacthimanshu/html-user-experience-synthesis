using System.Diagnostics;
using System.Globalization;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Grammar.Scoring;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;

namespace Uxc.Golden.Tests.Harness;

/// <summary>What the harness hands the pipeline for one golden.</summary>
/// <param name="Name">The golden's directory name.</param>
/// <param name="Directory">The golden directory.</param>
/// <param name="MockupPath">The committed <c>mockup.png</c>.</param>
/// <param name="SourcePxrPath">For a curated golden, its owner-supplied <c>source.pxr</c>; null for a synthetic one.</param>
/// <param name="OutputDirectory">A fresh directory the pipeline may write its run into.</param>
/// <param name="Expectation">The golden's <c>expected.json</c>.</param>
public sealed record GoldenInput(string Name, string Directory, string MockupPath, string? SourcePxrPath, string OutputDirectory, GoldenExpectation Expectation);

/// <summary>One generated element traced to its sources (<c>artifacts/source-map.json</c>; data-model §11).</summary>
/// <param name="Node">The generated node's path.</param>
/// <param name="Selector">Its CSS selector, when it has one.</param>
/// <param name="SemanticId">The <c>sem:</c> element.</param>
/// <param name="VomId">The <c>vom:</c> element.</param>
/// <param name="RegionIds">The <c>px:</c> regions.</param>
public sealed record SourceMapEntry(string Node, string? Selector, ElementId SemanticId, ElementId VomId, IReadOnlyList<ElementId> RegionIds);

/// <summary>What one compile of a golden produced, as the harness needs it.</summary>
public sealed record PipelineOutput
{
    /// <summary>The source PXR bytes (blessed as <c>source.pxr</c> for synthetic goldens).</summary>
    public required byte[] SourcePxr { get; init; }

    /// <summary>The detected primitives (type and box).</summary>
    public required IReadOnlyList<KeyPrimitive> Primitives { get; init; }

    /// <summary>The generated <c>index.html</c>.</summary>
    public required string Html { get; init; }

    /// <summary>The render of the generated page on this platform, when rendered.</summary>
    public byte[]? RenderPng { get; init; }

    /// <summary>Produced controls (semantic type and box).</summary>
    public IReadOnlyList<ActualItem> Controls { get; init; } = [];

    /// <summary>Produced containers.</summary>
    public IReadOnlyList<ActualItem> Containers { get; init; } = [];

    /// <summary>Produced layouts (kind and covered box).</summary>
    public IReadOnlyList<ActualItem> Layouts { get; init; } = [];

    /// <summary>Visual similarity of the render to the source, in [0, 1].</summary>
    public required double Similarity { get; init; }

    /// <summary>Unmatched meaningful source regions.</summary>
    public IReadOnlyList<string> HardGateFailures { get; init; } = [];

    /// <summary>Error per validation component.</summary>
    public IReadOnlyDictionary<string, double> ComponentErrors { get; init; } = new Dictionary<string, double>();

    /// <summary>The VOM (for tracing <c>vom:</c> to <c>px:</c>).</summary>
    public required VomPayload Vom { get; init; }

    /// <summary>The region ledger.</summary>
    public required LedgerPayload Ledger { get; init; }

    /// <summary>Every candidate (for the evidence behind each emitted control).</summary>
    public required CandidatesPayload Candidates { get; init; }

    /// <summary>The Semantic UI Model.</summary>
    public required SemanticUiModel Model { get; init; }

    /// <summary>The source map.</summary>
    public IReadOnlyList<SourceMapEntry> SourceMap { get; init; } = [];

    /// <summary>Compares the current render with a render snapshot file (the validation error model, anti-aliasing floor applied).</summary>
    public Func<string, RenderScore>? CompareRender { get; init; }

    /// <summary>Stage timings reported by the pipeline.</summary>
    public IReadOnlyDictionary<string, TimeSpan> StageTimings { get; init; } = new Dictionary<string, TimeSpan>();
}

/// <summary>The outcome of one golden.</summary>
public sealed record GoldenResult
{
    /// <summary>The golden.</summary>
    public required string Name { get; init; }

    /// <summary>The story whose assertions were applied.</summary>
    public required UserStory Story { get; init; }

    /// <summary>True while the expectation is a draft: a pass is provisional.</summary>
    public required bool Provisional { get; init; }

    /// <summary>Visual similarity of the render to the source.</summary>
    public required double Similarity { get; init; }

    /// <summary>Controls matched against <c>expected.json</c>.</summary>
    public required MatchReport Controls { get; init; }

    /// <summary>Containers matched against <c>expected.json</c>.</summary>
    public required MatchReport Containers { get; init; }

    /// <summary>Layouts matched against <c>expected.json</c>.</summary>
    public required MatchReport Layouts { get; init; }

    /// <summary>The render-snapshot comparison for this platform.</summary>
    public required SnapshotResult RenderSnapshot { get; init; }

    /// <summary>Whether every region has a terminal ledger disposition.</summary>
    public required bool LedgerComplete { get; init; }

    /// <summary>Wall-clock time of the pipeline call.</summary>
    public required TimeSpan Elapsed { get; init; }

    /// <summary>The pipeline's own stage timings.</summary>
    public required IReadOnlyDictionary<string, TimeSpan> StageTimings { get; init; }

    /// <summary>Everything that failed, one line each; empty when the golden passes.</summary>
    public required IReadOnlyList<string> Failures { get; init; }

    /// <summary>Explicit notices: skipped comparisons, provisional status, blessed files to review.</summary>
    public required IReadOnlyList<string> Notices { get; init; }

    /// <summary>Snapshot files written in bless mode.</summary>
    public required IReadOnlyList<string> Blessed { get; init; }

    /// <summary>True when nothing failed.</summary>
    public bool Passed => Failures.Count == 0;

    /// <summary>A one-line summary for test logs.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{Name} @ {Story}: {(Passed ? (Provisional ? "PASS (provisional)" : "PASS") : $"FAIL ({Failures.Count})")}, similarity {Similarity:0.####}, "
        + $"controls P {Controls.Overall.Precision:0.###} R {Controls.Overall.Recall:0.###}, render {RenderSnapshot.Outcome}, {Elapsed.TotalMilliseconds:0} ms");
}

/// <summary>
/// Runs one golden directory through an injected compile pipeline and checks everything a golden promises (tasks.md
/// T055; constitution § Golden Mock-ups): source fidelity and component limits, the <c>expected.json</c> matches, the
/// blessed <c>expected-primitives.json</c> and <c>expected.html</c>, this platform's render snapshot, ledger completeness,
/// and two invariants for every golden:
/// <list type="bullet">
/// <item><b>SC-002</b>: every emitted specialised control carries a confidence and at least one piece of evidence.</item>
/// <item><b>SC-025</b>: every source-map entry resolves <c>sem:</c> → <c>vom:</c> → <c>px:</c>.</item>
/// </list>
/// </summary>
/// <remarks>
/// <para>
/// <b>Bless mode</b> (<c>UXC_GOLDEN_BLESS=1</c>) writes <c>expected-primitives.json</c>, <c>expected.html</c> and this
/// platform's <c>expected-render.&lt;platform&gt;.png</c>, and <c>source.pxr</c> for synthetic goldens only: a curated
/// golden's <c>source.pxr</c> and <c>mockup.png</c> are owner-supplied inputs and are never written. Blessing on one
/// platform never touches another platform's render. Blessed snapshots are not compared in the same run; they are
/// listed for human review.
/// </para>
/// <para>
/// A golden is <b>synthetic</b> when it has a <c>fixture.html</c>, and <b>curated</b> otherwise (it must then supply
/// <c>source.pxr</c>).
/// </para>
/// </remarks>
public sealed class GoldenHarness(Func<GoldenInput, CancellationToken, Task<PipelineOutput>> pipeline, bool? bless = null, string? runRoot = null)
{
    /// <summary>The environment variable that switches bless mode on.</summary>
    public const string BlessVariable = "UXC_GOLDEN_BLESS";

    /// <summary>Primitive types whose boxes are kept as key boxes in <c>expected-primitives.json</c>.</summary>
    public static IReadOnlySet<string> KeyTypes { get; } = new HashSet<string>(StringComparer.Ordinal) { "Rectangle", "RoundedRectangle", "Circle", "Ellipse" };

    private readonly Func<GoldenInput, CancellationToken, Task<PipelineOutput>> _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));

    /// <summary>Where runs are written: <paramref name="runRoot"/>, else <c>uxc-golden-run</c> in the temp directory.</summary>
    public string RunRoot { get; } = runRoot ?? Path.Combine(Path.GetTempPath(), "uxc-golden-run");

    /// <summary>Whether this harness blesses snapshots.</summary>
    public bool Blessing { get; } = bless ?? Environment.GetEnvironmentVariable(BlessVariable) == "1";

    /// <summary>Runs <paramref name="goldenDirectory"/>, asserting expectations from <paramref name="story"/> (default: all).</summary>
    /// <exception cref="InvalidDataException">The golden is incomplete: no <c>mockup.png</c>, or a curated golden without <c>source.pxr</c>.</exception>
    public async Task<GoldenResult> RunAsync(string goldenDirectory, UserStory? story = null, CancellationToken cancellation = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(goldenDirectory);
        UserStory at = story ?? UserStory.All;
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(goldenDirectory));
        bool synthetic = File.Exists(Path.Combine(goldenDirectory, "fixture.html"));
        string mockup = Path.Combine(goldenDirectory, "mockup.png"), sourcePxr = Path.Combine(goldenDirectory, "source.pxr");
        if (!File.Exists(mockup))
        {
            throw new InvalidDataException($"{goldenDirectory}: no mockup.png. Synthetic goldens render it once with 'uxc golden render fixture.html --out mockup.png'; curated goldens are supplied by the owner.");
        }

        if (!synthetic && !File.Exists(sourcePxr))
        {
            throw new InvalidDataException($"{goldenDirectory}: a curated golden (no fixture.html) must supply its source.pxr.");
        }

        GoldenExpectation expectation = GoldenExpectation.Load(goldenDirectory);
        string output = Path.Combine(RunRoot, name + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(output);

        Stopwatch clock = Stopwatch.StartNew();
        PipelineOutput produced;
        try
        {
            produced = await _pipeline(new GoldenInput(name, goldenDirectory, mockup, synthetic ? null : sourcePxr, output, expectation), cancellation).ConfigureAwait(false);
        }
        finally
        {
            clock.Stop();
        }

        List<string> failures = [], notices = [], blessed = [];
        if (expectation.IsProvisional)
        {
            notices.Add($"PROVISIONAL: {GoldenExpectation.FileName} review.status is '{expectation.Review!.Status}'; a human must confirm it before passes count.");
        }

        // Source fidelity.
        failures.AddRange(expectation.Metrics.SourceFailures(produced.Similarity, produced.HardGateFailures, produced.ComponentErrors).Select(f => $"source: {f}"));

        // expected.json.
        MatchReport controls = ExpectationMatcher.MatchControls(expectation, produced.Controls, at);
        MatchReport containers = ExpectationMatcher.MatchContainers(expectation, produced.Containers, at);
        MatchReport layouts = ExpectationMatcher.MatchLayouts(expectation, produced.Layouts, at);
        foreach ((string kind, MatchReport report) in new[] { ("control", controls), ("container", containers), ("layout", layouts) })
        {
            failures.AddRange(report.Misses.Select(m => $"{kind} {m.ExpectedId} ({m.ExpectedType} at {m.ExpectedBox}) not found"));
            failures.AddRange(report.WrongType.Select(m => $"{kind} {m.ExpectedId}: expected {m.ExpectedType}, got {m.Actual!.Type}"));
            failures.AddRange(report.Matches.Where(m => m.TextMismatch is not null).Select(m => $"{kind} {m.ExpectedId}: {m.TextMismatch}"));
        }

        failures.AddRange(controls.TargetFailures(expectation.SemanticTargets).Select(f => $"semantic target: {f}"));

        // Blessed, platform-independent snapshots.
        PrimitiveSnapshot primitives = PrimitiveSnapshot.Of(produced.Primitives, KeyTypes);
        string html = HtmlSnapshot.Normalise(produced.Html);
        string primitivesPath = Path.Combine(goldenDirectory, PrimitiveSnapshot.FileName), htmlPath = Path.Combine(goldenDirectory, HtmlSnapshot.FileName);
        if (Blessing)
        {
            if (synthetic)
            {
                await Write(sourcePxr, produced.SourcePxr).ConfigureAwait(false);
            }

            await Write(primitivesPath, System.Text.Encoding.UTF8.GetBytes(primitives.ToJson())).ConfigureAwait(false);
            await Write(htmlPath, System.Text.Encoding.UTF8.GetBytes(html)).ConfigureAwait(false);
        }
        else
        {
            if (File.Exists(primitivesPath))
            {
                PrimitiveSnapshot expected = PrimitiveSnapshot.FromJson(await File.ReadAllTextAsync(primitivesPath, cancellation).ConfigureAwait(false));
                failures.AddRange(expected.Differences(primitives).Select(d => $"primitives: {d}"));
            }
            else
            {
                notices.Add($"SKIPPED (not a pass): no {PrimitiveSnapshot.FileName}; bless it with {BlessVariable}=1 after review.");
            }

            if (File.Exists(htmlPath))
            {
                string expectedHtml = await File.ReadAllTextAsync(htmlPath, cancellation).ConfigureAwait(false);
                if (expectedHtml.Replace("\r\n", "\n", StringComparison.Ordinal) != html)
                {
                    failures.Add($"html: structure differs from {HtmlSnapshot.FileName}{FirstDifference(expectedHtml, html)}");
                }
            }
            else
            {
                notices.Add($"SKIPPED (not a pass): no {HtmlSnapshot.FileName}; bless it with {BlessVariable}=1 after review.");
            }
        }

        // This platform's render snapshot.
        SnapshotResult render = await RenderSnapshotAsync(goldenDirectory, expectation, produced, notices, blessed).ConfigureAwait(false);
        if (render.Outcome == SnapshotOutcome.Failed)
        {
            failures.Add($"render snapshot: {render.Notice}");
        }

        // Ledger and invariants.
        if (!produced.Ledger.Complete)
        {
            failures.Add($"ledger: incomplete ({produced.Ledger.Counts.Recognized} region(s) without a terminal disposition)");
        }

        failures.AddRange(SpecialisedControlsCarryEvidence(produced));
        failures.AddRange(SourceMapResolves(produced));

        // Keep a failing run for inspection; a passing one is not needed.
        if (failures.Count > 0)
        {
            notices.Add($"run kept for inspection: {output}");
        }
        else
        {
            try
            {
                Directory.Delete(output, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                notices.Add($"could not delete {output}: {e.Message}");
            }
        }

        return new GoldenResult
        {
            Name = name,
            Story = at,
            Provisional = expectation.IsProvisional,
            Similarity = produced.Similarity,
            Controls = controls,
            Containers = containers,
            Layouts = layouts,
            RenderSnapshot = render,
            LedgerComplete = produced.Ledger.Complete,
            Elapsed = clock.Elapsed,
            StageTimings = produced.StageTimings,
            Failures = failures,
            Notices = notices,
            Blessed = blessed,
        };

        async Task Write(string path, byte[] bytes)
        {
            await File.WriteAllBytesAsync(path, bytes, cancellation).ConfigureAwait(false);
            blessed.Add(path);
        }
    }

    private async Task<SnapshotResult> RenderSnapshotAsync(string goldenDirectory, GoldenExpectation expectation, PipelineOutput produced, List<string> notices, List<string> blessed)
    {
        string? platform = RenderSnapshot.CurrentPlatform;
        if (platform is null)
        {
            notices.Add("SKIPPED (not a pass): this machine is not a CI platform (win-x64, linux-x64); render snapshots are not compared here.");
            return new SnapshotResult(SnapshotOutcome.Skipped, "none", notices[^1]);
        }

        string path = Path.Combine(goldenDirectory, RenderSnapshot.FileName(platform));
        if (Blessing && produced.RenderPng is byte[] png)
        {
            await File.WriteAllBytesAsync(path, png).ConfigureAwait(false);
            blessed.Add(path);
            return new SnapshotResult(SnapshotOutcome.Skipped, platform, $"blessed {Path.GetFileName(path)}: review the image before committing.");
        }

        if (produced.CompareRender is null)
        {
            string notice = $"SKIPPED (not a pass): the pipeline produced no render comparer, so {Path.GetFileName(path)} was not compared.";
            notices.Add(notice);
            return new SnapshotResult(SnapshotOutcome.Skipped, platform, notice);
        }

        SnapshotResult result = RenderSnapshot.Compare(goldenDirectory, platform, expectation.Metrics, produced.CompareRender);
        if (result.Outcome == SnapshotOutcome.Skipped)
        {
            notices.Add(result.Notice);
        }

        return result;
    }

    /// <summary>
    /// SC-002: every emitted specialised control (a known type, Confirmed) carries a confidence score above zero and at
    /// least one evidence item with a non-zero value from its winning candidate. Reviewer overrides are exempt from the
    /// evidence requirement: their evidence is the override, recorded in <c>overridesApplied</c>.
    /// </summary>
    public static IEnumerable<string> SpecialisedControlsCarryEvidence(PipelineOutput produced)
    {
        ArgumentNullException.ThrowIfNull(produced);
        foreach (SemanticControl c in produced.Model.Controls.Where(c => c.Type != ControlType.Unknown && c.Confidence.State == ConfidenceState.Confirmed))
        {
            if (c.Confidence.Score <= 0)
            {
                yield return $"SC-002: {c.Id} ({c.Type}) is emitted without a confidence score";
            }

            if (c.Confidence.Source == ConfidenceSource.Override)
            {
                continue;
            }

            IReadOnlyList<SemanticCandidate> candidates = produced.Candidates.ByElement.TryGetValue(c.VomId, out IReadOnlyList<SemanticCandidate>? found) ? found : [];
            SemanticCandidate? winner = candidates.FirstOrDefault(k => k.CandidateType == c.Type.ToString());
            if (winner is null || !winner.Evidence.Any(e => e.Value > 0))
            {
                yield return $"SC-002: {c.Id} ({c.Type}) from {c.VomId} has no inspectable evidence in candidates.json";
            }
        }
    }

    /// <summary>
    /// SC-025: every source-map entry's <c>sem:</c> id is in the model, its <c>vom:</c> id is in the VOM, and its
    /// <c>px:</c> ids are exactly regions that VOM element covers (an inferred element covers none) and that the ledger knows.
    /// </summary>
    public static IEnumerable<string> SourceMapResolves(PipelineOutput produced)
    {
        ArgumentNullException.ThrowIfNull(produced);
        HashSet<ElementId> semantic = [.. produced.Model.Controls.Select(c => c.Id), .. produced.Model.Containers.Select(c => c.Id)];
        Dictionary<ElementId, IReadOnlyList<ElementId>> vom = produced.Vom.Elements.ToDictionary(e => e.Id, e => e.SourceRegions);
        HashSet<ElementId> ledger = [.. produced.Ledger.Regions.Select(r => r.RegionId)];
        foreach (SourceMapEntry entry in produced.SourceMap)
        {
            if (entry.SemanticId.Stage != IdStage.Sem || !semantic.Contains(entry.SemanticId))
            {
                yield return $"SC-025: {entry.Node} → {entry.SemanticId} is not in the semantic model";
            }

            if (!vom.TryGetValue(entry.VomId, out IReadOnlyList<ElementId>? covered))
            {
                yield return $"SC-025: {entry.Node} → {entry.VomId} is not in the VOM";
                continue;
            }

            if (entry.RegionIds.Count == 0 && covered.Count > 0)
            {
                yield return $"SC-025: {entry.Node} → {entry.VomId} lists no px: regions, but the element covers {covered.Count}";
            }

            foreach (ElementId region in entry.RegionIds.Where(r => r.Stage != IdStage.Px || !covered.Contains(r) || !ledger.Contains(r)))
            {
                yield return $"SC-025: {entry.Node} → {entry.VomId} → {region} does not resolve to a ledgered region of that element";
            }
        }
    }

    private static string FirstDifference(string expected, string actual)
    {
        string[] e = expected.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'), a = actual.Split('\n');
        for (int i = 0; i < Math.Max(e.Length, a.Length); i++)
        {
            string left = i < e.Length ? e[i] : "(end)", right = i < a.Length ? a[i] : "(end)";
            if (left != right)
            {
                return string.Create(CultureInfo.InvariantCulture, $" at line {i + 1}: expected '{left.Trim()}', got '{right.Trim()}'");
            }
        }

        return string.Empty;
    }
}
