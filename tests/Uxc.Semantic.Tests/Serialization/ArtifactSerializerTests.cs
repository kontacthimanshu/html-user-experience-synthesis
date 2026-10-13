using System.Text;
using System.Text.Json;
using Cssimg.Pxr;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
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
using Uxc.Vom;

namespace Uxc.Semantic.Tests.Serialization;

// Artefact writers and readers (tasks.md T046; contracts/run-artifacts.md §1–§2). The upstream artefacts come from the
// curated projectmock (review.status "draft", so provisional): its real VOM, spatial graph, ledger and candidates.
public sealed class ArtifactSerializerTests : IDisposable
{
    private static readonly ArtifactHeader Header = new("r-7f3a", "uxc 0.1.0", "sha256:" + new string('a', 64));

    private static readonly Confidence Sure = new(0.9, ConfidenceState.Confirmed);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "uxc-artifacts-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private sealed record Pipeline(Uxc.Vom.Vom Vom, SpatialGraph Graph, RegionLedger Ledger, CandidateScoring Scoring);

    private static Pipeline Run()
    {
        var m = PxrDecoder.Decode(File.ReadAllBytes(Path.Combine(TestPaths.Curated("projectmock"), "source.pxr")));
        RegionLedger ledger = new();
        Uxc.Vom.Vom vom = new VomBuilder().Build(new PrimitiveDetector(new SegmentationConfig()).Detect(m, ledger), 1);
        SpatialGraph graph = new SpatialGraphBuilder().Build(vom);
        InferenceContext context = new(vom, graph, new RelationalGeometryBuilder().Build(vom, graph));
        GrammarRule input = new()
        {
            Id = "text-input", Version = "0.0.1", Target = "TextInput",
            AppliesTo = [RuleTarget.Rectangle, RuleTarget.RoundedRectangle],
            Evidence = [new() { Feature = "singleLineHeight", Weight = 0.3 }, new() { Feature = "labelAbove", Weight = 0.4 }, new() { Feature = "visibleBoundary", Weight = 0.3 }],
            CounterEvidence = [new() { Feature = "centeredContent", Weight = 0.2 }],
            Thresholds = new() { Probable = 0.6, Confirmed = 0.8 },
        };
        GrammarRule button = input with
        {
            Id = "button", Target = "Button",
            Evidence = [new() { Feature = "centeredContent", Weight = 0.5 }, new() { Feature = "fillContrastToParent", Weight = 0.5 }],
            CounterEvidence = [new() { Feature = "labelAbove", Weight = 0.3 }],
        };
        CandidateScoring scoring = new CandidateScorer(new FeatureRegistry().RegisterGeometric()).Score([input, button], context);
        return new(vom, graph, ledger, scoring);
    }

    private static readonly Lazy<Pipeline> Projectmock = new(Run);

    private static SemanticUiModel Model()
    {
        ElementId Sem(int n) => new(IdStage.Sem, n);
        SemanticControl label = new() { Id = Sem(2), VomId = new(IdStage.Vom, 2), Type = ControlType.Label, Text = "Name", TextRecognized = true, LabelFor = Sem(3), Confidence = Sure };
        SemanticControl input = new()
        {
            Id = Sem(3), VomId = new(IdStage.Vom, 3), Type = ControlType.TextInput, Confidence = Sure,
            State = new() { Flags = ControlStateFlags.Focused | ControlStateFlags.Enabled },
            TextEffects = new() { Uppercase = new() { Confidence = 0.8, CssReproducible = true } },
        };
        SemanticControl tag = new() { Id = Sem(4), VomId = new(IdStage.Vom, 4), Type = ControlType.Tag, Text = "New", Confidence = Sure, Variant = null };
        SemanticContainer page = new() { Id = Sem(1), Type = ContainerType.Page, ChildIds = [Sem(2), Sem(3), Sem(4)], SourceGeometry = new Box(0, 0, 1099, 913), Confidence = Sure };
        return new SemanticUiModel
        {
            Id = "model", MockupId = Header.InputDigest, Page = page, Controls = [label, input, tag], Containers = [page],
            Layout = Layout(),
            Accessibility = new() { LabelLinks = [new(Sem(2), Sem(3))], AriaAttributes = [new(Sem(4), AccessibilityPropertyKind.Hidden, "true")] },
            StyleRefs = [new(Sem(3), new(IdStage.Vom, 3))],
            DesignTokens = Tokens(),
            UnknownRegions = [new(new(IdStage.Vom, 9), new Box(5, 5, 3, 3), [new(IdStage.Px, 9)], "no rule reached probable")],
        };
    }

