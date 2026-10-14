using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Cssimg.Pxr;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Core.Run;
using Uxc.Core.Serialization;
using Uxc.Grammar.Features;
using Uxc.Grammar.Features.Geometric;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Primitives;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;
using Uxc.Spatial;
using Uxc.Testing;
using Uxc.Text.Effects;
using Uxc.Validation;
using Uxc.Vom;

namespace Uxc.Contract.Tests;

// Artefact contract tests (tasks.md T049; contracts/run-artifacts.md §1–§2): every artefact round-trips, unknown fields
// are refused, the envelope schema ids and file names are the contract's, the semantic model carries no HTML or
// Bootstrap vocabulary, and the published rule schema is the spec contract byte for byte. Upstream payloads come from
// the curated projectmock (review.status "draft": provisional).
public sealed partial class ArtifactContractTests
{
    private static readonly string Contracts = Path.Combine(TestPaths.RepositoryRoot, "specs", "001-pxr-ux-to-html", "contracts");

    private static readonly ArtifactHeader Header = new("r-7f3a", "uxc 0.1.0", "sha256:" + new string('a', 64));

    private static readonly Confidence Sure = new(0.9, ConfidenceState.Confirmed);

    // Artefacts whose writers arrive with later tasks. When one lands, move it to Written below.
    private static readonly Dictionary<string, string> Pending = new(StringComparer.Ordinal)
    {
        ["source-map.json"] = "T074",
        ["explanations.json"] = "T171",
    };

    // ---- Samples ---------------------------------------------------------------------------------------------

    private sealed record Upstream(Uxc.Vom.Vom Vom, SpatialGraph Graph, RegionLedger Ledger, CandidateScoring Scoring);

