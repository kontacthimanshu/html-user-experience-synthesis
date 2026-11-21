using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Uxc.Core.Configuration;
using Uxc.Core.Errors;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Run;
using Uxc.Core.Serialization;
using Uxc.Diagnostics.Explanations;
using Uxc.Generation.Bootstrap;
using Uxc.Generation.Css;
using Uxc.Generation.Html;
using Uxc.Semantic.Model;
using Uxc.Semantic.Overrides;
using Uxc.Semantic.Serialization;

namespace Uxc.Cli.Pipeline;

/// <summary>What <c>uxc regenerate</c> reads.</summary>
public sealed record GenerateOptions
{
    /// <summary>The output directory of a compile.</summary>
    public required string RunDirectory { get; init; }

    /// <summary>Reviewer overrides (<c>--overrides</c>), read and checked before anything else.</summary>
    public OverrideSet? Overrides { get; init; }

    /// <summary>Allow the vendored Bootstrap bundle (<c>--interactive</c>); linked only when the model needs it.</summary>
    public bool Interactive { get; init; }

    /// <summary>The processing configuration (responsive breakpoints, output settings).</summary>
    public UxcConfig Config { get; init; } = UxcConfig.Default;
}

/// <summary>What <c>uxc regenerate</c> did.</summary>
/// <param name="RunDirectory">The regenerated run.</param>
/// <param name="Applied">The overrides applied.</param>
/// <param name="Notes">Overrides not applied (unresolved, or finding nothing of their kind) and crops dropped.</param>
public sealed record GenerateResult(string RunDirectory, int Applied, IReadOnlyList<string> Notes);

/// <summary>
/// <c>uxc regenerate &lt;run-dir&gt; [--overrides] [--interactive]</c> (tasks.md T198; contracts/cli.md §3; FR-122, SC-009): regenerates
/// a compile's HTML and CSS from its serialized Semantic UI Model, with reviewer overrides applied, without reading any pixel.
/// </summary>
/// <remarks>
/// <para><b>Reads.</b> <c>semantic-model.json</c> (with its layout), <c>vom.json</c> (element ids and boxes, to resolve overrides),
/// <c>candidates.json</c> (the Probable readings <c>acceptProbable</c> accepts), <c>generation-inputs.json</c> (what generation took
/// from the pixels at compile time: text-line measurements, crops, icon substitutions), <c>source-map.json</c> (the source regions
/// of each element) and the crops' files as opaque bytes. Never <c>source.pxr</c>, the mock-up or a render.</para>
/// <para><b>Overrides.</b> Resolved against the VOM; a conflict refuses the run (exit 4) before anything is written; applied to the
/// model (OverrideApplier); each one not applied reported. A crop of an element an override made specific (a promoted region,
/// recognised text) is dropped: its element is generated live now. A newly generic element gets no crop: none can be made
/// without pixels, and that is reported.</para>
/// <para><b>Writes, in place.</b> <c>index.html</c>, <c>styles/uxc.css</c>, the vendored files the page links, the crops it uses,
/// and <c>semantic-model.json</c>, <c>layout.json</c>, <c>explanations.json</c>, <c>source-map.json</c> and
/// <c>run-manifest.json</c> (a <c>generate</c> stage appended, the overrides digest recorded). <c>vom.json</c>, the source and the
/// other analysis artefacts are untouched; the validation report describes the compile's page until <c>uxc validate</c> runs.</para>
/// </remarks>
public sealed class GeneratePipeline
{
    private readonly UxcHome _home;

    /// <summary>Creates the pipeline over <paramref name="home"/> (the located installation when null).</summary>
    public GeneratePipeline(UxcHome? home = null) => _home = home ?? UxcHome.Locate();