    private static IReadOnlyList<LayoutNode> Layout() =>
    [
        new LayoutNode
        {
            Id = new(IdStage.Lay, 1), ContainerId = new(IdStage.Sem, 1), Kind = LayoutKind.Grid, Grid = new(2, 2, [534, 533]),
            OrderedChildren = [new(IdStage.Sem, 2), new(IdStage.Sem, 3)], Gaps = new(25.015625, 19), Padding = new(10, 4, 1, 10.5),
            ResponsiveHints = new() { StackBelow = 768, Spans = [new(768, 6)] },
            Realisation = new(LayoutRealisationKind.TwelveColumns, [6, 6], "2 columns fit the 12-column grid within ±1 px: spans 6 6"),
            SourceGeometry = [new(new(IdStage.Sem, 2), new Box(11, 60, 57, 14, new SubPixel(0.25, 0, -0.5, 0)))],
            Confidence = new(0.75, ConfidenceState.Probable),
        },
    ];

    private static DesignTokenSet Tokens() => new()
    {
        Colors = [new("orange", Color.Parse("#FF6500"), 7)],
        Radii = [new("radius", 8.75, 6)],
        Shadows = [new("raised", new ShadowValue(0, 1, 3, 0, Color.Parse("#00000040")), 3)],
        FontWeights = [new("bold", 700, 4)],
    };

    // Write → read → write must reproduce the bytes exactly.
    private static byte[] RoundTrip<T>(ArtifactKind<T> kind, T payload)
    {
        byte[] first = ArtifactSerializer.Serialize(kind, Header, payload);
        ArtifactEnvelope<T> read = ArtifactSerializer.Deserialize(kind, Encoding.UTF8.GetString(first));
        Assert.Equal((kind.Schema, Header.RunId, Header.ProducedBy, Header.InputDigest), (read.Schema, read.RunId, read.ProducedBy, read.InputDigest));
        Assert.Equal(Encoding.UTF8.GetString(first), Encoding.UTF8.GetString(ArtifactSerializer.Serialize(kind, Header, read.Payload)));
        return first;
    }

    [Fact]
    public void Every_artifact_round_trips_byte_for_byte()
    {
        Pipeline p = Projectmock.Value;

        RoundTrip(Artifacts.Vom, VomPayload.From(p.Vom));
        RoundTrip(Artifacts.SpatialGraph, SpatialGraphPayload.From(p.Vom, p.Graph));
        RoundTrip(Artifacts.Candidates, CandidatesPayload.From(p.Scoring));
        RoundTrip(Artifacts.Ledger, LedgerPayload.From(p.Ledger));
        RoundTrip(Artifacts.SemanticModel, Model());
        RoundTrip(Artifacts.Layout, Layout());
        RoundTrip(Artifacts.DesignTokens, Tokens());
        RoundTrip(Artifacts.DesignTokens, DesignTokenSet.Empty);
    }

