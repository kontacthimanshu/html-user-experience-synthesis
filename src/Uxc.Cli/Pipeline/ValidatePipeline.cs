using System.Diagnostics;
using System.Globalization;
using Cssimg.Core.Pixels;
using Cssimg.Pxr;
using Uxc.Core.Configuration;
using Uxc.Core.Errors;
using Uxc.Core.Ids;
using Uxc.Core.Ledger;
using Uxc.Core.Run;
using Uxc.Core.Serialization;
using Uxc.Correction;
using Uxc.Generation.Bootstrap;
using Uxc.Generation.Css;
using Uxc.Generation.Html;
using Uxc.Grammar.Rules;
using Uxc.Ingestion;
using Uxc.Primitives;
using Uxc.Rendering;
using Uxc.Rendering.Cdp;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;
using Uxc.Text.Lines;
using Uxc.Validation;

namespace Uxc.Cli.Pipeline;

/// <summary>What <c>uxc validate</c> was asked to do (contracts/cli.md §4).</summary>
public sealed record ValidateOptions
{
    /// <summary>The compile output directory.</summary>
    public required string RunDirectory { get; init; }

    /// <summary>The configuration (with <c>--threshold</c> and <c>--max-iterations</c> applied).</summary>
    public UxcConfig Config { get; init; } = UxcConfig.Default;

    /// <summary>False for <c>--no-correct</c>.</summary>
    public bool Correct { get; init; } = true;

    /// <summary>Extra breakpoints to check (<c>--breakpoints</c>; T151).</summary>
    public IReadOnlyList<string> Breakpoints { get; init; } = [];

    /// <summary>Proceed despite environment drift and record it (<c>--accept-drift</c>).</summary>
    public bool AcceptDrift { get; init; }

    /// <summary>A golden's <c>expected.json</c>, for per-type semantic accuracy in the report (T153); supplied by the golden harness.</summary>
    public string? Expectations { get; init; }
}

/// <summary>What a validation produced.</summary>
/// <param name="RunDirectory">The run directory, rewritten in place.</param>
/// <param name="Accepted">True when the rewritten report passed.</param>
/// <param name="Report">The rewritten <c>artifacts/validation-report.json</c>.</param>
/// <param name="Drift">The environment drift accepted (empty without drift).</param>
/// <param name="CorrectionStop">Why correction stopped, when it ran.</param>
/// <param name="Corrected">True when a correction changed <c>styles/uxc.css</c>.</param>
public sealed record ValidateResult(string RunDirectory, bool Accepted, ValidationReport Report, IReadOnlyList<EnvironmentDrift> Drift, CorrectionStop? CorrectionStop, bool Corrected);

/// <summary>
/// <c>uxc validate &lt;run-dir&gt;</c> (contracts/cli.md §4; tasks.md T152): re-validates an existing compile output.
/// </summary>
/// <remarks>
/// <para>
/// <b>Drift first.</b> Before rendering it compares the environment with <c>run-manifest.json</c>: the cssimg commit, the
/// built-in rule set's digest, the Bootstrap version, the Chrome version and, when the run used OCR, the traineddata digest. Any
/// difference is refused with exit 4, listing each drifted item with its recorded and current values, unless
/// <see cref="ValidateOptions.AcceptDrift"/>; the drift is then recorded in the report (spec edge case "PXR converter changes
/// between runs").
/// </para>
/// <para>
/// <b>Then validation.</b> It reloads the source PXR, the VOM and the Semantic UI Model from the artefacts, renders the output at
/// the source viewport, compares, optionally corrects (regenerating <c>styles/uxc.css</c> exactly as compile does), checks the
/// extra breakpoints, and rewrites <c>artifacts/validation-report.json</c>, the renders and <c>run-manifest.json</c> (current
/// versions, a <c>validate</c> stage). A correction that improved the output rewrites <c>styles/uxc.css</c>.
/// </para>
/// </remarks>
public sealed class ValidatePipeline
{
    private readonly UxcHome _home;
    private readonly Func<CancellationToken, Task<PageRenderer>> _launch;

    /// <summary>Creates the pipeline over <paramref name="home"/>, launching the browser through <paramref name="launch"/>.</summary>
    public ValidatePipeline(UxcHome? home = null, Func<CancellationToken, Task<PageRenderer>>? launch = null)
    {
        _home = home ?? UxcHome.Locate();
        _launch = launch ?? PageRenderer.LaunchAsync;
    }