    /// <summary>Regenerates the run.</summary>
    /// <exception cref="UxcRefusal">Exit 4: not a compile output (or one from before generation inputs were kept), or conflicting overrides.</exception>
    public GenerateResult Run(GenerateOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Stopwatch clock = Stopwatch.StartNew();
        string run = Path.GetFullPath(options.RunDirectory);
        string artifacts = Path.Combine(run, "artifacts");
        foreach (string required in new[] { "index.html", Path.Combine("styles", "uxc.css"), Path.Combine("artifacts", "run-manifest.json"),
            Path.Combine("artifacts", Artifacts.Vom.FileName), Path.Combine("artifacts", Artifacts.SemanticModel.FileName),
            Path.Combine("artifacts", "explanations.json"), Path.Combine("artifacts", GenerationInputs.FileName) })
        {
            if (!File.Exists(Path.Combine(run, required)))
            {
                throw new UxcRefusal(ExitCode.InvalidRequest, $"{run} has no {required}",
                    "the output directory of a `uxc generate` run (with artifacts/generation-inputs.json)", "pass the --out directory of a `uxc generate --internals` run, generating it again if it was written without --internals or predates uxc regenerate");
            }
        }

        UxcConfig config = options.Config;
        VomPayload vomPayload = ArtifactSerializer.ReadFile(Artifacts.Vom, artifacts).Payload;
        Uxc.Vom.Vom vom = Uxc.Vom.Vom.Restore(vomPayload.Width, vomPayload.Height, vomPayload.ScaleFactor, vomPayload.Elements);
        ArtifactEnvelope<SemanticUiModel> semantic = ArtifactSerializer.ReadFile(Artifacts.SemanticModel, artifacts);
        SemanticUiModel model = semantic.Payload;
        ArtifactHeader header = new(semantic.RunId, semantic.ProducedBy, semantic.InputDigest);
        GenerationInputs inputs = GenerationInputs.Read(artifacts);
        List<string> notes = [];

        // Overrides: resolved, refused on a conflict before anything is written, applied.
        int applied = 0;
        if (options.Overrides is OverrideSet overrides)
        {
            OverrideResolution resolution = OverrideResolver.Resolve(overrides, vom);
            resolution.ThrowIfConflicts();
            IReadOnlyDictionary<ElementId, string> winners = ProbableWinners(artifacts);
            int before = model.OverridesApplied.Count;
            OverrideOutcome outcome = OverrideApplier.Apply(model, resolution, id => winners.GetValueOrDefault(id), config.Responsive);
            model = outcome.Model;
            notes.AddRange(outcome.Notes);
            applied = model.OverridesApplied.Count - before;
        }

        // The crops still needed, read as bytes; the elements an override made specific are generated live now.
        (List<RasterAsset> crops, HashSet<ElementId> covered) = Crops(run, inputs, model, notes);
        (MappedPage mapped, RasterExport raster) = StylesheetBuilder.MapRestored(config, model, vom, crops, covered, inputs.IconDecisions());
        mapped = mapped with
        {
            Body = AccessibilityEnricher.Enrich(mapped.Body, new AccessibilityInputs(model,
                mapped.Elements.GroupBy(e => e.ClassName).ToDictionary(g => g.Key, g => g.First().SemanticId, StringComparer.Ordinal), StyleNames.IdOf)),
        };

        VendorManifest vendor = VendorManifest.Load(_home.Vendor);
        bool icons = StylesheetBuilder.UsesIcons(mapped);
        bool interactive = ScriptPolicy.IncludeBundle(options.Interactive || config.Output.Interactive, model);
        HtmlElement document = HtmlDocumentBuilder.Build(new HtmlDocumentOptions
        {
            UxcVersion = CliApp.Version,
            BootstrapVersion = vendor.BootstrapVersion,
            BootstrapCss = vendor.Asset(VendorManifest.BootstrapCss),
            BootstrapBundle = vendor.Asset(VendorManifest.BootstrapBundle),
            BootstrapIconsCss = icons ? vendor.Asset(VendorManifest.BootstrapIconsCss) : null,
            Interactive = interactive,
            Title = mapped.Title,
        }, mapped.Body);
        AccessibilityInputs a11y = new(model, mapped.Elements.GroupBy(e => e.ClassName).ToDictionary(g => g.Key, g => g.First().SemanticId, StringComparer.Ordinal), StyleNames.IdOf);
        document = AriaRelations.Apply(ElementIds.Assign(document, a11y.ElementOfClass, StyleNames.IdOf), a11y);   // an id on every body element, then ARIA names and relations
        bool minify = !File.ReadAllText(Path.Combine(run, "styles", "uxc.css")).Contains("/*", StringComparison.Ordinal);
        string css = StylesheetBuilder.Css(config, model, vom, mapped.Elements, raster, inputs.Text(), adjustments: null, minify);
        SourceMapPayload map = SourceMapBuilder.Build(document, [.. mapped.Elements.Select(e => (e.SemanticId, e.ClassName))], model, Regions(artifacts));

        // Written to a staging copy first (the bundle with its vendored files and crops), then moved into the run.
        ArtifactEnvelope<RunManifest> manifest = RunManifest.Read(File.ReadAllText(Path.Combine(artifacts, "run-manifest.json")));
        RunManifest updated = manifest.Payload with
        {
            Digests = manifest.Payload.Digests with { Overrides = options.Overrides?.Digest ?? manifest.Payload.Digests.Overrides },
            Stages = [.. manifest.Payload.Stages, new StageRecord { Name = "generate", DurationMs = clock.ElapsedMilliseconds, Artefacts = ["index.html", "styles/uxc.css"] }],
        };
        List<OutputFile> outputs =
        [
            new(Artifacts.SemanticModel.FileName, ArtifactSerializer.Serialize(Artifacts.SemanticModel, header, model)),
            new(Artifacts.Layout.FileName, ArtifactSerializer.Serialize(Artifacts.Layout, header, model.Layout)),
            new("explanations.json", Explanations(artifacts, model)),
            new("run-manifest.json", CanonicalJson.SerializeToUtf8Bytes(manifest with { Payload = updated })),
        ];

        string staging = Path.Combine(Path.GetTempPath(), "uxc-generate-" + Guid.NewGuid().ToString("N"));
        try
        {
            new OutputWriter(vendor).Write(new OutputBundle
            {
                Document = document,
                Css = css,
                Assets = [.. raster.Assets.Select(a => new OutputFile(a.Path, a.Png))],
                Interactive = interactive,
                Icons = icons,
                Fonts = [.. BundledFonts.Faces(model).Select(f => f.Path)],
                SourceMap = map,
                Header = header,
                Artifacts = outputs,
            }, staging, force: true);
            Replace(staging, run, [.. raster.Assets.Select(a => a.Path)]);
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }

        Reports.ReportPages.Write(run);   // the pages of the artifacts generation rewrote
        return new GenerateResult(run, applied, notes);
    }

