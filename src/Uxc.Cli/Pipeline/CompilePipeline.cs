using System.Diagnostics;
using System.Globalization;
using Cssimg.Core.Pixels;
using Uxc.Containers.Model;
using Uxc.Containers;
using Uxc.Core.Configuration;
using Uxc.Core.Errors;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Core.Run;
using Uxc.Core.Serialization;
using Uxc.Diagnostics.Explanations;
using Uxc.Diagnostics.Overlays;
using Uxc.Correction;
using Uxc.Generation.Bootstrap;
using Uxc.Generation.Css;
using Uxc.Generation.Html;
using Uxc.Grammar.Features;
using Uxc.Grammar.Latent;
using Uxc.Grammar.Patterns;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Ingestion;
using Uxc.Layout;
using Uxc.Primitives;
using Uxc.Rendering.Cdp;
using Uxc.Rendering;
using Uxc.Semantic.Invariants;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;
using Uxc.Semantic;
using Uxc.Spatial;
using Uxc.Text.Fonts;
using Uxc.Text.Lines;
using Uxc.Text.Ocr;
using Uxc.Semantic.Overrides;
using Uxc.Validation;
using Uxc.Vom;

namespace Uxc.Cli.Pipeline;

/// <summary>The text recognizer of a compile (<c>--ocr</c>).</summary>
public enum OcrMode
{
    /// <summary>Tesseract with the pinned traineddata (the default).</summary>
    Tesseract,

    /// <summary>No recognition: every line is preserved visually.</summary>
    None,
}

/// <summary>What to compile and how (contracts/cli.md §1; the options US1 supports).</summary>
public sealed record CompileOptions
{
    /// <summary>The mock-up image or PXR document.</summary>
    public required string Input { get; init; }

    /// <summary>The output directory.</summary>
    public required string Out { get; init; }

    /// <summary>The mock-up's device scale factor.</summary>
    public double Scale { get; init; } = 1;

    /// <summary>The processing configuration (<c>--config</c>, with <c>--threshold</c> and <c>--max-iterations</c> applied).</summary>
    public UxcConfig Config { get; init; } = UxcConfig.Default;

    /// <summary>Rule directories after the built-in one; later directories override the same id.</summary>
    public IReadOnlyList<string> RuleDirectories { get; init; } = [];

    /// <summary>The recognizer; <see langword="null"/> takes <c>ocr.engine</c> from the configuration.</summary>
    public OcrMode? Ocr { get; init; }

    /// <summary>False for <c>--no-validate</c>: no render, never accepted.</summary>
    public bool Validate { get; init; } = true;

    /// <summary>False for <c>--no-correct</c>.</summary>
    public bool Correct { get; init; } = true;

    /// <summary>
    /// Extra breakpoints (<c>--breakpoints</c>: xs, sm, md, lg, xl, xxl) at which the kept output is rendered and checked for
    /// overflow, overlapping controls and clipped text (T151; research R-013).
    /// </summary>
    public IReadOnlyList<string> Breakpoints { get; init; } = [];

    /// <summary>
    /// A golden's <c>expected.json</c>: when given, the report adds per-type semantic accuracy, apart from the visual similarity
    /// (T153; SC-017). Supplied by the golden harness, not a command-line option.
    /// </summary>
    public string? Expectations { get; init; }

    /// <summary>Allow the vendored Bootstrap bundle (<c>--interactive</c>, or <c>output.interactive</c>); linked only when the model needs it (<see cref="ScriptPolicy"/>).</summary>
    public bool Interactive { get; init; }

    /// <summary>Write the diagnostic overlays to <c>diagnostics/</c> (<c>--diagnostics</c>; T173).</summary>
    public bool Diagnostics { get; init; }

    /// <summary>Omit source-map comments from <c>uxc.css</c>.</summary>
    public bool Minify { get; init; }

    /// <summary>
    /// Also write the analysis artefacts (<c>--internals</c>): the VOM, spatial graph, candidates, ledger, explanations, layout,
    /// design tokens, Semantic UI Model, generation inputs, run manifest, PXR matrices, the full fidelity report and source map,
    /// and the CSS source-map comments. Off by default: the output then holds only the page, the conversion fidelity and the
    /// source map (<see cref="PublishedOutput"/>). <c>uxc validate</c>, <c>regenerate</c> and <c>explain</c> need it on.
    /// </summary>
    public bool Internals { get; init; }

    /// <summary>Replace an existing output directory.</summary>
    public bool Force { get; init; }

    /// <summary>Reviewer overrides (<c>--overrides</c>; contracts/overrides.md), read and checked before any analysis (T197).</summary>
    public OverrideSet? Overrides { get; init; }

    /// <summary>Recorded in the run manifest; every stage of this build is deterministic either way.</summary>
    public bool Deterministic { get; init; } = true;
}