    /// <summary>Runs the validation.</summary>
    /// <exception cref="UxcRefusal">Exit 4: the run directory is not a compile output, or the environment drifted.</exception>
    public async Task<ValidateResult> RunAsync(ValidateOptions options, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        string run = Path.GetFullPath(options.RunDirectory);
        string artifacts = Path.Combine(run, "artifacts");
        foreach (string required in new[] { Path.Combine(run, "index.html"), Path.Combine(run, "styles", "uxc.css"), Path.Combine(artifacts, "run-manifest.json"),
            Path.Combine(artifacts, PxrSource.FileName), Path.Combine(artifacts, Artifacts.Vom.FileName), Path.Combine(artifacts, Artifacts.SemanticModel.FileName) })
        {
            if (!File.Exists(required))
            {
                throw new UxcRefusal(ExitCode.InvalidRequest, $"{run} has no {Path.GetRelativePath(run, required)}",
                    "the output directory of a `uxc generate --internals` run", "pass the --out directory of a `uxc generate` run written with --internals");
            }
        }

        UxcConfig config = options.Config;
        ArtifactEnvelope<RunManifest> manifest = RunManifest.Read(File.ReadAllText(Path.Combine(artifacts, "run-manifest.json")));
        VendorManifest vendor = VendorManifest.Load(_home.Vendor);
        RunVersions current = Current(manifest.Payload, vendor, config);
        EnvironmentDrift[] drift = [.. Drift(manifest.Payload, current)];
        if (drift.Length > 0 && !options.AcceptDrift)
        {
            throw new UxcRefusal(ExitCode.InvalidRequest,
                "the environment drifted since the run: " + string.Join("; ", drift.Select(d => $"{d.Item} recorded {d.Recorded}, now {d.Current}")),
                "the versions recorded in run-manifest.json", "re-run `uxc generate`, or pass --accept-drift to validate anyway and record the drift");
        }

        // The run's analysis, as published: the source pixels, the VOM (with its inferred elements) and the model.
        PixelMatrix matrix = PxrDecoder.Decode(File.ReadAllBytes(Path.Combine(artifacts, PxrSource.FileName)), PxrSource.FileName, PxrLimits.Unbounded);
        VomPayload vomPayload = ArtifactSerializer.ReadFile(Artifacts.Vom, artifacts).Payload;
        Uxc.Vom.Vom vom = Uxc.Vom.Vom.Restore(vomPayload.Width, vomPayload.Height, vomPayload.ScaleFactor, vomPayload.Elements);
        ArtifactEnvelope<SemanticUiModel> semantic = ArtifactSerializer.ReadFile(Artifacts.SemanticModel, artifacts);
        SemanticUiModel model = semantic.Payload;
        ArtifactHeader header = new(semantic.RunId, semantic.ProducedBy, semantic.InputDigest);
        string originalCss = File.ReadAllText(Path.Combine(run, "styles", "uxc.css"));
        bool minify = !originalCss.Contains("/*", StringComparison.Ordinal);

        string work = Path.Combine(Path.GetTempPath(), "uxc-validate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            ValidationEngine validation = new(config);
            Stopwatch clock = Stopwatch.StartNew();
            await using PageRenderer renderer = await _launch(cancellation).ConfigureAwait(false);

            // Regeneration for corrections: the same mapping and stylesheet as compile, from the same analysis.
            Lazy<(MappedPage Mapped, RasterExport Raster, TextLayout Text)> generation = new(() =>
            {
                (MappedPage mapped, RasterExport raster) = StylesheetBuilder.Map(config, model, vom, matrix, StylesheetBuilder.Icons(_home.Vendor));
                TextLayout text = new TextLineDetector().Detect(vom, new PrimitiveDetector(config.Segmentation, vom.ScaleFactor).Detect(matrix, new RegionLedger()), matrix);
                return (mapped, raster, text);
            });

            int attempts = 0;
            async Task<CorrectionAttempt<Attempt>> Validated(IReadOnlyDictionary<ElementId, StyleAdjustment>? adjustments)
            {
                string dir = run, css = originalCss;
                if (adjustments is not null)
                {
                    dir = Path.Combine(work, "attempt-" + (attempts++).ToString(CultureInfo.InvariantCulture));
                    Copy(run, dir);
                    css = StylesheetBuilder.Css(config, model, vom, generation.Value.Mapped.Elements, generation.Value.Raster, generation.Value.Text, adjustments, minify);
                    File.WriteAllText(Path.Combine(dir, "styles", "uxc.css"), css);
                }

                ValidationRun result = await validation.ValidateAsync(renderer, Path.Combine(dir, "index.html"), matrix, vom, model: model, cancellation: cancellation).ConfigureAwait(false);
                return new(result.Evaluation, new Attempt(css, result.Render, dir));
            }

            CorrectionAttempt<Attempt> initial = await Validated(null).ConfigureAwait(false);
            CorrectionAttempt<Attempt> best = initial;
            IReadOnlyList<ValidationIteration>? iterations = null;
            CorrectionStop? stop = null;
            if (options.Correct)
            {
                CorrectionResult<Attempt> loop = await new CorrectionEngine(config).RunAsync(model, initial, (adjust, _, _) => Validated(adjust), cancellation).ConfigureAwait(false);
                (best, iterations, stop) = (loop.Best, loop.Iterations, loop.Stop);
            }

            ValidationReport report = validation.Report(best.Evaluation.Measurement, "artifacts/" + PxrSource.FileName, CompilePipeline.RenderPxrPath, iterations) with
            {
                EnvironmentDrift = drift,
            };

            if (options.Expectations is string expected)   // semantic accuracy, reported apart from fidelity (T153; SC-017)
            {
                report = report with
                {
                    SemanticAccuracy = SemanticAccuracy.Measure(expected, SemanticAccuracy.LoadExpectations(expected), SemanticAccuracy.Produced(model, vom)),
                };
            }

            List<(string Name, PageRender Render)> breakpointRenders = [];
            if (options.Breakpoints.Count > 0)
            {
                int height = ValidationEngine.SourceViewport(matrix, vom.ScaleFactor).Viewport.Height;
                List<BreakpointCheck> checks = [];
                foreach (string name in options.Breakpoints.Distinct(StringComparer.Ordinal))
                {
                    (BreakpointCheck check, PageRender render) = await BreakpointValidator.ValidateAsync(
                        renderer, Path.Combine(best.Output.Directory, "index.html"), name, BreakpointValidator.WidthOf(name, config.Responsive.Breakpoints), height, vom.ScaleFactor, cancellation).ConfigureAwait(false);
                    checks.Add(check);
                    breakpointRenders.Add((name, render));
                }

                report = report with { Breakpoints = checks };
            }

            // Rewrite in place: the corrected stylesheet (only when correction changed it), the report, the renders, the manifest.
            bool corrected = !ReferenceEquals(best, initial) && best.Output.Css != originalCss;
            if (corrected)
            {
                File.WriteAllText(Path.Combine(run, "styles", "uxc.css"), best.Output.Css);
            }

            ValidationReportArtifact.WriteFile(artifacts, header, report);
            Write(Path.Combine(artifacts, "render"), CompilePipeline.RenderName, best.Output.Render);
            foreach (string stale in new[] { "source.png", "source.pxr" })   // the render's name before it was renamed
            {
                File.Delete(Path.Combine(artifacts, "render", stale));
            }

            foreach ((string name, PageRender render) in breakpointRenders)
            {
                Write(Path.Combine(artifacts, "render"), name, render);
            }

            RunManifest updated = manifest.Payload with
            {
                Versions = manifest.Payload.Versions with
                {
                    Chrome = current.Chrome, CssimgCommit = current.CssimgCommit, Bootstrap = current.Bootstrap, Traineddata = current.Traineddata,
                },
                Digests = manifest.Payload.Digests with { Rules = current.Rules },
                Stages = [.. manifest.Payload.Stages, new StageRecord { Name = "validate", DurationMs = clock.ElapsedMilliseconds, Artefacts = ["artifacts/validation-report.json", CompilePipeline.RenderPxrPath] }],
            };
            File.WriteAllBytes(Path.Combine(artifacts, "run-manifest.json"), CanonicalJson.SerializeToUtf8Bytes(manifest with { Payload = updated }));
            Reports.ReportPages.Write(run);   // the pages of the report and manifest validation rewrote

            return new ValidateResult(run, report.Passed, report, drift, stop, corrected);
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    // One validated output: its stylesheet, its render and the directory it was rendered from.
    private sealed record Attempt(string Css, PageRender Render, string Directory);

    // The versions validation would run under now.
    private sealed record RunVersions(string Chrome, string CssimgCommit, string Bootstrap, string? Traineddata, string Rules);

    private RunVersions Current(RunManifest recorded, VendorManifest vendor, UxcConfig config)
    {
        string? traineddata = null;
        if (recorded.Versions.Traineddata is not null)
        {
            string path = _home.Resolve(config.Ocr.Traineddata);
            traineddata = File.Exists(path) ? Digest.OfFile(path) : "missing";
        }

        return new RunVersions(CdpBrowser.PinnedVersion, PxrSource.CssimgCommit, vendor.BootstrapVersion, traineddata, new RuleLoader().Load([_home.Rules]).Digest);
    }

    private static IEnumerable<EnvironmentDrift> Drift(RunManifest recorded, RunVersions current)
    {
        IEnumerable<(string Item, string? Recorded, string? Current)> items =
        [
            ("cssimgCommit", recorded.Versions.CssimgCommit, current.CssimgCommit),
            ("rules", recorded.Digests.Rules, current.Rules),
            ("bootstrap", recorded.Versions.Bootstrap, current.Bootstrap),
            ("chrome", recorded.Versions.Chrome, current.Chrome),
            ("traineddata", recorded.Versions.Traineddata, current.Traineddata),
        ];
        return items.Where(i => !string.Equals(i.Recorded, i.Current, StringComparison.Ordinal))
            .Select(i => new EnvironmentDrift(i.Item, i.Recorded ?? "none", i.Current ?? "none"));
    }

    private static void Write(string directory, string stem, PageRender render)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, stem + ".png"), render.Png);
        File.WriteAllText(Path.Combine(directory, stem + ".pxr"), render.PxrText);
    }

    private static void Copy(string from, string to)
    {
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }
}