    // Each element's winning candidate type, when at least Probable (candidates.json: the winner is listed first).
    private static Dictionary<ElementId, string> ProbableWinners(string artifacts)
    {
        string path = Path.Combine(artifacts, Artifacts.Candidates.FileName);
        Dictionary<ElementId, string> winners = [];
        if (!File.Exists(path))
        {
            return winners;
        }

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (JsonProperty element in doc.RootElement.GetProperty("payload").GetProperty("byElement").EnumerateObject())
        {
            if (element.Value.EnumerateArray().FirstOrDefault() is { ValueKind: JsonValueKind.Object } winner
                && winner.GetProperty("confidence").GetProperty("state").GetString() is "Probable" or "Confirmed")
            {
                winners[ElementId.Parse(element.Name)] = winner.GetProperty("candidateType").GetString()!;
            }
        }

        return winners;
    }

    // The compile's crops still needed: not those of an element an override made specific (a promoted or retyped region, a line
    // whose text is now known); each read from the run as bytes. The elements a dropped whole crop covered are drawn again.
    private static (List<RasterAsset> Crops, HashSet<ElementId> Covered) Crops(string run, GenerationInputs inputs, SemanticUiModel model, List<string> notes)
    {
        HashSet<ElementId> generic = [.. model.Controls.Where(c => c.Type == ControlType.Unknown).Select(c => c.Id), .. model.Containers.Where(c => c.Type == ContainerType.Unknown).Select(c => c.Id)];
        HashSet<ElementId> raster = [.. model.Controls.Where(c => c.TextEffects.RasterPreserved).Select(c => c.Id)];
        Dictionary<ElementId, TextContent> lines = model.TextContent.ToDictionary(t => t.VomId);
        HashSet<ElementId> semantic = [.. model.Controls.Select(c => c.Id), .. model.Containers.Select(c => c.Id)];
        List<RasterAsset> kept = [];
        List<GenerationCrop> dropped = [];
        foreach (GenerationCrop crop in inputs.Crops)
        {
            bool line = crop.Path.Contains("-vom-", StringComparison.Ordinal);
            bool needed = semantic.Contains(crop.SemanticId) && (raster.Contains(crop.SemanticId) || (line
                ? !lines.TryGetValue(crop.VomId, out TextContent? text) || text.Text is null || crop.Reason.StartsWith("text effect", StringComparison.Ordinal)
                : generic.Contains(crop.SemanticId) || crop.Usage == RasterUsage.Image));
            string file = Path.Combine(run, crop.Path.Replace('/', Path.DirectorySeparatorChar));
            if (!needed)
            {
                dropped.Add(crop);
                continue;
            }

            if (!File.Exists(file))
            {
                notes.Add($"crop {crop.Path} is missing from the run: {crop.SemanticId} is generated without it");
                continue;
            }

            kept.Add(new RasterAsset(crop.SemanticId, crop.VomId, crop.Path, crop.Source, crop.Usage, crop.Reason, File.ReadAllBytes(file)) { Masks = crop.Masks });
        }

        HashSet<ElementId> covered = [.. inputs.Covered];
        foreach (GenerationCrop crop in dropped.Where(c => !c.Path.Contains("-vom-", StringComparison.Ordinal)))
        {
            covered.RemoveWhere(id => model.Controls.FirstOrDefault(c => c.Id == id)?.SourceGeometry is { } box && crop.Source.Contains(box));
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"crop {crop.Path} dropped: {crop.SemanticId} is generated as {Describe(model, crop.SemanticId)} now"));
        }

        foreach (ElementId id in generic.Where(id => !kept.Any(k => k.SemanticId == id) && model.OverridesApplied.Any(o => o.TargetId == id)))
        {
            notes.Add($"{id} was made generic by an override: it is generated as a CSS region, since no crop can be made without pixels");
        }

        return (kept, covered);
    }

    private static string Describe(SemanticUiModel model, ElementId id) =>
        model.Controls.FirstOrDefault(c => c.Id == id)?.Type.ToString() ?? model.Containers.FirstOrDefault(c => c.Id == id)?.Type.ToString() ?? "nothing";

    // Each semantic element's source regions, as the run's source map records them.
    private static Dictionary<ElementId, IReadOnlyList<ElementId>> Regions(string artifacts)
    {
        string path = Path.Combine(artifacts, "source-map.json");
        Dictionary<ElementId, IReadOnlyList<ElementId>> regions = [];
        if (!File.Exists(path))
        {
            return regions;
        }

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (JsonElement entry in doc.RootElement.GetProperty("payload").GetProperty("entries").EnumerateArray())
        {
            if (!entry.TryGetProperty("semanticId", out JsonElement semantic))
            {
                continue;   // a layout wrapper or an option: no semantic element
            }

            ElementId id = ElementId.Parse(semantic.GetString()!);
            regions.TryAdd(id, [.. entry.GetProperty("regionIds").EnumerateArray().Select(r => ElementId.Parse(r.GetString()!))]);
        }

        return regions;
    }

    // explanations.json with each element's type and applied overrides brought up to date, and the elements gone dropped.
    private static byte[] Explanations(string artifacts, SemanticUiModel model)
    {
        JsonNode doc = JsonNode.Parse(File.ReadAllText(Path.Combine(artifacts, "explanations.json")))!;
        JsonObject payload = doc["payload"]!.AsObject();
        Dictionary<string, string> types = model.Controls.Select(c => (c.Id, Type: c.Type.ToString()))
            .Concat(model.Containers.Select(c => (c.Id, Type: c.Type.ToString()))).ToDictionary(x => x.Id.ToString(), x => x.Type, StringComparer.Ordinal);
        foreach (string id in payload.Select(p => p.Key).ToList())
        {
            if (!types.TryGetValue(id, out string? type))
            {
                payload.Remove(id);
                continue;
            }

            JsonObject entry = payload[id]!.AsObject();
            entry["type"] = type;
            entry["overrides"] = new JsonArray([.. model.OverridesApplied.Where(o => o.TargetId.ToString() == id).Select(o => (JsonNode)JsonValue.Create(ExplanationBuilder.OverrideNote(o))!)]);
        }

        return CanonicalJson.SerializeToUtf8Bytes(doc);
    }

    // Moves the regenerated files from `staging` into `run`: the page, its stylesheet, its vendored files and crops, and the
    // regenerated artefacts; crops no longer used are removed. Everything else in the run is left as it is.
    private static void Replace(string staging, string run, IReadOnlyList<string> crops)
    {
        foreach (string file in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(run, Path.GetRelativePath(staging, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to, overwrite: true);
        }

        string regions = Path.Combine(run, RasterRegionExporter.Folder.Replace('/', Path.DirectorySeparatorChar));
        if (Directory.Exists(regions))
        {
            HashSet<string> used = new(crops.Select(c => Path.GetFullPath(Path.Combine(run, c.Replace('/', Path.DirectorySeparatorChar)))), StringComparer.OrdinalIgnoreCase);
            foreach (string stale in Directory.EnumerateFiles(regions).Where(f => !used.Contains(Path.GetFullPath(f))))
            {
                File.Delete(stale);
            }
        }
    }
}