/// <summary>What a compile produced.</summary>
/// <param name="OutDirectory">The written output directory.</param>
/// <param name="Accepted">True when the validation report passed.</param>
/// <param name="Report">The validation report written to <c>artifacts/validation-report.json</c>.</param>
/// <param name="Ledger">The ledger report: counts per disposition, completeness and the raster-fallback share (T143).</param>
/// <param name="Manifest">The run manifest.</param>
/// <param name="CorrectionStop">Why correction stopped, when it ran.</param>
/// <param name="Notes">Warnings and notes for the run report, in order.</param>
public sealed record CompileResult(
    string OutDirectory,
    bool Accepted,
    ValidationReport Report,
    LedgerReport Ledger,
    RunManifest Manifest,
    CorrectionStop? CorrectionStop,
    IReadOnlyList<string> Notes)
{
    /// <summary>The share of the page preserved as raster crops (the ledger report's).</summary>
    public double RasterFallbackRatio => Ledger.RasterFallbackAreaRatio;
}

/// <summary>What <c>uxc analyze</c> produced (T174).</summary>
/// <param name="OutDirectory">The written output directory (artefacts, and diagnostics when asked for).</param>
/// <param name="Controls">The number of semantic controls.</param>
/// <param name="Containers">The number of semantic containers.</param>
/// <param name="UnknownRegions">The number of unknown regions.</param>
/// <param name="Ledger">The ledger report (no page, so no raster-fallback share).</param>
/// <param name="Manifest">The run manifest.</param>
/// <param name="Notes">Warnings and notes, in order.</param>
public sealed record AnalyzeResult(string OutDirectory, int Controls, int Containers, int UnknownRegions, LedgerReport Ledger, RunManifest Manifest, IReadOnlyList<string> Notes);

/// <summary>
/// The compile pipeline (contracts/cli.md §1; tasks.md T077): ingest → primitives → VOM → spatial graph → grammar →
/// text → layout → semantic model → generate → render → validate → (correct → generate → render → validate)* →
/// report, writing every artefact of contracts/cli.md §9 and the run manifest.
/// </summary>
/// <remarks>
/// <para>
/// <b>Ledger.</b> After every analysis stage the region ledger must account for every <c>px:</c> region
/// (<see cref="RegionLedger.AssertComplete"/>), and before writing every region must have its one terminal disposition
/// (<see cref="RegionLedger.AssertFinal"/>). A violation is exit 3 and nothing is written.
/// </para>
/// <para>
/// <b>Output.</b> Each candidate output is written to a private work directory and rendered from there; only the kept
/// one (the correction loop's best) is written to <c>--out</c>, with all artefacts, in one atomic
/// <see cref="OutputWriter"/> write. The work directory is always deleted.
/// </para>
/// <para>
/// <b>Determinism.</b> The run id and every artefact derive from the inputs only; the manifest's stage durations are
/// the one exempt field (FR-185, FR-187).
/// </para>
/// </remarks>
public sealed class CompilePipeline
{
    /// <summary>The report path of the source PXR, relative to the output directory.</summary>
    public const string SourcePxrPath = "artifacts/source.pxr";

    /// <summary>
    /// The file stem of the generated page's render at the source viewport, under <c>artifacts/render/</c>. It is not named
    /// "source", which read as the source itself beside <c>artifacts/source.pxr</c>; breakpoint renders are named by breakpoint.
    /// </summary>
    public const string RenderName = "page-at-source-width";

    /// <summary>
    /// The file stem of the copy of the input written beside <c>index.html</c> (its extension, lower-cased, kept), so the mock-up
    /// and the page can be compared side by side. It is the input's exact bytes.
    /// </summary>
    public const string InputCopyName = "input-mock-up";

    /// <summary>The output-relative path of the input's copy for <paramref name="input"/>.</summary>
    public static string InputCopyPath(string input) => InputCopyName + Path.GetExtension(input).ToLowerInvariant();

    /// <summary>The report path of the source-breakpoint render PXR.</summary>
    public const string RenderPxrPath = "artifacts/render/" + RenderName + ".pxr";

    /// <summary>The path of the source-breakpoint render PNG.</summary>
    public const string RenderPngPath = "artifacts/render/" + RenderName + ".png";

    private readonly UxcHome _home;
    private readonly Func<CancellationToken, Task<PageRenderer>> _launch;

    /// <summary>
    /// Test-only fault injection (<see cref="IPipelineFaultInjector"/>; tasks.md T141, T144): a test breaks a stage's output and
    /// proves the run is refused. <see cref="PipelineHooks.None"/>, a no-op, in production.
    /// </summary>
    internal IPipelineFaultInjector Faults { get; init; } = PipelineHooks.None;

    /// <summary>Creates the pipeline over <paramref name="home"/>, launching the browser through <paramref name="launch"/>.</summary>
    public CompilePipeline(UxcHome? home = null, Func<CancellationToken, Task<PageRenderer>>? launch = null)
    {
        _home = home ?? UxcHome.Locate();
        _launch = launch ?? PageRenderer.LaunchAsync;
    }