    private static readonly Lazy<Upstream> Projectmock = new(() =>
    {
        var m = PxrDecoder.Decode(File.ReadAllBytes(Path.Combine(TestPaths.Curated("projectmock"), "source.pxr")));
        RegionLedger ledger = new();
        Uxc.Vom.Vom vom = new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(m, ledger), 1);
        SpatialGraph graph = new SpatialGraphBuilder().Build(vom);
        InferenceContext context = new(vom, graph, new RelationalGeometryBuilder().Build(vom, graph));
        GrammarRule rule = new()
        {
            Id = "text-input", Version = "0.0.1", Target = "TextInput", AppliesTo = [RuleTarget.RoundedRectangle],
            Evidence = [new() { Feature = "singleLineHeight", Weight = 0.5 }, new() { Feature = "labelAbove", Weight = 0.5 }],
            CounterEvidence = [new() { Feature = "centeredContent", Weight = 0.2 }],
            Thresholds = new() { Probable = 0.6, Confirmed = 0.8 },
        };
        return new(vom, graph, ledger, new CandidateScorer(new FeatureRegistry().RegisterGeometric()).Score([rule], context));
    });

    private static ElementId Sem(int n) => new(IdStage.Sem, n);

    private static IReadOnlyList<LayoutNode> Layout() =>
    [
        new LayoutNode
        {
            Id = new(IdStage.Lay, 1), ContainerId = Sem(1), Kind = LayoutKind.Vertical, OrderedChildren = [Sem(2), Sem(3)],
            Gaps = new(14, 0), Padding = new(10, 4, 10, 10), ResponsiveHints = new() { StackBelow = 768 },
            SourceGeometry = [new(Sem(2), new Box(11, 60, 57, 14)), new(Sem(3), new Box(10, 88, 1085, 65))],
            Confidence = new(0.82, ConfidenceState.Confirmed),
        },
    ];

    private static DesignTokenSet Tokens() => new()
    {
        Colors = [new("accent", Color.Parse("#FF6500"), 6)],
        Radii = [new("radius", 8.75, 6)],
        ControlHeights = [new("field", 65, 3)],
    };

    private static SemanticUiModel Model()
    {
        SemanticControl label = new() { Id = Sem(2), VomId = new(IdStage.Vom, 2), Type = ControlType.Label, Text = "Name", TextRecognized = true, LabelFor = Sem(3), Confidence = Sure };
        SemanticControl input = new()
        {
            Id = Sem(3), VomId = new(IdStage.Vom, 3), Type = ControlType.TextInput, Confidence = Sure, Relations = new() { HelpText = Sem(5) },
            State = new() { Flags = ControlStateFlags.Enabled },
        };
        SemanticControl button = new() { Id = Sem(4), VomId = new(IdStage.Vom, 30), Type = ControlType.Button, Text = "Create and Select", TextRecognized = true, Variant = ControlVariant.Primary, Confidence = Sure };
        SemanticControl help = new()
        {
            Id = Sem(5), VomId = new(IdStage.Vom, 24), Type = ControlType.Paragraph, Text = "Select one or more deployment environments.", Confidence = Sure,
            TextEffects = new() { Decoration = new() { Confidence = 0.7, CssReproducible = true, Underline = true } },
        };
        SemanticControl list = new()
        {
            Id = Sem(6), VomId = new(IdStage.Vom, 13), Type = ControlType.ListBox, Confidence = new(0.7, ConfidenceState.Probable),
            State = new() { SelectedOptions = ["Development", "Test"] },
        };
        SemanticContainer page = new() { Id = Sem(1), VomId = new(IdStage.Vom, 0), Type = ContainerType.Page, LayoutNodeId = new(IdStage.Lay, 1), ChildIds = [Sem(7)], Confidence = Sure };
        SemanticContainer group = new() { Id = Sem(7), Type = ContainerType.FormGroup, ChildIds = [Sem(2), Sem(3), Sem(5)], Title = Sem(2), Confidence = Sure };
        return new SemanticUiModel
        {
            Id = "model", MockupId = Header.InputDigest, Page = page,
            Controls = [label, input, button, help, list], Containers = [page, group], Layout = Layout(),
            Patterns = [new PatternGroup { Id = "pattern-1", PrototypeId = Sem(3), MemberIds = [Sem(3)], ClassificationConsistency = 1, CommonGeometry = new(1085, 65) }],
            TextContent = [new() { SemanticId = Sem(2), VomId = new(IdStage.Vom, 2), Text = "Name", RecognitionConfidence = 0.96, Style = new() { FontSize = 18, FontWeight = 600, Color = Color.Parse("#FF4800") } }],
            Accessibility = new() { LabelLinks = [new(Sem(2), Sem(3))], AriaAttributes = [new(Sem(3), AccessibilityPropertyKind.DescribedBy, "sem:00005")] },
            StyleRefs = [new(Sem(3), new(IdStage.Vom, 3))], DesignTokens = Tokens(),
            UnknownRegions = [new(new(IdStage.Vom, 40), new Box(5, 5, 3, 3), [new(IdStage.Px, 40)], "no rule reached probable")],
            OverridesApplied = [new(Sem(6), OverrideKind.ControlType, "ListBox", "reviewer")],
        };
    }

    private static RunManifest Manifest() => new()
    {
        Deterministic = true,
        Digests = new() { Config = Header.InputDigest, Fonts = Header.InputDigest, Overrides = null, Rules = Header.InputDigest },
        Inputs = new() { Mockup = Header.InputDigest, Pxr = Header.InputDigest, ScaleFactor = 1 },
        Versions = new() { Bootstrap = "5.3.8", BootstrapIcons = "1.13.1", Chrome = "153.0.8010.52", CssimgCommit = "876c7ce", Ocr = "tesseract", Traineddata = Header.InputDigest, Uxc = "0.1.0" },
        Stages = [new() { Name = "ingest", DurationMs = 12, Artefacts = ["artifacts/source.pxr"] }],
    };

    // One written sample per implemented artefact: file name, schema, bytes, and a strict reader.
    private sealed record Written(string FileName, string Schema, byte[] Bytes, Action<string> Read);

    private static Written Sample<T>(ArtifactKind<T> kind, T payload) =>
        new(kind.FileName, kind.Schema, ArtifactSerializer.Serialize(kind, Header, payload), json => ArtifactSerializer.Deserialize(kind, json));

    private static IEnumerable<Written> All()
    {
        Upstream p = Projectmock.Value;
        yield return Sample(Artifacts.Vom, VomPayload.From(p.Vom));
        yield return Sample(Artifacts.SpatialGraph, SpatialGraphPayload.From(p.Vom, p.Graph));
        yield return Sample(Artifacts.Candidates, CandidatesPayload.From(p.Scoring));
        yield return Sample(Artifacts.SemanticModel, Model());
        yield return Sample(Artifacts.Layout, Layout());
        yield return Sample(Artifacts.DesignTokens, Tokens());
        yield return Sample(Artifacts.Ledger, LedgerPayload.From(p.Ledger));
        ArtifactEnvelope<RunManifest> manifest = new() { Schema = RunManifest.SchemaId, RunId = Header.RunId, ProducedBy = Header.ProducedBy, InputDigest = Header.InputDigest, Payload = Manifest() };
        yield return new("run-manifest.json", RunManifest.SchemaId, CanonicalJson.SerializeToUtf8Bytes(manifest), json => RunManifest.Read(json));
        yield return new(ValidationReportArtifact.FileName, ValidationReportArtifact.SchemaId, ValidationReportArtifact.Serialize(Header, Report()), json => ValidationReportArtifact.Deserialize(json));
        yield return new(Uxc.Cli.Pipeline.GenerationInputs.FileName, Uxc.Cli.Pipeline.GenerationInputs.SchemaId, Inputs().Serialize(Header), json => Read(json));
    }

    private static Uxc.Cli.Pipeline.GenerationInputs Inputs() => new(
        [new(new(IdStage.Vom, 2), new Box(10, 20, 80, 14), 31, 7.5, 10.25, 1.5, 3.5, Uxc.Text.Lines.TextAlignment.Start, Color.Parse("#112233"), Color.Parse("#FFFFFF"))],
        [new(Sem(6), new(IdStage.Vom, 13), "assets/regions/sem-00006.png", new Box(100, 100, 40, 30), Uxc.Generation.Css.RasterUsage.Image, "generic region",
            [new(new Box(105, 105, 10, 10), Color.Parse("#F0F0F0"))])],
        [Sem(7)],
        [new(Sem(5), "search", "F52A", 16, 0.5, -1, Color.Parse("#000000"))]);

    private static Uxc.Cli.Pipeline.GenerationInputs Read(string json) =>
        CanonicalJson.ReadArtifact<Uxc.Cli.Pipeline.GenerationInputs>(json, Uxc.Cli.Pipeline.GenerationInputs.SchemaId).Payload;

    private static ValidationReport Report() => new()
    {
        Breakpoint = "source", SourcePxr = "artifacts/source.pxr", RenderPxr = "artifacts/render/page-at-source-width.pxr",
        Components = new(0.006, 0.011, 0.008, 0.004, 0.021, 0, 0.002), Weights = new(0.30, 0.15, 0.15, 0.10, 0.10, 0.15, 0.05),
        Error = 0.0069, VisualSimilarity = 0.9931, Threshold = 0.99, Passed = false, Validated = true,
        HardGateFailures = [new(new(IdStage.Vom, 7), Uxc.Primitives.Shapes.PrimitiveType.IconRegion, new Box(40, 12, 16, 16))],
        Iterations = [new(0, 0.9874, []), new(1, 0.9931, ["diff:00003→sem:00042.padding.left"])],
        UnresolvedDifferences =
        [
            new() { Id = new(IdStage.Diff, 3), Category = DifferenceCategory.Position, Region = new Box(10, 10, 60, 30), Magnitude = 0.06, SourceValue = "x=10 y=10", GeneratedValue = "x=14 y=10",
                    SourceVomId = new(IdStage.Vom, 3), RenderVomId = new(IdStage.Vom, 4), CorrectionTarget = new(Sem(3), "margin.left"), Resolved = false },
        ],
        EnvironmentDrift = [new("chrome", "153.0.8010.52", "153.0.8010.60")],
        TextEffectFallbacks = [new(Sem(4), "glow", "blur radius not representable")],
        Disclaimer = ValidationReport.DisclaimerText,
    };

    public static TheoryData<string> WrittenFiles() => [.. All().Select(w => w.FileName)];

    private static Written Find(string fileName) => All().Single(w => w.FileName == fileName);

    // ---- The contract table ----------------------------------------------------------------------------------

    [GeneratedRegex(@"^\|\s*`(?<file>[a-z-]+\.json)`\s*\|\s*`(?<schema>uxc/[a-z-]+@[0-9]+)`\s*\|", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ContractRow();

    private static Dictionary<string, string> ContractTable() =>
        ContractRow().Matches(File.ReadAllText(Path.Combine(Contracts, "run-artifacts.md")))
            .ToDictionary(m => m.Groups["file"].Value, m => m.Groups["schema"].Value, StringComparer.Ordinal);

    [Fact]
    public void Every_contract_artifact_is_written_with_its_schema_id_or_is_pending_a_named_task()
    {
        Dictionary<string, string> table = ContractTable();
        Dictionary<string, string> written = All().ToDictionary(w => w.FileName, w => w.Schema, StringComparer.Ordinal);

        Assert.Equal(12, table.Count);   // §2 lists twelve artefacts
        foreach ((string file, string schema) in table.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (written.TryGetValue(file, out string? ours))
            {
                Assert.Equal(schema, ours);
            }
            else
            {
                Assert.True(Pending.ContainsKey(file), $"{file} ({schema}) has no writer and is not listed as pending");
            }
        }

        Assert.Empty(written.Keys.Except(table.Keys));          // nothing written outside the contract
        Assert.Empty(Pending.Keys.Intersect(written.Keys));     // a pending artefact that is now written must leave the list
        Assert.Empty(Pending.Keys.Except(table.Keys));
    }

    // ---- Round trip ------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(WrittenFiles))]
    public void Every_artifact_round_trips_byte_for_byte(string fileName)
    {
        Written w = Find(fileName);
        string json = Encoding.UTF8.GetString(w.Bytes);

        w.Read(json);   // strict read succeeds

        JsonNode reread = JsonNode.Parse(json)!;
        Assert.Equal(w.Schema, reread["schema"]!.GetValue<string>());
        Assert.Equal(json, Rewrite(w, json));
    }

    // Read with the artefact's own reader, then write again with the same writer.
    private static string Rewrite(Written w, string json) => w.FileName switch
    {
        "vom.json" => Again(Artifacts.Vom, json),
        "spatial-graph.json" => Again(Artifacts.SpatialGraph, json),
        "candidates.json" => Again(Artifacts.Candidates, json),
        "semantic-model.json" => Again(Artifacts.SemanticModel, json),
        "layout.json" => Again(Artifacts.Layout, json),
        "design-tokens.json" => Again(Artifacts.DesignTokens, json),
        "ledger.json" => Again(Artifacts.Ledger, json),
        "run-manifest.json" => CanonicalJson.Serialize(RunManifest.Read(json)),
        "validation-report.json" => Encoding.UTF8.GetString(ValidationReportArtifact.Serialize(Header, ValidationReportArtifact.Deserialize(json).Payload)),
        "generation-inputs.json" => Encoding.UTF8.GetString(Read(json).Serialize(Header)),
        _ => throw new InvalidOperationException(w.FileName),
    };

    private static string Again<T>(ArtifactKind<T> kind, string json) =>
        Encoding.UTF8.GetString(ArtifactSerializer.Serialize(kind, Header, ArtifactSerializer.Deserialize(kind, json).Payload));

    // ---- Encoding rules (§1) ---------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(WrittenFiles))]
    public void Every_artifact_follows_the_common_encoding_rules(string fileName)
    {
        byte[] bytes = Find(fileName).Bytes;
        string json = Encoding.UTF8.GetString(bytes);

        Assert.False(bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()), "no BOM");
        Assert.DoesNotContain("\r", json, StringComparison.Ordinal);
        Assert.EndsWith("\n", json, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"[0-9][eE][+-]?[0-9]", NumbersOnly(json));   // no exponent notation
        AssertSorted(JsonNode.Parse(json)!, "$");
        JsonObject envelope = JsonNode.Parse(json)!.AsObject();
        Assert.Equal(["inputDigest", "payload", "producedBy", "runId", "schema"], envelope.Select(p => p.Key));
    }

    private static string NumbersOnly(string json) => Regex.Replace(json, "\"(?:[^\"\\\\]|\\\\.)*\"", "\"\"");

    private static void AssertSorted(JsonNode node, string path)
    {
        switch (node)
        {
            case JsonObject o:
                string[] keys = [.. o.Select(p => p.Key)];
                Assert.True(keys.SequenceEqual(keys.Order(StringComparer.Ordinal)), $"keys at {path} are not ordinal-sorted: {string.Join(", ", keys)}");
                foreach ((string key, JsonNode? child) in o)
                {
                    if (child is not null)
                    {
                        AssertSorted(child, $"{path}.{key}");
                    }
                }

                break;
            case JsonArray a:
                for (int i = 0; i < a.Count; i++)
                {
                    if (a[i] is JsonNode child)
                    {
                        AssertSorted(child, $"{path}[{i}]");
                    }
                }

                break;
        }
    }

    // ---- Unknown fields are refused --------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(WrittenFiles))]
    public void Unknown_fields_are_refused_in_the_envelope_and_in_the_payload(string fileName)
    {
        Written w = Find(fileName);
        string json = Encoding.UTF8.GetString(w.Bytes);

        JsonObject envelope = JsonNode.Parse(json)!.AsObject();
        envelope["schemaVersion"] = 2;
        Assert.Throws<CanonicalJsonException>(() => w.Read(envelope.ToJsonString()));

        JsonObject withPayloadExtra = JsonNode.Parse(json)!.AsObject();
        FirstObject(withPayloadExtra["payload"]!)["colour"] = "red";
        Assert.Throws<CanonicalJsonException>(() => w.Read(withPayloadExtra.ToJsonString()));
    }

    [Theory]
    [MemberData(nameof(WrittenFiles))]
    public void Another_artifacts_schema_is_refused(string fileName)
    {
        Written w = Find(fileName);
        JsonObject envelope = JsonNode.Parse(Encoding.UTF8.GetString(w.Bytes))!.AsObject();

        envelope["schema"] = w.Schema.Replace("@1", "@2", StringComparison.Ordinal);
        Assert.Throws<CanonicalJsonException>(() => w.Read(envelope.ToJsonString()));
    }

    // The payload itself, or the first object of a payload array.
    private static JsonObject FirstObject(JsonNode payload) => payload switch
    {
        JsonObject o => o,
        JsonArray a => a[0]!.AsObject(),
        _ => throw new InvalidOperationException("payload must be an object or an array of objects"),
    };

    // ---- semantic-model.json carries no HTML or Bootstrap vocabulary ------------------------------------------

    [GeneratedRegex(@"(?<![A-Za-z0-9-])btn(?![A-Za-z0-9])|form-control|form-label|(?<![A-Za-z0-9-])col-|<\s*/?\s*[a-z][a-z0-9]*[\s>/]|\b(class|className|bootstrap|html|css)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FrameworkVocabulary();

    [Fact]
    public void The_semantic_model_contains_no_html_tag_names_or_bootstrap_classes()
    {
        JsonNode model = JsonNode.Parse(Encoding.UTF8.GetString(Find("semantic-model.json").Bytes))!["payload"]!;
        List<string> found = [];
        Walk(model, "$", found);

        Assert.True(found.Count == 0, "framework vocabulary in semantic-model.json: " + string.Join("; ", found));
    }

    // Keys and string values. Recognised text is content, not vocabulary, so the text fields are skipped.
    private static void Walk(JsonNode node, string path, List<string> found)
    {
        switch (node)
        {
            case JsonObject o:
                foreach ((string key, JsonNode? child) in o)
                {
                    if (FrameworkVocabulary().IsMatch(key))
                    {
                        found.Add($"key {path}.{key}");
                    }

                    if (child is not null && key is not ("text" or "selectedOptions" or "selectedValue"))
                    {
                        Walk(child, $"{path}.{key}", found);
                    }
                }

                break;
            case JsonArray a:
                for (int i = 0; i < a.Count; i++)
                {
                    if (a[i] is JsonNode child)
                    {
                        Walk(child, $"{path}[{i}]", found);
                    }
                }

                break;
            case JsonValue v when v.GetValueKind() == JsonValueKind.String && FrameworkVocabulary().IsMatch(v.GetValue<string>()):
                found.Add($"{path} = \"{v.GetValue<string>()}\"");
                break;
        }
    }

    [Theory]
    [InlineData("btn-primary", true)]
    [InlineData("form-control", true)]
    [InlineData("col-md-6", true)]
    [InlineData("<label>", true)]
    [InlineData("cssClass", false)]   // not a word on its own
    [InlineData("className", true)]
    [InlineData("TextInput", false)]
    [InlineData("row", false)]        // a data-model field name (gaps.row), not a class
    [InlineData("FlexGroup", false)]
    [InlineData("cssReproducible", false)]
    public void The_vocabulary_check_flags_framework_terms(string text, bool flagged)
    {
        Assert.Equal(flagged, FrameworkVocabulary().IsMatch(text));
    }

    // ---- The published rule schema is the spec contract --------------------------------------------------------

    [Fact]
    public void The_rule_schema_is_byte_identical_to_the_spec_contract()
    {
        byte[] published = File.ReadAllBytes(Path.Combine(TestPaths.RepositoryRoot, "rules", "grammar-rule.schema.json"));
        byte[] contract = File.ReadAllBytes(Path.Combine(Contracts, "grammar-rule.schema.json"));

        Assert.True(published.AsSpan().SequenceEqual(contract),
            "rules/grammar-rule.schema.json differs from specs/001-pxr-ux-to-html/contracts/grammar-rule.schema.json; change the contract first, then copy it");
    }
}