    [Fact]
    public void Read_payloads_keep_their_values()
    {
        Pipeline p = Projectmock.Value;

        VomPayload vom = ArtifactSerializer.Deserialize(Artifacts.Vom, Encoding.UTF8.GetString(ArtifactSerializer.Serialize(Artifacts.Vom, Header, VomPayload.From(p.Vom)))).Payload;
        Assert.Equal((1099, 913, 1.0), (vom.Width, vom.Height, vom.ScaleFactor));
        Assert.Equal(p.Vom.Elements.Select(e => (e.Id, e.Bounds, e.Fill, e.Radius, e.ParentId)), vom.Elements.Select(e => (e.Id, e.Bounds, e.Fill, e.Radius, e.ParentId)));
        Assert.Equal(p.Vom.Elements.Select(e => e.Border?.Widths), vom.Elements.Select(e => e.Border?.Widths));

        CandidatesPayload candidates = ArtifactSerializer.Deserialize(Artifacts.Candidates, Encoding.UTF8.GetString(ArtifactSerializer.Serialize(Artifacts.Candidates, Header, CandidatesPayload.From(p.Scoring)))).Payload;
        ElementScoring scored = p.Scoring.Elements.First(e => e.Candidates.Count > 0);
        SemanticCandidate original = scored.Candidates[0], back = candidates.ByElement[scored.ElementId][0];
        Assert.Equal((original.RuleId, original.Confidence, original.Interactive), (back.RuleId, back.Confidence, back.Interactive));
        Assert.Equal(original.Evidence.Select(e => (e.Feature, e.Weight, e.Detail, e.IsCounterEvidence)), back.Evidence.Select(e => (e.Feature, e.Weight, e.Detail, e.IsCounterEvidence)));

        SemanticUiModel model = ArtifactSerializer.Deserialize(Artifacts.SemanticModel, Encoding.UTF8.GetString(ArtifactSerializer.Serialize(Artifacts.SemanticModel, Header, Model()))).Payload;
        Assert.Empty(model.Problems());
        Assert.False(model.Controls.Single(c => c.Type == ControlType.Tag).Interactive);
        Assert.Equal(ControlStateFlags.Focused | ControlStateFlags.Enabled, model.Controls[1].State.Flags);
        Assert.Equal(Color.Parse("#00000040"), model.DesignTokens!.Shadows[0].Value.Color);
    }

    [Fact]
    public void The_wire_format_follows_the_common_encoding_rules()
    {
        byte[] bytes = ArtifactSerializer.Serialize(Artifacts.Layout, Header, Layout());
        string text = Encoding.UTF8.GetString(bytes);

        Assert.False(bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()));
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
        Assert.EndsWith("}\n", text, StringComparison.Ordinal);
        Assert.StartsWith("{\n  \"inputDigest\": ", text, StringComparison.Ordinal);   // sorted keys, 2-space indent