    /// <summary>Runs the compile.</summary>
    /// <exception cref="UxcException">Exit 2 (input), 3 (ledger), 4 (request, rules, existing output), 5 (browser, OCR data).</exception>
    public Task<CompileResult> RunAsync(CompileOptions options, CancellationToken cancellation = default) =>
        InWorkDirectory(options, run => run.ExecuteAsync(cancellation));

    /// <summary>
    /// Runs <c>uxc analyze</c> (contracts/cli.md §2; tasks.md T174): the compile's stages up to the Semantic UI Model, then
    /// <c>artifacts/</c> (everything but the validation report and renders) and, with <see cref="CompileOptions.Diagnostics"/>,
    /// <c>diagnostics/</c>; no page is generated, rendered or validated.
    /// </summary>
    /// <exception cref="UxcException">Exit 2 (input), 3 (ledger), 4 (request, rules, existing output), 5 (OCR data).</exception>
    public Task<AnalyzeResult> AnalyzeAsync(CompileOptions options, CancellationToken cancellation = default) =>
        InWorkDirectory(options, run => Task.FromResult(run.AnalyzeOnly()));

    private async Task<T> InWorkDirectory<T>(CompileOptions options, Func<Run, Task<T>> body)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Input);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Out);

        // Refused before any work, with OutputWriter's own message (which checks again at the final write).
        string target = Path.GetFullPath(options.Out);
        OutputWriter.RefuseUnlessReplaceable(target, options.Force);

        string work = Path.Combine(Path.GetTempPath(), "uxc-work-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            return await body(new Run(this, options, work)).ConfigureAwait(false);
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    /// <summary>The built-in feature extractors: every public parameterless extractor of the grammar assembly, by full name.</summary>
    public static FeatureRegistry BuiltInFeatures()
    {
        FeatureRegistry registry = new();
        foreach (Type t in typeof(IFeatureExtractor).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false, IsPublic: true } && typeof(IFeatureExtractor).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            registry.Register((IFeatureExtractor)Activator.CreateInstance(t)!);
        }

        return registry;
    }

    // The analysis up to the Semantic UI Model (T174): what compile goes on from and analyze writes.
    private sealed record Analysis(
        double Scale, IngestionResult Ingested, PixelMatrix Matrix, ArtifactHeader Header, Uxc.Vom.Vom Vom, SpatialGraph Graph, InferenceContext Context, RuleSet Rules,
        IReadOnlyList<BoundaryEvidence> BoundaryEvidence, ContainerHierarchy Containers, CandidateScoring Scoring, TextLayout Text, OcrResult Ocr, SemanticUiModel Model);

    // The generated page apart from its stylesheet, which is all a correction changes.
    private sealed record Page(HtmlElement Document, MappedPage Mapped, RasterExport Raster, SourceMapPayload SourceMap, bool Interactive, bool Icons, IReadOnlyList<string> Fonts)
    {
        /// <summary>The icons drawn by a Bootstrap Icons glyph (kept in generation-inputs.json, T198).</summary>
        public IReadOnlyDictionary<ElementId, IconDecision> Substituted { get; init; } = new Dictionary<ElementId, IconDecision>();
    }

    // A rendered attempt: its stylesheet and its render.
    private sealed record Attempt(string Css, PageRender Render, string Directory);

    private sealed class Run(CompilePipeline owner, CompileOptions options, string work)
    {
        private readonly UxcConfig _config = options.Config;
        private readonly List<StageRecord> _stages = [];
        private readonly List<string> _notes = [];
        private readonly RegionLedger _ledger = new();
        private readonly VendorManifest _vendor = VendorManifest.Load(owner._home.Vendor);

        // Everything up to the Semantic UI Model: shared by compile and analyze (T174).
        private Analysis Analyze()
        {
            double scale = options.Scale;

            // ---- Analysis ----------------------------------------------------------------------------------------
            IngestionResult ingested = Stage("ingest", [SourcePxrPath], assert: false,
                () => new PxrSource(_config.Limits.MaxDimension).Ingest(options.Input, Path.Combine(work, "source"), scale));
            _notes.AddRange(ingested.Notes);
            PixelMatrix matrix = ingested.Pxr.Matrix;
            ArtifactHeader header = new("r-" + ingested.Pxr.Id.Substring(Digest.Prefix.Length, 12), "uxc " + CliApp.Version, ingested.Mockup.Digest);

            PrimitiveDetection detection = Stage(PrimitiveDetector.Stage, [], assert: true,
                () => new PrimitiveDetector(_config.Segmentation, scale).Detect(matrix, _ledger));
            Uxc.Vom.Vom vom = Stage("vom", ["artifacts/vom.json"], assert: true, () =>
            {
                Uxc.Vom.Vom built = new VomBuilder().Build(detection, scale);
                return owner.Faults.AfterVom(built);
            });
            AssertElements("vom", vom);
            // Text lines and OCR come before scoring, so the features that read the words (actionWording, numericOnlyContent;
            // T186, T187) see them: element ids are stable through the latent and container insertions, which carry the text on.
            // OCR is its own stage, so its time is measured apart from the analysis (research R-019).
            TextLayout text = Stage("text", [], assert: true, () => new TextLineDetector().Detect(vom, detection, matrix));
            OcrResult ocr = Stage("ocr", [], assert: true, () =>
            {
                using ITextRecognizer recognizer = Recognizer();
                return TextRecognition.Recognize(recognizer, text, _config.Ocr.LineAcceptance);
            });
            Dictionary<ElementId, string> read = ocr.Lines.Where(l => l.Accepted).ToDictionary(l => l.ElementId, l => l.Text);

            (SpatialGraph graph, InferenceContext context) = Stage("spatial", ["artifacts/spatial-graph.json"], assert: true, () =>
            {
                SpatialGraph g = new SpatialGraphBuilder().Build(vom);
                return (g, new InferenceContext(vom, g, new RelationalGeometryBuilder().Build(vom, g), read, matrix));
            });

            RuleSet rules = Stage("grammar", ["artifacts/candidates.json"], assert: true,
                () => new RuleLoader().Load([owner._home.Rules, .. options.RuleDirectories]));
            _notes.AddRange(rules.Warnings.Select(w => $"rule {w.RuleId}: {w.Message}"));
            FeatureRegistry features = BuiltInFeatures();
            RuleValidator validator = RuleValidator.For(features);
            validator.ValidateOrThrow(rules);   // an invalid rule is refused (exit 4), as `uxc rules validate` reports it (T178)
            _notes.AddRange(validator.Warnings(rules).Select(w => $"rule {w.RuleId}: {w.Message}"));   // weight sums, absolute-px misuse (T180)

            // White-on-white: latent boxes proposed, scored and kept ones inserted; the graph is rebuilt around them (T104).
            IReadOnlyList<BoundaryEvidence> boundaryEvidence = [];
            if (_config.LatentBoundaries.Enabled)
            {
                LatentPassResult latent = Stage("latent", [], assert: true, () => new LatentPass(features).Run(context, rules));
                (context, vom, graph, boundaryEvidence) = (latent.Context, latent.Context.Vom, latent.Context.Graph, latent.Evidence);
                AssertElements("latent", vom);
            }

            // Containers: structural groups proposed and the credible ones inserted, then the hierarchy assembled top-down (T114).
            // The hierarchy's scoring covers the inserted groups; the grammar stage reuses it.
            ContainerHierarchy containers = Stage("containers", [], assert: true, () => new ContainerInferrer(features).Run(context, rules));
            (context, vom, graph) = (containers.Context, containers.Context.Vom, containers.Context.Graph);
            AssertElements("containers", vom);
            // Pattern groups and guarded propagation of confident classifications within them (T165, T166); the groups are
            // detected again on the propagated scoring, so their classification consistency is the final one.
            (CandidateScoring scoring, IReadOnlyList<DetectedPattern> patterns) = Stage("grammar.score", [], assert: true, () =>
            {
                PatternGroupDetector detector = new();
                CandidateScoring propagated = new ClassificationPropagator().Propagate(
                    containers.Scoring, detector.Detect(vom, graph, containers.Scoring), [.. rules.Rules.Select(r => r.Rule)], graph);
                return (propagated, detector.Detect(vom, graph, propagated));
            });

            LayoutTree layout = Stage("layout", ["artifacts/layout.json"], assert: true, () => new LayoutInferrer().Infer(vom, graph));
            StateEvaluation states = Stage("states", [], assert: true, () => new StateEvaluator(features).Evaluate(scoring, rules, context, id => read.GetValueOrDefault(id)));
            SemanticUiModel model = Stage(SemanticModelBuilder.Stage, ["artifacts/semantic-model.json", "artifacts/design-tokens.json", "artifacts/explanations.json"], assert: true,
                () =>
                {
                    SemanticUiModel detected = TextEffectStages.Detect(   // the FR-214 effects of each control's text, from the pixels (T188, T189)
                        new SemanticModelBuilder().Build(new SemanticInputs(ingested.Mockup.Digest, context, scoring, ocr, text, layout, states, containers,
                            new FontMatcher(FontMetricTable.Embedded(), _config.Fonts.Fallbacks), patterns), _ledger), vom, matrix);
                    using ITextRecognizer rotated = Recognizer();   // rotated lettering, read upright (T215)
                    return TextEffectStages.ReadRotated(detected, matrix, scale, rotated, _config.Ocr.LineAcceptance);
                });
            _ledger.AssertFinal();

            // Reviewer overrides (T197; FR-194–FR-199): resolved against the final VOM (by id, else by anchor), refused on a
            // conflict (exit 4, nothing written), applied to the model, and each one not applied reported. Geometry is untouched.
            if (options.Overrides is OverrideSet overrides)
            {
                OverrideResolution resolution = OverrideResolver.Resolve(overrides, vom);
                resolution.ThrowIfConflicts();
                Dictionary<ElementId, ElementScoring> scored = scoring.Elements.ToDictionary(e => e.ElementId);
                OverrideOutcome outcome = OverrideApplier.Apply(model, resolution,
                    id => scored.TryGetValue(id, out ElementScoring? e) && e.Confidence.State >= ConfidenceState.Probable ? e.Winner?.CandidateType : null,
                    _config.Responsive);
                model = outcome.Model;
                _notes.AddRange(outcome.Notes);
            }
            // Every font substitution is reported (FR-096; T161): the text's face is not bundled, the nearest bundled one draws it.
            _notes.AddRange(FontStages.Notes(model));

            GeometryInvariant.Assert(model, vom);   // absolute geometry survives relational inference (T127; FR-089, SC-010)
            return new Analysis(scale, ingested, matrix, header, vom, graph, context, rules, boundaryEvidence, containers, scoring, text, ocr, model);
        }

        /// <summary>Analysis only (<c>uxc analyze</c>): the artefacts up to the model, with optional diagnostics, and no page.</summary>
        public AnalyzeResult AnalyzeOnly()
        {
            Analysis a = Analyze();
            IReadOnlyList<OutputFile> diagnostics = Diagnostics(a, report: null);
            RunManifest manifest = Manifest(a.Ingested, a.Rules, a.Ocr, a.Scale);
            LedgerReport accounting = LedgerReport.From(_ledger, 0, _config.Output.RasterFallbackWarnRatio);
            OutputWriter.WriteFiles([.. AnalysisArtifacts(a, manifest).Select(f => f with { Path = "artifacts/" + f.Path }), .. diagnostics.Select(d => d with { Path = "diagnostics/" + d.Path })],
                options.Out, options.Force);
            Reports.ReportPages.Write(options.Out);   // readable pages of the artifacts
            return new AnalyzeResult(Path.GetFullPath(options.Out), a.Model.Controls.Count, a.Model.Containers.Count, a.Model.UnknownRegions.Count, accounting, manifest, _notes);
        }

        public async Task<CompileResult> ExecuteAsync(CancellationToken cancellation)
        {
            Analysis analysis = Analyze();
            (double scale, IngestionResult ingested, PixelMatrix matrix, ArtifactHeader header, Uxc.Vom.Vom vom, SpatialGraph graph, InferenceContext context, RuleSet rules,
                IReadOnlyList<BoundaryEvidence> boundaryEvidence, ContainerHierarchy containers, CandidateScoring scoring, TextLayout text, OcrResult ocr, SemanticUiModel model) = analysis;

            // ---- Text effects: verified by one batched render, settled in the model before generation (T189) ----------
            // Generation reads only the settled sets; without validation (--no-validate) there is no browser, so the detected
            // effects stand unverified.
            await using PageRenderer? renderer = options.Validate ? await owner._launch(cancellation).ConfigureAwait(false) : null;

            // ---- Fonts: the estimated typography verified by one batched render (FontVerifier) ------------------------
            // The measured evidence barely tells faces apart at UI sizes; rendering the recognised text in each plausible
            // face and size does. Without validation there is no browser, and the estimates stand.
            if (renderer is not null && FontStages.Lines(model, vom, text, matrix) is { Count: > 0 } fontLines)
            {
                Stopwatch fontsClock = Stopwatch.StartNew();
                IReadOnlyList<FontChoice> chosen = await new FontVerifier(_config).VerifyAsync(renderer, matrix, vom.ScaleFactor, fontLines,
                    Path.Combine(work, "fonts"), owner._home.Vendor, cancellation).ConfigureAwait(false);
                model = FontStages.Apply(model, chosen);
                analysis = analysis with { Model = model };
                Record("fontVerification", fontsClock, []);
                _notes.RemoveAll(n => n.StartsWith("font substitution: ", StringComparison.Ordinal) || n.StartsWith("installed font: ", StringComparison.Ordinal));
                _notes.AddRange(FontStages.Notes(model));   // the verified faces replace the estimates' account
            }

            if (TextEffectStages.AnyToVerify(model))
            {
                if (renderer is not null)
                {
                    Stopwatch effectsClock = Stopwatch.StartNew();
                    IReadOnlyList<TextEffectVerification> verified = await new TextEffectVerifier(_config).VerifyAsync(renderer, matrix, vom.ScaleFactor,
                        TextEffectStages.Candidates(model, vom, matrix), Path.Combine(work, "text-effects"), owner._home.Vendor, cancellation).ConfigureAwait(false);
                    model = TextEffectStages.Apply(model, verified);
                    analysis = analysis with { Model = model };
                    Record("textEffectVerification", effectsClock, []);
                }
                else
                {
                    _notes.Add("text effects were detected but not verified (--no-validate): they are emitted as detected.");
                }
            }

            // ---- Generation, validation, correction ---------------------------------------------------------------
            Page page = Stage("generate", ["index.html", "styles/uxc.css", "artifacts/source-map.json"], assert: false, () => Generate(model, vom, matrix, text, header));

            // A control the raster plan crops whole already shows its effects as pixels: they are raster-preserved, so the
            // stylesheet adds no effect CSS over the crop and the report lists them (T190; SC-027).
            model = TextEffectStages.MarkCropped(model, page.Raster);
            analysis = analysis with { Model = model };
            IReadOnlyList<TextEffectFallback> effectFallbacks = TextEffectStages.Fallbacks(model);
            LedgerReport accounting = LedgerReport.From(_ledger, page.Raster.AreaRatio, _config.Output.RasterFallbackWarnRatio);
            if (accounting.Warning is string warning)
            {
                _notes.Add(warning);
            }

            ValidationEngine validation = new(_config);
            List<(string Name, PageRender Render)> breakpointRenders = [];
            ValidationReport report;
            string css;
            PageRender? render = null;
            CorrectionStop? stop = null;
            if (!options.Validate)
            {
                css = Css(model, vom, page, text, adjustments: null);
                report = validation.NotValidated(SourcePxrPath);
                _notes.Insert(0, ValidationReport.NotValidatedNotice);
                if (options.Breakpoints.Count > 0)
                {
                    _notes.Add("--breakpoints needs browser rendering: the breakpoint checks were skipped (--no-validate).");
                }
            }
            else
            {
                Stopwatch clock = Stopwatch.StartNew();
                int attempts = 0;
                async Task<CorrectionAttempt<Attempt>> Attempt(IReadOnlyDictionary<ElementId, StyleAdjustment>? adjustments)
                {
                    string stylesheet = Css(model, vom, page, text, adjustments);
                    string dir = Path.Combine(work, "attempt-" + (attempts++).ToString(CultureInfo.InvariantCulture));
                    new OutputWriter(_vendor).Write(Bundle(page, stylesheet, header, []), dir, force: true);
                    ValidationRun run = await validation.ValidateAsync(renderer!, Path.Combine(dir, "index.html"), matrix, vom, model: model, cancellation: cancellation).ConfigureAwait(false);
                    return new CorrectionAttempt<Attempt>(run.Evaluation, new Attempt(stylesheet, run.Render, dir));
                }

                CorrectionAttempt<Attempt> initial = await Attempt(null).ConfigureAwait(false);
                Record("validate", clock, [RenderPngPath, RenderPxrPath, "artifacts/validation-report.json"]);

                CorrectionAttempt<Attempt> best = initial;
                IReadOnlyList<ValidationIteration>? iterations = null;
                if (options.Correct)
                {
                    clock.Restart();
                    CorrectionResult<Attempt> corrected = await new CorrectionEngine(_config)
                        .RunAsync(model, initial, (adjust, _, ct) => Attempt(adjust), cancellation).ConfigureAwait(false);
                    (best, iterations, stop) = (corrected.Best, corrected.Iterations, corrected.Stop);
                    Record("correct", clock, []);
                }

                (css, render) = (best.Output.Css, best.Output.Render);
                report = validation.Report(best.Evaluation.Measurement, SourcePxrPath, RenderPxrPath, iterations);

                // Extra breakpoints: the kept output at each requested width, checked for regressions only (T151; R-013).
                if (options.Breakpoints.Count > 0)
                {
                    clock.Restart();
                    int height = ValidationEngine.SourceViewport(matrix, vom.ScaleFactor).Viewport.Height;
                    List<BreakpointCheck> checks = [];
                    foreach (string name in options.Breakpoints.Distinct(StringComparer.Ordinal))
                    {
                        int width = BreakpointValidator.WidthOf(name, _config.Responsive.Breakpoints);
                        (BreakpointCheck check, PageRender breakpointRender) = await BreakpointValidator.ValidateAsync(
                            renderer!, Path.Combine(best.Output.Directory, "index.html"), name, width, height, vom.ScaleFactor, cancellation).ConfigureAwait(false);
                        checks.Add(check);
                        breakpointRenders.Add((name, breakpointRender));
                    }

                    report = report with { Breakpoints = checks };
                    Record("breakpoints", clock, [.. checks.Select(c => c.RenderPng)]);
                }
            }

            report = report with { TextEffectFallbacks = effectFallbacks };   // effects raster-preserved for want of CSS (SC-027)

            if (options.Expectations is string expected)   // semantic accuracy, reported apart from fidelity (T153; SC-017)
            {
                report = report with
                {
                    SemanticAccuracy = SemanticAccuracy.Measure(expected, SemanticAccuracy.LoadExpectations(expected), SemanticAccuracy.Produced(model, vom)),
                };
            }

            // ---- Output -------------------------------------------------------------------------------------------
            IReadOnlyList<OutputFile> diagnostics = Diagnostics(analysis, render is null ? null : report);

            RunManifest manifest = Manifest(ingested, rules, ocr, scale);
            // Without --internals only the conversion fidelity and the source map are published, trimmed (PublishedOutput).
            bool internals = options.Internals;
            List<OutputFile> artifacts = internals
                ?
                [
                    .. AnalysisArtifacts(analysis, manifest),
                    new(ValidationReportArtifact.FileName, ValidationReportArtifact.Serialize(header, report)),
                    new(GenerationInputs.FileName, GenerationInputs.From(text, page.Raster, page.Substituted).Serialize(header)),   // for uxc regenerate (T198)
                ]
                : [new(ValidationReportArtifact.FileName, PublishedOutput.ValidationReport(ValidationReportArtifact.Serialize(header, report)))];
            if (render is not null)
            {
                artifacts.Add(new($"render/{RenderName}.png", render.Png));
                if (internals)
                {
                    artifacts.Add(new($"render/{RenderName}.pxr", System.Text.Encoding.UTF8.GetBytes(render.PxrText)));
                }
            }

            foreach ((string name, PageRender breakpointRender) in breakpointRenders)
            {
                artifacts.Add(new($"render/{name}.png", breakpointRender.Png));
                if (internals)
                {
                    artifacts.Add(new($"render/{name}.pxr", System.Text.Encoding.UTF8.GetBytes(breakpointRender.PxrText)));
                }
            }

            OutputBundle bundle = Bundle(page, internals ? css : PublishedOutput.Css(css), header, artifacts);
            if (!internals)
            {
                bundle = bundle with
                {
                    SourceMapContent = PublishedOutput.SourceMap(ArtifactSerializer.Serialize(Artifacts.SourceMap, header, page.SourceMap), model),
                };
            }
            new OutputWriter(_vendor).Write(bundle with
            {
                Assets = [.. bundle.Assets, new OutputFile(InputCopyPath(options.Input), File.ReadAllBytes(options.Input))],
                Diagnostics = diagnostics,
            }, options.Out, options.Force);
            Reports.ReportPages.Write(options.Out);   // readable pages of the artifacts
            return new CompileResult(Path.GetFullPath(options.Out), report.Passed, report, accounting, manifest, stop, _notes);
        }

        // Diagnostic overlays, apart from the production output and only on request (FR-182/183; T173); null report: not validated.
        private IReadOnlyList<OutputFile> Diagnostics(Analysis a, ValidationReport? report) => !options.Diagnostics ? [] :
            Stage("diagnostics", [.. OverlayRenderer.Files(validated: report is not null).Select(f => "diagnostics/" + f)], assert: false,
                () => OverlayRenderer.Render(new OverlayInputs { Source = a.Matrix, Vom = a.Vom, Geometry = a.Context.Geometry, Model = a.Model, Report = report, Header = a.Header }));

        // The analysis artefacts (relative to artifacts/), with the run manifest: everything but the validation report and renders.
        private List<OutputFile> AnalysisArtifacts(Analysis a, RunManifest manifest) =>
        [
            new(PxrSource.FileName, File.ReadAllBytes(a.Ingested.PxrPath)),
            Artifact(Artifacts.Vom, a.Header, VomPayload.From(a.Vom, a.BoundaryEvidence, a.Containers.Groups)),
            Artifact(Artifacts.SpatialGraph, a.Header, SpatialGraphPayload.From(a.Vom, a.Graph)),
            Artifact(Artifacts.Candidates, a.Header, CandidatesPayload.From(a.Scoring)),
            Artifact(Artifacts.SemanticModel, a.Header, a.Model),
            Artifact(Artifacts.Layout, a.Header, a.Model.Layout),
            Artifact(Artifacts.DesignTokens, a.Header, a.Model.DesignTokens ?? DesignTokenSet.Empty),
            Artifact(Artifacts.Ledger, a.Header, LedgerPayload.From(_ledger)),
            new(ExplanationBuilder.FileName, ExplanationBuilder.Serialize(a.Header, ExplanationBuilder.Build(a.Model, a.Scoring, _ledger))),
            new("run-manifest.json", CanonicalJson.SerializeToUtf8Bytes(new ArtifactEnvelope<RunManifest>
            {
                Schema = RunManifest.SchemaId, RunId = a.Header.RunId, ProducedBy = a.Header.ProducedBy, InputDigest = a.Header.InputDigest, Payload = manifest,
            })),
        ];

        private ITextRecognizer Recognizer()
        {
            OcrMode mode = options.Ocr ?? (_config.Ocr.Engine == "none" ? OcrMode.None : OcrMode.Tesseract);
            if (mode == OcrMode.None)
            {
                _notes.Add("text not recognised (--ocr none): every text line is preserved visually, counts toward the raster-fallback ratio, and labels have no accessible name.");
                return new NoOcrRecognizer();
            }

            return new TesseractRecognizer(owner._home.Resolve(_config.Ocr.Traineddata));
        }

        private Page Generate(SemanticUiModel model, Uxc.Vom.Vom vom, PixelMatrix matrix, TextLayout text, ArtifactHeader header)
        {
            (MappedPage mapped, RasterExport raster, IReadOnlyDictionary<ElementId, IconDecision> substituted) =
                StylesheetBuilder.MapWithIcons(_config, model, vom, matrix, StylesheetBuilder.Icons(_vendor.Root));   // shared with uxc validate (T152)
            bool icons = StylesheetBuilder.UsesIcons(mapped);   // an icon drawn by its Bootstrap Icons glyph (T160)
            mapped = mapped with   // accessibility metadata that changes no rendering (T135)
            {
                Body = AccessibilityEnricher.Enrich(mapped.Body, new AccessibilityInputs(model,
                    mapped.Elements.GroupBy(e => e.ClassName).ToDictionary(g => g.Key, g => g.First().SemanticId, StringComparer.Ordinal), StyleNames.IdOf)),
            };
            bool interactive = ScriptPolicy.IncludeBundle(Interactive, model);   // the flag and a component that needs it (T137)
            HtmlElement document = HtmlDocumentBuilder.Build(new HtmlDocumentOptions
            {
                UxcVersion = CliApp.Version,
                BootstrapVersion = _vendor.BootstrapVersion,
                BootstrapCss = _vendor.Asset(VendorManifest.BootstrapCss),
                BootstrapBundle = _vendor.Asset(VendorManifest.BootstrapBundle),
                BootstrapIconsCss = icons ? _vendor.Asset(VendorManifest.BootstrapIconsCss) : null,
                Interactive = interactive,
                Title = mapped.Title,
            }, mapped.Body);
            AccessibilityInputs a11y = new(model, mapped.Elements.GroupBy(e => e.ClassName).ToDictionary(g => g.Key, g => g.First().SemanticId, StringComparer.Ordinal), StyleNames.IdOf);
            document = AriaRelations.Apply(ElementIds.Assign(document, a11y.ElementOfClass, StyleNames.IdOf), a11y);   // an id on every body element, then ARIA names and relations
            SourceMapPayload map = SourceMapBuilder.Build(document, [.. mapped.Elements.Select(e => (e.SemanticId, e.ClassName))], model, _ledger);
            return new Page(document, mapped, raster, map, interactive, icons, [.. BundledFonts.Faces(model).Select(f => f.Path)]) { Substituted = substituted };
        }

        private bool Interactive => options.Interactive || _config.Output.Interactive;

        private string Css(SemanticUiModel model, Uxc.Vom.Vom vom, Page page, TextLayout text, IReadOnlyDictionary<ElementId, StyleAdjustment>? adjustments) =>
            StylesheetBuilder.Css(_config, model, vom, page.Mapped.Elements, page.Raster, text, adjustments, options.Minify);

        private OutputBundle Bundle(Page page, string css, ArtifactHeader header, IReadOnlyList<OutputFile> artifacts) => new()
        {
            Document = page.Document,
            Css = css,
            Assets = [.. page.Raster.Assets.Select(a => new OutputFile(a.Path, a.Png))],
            Interactive = page.Interactive,
            Icons = page.Icons,
            Fonts = page.Fonts,   // the bundled fonts the stylesheet declares (T161)
            SourceMap = page.SourceMap,
            Header = header,
            Artifacts = artifacts,
        };

        private RunManifest Manifest(IngestionResult ingested, RuleSet rules, OcrResult ocr, double scale) => new()
        {
            Deterministic = options.Deterministic,
            Digests = new()
            {
                Config = Digest.OfCanonicalJson(_config),
                Fonts = Digest.OfCanonicalJson(FontMetricTable.Embedded().Select(f => $"{f.Family} {f.Weight} {f.Sha256}").ToArray()),   // the bundled font set (T161)
                Overrides = options.Overrides?.Digest,   // the overrides file's digest (T197)
                Rules = rules.Digest,
            },
            Inputs = new() { Mockup = ingested.Mockup.Digest, Pxr = ingested.Pxr.Id, ScaleFactor = scale },
            Versions = new()
            {
                Bootstrap = _vendor.BootstrapVersion,
                BootstrapIcons = _vendor.Files.Values.FirstOrDefault(f => f.Package == "bootstrap-icons")?.Version ?? "none",
                Chrome = CdpBrowser.PinnedVersion,
                CssimgCommit = PxrSource.CssimgCommit,
                Ocr = ocr.Version,
                Traineddata = ocr.TraineddataDigest,
                Uxc = CliApp.Version,
            },
            Stages = _stages,
        };

        private static OutputFile Artifact<T>(ArtifactKind<T> kind, ArtifactHeader header, T payload) => new(kind.FileName, ArtifactSerializer.Serialize(kind, header, payload));

        // Every region recognised as a VOM element still has it (a stage that drops an element is a ledger violation, T141).
        private void AssertElements(string stage, Uxc.Vom.Vom vom)
        {
            HashSet<ElementId> ids = [.. vom.Elements.Select(e => e.Id)];
            _ledger.AssertElements(stage, ids.Contains);
        }

        // Runs one stage, records its duration and artefacts, and checks the ledger after it.
        private T Stage<T>(string name, IReadOnlyList<string> artefacts, bool assert, Func<T> body)
        {
            Stopwatch clock = Stopwatch.StartNew();
            T result = body();
            if (assert)
            {
                _ledger.AssertComplete(name);
            }

            Record(name, clock, artefacts);
            return result;
        }

        private void Record(string name, Stopwatch clock, IReadOnlyList<string> artefacts) =>
            _stages.Add(new StageRecord { Name = name, DurationMs = clock.ElapsedMilliseconds, Artefacts = artefacts });
    }
}