        using JsonDocument doc = JsonDocument.Parse(text);
        JsonElement node = doc.RootElement.GetProperty("payload")[0];
        Assert.Equal("uxc/layout@1", doc.RootElement.GetProperty("schema").GetString());
        Assert.Equal("lay:00001", node.GetProperty("id").GetString());
        Assert.Equal("Grid", node.GetProperty("kind").GetString());
        Assert.Equal("25.015625", node.GetProperty("gaps").GetProperty("row").GetRawText());     // geometry: exact 1/64
        Assert.Equal("0.75", node.GetProperty("confidence").GetProperty("score").GetRawText());   // score: 4 decimals
        JsonElement box = node.GetProperty("sourceGeometry")[0].GetProperty("box");
        Assert.Equal(["height", "subPixel", "width", "x", "y"], box.EnumerateObject().Select(p => p.Name));   // no derived edges
        Assert.Equal("-0.5", box.GetProperty("subPixel").GetProperty("dw").GetRawText());
    }

    [Fact]
    public void Ids_colours_and_upstream_geometry_are_written_canonically()
    {
        string vom = Encoding.UTF8.GetString(ArtifactSerializer.Serialize(Artifacts.Vom, Header, VomPayload.From(Projectmock.Value.Vom)));
        using JsonDocument doc = JsonDocument.Parse(vom);
        JsonElement input = doc.RootElement.GetProperty("payload").GetProperty("elements").EnumerateArray()
            .First(e => e.TryGetProperty("border", out JsonElement b) && b.ValueKind == JsonValueKind.Object);

        Assert.Matches("^vom:[0-9]{5}$", input.GetProperty("id").GetString());
        Assert.Equal("#FF6500", input.GetProperty("border").GetProperty("color").GetString());
        Assert.Equal("8.75", input.GetProperty("radius").GetProperty("topLeft").GetRawText());
        Assert.False(input.GetProperty("radius").TryGetProperty("all", out _));                 // derived, not stored
        Assert.False(input.GetProperty("bounds").TryGetProperty("right", out _));
    }

    [Fact]
    public void Source_generated_and_reflection_serialisation_produce_the_same_bytes()
    {
        ArtifactEnvelope<SemanticUiModel> envelope = new() { Schema = "uxc/semantic-model@1", RunId = Header.RunId, ProducedBy = Header.ProducedBy, InputDigest = Header.InputDigest, Payload = Model() };

        Assert.Equal(CanonicalJson.Serialize(envelope), Encoding.UTF8.GetString(ArtifactSerializer.Serialize(Artifacts.SemanticModel, Header, Model())));
    }

    [Fact]
    public void Two_independent_runs_write_identical_bytes()
    {
        Pipeline a = Run(), b = Run();

        Assert.Equal(ArtifactSerializer.Serialize(Artifacts.Vom, Header, VomPayload.From(a.Vom)), ArtifactSerializer.Serialize(Artifacts.Vom, Header, VomPayload.From(b.Vom)));
        Assert.Equal(ArtifactSerializer.Serialize(Artifacts.SpatialGraph, Header, SpatialGraphPayload.From(a.Vom, a.Graph)), ArtifactSerializer.Serialize(Artifacts.SpatialGraph, Header, SpatialGraphPayload.From(b.Vom, b.Graph)));
        Assert.Equal(ArtifactSerializer.Serialize(Artifacts.Candidates, Header, CandidatesPayload.From(a.Scoring)), ArtifactSerializer.Serialize(Artifacts.Candidates, Header, CandidatesPayload.From(b.Scoring)));
        Assert.Equal(ArtifactSerializer.Serialize(Artifacts.Ledger, Header, LedgerPayload.From(a.Ledger)), ArtifactSerializer.Serialize(Artifacts.Ledger, Header, LedgerPayload.From(b.Ledger)));
    }

    [Fact]
    public void Files_are_written_under_their_contract_names_and_read_back()
    {
        string path = ArtifactSerializer.WriteFile(Artifacts.DesignTokens, _dir, Header, Tokens());

        Assert.Equal(Path.Combine(_dir, "design-tokens.json"), path);
        Assert.Equal(7, ArtifactSerializer.ReadFile(Artifacts.DesignTokens, _dir).Payload.Colors[0].UsageCount);
        Assert.Equal(
            ["candidates.json", "design-tokens.json", "layout.json", "ledger.json", "semantic-model.json", "spatial-graph.json", "vom.json"],
            new[] { Artifacts.Vom.FileName, Artifacts.SpatialGraph.FileName, Artifacts.Candidates.FileName, Artifacts.SemanticModel.FileName, Artifacts.Layout.FileName, Artifacts.DesignTokens.FileName, Artifacts.Ledger.FileName }.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Readers_refuse_another_schema_unknown_members_and_malformed_values()
    {
        string tokens = Encoding.UTF8.GetString(ArtifactSerializer.Serialize(Artifacts.DesignTokens, Header, Tokens()));

        Assert.Throws<CanonicalJsonException>(() => ArtifactSerializer.Deserialize(Artifacts.Layout, tokens));
        Assert.Throws<CanonicalJsonException>(() => ArtifactSerializer.Deserialize(Artifacts.DesignTokens, tokens.Replace("\"radii\"", "\"colour\": 1,\n    \"radii\"", StringComparison.Ordinal)));
        Assert.Throws<CanonicalJsonException>(() => ArtifactSerializer.Deserialize(Artifacts.DesignTokens, tokens.Replace("#FF6500", "#ff6500", StringComparison.Ordinal)));
        Assert.Throws<CanonicalJsonException>(() => ArtifactSerializer.Deserialize(Artifacts.DesignTokens, tokens.Replace("\"usageCount\": 7", "\"usageCount\": 2", StringComparison.Ordinal)));

        string layout = Encoding.UTF8.GetString(ArtifactSerializer.Serialize(Artifacts.Layout, Header, Layout()));
        Assert.Throws<CanonicalJsonException>(() => ArtifactSerializer.Deserialize(Artifacts.Layout, layout.Replace("lay:00001", "lay:1", StringComparison.Ordinal)));
        Assert.Throws<CanonicalJsonException>(() => ArtifactSerializer.Deserialize(Artifacts.Layout, layout.Replace("\"width\": 57", "\"width\": 57,\n      \"right\": 68", StringComparison.Ordinal)));
    }

    [Fact]
    public void Writers_refuse_a_malformed_header()
    {
        Assert.Throws<ArgumentException>(() => ArtifactSerializer.Serialize(Artifacts.DesignTokens, Header with { InputDigest = "sha256:XYZ" }, Tokens()));
        Assert.Throws<ArgumentException>(() => ArtifactSerializer.Serialize(Artifacts.DesignTokens, Header with { RunId = " " }, Tokens()));
    }

    [Fact]
    public void The_ledger_payload_counts_current_dispositions_and_reports_completeness()
    {
        RegionLedger ledger = new();
        ElementId a = new(IdStage.Px, 1), b = new(IdStage.Px, 2), c = new(IdStage.Px, 3);
        foreach (ElementId id in new[] { a, b, c })
        {
            ledger.Register(id);
        }

        ledger.Recognize(a, new(IdStage.Vom, 1), "vom");
        ledger.Recognize(b, new(IdStage.Vom, 2), "vom");
        ledger.SuppressBackground(c, "page background", "primitives");
        LedgerPayload open = LedgerPayload.From(ledger);
        ledger.Classify(a, new(IdStage.Sem, 1), "semantic");
        ledger.PreserveGeneric(b, new(IdStage.Sem, 2), "semantic");
        LedgerPayload done = LedgerPayload.From(ledger);

        Assert.False(open.Complete);
        Assert.Equal(new LedgerCounts(2, 0, 0, 1, 0), open.Counts);
        Assert.True(done.Complete);
        Assert.Equal(new LedgerCounts(0, 0, 1, 1, 1), done.Counts);
        Assert.Equal([a, b, c], done.Regions.Select(r => r.RegionId));
        string json = Encoding.UTF8.GetString(RoundTrip(Artifacts.Ledger, done));
        Assert.DoesNotContain("\"targetId\": null", json, StringComparison.Ordinal);
    }

    [Fact]
    public void A_split_region_shows_the_region_it_was_cut_from_alongside_its_final_disposition()
    {
        RegionLedger ledger = new();
        ElementId page = new(IdStage.Px, 0), panel = new(IdStage.Px, 7);
        ledger.Register(page);
        ledger.Split(panel, page, "nested equal-fill structure told apart by a shadow", "primitives");
        ledger.SuppressBackground(page, "page background", "primitives");
        ledger.SuppressBackground(panel, "container background", "primitives");

        LedgerPayload payload = LedgerPayload.From(ledger);
        LedgerRegion row = payload.Regions.Single(r => r.RegionId == panel);

        Assert.Equal((Disposition.SuppressedBackground, page, "nested equal-fill structure told apart by a shadow"), (row.Disposition, row.SplitFrom!.Value, row.SplitReason));
        Assert.Null(payload.Regions.Single(r => r.RegionId == page).SplitFrom);
        Assert.True(payload.Complete);
        string json = Encoding.UTF8.GetString(RoundTrip(Artifacts.Ledger, payload));
        Assert.Contains("\"splitFrom\": \"px:00000\"", json, StringComparison.Ordinal);
        Assert.Equal(1, CountOf(json, "splitFrom"));
    }

    private static int CountOf(string text, string word) => (text.Length - text.Replace(word, string.Empty, StringComparison.Ordinal).Length) / word.Length;
}
