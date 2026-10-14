using Uxc.Containers.Model;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Grammar.Features;
using Uxc.Grammar.Patterns;
using Uxc.Grammar.Scoring;
using Uxc.Layout;
using Uxc.Primitives.Shapes;
using Uxc.Semantic.Containers;
using Uxc.Semantic.Forms;
using Uxc.Semantic.Layout;
using Uxc.Semantic.Model;
using Uxc.Semantic.Text;
using Uxc.Semantic.Tokens;
using Uxc.Text.Fonts;
using Uxc.Text.Lines;
using Uxc.Text.Ocr;
using Uxc.Vom;
using LineAlignment = Uxc.Text.Lines.TextAlignment;

namespace Uxc.Semantic;

/// <summary>What the semantic stage reads: the VOM with its spatial context, the rule scoring, and recognised text.</summary>
/// <param name="MockupId">The input digest, recorded as the model's <c>mockupId</c>.</param>
/// <param name="Context">The VOM, spatial graph and relational geometry the rules were scored on.</param>
/// <param name="Scoring">The candidate scoring of every VOM element.</param>
/// <param name="Ocr">The OCR stage's result; <see langword="null"/> when nothing was recognised (every text kept as raster).</param>
/// <param name="Text">The measured text lines, for text colour and alignment; optional.</param>
/// <param name="Layout">The inferred layout (<see cref="LayoutInferrer"/>); optional.</param>
/// <param name="States">The grounded states of the classified elements (<see cref="StateEvaluator"/>); optional.</param>
/// <param name="Fonts">Font inference over the bundled fonts (tasks.md T161); without it text styles carry no family.</param>
/// <param name="Patterns">The pattern groups (<see cref="PatternGroupDetector"/>, T165); none without them.</param>
public sealed record SemanticInputs(
    string MockupId, InferenceContext Context, CandidateScoring Scoring, OcrResult? Ocr = null, TextLayout? Text = null, LayoutTree? Layout = null,
    StateEvaluation? States = null, ContainerHierarchy? Containers = null, FontMatcher? Fonts = null, IReadOnlyList<DetectedPattern>? Patterns = null);

/// <summary>
/// Builds the US1 Semantic UI Model (data-model §8–§9; tasks.md T068) from the scored VOM.
/// </summary>
/// <remarks>
/// <para>
/// <b>One semantic element per VOM element</b>, with the same ordinal (<c>vom:00012</c> → <c>sem:00012</c>), so every
/// model element traces to its source and ids are deterministic. The VOM root is the <see cref="ContainerType.Page"/>.
/// </para>
/// <para>
/// <b>Classification.</b> An element whose winner is <see cref="ConfidenceState.Confirmed"/> becomes a specialised
/// <see cref="SemanticControl"/> (or container) of the winner's type, and its regions are ledgered
/// <see cref="Disposition.Classified"/>. Everything else is preserved generically (FR-110–FR-113): an element with
/// semantic children as an <see cref="ContainerType.Unknown"/> container, a leaf as an <see cref="ControlType.Unknown"/>
/// control, each listed among the unknown regions with the reason (the probable or ambiguous hint, or no candidate),
/// and its regions ledgered <see cref="Disposition.GenericPreserved"/>. Probable is not enough to specialise: it means
/// generic output with a semantic hint (research R-007).
/// </para>
/// <para>
/// <b>Text.</b> A control's text is its own line, or the lines drawn inside it (a button's caption, an input's value).
/// Lines inside a specialised control belong to it: they get no semantic element of their own, and their regions are
/// classified to the control. Anything drawn inside a text line (the specks of a period that sub-pixel rendering split
/// off) is part of that text and goes wherever the line goes. Text is attached only when every line was accepted by OCR; otherwise the text is kept as
/// a raster and the control is flagged <c>textRecognized = false</c> (FR-095). Every text line gets a
/// <see cref="TextContent"/> entry with its recognition confidence, colour and alignment.
/// </para>
/// <para>
/// <b>Interactivity</b> follows the type (<see cref="SemanticTypeFacts.DefaultInteractive"/>; FR-212).
/// </para>
/// <para>
/// <b>Labels (baseline <c>labelFor</c>).</b> A Label is linked to a text-entry control when it lies directly above it
/// (gap at most <see cref="LabelGapFactor"/> × the label's height, left edges within the alignment tolerance) or directly
/// left of it (same gap, vertical centre within the control's height), and no heading-ranked text or other text-entry
/// control lies between them. Pairs are taken nearest first, one label per control and one control per label. A Label
/// without a link stays plain text (FR-215). US4's form-structure inference replaces this association.
/// </para>
/// <para>
/// The stage ends with <see cref="RegionLedger.AssertComplete"/>: every region has been accounted for.
/// </para>
/// </remarks>
public sealed class SemanticModelBuilder
{
    /// <summary>The ledger stage name.</summary>
    public const string Stage = "semantic";

    /// <summary>The largest gap between a label and its control, as a multiple of the label's height.</summary>
    public const double LabelGapFactor = FormStructureInferrer.LabelGapFactor;

    /// <summary>The control types a label can name in US1: the text-entry family.</summary>
    public static IReadOnlySet<ControlType> Labellable => FormStructureInferrer.Labellable;

    /// <summary>Builds the model and ledgers every region's final disposition.</summary>
    public SemanticUiModel Build(SemanticInputs inputs, RegionLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentException.ThrowIfNullOrWhiteSpace(inputs.MockupId);

        Uxc.Vom.Vom vom = inputs.Context.Vom;
        Dictionary<ElementId, Kind> kinds = Classify(vom, inputs.Scoring);
        Dictionary<ElementId, ElementId> owner = TextOwners(vom, kinds);
        Dictionary<ElementId, MaskedValue> masks = Masks(vom, kinds, inputs.Context, owner);
        Dictionary<ElementId, ScrollTrack> tracks = Tracks(vom, kinds, inputs.Context);

        // Which semantic elements exist: every VOM element except text lines owned by a specialised control.
        Dictionary<ElementId, ElementId> semOf = vom.Elements.Where(e => !owner.ContainsKey(e.Id)).ToDictionary(e => e.Id, e => Sem(e.Id));
        foreach ((ElementId text, ElementId control) in owner)
        {
            semOf[text] = semOf[control];
        }

        // The semantic parent: the nearest VOM ancestor that is a semantic container.
        HashSet<ElementId> parents = [.. vom.Elements.Where(c => c.ParentId is not null && !owner.ContainsKey(c.Id)).Select(c => c.ParentId!.Value)];
        // A container: the page, a container-typed element, an element holding others that is no control, or an element the
        // container hierarchy (T114) made a node of a container type.
        ContainerNode? NodeOf(VomElement e) => inputs.Containers?.NodeOf(e.Id);

        // A container's active item is the semantic element of its VOM item: the control that owns it, when it is a text line.
        ContainerState Resolve(ContainerState state) => state.ActiveItem is ElementId a && semOf.TryGetValue(a.WithStage(IdStage.Vom), out ElementId item)
            ? state with { ActiveItem = item }
            : state with { ActiveItem = null };
        bool IsContainer(VomElement e) => e.Id == vom.Root.Id || kinds[e.Id].Container is not null
            || (kinds[e.Id].Control is null && parents.Contains(e.Id))
            || (kinds[e.Id].Control is null && NodeOf(e) is ContainerNode n && ContainerMapper.TypeOf(n) is not null);
        HashSet<ElementId> containerIds = [.. vom.Elements.Where(IsContainer).Select(e => e.Id)];
        Dictionary<ElementId, List<VomElement>> children = [];
        foreach (VomElement e in vom.Elements.Where(e => e.Id != vom.Root.Id && !owner.ContainsKey(e.Id)))
        {
            ElementId parent = e.ParentId ?? vom.Root.Id;
            while (!containerIds.Contains(parent))
            {
                parent = vom[parent].ParentId ?? vom.Root.Id;
            }

            (children.TryGetValue(parent, out List<VomElement>? list) ? list : children[parent] = []).Add(e);
        }

        IReadOnlyList<ElementId> ChildIds(ElementId id) => children.TryGetValue(id, out List<VomElement>? list)
            ? [.. list.OrderBy(c => c.Bounds.Y).ThenBy(c => c.Bounds.X).ThenBy(c => c.Id).Select(c => Sem(c.Id))]
            : [];

        // The family most of the page's text is set in (FontMatcher.PageFamily): a line leaves it only on decisive evidence.
        string? pageFamily = inputs.Fonts is FontMatcher pageFonts && inputs.Text is TextLayout pageText
            ? pageFonts.PageFamily(pageText.Lines, [.. pageText.Lines.Select(l => inputs.Ocr?[l.ElementId] is { Accepted: true } r ? r.Text : null)])
            : null;

        List<SemanticControl> controls = [];
        List<SemanticContainer> containers = [];
        List<UnknownRegion> unknown = [];
        List<TextContent> texts = [];
        foreach (VomElement e in vom.Elements.Where(e => !owner.ContainsKey(e.Id)))
        {
            Kind kind = kinds[e.Id];
            ElementId sem = Sem(e.Id);
            bool specialised = e.Id == vom.Root.Id || kind.Control is not null || kind.Container is not null;
            if (containerIds.Contains(e.Id))
            {
                ContainerNode? node = NodeOf(e);
                containers.Add(new SemanticContainer
                {
                    Id = sem,
                    VomId = e.Id,
                    ContainerNodeId = node?.Id,
                    Type = e.Id == vom.Root.Id ? ContainerType.Page : kind.Container ?? (node is null ? null : ContainerMapper.TypeOf(node)) ?? ContainerType.Unknown,
                    ChildIds = ChildIds(e.Id),
                    SourceGeometry = e.Bounds,
                    State = node is null ? ContainerState.None : Resolve(ContainerMapper.StateOf(node)),
                    Confidence = e.Id == vom.Root.Id ? new Confidence(1, ConfidenceState.Confirmed) : kind.Confidence,
                });
            }
            else
            {
                VomElement[] lines = [.. LinesOf(e, vom, owner)];
                (string? text, bool recognized) = masks.ContainsKey(e.Id) ? (null, false) : TextOf(lines, inputs.Ocr);   // a mask is no text
                ControlState state = kind.Control is null ? ControlState.None : StateMapping.State(inputs.States?[e.Id] ?? []);
                if (kind.Control is ControlType.Breadcrumb or ControlType.Pagination && NodeOf(e) is ContainerNode n && CurrentText(n, lines, vom, inputs.Ocr) is string current)
                {
                    state = state with { SelectedValue = current };   // the current crumb or page (T116)
                }

                controls.Add(new SemanticControl
                {
                    Id = sem,
                    VomId = e.Id,
                    SourceGeometry = e.Bounds,
                    Type = kind.Control ?? ControlType.Unknown,
                    Text = text,
                    TextRecognized = recognized,
                    State = state,
                    Variant = kind.Control is null ? null : StateMapping.Variant(inputs.States?[e.Id] ?? []),
                    Mask = masks.GetValueOrDefault(e.Id),
                    Track = tracks.GetValueOrDefault(e.Id),
                    Confidence = kind.Confidence,
                });
                texts.AddRange(Contents(sem, lines, inputs, pageFamily));
            }

            if (!specialised)
            {
                bool controlLike = kind.ControlLike && !containerIds.Contains(e.Id);
                unknown.Add(new UnknownRegion(e.Id, e.Bounds, e.SourceRegions, kind.Reason, controlLike ? UnknownKind.Control : UnknownKind.VisualRegion));
            }

            Account(ledger, e.SourceRegions, sem, specialised);
        }

        foreach ((ElementId part, ElementId whole) in owner.OrderBy(o => o.Key))
        {
            Account(ledger, vom[part].SourceRegions, Sem(whole), specialised: whole == vom.Root.Id || kinds[whole].Control is not null || kinds[whole].Container is not null);
        }

        ledger.AssertComplete(Stage);

        // Form structure (T115; FR-104–FR-106): label links, and help text, messages, add-ons and buttons per field.
        Box[] blockers = [.. vom.Elements
            .Where(e => !owner.ContainsKey(e.Id) && (HeadingRanked(inputs.Scoring[e.Id]) || (kinds[e.Id].Control is ControlType t && Labellable.Contains(t))))
            .Select(e => e.Bounds)];
        FormStructure form = new FormStructureInferrer().Infer(new FormInputs(vom, controls, containers, blockers, inputs.Context.Pixels));
        List<LabelLink> links = [.. form.Labels];
        Dictionary<ElementId, ElementId> labelFor = links.ToDictionary(l => l.LabelId, l => l.ControlId);
        controls = [.. controls.Select(c => labelFor.TryGetValue(c.Id, out ElementId target) ? c with { LabelFor = target } : c)
            .Select(c => form.Relations.TryGetValue(c.Id, out ControlRelations? r) ? c with { Relations = r } : c)];
        controls = [.. DismissAffordances.Link(controls, inputs.Context)];   // a chip's × is its own button (T191; FR-213)

        List<LayoutNode> layout = [];
        if (inputs.Layout is LayoutTree tree)
        {
            (containers, layout) = ProjectLayout(tree, containers, semOf, owner, vom);
        }

        SemanticContainer page = containers.Single(c => c.VomId == vom.Root.Id);

        // Heading levels by relative size, and the page title (T136).
        IReadOnlyDictionary<ElementId, double> sizes = HeadingRanker.Sizes(controls, texts);
        IReadOnlyDictionary<ElementId, int> levels = HeadingRanker.Rank(sizes);
        controls = [.. controls.Select(c => levels.TryGetValue(c.Id, out int level) ? c with { HeadingLevel = level } : c)];
        SemanticUiModel model = new()
        {
            Title = PageTitleSelector.Select(controls, sizes),
            Id = "model",
            MockupId = inputs.MockupId,
            Page = page,
            Controls = controls,
            Containers = [.. containers.OrderBy(c => c.Id)],
            Layout = layout,
            TextContent = [.. texts.OrderBy(t => t.VomId)],
            Accessibility = new AccessibilityInfo { LabelLinks = links },
            StyleRefs = [.. semOf.Where(s => !owner.ContainsKey(s.Key)).OrderBy(s => s.Value).Select(s => new StyleRef(s.Value, s.Key))],
            UnknownRegions = unknown,
            Patterns = Patterns(inputs.Patterns ?? [], [.. controls.Select(c => c.Id), .. containers.Select(c => c.Id)]),
        };
        return model with { DesignTokens = DesignTokenInferrer.Infer(model, vom) };   // the values used often enough to name (T167)
    }

    // The detected groups over the model's elements (same ordinals): members and outliers that became model elements (T165).
    private static IReadOnlyList<PatternGroup> Patterns(IReadOnlyList<DetectedPattern> detected, HashSet<ElementId> elements)
    {
        List<PatternGroup> groups = [];
        foreach (DetectedPattern p in detected)
        {
            ElementId[] members = [.. p.MemberIds.Select(Sem).Where(elements.Contains)];
            if (members.Length < PatternGroupDetector.MinMembers || !elements.Contains(Sem(p.PrototypeId)))
            {
                continue;
            }

            groups.Add(new PatternGroup
            {
                Id = p.Id,
                PrototypeId = Sem(p.PrototypeId),
                MemberIds = members,
                CommonGeometry = new PatternGeometry(p.Width, p.Height),
                CommonStyle = new PatternStyle(p.Look.Fill, p.Look.BorderColor, p.Look.BorderWidth, p.Look.Radius),
                CommonSpacing = p.Spacing,
                ClassificationConsistency = p.ClassificationConsistency,
                OutlierIds = [.. p.OutlierIds.Select(Sem).Where(elements.Contains)],
            });
        }

        return groups;
    }

    private static ElementId Sem(ElementId vomId) => vomId.WithStage(IdStage.Sem);

    private static double Median(IReadOnlyList<double> values)
    {
        double[] sorted = [.. values.Order()];
        return sorted.Length == 0 ? 0 : sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2.0;
    }

    /// <summary>
    /// The layout nodes of <paramref name="tree"/> projected onto <paramref name="model"/>'s containers: what
    /// <c>layout.json</c> holds. The projection reads the container structure and the geometry only, never a control's type
    /// (US5 scenario 4; tasks.md T118): VOM elements without a semantic element of their own are the text lines a control
    /// owns, and stay out of the layout.
    /// </summary>
    public static IReadOnlyList<LayoutNode> ProjectLayout(LayoutTree tree, SemanticUiModel model, Uxc.Vom.Vom vom)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(vom);
        Dictionary<ElementId, ElementId> semOf = model.Controls.Select(c => (c.VomId, c.Id))
            .Concat(model.Containers.Where(c => c.VomId is not null).Select(c => (c.VomId!.Value, c.Id)))
            .ToDictionary(x => x.Item1, x => x.Item2);
        Dictionary<ElementId, ElementId> owner = vom.Elements.Where(e => !semOf.ContainsKey(e.Id)).ToDictionary(e => e.Id, _ => vom.Root.Id);
        return ProjectLayout(tree, [.. model.Containers.Where(c => c.VomId is not null)], semOf, owner, vom).Item2;
    }

    // Each semantic container's layout group becomes its LayoutNode; a derived row becomes a Row container (it exists
    // only as a layout projection, FR-074) with its own node, and grid rows, cells and flows become Row, Column and
    // FlexGroup containers (LayoutContainerMapper, T122). A laid-out container lists its children in layout order,
    // rows in place of their members, then any children hoisted from inside its controls in (y, x) order.
    private static (List<SemanticContainer>, List<LayoutNode>) ProjectLayout(
        LayoutTree tree, List<SemanticContainer> containers, Dictionary<ElementId, ElementId> semOf, Dictionary<ElementId, ElementId> owner, Uxc.Vom.Vom vom)
    {
        Dictionary<ElementId, ElementId> rowSem = [];
        int nextRow = vom.Elements.Max(e => e.Id.Ordinal) + 1;
        HashSet<ElementId> semanticContainers = [.. containers.Select(c => c.VomId!.Value)];
        LayoutGroup[] used = [.. tree.Groups.Where(g => g.ContainerId is ElementId c ? semanticContainers.Contains(c) : g.ParentGroupId is ElementId p && Used(p))];
        bool Used(ElementId groupId) => tree[groupId].ContainerId is ElementId c && semanticContainers.Contains(c);
        foreach (LayoutGroup row in used.Where(g => g.ContainerId is null && g.Kind != LayoutGroupKind.AbsoluteOverlay))
        {
            rowSem[row.Id] = new ElementId(IdStage.Sem, nextRow++);
        }

        // An overlay's node is keyed to the overlaying element (data-model §8): it says how that element is placed, beside the
        // element's own flow node when it has content of its own. Consumers index the flow nodes by container, overlays apart.
        Dictionary<ElementId, ElementId> overlaySem = [];
        foreach (LayoutGroup overlay in used.Where(g => g.Kind == LayoutGroupKind.AbsoluteOverlay))
        {
            if (overlay.Items[0].ElementId is ElementId e && !owner.ContainsKey(e))
            {
                overlaySem[overlay.Id] = semOf[e];
            }
        }

        used = [.. used.Where(g => g.Kind != LayoutGroupKind.AbsoluteOverlay || overlaySem.ContainsKey(g.Id))];

        IReadOnlyList<ElementId> Members(LayoutGroup g) => [.. g.Items
            .Select(i => i.GroupId is ElementId row ? rowSem[row] : i.ElementId is ElementId e && !owner.ContainsKey(e) ? semOf[e] : (ElementId?)null)
            .OfType<ElementId>()];

        List<LayoutNode> nodes = [];
        Dictionary<ElementId, SemanticContainer> byVom = containers.ToDictionary(c => c.VomId!.Value);
        List<SemanticContainer> rows = [];
        foreach (LayoutGroup g in used)
        {
            ElementId container = g.ContainerId is ElementId c ? byVom[c].Id : overlaySem.TryGetValue(g.Id, out ElementId o) ? o : rowSem[g.Id];
            IReadOnlyList<ElementId> members = Members(g);
            Dictionary<ElementId, Box> boxes = g.Items.Zip(g.Items.Select(i => i.GroupId is ElementId row ? rowSem[row] : i.ElementId is ElementId e && !owner.ContainsKey(e) ? semOf[e] : (ElementId?)null))
                .Where(p => p.Second is not null).ToDictionary(p => p.Second!.Value, p => p.First.Box);
            Dictionary<ElementId, ElementId?> vomOf = g.Items.Where(i => i.ElementId is ElementId e && !owner.ContainsKey(e))
                .ToDictionary(i => semOf[i.ElementId!.Value], i => i.ElementId);   // the drawn children's VOM elements (T127)
            nodes.Add(new LayoutNode
            {
                Id = g.Id,
                ContainerId = container,
                Kind = g.Kind switch
                {
                    LayoutGroupKind.Horizontal => LayoutKind.Horizontal,
                    LayoutGroupKind.Grid => LayoutKind.Grid,
                    LayoutGroupKind.Flow => LayoutKind.Flow,
                    LayoutGroupKind.AbsoluteOverlay => LayoutKind.AbsoluteOverlay,
                    _ => LayoutKind.Vertical,
                },
                Grid = g.Grid is GridTracks t ? new GridSpec(t.Rows.Count, t.Columns.Count, t.Columns) : null,
                Realisation = g.Choice is LayoutChoice choice
                    ? new LayoutRealisationChoice(choice.Realisation switch
                    {
                        LayoutRealisation.BootstrapColumns => LayoutRealisationKind.TwelveColumns,
                        LayoutRealisation.CssGrid => LayoutRealisationKind.Tracks,
                        _ => LayoutRealisationKind.Linear,
                    }, choice.Spans, choice.Reason)
                    : null,
                OrderedChildren = members,
                Alignment = new LayoutAlignment(g.Main switch
                {
                    CrossAlignment.Center => Alignment.Center,
                    CrossAlignment.End => Alignment.End,
                    _ => Alignment.Start,
                }, g.Cross switch
                {
                    CrossAlignment.Center => Alignment.Center,
                    CrossAlignment.End => Alignment.End,
                    CrossAlignment.Stretch => Alignment.Stretch,
                    _ => Alignment.Start,
                }),
                Gaps = g.Grid is GridTracks tracks ? new LayoutGaps(Median(tracks.RowGaps), Median(tracks.ColumnGaps))
                    : g.Kind == LayoutGroupKind.Vertical ? new LayoutGaps(g.Gap, 0) : new LayoutGaps(0, g.Gap),
                Padding = new Insets(g.Padding.Top, g.Padding.Right, g.Padding.Bottom, g.Padding.Left),
                SourceGeometry = [.. members.Select(m => new ChildGeometry(m, boxes[m], vomOf.GetValueOrDefault(m)))],
                Confidence = g.Confidence,
            });

            if (g.ContainerId is null && g.Kind != LayoutGroupKind.AbsoluteOverlay)
            {
                rows.Add(new SemanticContainer
                {
                    Id = container,
                    LayoutNodeId = g.Id,
                    Type = ContainerType.Row,
                    ChildIds = members,
                    SourceGeometry = g.Bounds,
                    Confidence = g.Confidence,
                });
            }
        }

        Dictionary<ElementId, LayoutNode> nodeOf = nodes.Where(n => n.Kind != LayoutKind.AbsoluteOverlay).ToDictionary(n => n.ContainerId);
        HashSet<ElementId> inRows = [.. rows.SelectMany(r => r.ChildIds)];
        List<SemanticContainer> projected = [.. containers.Select(c =>
        {
            if (!nodeOf.TryGetValue(c.Id, out LayoutNode? node))
            {
                return c;
            }

            ElementId[] rest = [.. c.ChildIds.Where(id => !node.OrderedChildren.Contains(id) && !inRows.Contains(id))];
            return c with { LayoutNodeId = node.Id, ChildIds = [.. node.OrderedChildren, .. rest] };
        })];

        // Grid rows and cells, and flow groups, become containers of their own (T122; FR-074).
        List<SemanticContainer> all = LayoutContainerMapper.Materialise([.. projected, .. rows], nodes, () => new ElementId(IdStage.Sem, nextRow++));
        return (all, [.. nodes.OrderBy(n => n.Id)]);
    }

    // A VOM element's classification: the confirmed winner's type, or nothing with the reason it stays generic and whether
    // its geometry is control-like (its best reading an interactive control at ControlLikeScore or more, and at least
    // ControlLikeMinCssPx on each side; T095).
    private sealed record Kind(ControlType? Control, ContainerType? Container, Confidence Confidence, string Reason, bool ControlLike = false);

    /// <summary>
    /// The score from which an unclassified element's best interactive control reading makes it an UnknownControl rather
    /// than an UnknownVisualRegion: some evidence for a control, short of Probable (tasks.md T095).
    /// </summary>
    public const double ControlLikeScore = 0.3;

    /// <summary>The smallest side, in CSS px, of control-like geometry: an anti-aliasing speck is never an UnknownControl.</summary>
    public const double ControlLikeMinCssPx = 8;

    private static Dictionary<ElementId, Kind> Classify(Uxc.Vom.Vom vom, CandidateScoring scoring)
    {
        Dictionary<ElementId, Kind> kinds = [];
        foreach (VomElement e in vom.Elements)
        {
            ElementScoring s = scoring[e.Id];
            SemanticCandidate? winner = s.Winner;
            if (winner is not null && s.Confidence.State == ConfidenceState.Confirmed)
            {
                if (Enum.TryParse(winner.CandidateType, ignoreCase: false, out ControlType control) && control != ControlType.Unknown)
                {
                    kinds[e.Id] = new Kind(control, null, s.Confidence, string.Empty);
                    continue;
                }

                if (Enum.TryParse(winner.CandidateType, ignoreCase: false, out ContainerType container) && container is not (ContainerType.Unknown or ContainerType.Page))
                {
                    kinds[e.Id] = new Kind(null, container, s.Confidence, string.Empty);
                    continue;
                }
            }

            SemanticCandidate? best = s.Winner ?? s.Candidates.OrderByDescending(c => c.Confidence.Score).ThenBy(c => c.CandidateType, StringComparer.Ordinal).FirstOrDefault();
            double min = ControlLikeMinCssPx * vom.ScaleFactor;
            bool controlLike = best is { Interactive: true } && best.Confidence.Score >= ControlLikeScore
                && Enum.TryParse(best.CandidateType, ignoreCase: false, out ControlType _) && e.Bounds.Width >= min && e.Bounds.Height >= min;
            kinds[e.Id] = new Kind(null, null, s.Confidence, Reason(s), controlLike);
        }

        PromoteLadderHeadings(vom, scoring, kinds);
        PromotePlainText(vom, scoring, kinds);
        return kinds;
    }

    // Plain text: a text line no rule classified, whose paragraph reading finds it body-sized (bodySizedText ≥ 0.9), labelling
    // no control and inside none, and which no other reading claims even as Probable, is a paragraph: loose body text is a
    // <p> in HTML. Short standalone lines (a specimen, a note) are neither long nor stacked, which the paragraph rule needs to
    // confirm; nothing else claims them. Stray marks, captions, labels and probable headings keep their readings.
    private static void PromotePlainText(Uxc.Vom.Vom vom, CandidateScoring scoring, Dictionary<ElementId, Kind> kinds)
    {
        static double Value(SemanticCandidate c, string feature) =>
            c.Evidence.Concat(c.CounterEvidence).FirstOrDefault(e => e.Feature == feature)?.Value ?? 0;

        foreach (VomElement line in vom.Elements.Where(e => e.PrimitiveType == PrimitiveType.TextRegion))
        {
            Kind kind = kinds[line.Id];
            ElementScoring s = scoring[line.Id];
            SemanticCandidate? paragraph = s.Candidates.FirstOrDefault(c => c.CandidateType == nameof(ControlType.Paragraph));
            if (kind.Control is not null || kind.Container is not null || paragraph is null
                || s.Candidates.Any(c => c.CandidateType != nameof(ControlType.Paragraph) && c.Confidence.State >= ConfidenceState.Probable)
                || Value(paragraph, "bodySizedText") < 0.9 || Value(paragraph, "labelsControl") > 0 || Value(paragraph, "insideControl") > 0)
            {
                continue;
            }

            kinds[line.Id] = new Kind(ControlType.Paragraph, null, paragraph.Confidence, "plain text: body-sized, standalone");
        }
    }

    /// <summary>A heading below a heading is at most this share of its x-height (a clearly smaller rung of the ladder).</summary>
    public const double LadderStep = 1 / 1.2;

    // A heading ladder (page title, section heading, subsection title): a line whose best reading is a Probable Heading becomes
    // a heading when the text right above it is a heading, at least 1.2× its x-height and left-aligned with it, and the text
    // right below it is smaller, what it heads. One line's few pixels cannot confirm a 1.25× semibold subsection title; its
    // place under a confirmed heading, over the content it heads, does. Lines are taken top to bottom, so a ladder continues
    // down from a promoted rung; Probable headings elsewhere stay unclassified.
    // The element itself if text, else its topmost text descendant.
    private static VomElement? TopText(Uxc.Vom.Vom vom, VomElement e) => e.PrimitiveType == PrimitiveType.TextRegion ? e
        : e.ChildIds.Select(c => TopText(vom, vom[c])).OfType<VomElement>().OrderBy(t => t.Bounds.Y).ThenBy(t => t.Bounds.X).ThenBy(t => t.Id).FirstOrDefault();

    private static void PromoteLadderHeadings(Uxc.Vom.Vom vom, CandidateScoring scoring, Dictionary<ElementId, Kind> kinds)
    {
        static bool Graphic(VomElement e) => e.ChildIds.Count == 0 && (e.Media is not null || e.PrimitiveType is PrimitiveType.IconRegion or PrimitiveType.ImageRegion);
        static double X(VomElement e) => e.Text is { XHeight: > 0 } t ? t.XHeight : e.Bounds.Height / 2.0;

        foreach (VomElement line in vom.Elements.Where(e => e.PrimitiveType == PrimitiveType.TextRegion).OrderBy(e => e.Bounds.Y).ThenBy(e => e.Bounds.X).ThenBy(e => e.Id))
        {
            ElementScoring s = scoring[line.Id];
            if (kinds[line.Id].Control is not null || s.Winner is not { CandidateType: nameof(ControlType.Heading) } || s.Confidence.State != ConfidenceState.Probable)
            {
                continue;
            }

            VomElement[] siblings = [.. line.SiblingIds.Select(id => vom[id]).Where(o => !Graphic(o))];
            VomElement? above = siblings.Where(o => o.Bounds.Bottom <= line.Bounds.Y).OrderByDescending(o => o.Bounds.Bottom).ThenBy(o => o.Id).FirstOrDefault();
            VomElement? next = siblings.Where(o => o.Bounds.Y >= line.Bounds.Bottom).OrderBy(o => o.Bounds.Y).ThenBy(o => o.Id).FirstOrDefault();
            VomElement? below = next is null ? null : TopText(vom, next);   // a group below (a form group) is headed by its first text
            double x = X(line);
            if (above is { PrimitiveType: PrimitiveType.TextRegion } && kinds[above.Id].Control == ControlType.Heading && x <= LadderStep * X(above)
                && Math.Abs(above.Bounds.X - line.Bounds.X) <= Math.Max(2 * vom.ScaleFactor, 0.5 * x)
                && below is { PrimitiveType: PrimitiveType.TextRegion } && X(below) < x)
            {
                kinds[line.Id] = new Kind(ControlType.Heading, null, s.Confidence, $"heading ladder: under heading {above.Id}, over smaller text {below.Id}");
            }
        }
    }

    private static string Reason(ElementScoring s)
    {
        SemanticCandidate? top = s.Winner ?? s.Candidates.OrderByDescending(c => c.Confidence.Score).ThenBy(c => c.CandidateType, StringComparer.Ordinal).FirstOrDefault();
        string score = top is null ? string.Empty : top.Confidence.Score.ToString("0.00##", System.Globalization.CultureInfo.InvariantCulture);
        return s.Confidence.State switch
        {
            _ when top is null => "no rule applies",
            ConfidenceState.Ambiguous => $"ambiguous: {string.Join(" or ", s.Candidates.OrderByDescending(c => c.Confidence.Score).ThenBy(c => c.CandidateType, StringComparer.Ordinal).Take(2).Select(c => c.CandidateType))}",
            ConfidenceState.Probable => $"probable {top.CandidateType} ({score}), below the confirmed threshold",
            ConfidenceState.Confirmed => $"{top.CandidateType} is not a US1 semantic type",
            _ => $"no rule reached its probable threshold (best {top.CandidateType} {score})",
        };
    }

    // Text lines inside a specialised control (at any depth, without another control in between) belong to it, and
    // whatever is drawn inside a text line belongs to the line's owner (the line itself when it is its own element).
    private static Dictionary<ElementId, ElementId> TextOwners(Uxc.Vom.Vom vom, Dictionary<ElementId, Kind> kinds)
    {
        Dictionary<ElementId, ElementId> owner = [];
        foreach (VomElement e in vom.Elements.Where(e => e.PrimitiveType == PrimitiveType.TextRegion && kinds[e.Id].Control is null))
        {
            for (ElementId? p = e.ParentId; p is ElementId parent; p = vom[parent].ParentId)
            {
                if (kinds[parent].Control is not null)
                {
                    owner[e.Id] = parent;
                    break;
                }

                if (kinds[parent].Container is not null)
                {
                    break;
                }
            }
        }

        // A list box's contents are all its own: every row is one of its options, whatever its own reading (a row outside the
        // highlight read as a paragraph by itself), and the highlight band and scrollbar marks are its drawing. Left apart,
        // its unselected rows became paragraphs, and they, the band and the arrows were drawn again over the generated list.
        foreach (VomElement box in vom.Elements.Where(e => kinds[e.Id].Control is ControlType.ListBox).OrderBy(e => e.Id))
        {
            foreach (VomElement inside in Descendants(vom, box).Where(d => !owner.ContainsKey(d.Id)))
            {
                owner[inside.Id] = box.Id;
            }
        }

        // Anything drawn inside a text line (the specks of a period split by sub-pixel rendering) is part of that text.
        foreach (VomElement e in vom.Elements.Where(e => !owner.ContainsKey(e.Id)))
        {
            for (ElementId? p = e.ParentId; p is ElementId parent; p = vom[parent].ParentId)
            {
                if (vom[parent].PrimitiveType == PrimitiveType.TextRegion)
                {
                    ElementId text = OutermostText(vom, parent);
                    owner[e.Id] = owner.TryGetValue(text, out ElementId control) ? control : text;
                    break;
                }
            }
        }

        return owner;
    }

    // A text-entry field showing a masked value (MaskedDotsFeature.Mask): the mask, and the marks drawn within it (each
    // dot, or the specks of one) become the field's own, like its text, so they get no semantic element of their own. Marks
    // elsewhere in the field (a show-password eye) keep theirs.
    private static Dictionary<ElementId, MaskedValue> Masks(Uxc.Vom.Vom vom, Dictionary<ElementId, Kind> kinds, InferenceContext context, Dictionary<ElementId, ElementId> owner)
    {
        Dictionary<ElementId, MaskedValue> masks = [];
        foreach (VomElement field in vom.Elements.Where(e => kinds[e.Id].Control is ControlType.PasswordInput))
        {
            if (Uxc.Grammar.Features.Controls.MaskedDotsFeature.Mask(field, context) is not { } run)
            {
                continue;
            }

            int slack = Math.Max(1, (int)Math.Round(context.Vom.ScaleFactor));   // a speck of anti-aliasing at a dot's rim
            Box within = new(run.Extent.X - slack, run.Extent.Y - slack, run.Extent.Width + (2 * slack), run.Extent.Height + (2 * slack));
            VomElement[] marks = [.. Descendants(vom, field).Where(d => d.ChildIds.Count == 0 && kinds[d.Id].Control is null && kinds[d.Id].Container is null && within.Contains(d.Bounds))];
            foreach (VomElement mark in marks)
            {
                owner[mark.Id] = field.Id;
            }

            masks[field.Id] = new MaskedValue(run.Count, run.Extent, run.Ink, run.Pitch);
        }

        return masks;
    }

    // Each list box's scrollbar track, when it draws a scrollbar (marks at its right edge, as the CSS paints them): ScrollTracks.
    private static Dictionary<ElementId, ScrollTrack> Tracks(Uxc.Vom.Vom vom, Dictionary<ElementId, Kind> kinds, InferenceContext context)
    {
        Dictionary<ElementId, ScrollTrack> tracks = [];
        if (context.Pixels is not Cssimg.Core.Pixels.PixelMatrix m)
        {
            return tracks;
        }

        foreach (VomElement box in vom.Elements.Where(e => kinds[e.Id].Control is ControlType.ListBox && e.Fill is not null))
        {
            Box[] marks = [.. Descendants(vom, box).Where(c => c.PrimitiveType != PrimitiveType.TextRegion && c.Fill is not null
                && c.Bounds.X >= box.Bounds.Right - (0.15 * box.Bounds.Width) && c.Bounds.Width <= 0.1 * box.Bounds.Width).Select(c => c.Bounds)];
            if (ScrollTracks.Read(m, box.Bounds, box.Border?.Widths ?? default, box.Fill!.Value, marks) is ScrollTrack track)
            {
                tracks[box.Id] = track;
            }
        }

        return tracks;
    }

    private static IEnumerable<VomElement> Descendants(Uxc.Vom.Vom vom, VomElement e) =>
        e.ChildIds.Select(c => vom[c]).SelectMany(c => (IEnumerable<VomElement>)[c, .. Descendants(vom, c)]);

    private static ElementId OutermostText(Uxc.Vom.Vom vom, ElementId text)
    {
        for (ElementId? p = vom[text].ParentId; p is ElementId parent; p = vom[parent].ParentId)
        {
            if (vom[parent].PrimitiveType == PrimitiveType.TextRegion)
            {
                text = parent;
            }
        }

        return text;
    }

    private static IEnumerable<VomElement> LinesOf(VomElement control, Uxc.Vom.Vom vom, Dictionary<ElementId, ElementId> owner) =>
        control.PrimitiveType == PrimitiveType.TextRegion
            ? [control]
            : owner.Where(o => o.Value == control.Id && vom[o.Key].PrimitiveType == PrimitiveType.TextRegion).Select(o => vom[o.Key]).OrderBy(l => l.Bounds.Y).ThenBy(l => l.Bounds.X).ThenBy(l => l.Id);

    // The text of the item a breadcrumb's or pagination's container node names (its current crumb or page): its accepted lines.
    private static string? CurrentText(ContainerNode node, IReadOnlyList<VomElement> lines, Uxc.Vom.Vom vom, OcrResult? ocr)
    {
        string? id = node.State.GetValueOrDefault("currentItem") ?? node.State.GetValueOrDefault("activeItem");
        if (ocr is null || !ElementId.TryParse(id, out ElementId item) || item.Stage != IdStage.Vom || !vom.Elements.Any(v => v.Id == item))
        {
            return null;
        }

        Box box = vom[item].Bounds;
        RecognizedLine[] inside = [.. lines.Where(l => box.Contains(l.Bounds) || l.Bounds.Contains(box)).Select(l => ocr[l.Id])];
        return inside.Length > 0 && inside.All(r => r.Accepted) ? string.Join(" ", inside.Select(r => r.Text)) : null;
    }

    // The control's text: its lines joined (one per line), only when every line was accepted.
    private static (string? Text, bool Recognized) TextOf(IReadOnlyList<VomElement> lines, OcrResult? ocr)
    {
        if (lines.Count == 0 || ocr is null)
        {
            return (null, false);
        }

        RecognizedLine[] recognised = [.. lines.Select(l => ocr[l.Id])];
        return recognised.All(r => r.Accepted) ? (string.Join("\n", recognised.Select(r => r.Text)), true) : (null, false);
    }

    // A paragraph's lines (cap heights within a fifth of each other) share one font match, with their baseline pitch as line
    // height; otherwise each line is matched on its own (T161).
    public const double ParagraphCapTolerance = 0.2;

    private static IEnumerable<TextContent> Contents(ElementId semanticId, IReadOnlyList<VomElement> lines, SemanticInputs inputs, string? pageFamily)
    {
        TextLineGeometry[] geometry = inputs.Text is null ? [] : [.. lines.Select(l => inputs.Text.Lines.FirstOrDefault(g => g.ElementId == l.Id)).OfType<TextLineGeometry>()];
        string? Recognised(ElementId id) => inputs.Ocr?[id] is { Accepted: true } r ? r.Text : null;   // its width is evidence of the face
        FontMatch? joint = null;
        if (inputs.Fonts is FontMatcher fonts && geometry.Length >= 2 && geometry.Length == lines.Count)
        {
            double[] caps = [.. geometry.Select(g => g.CapHeight)];
            if (caps.Max() <= (1 + ParagraphCapTolerance) * caps.Min())
            {
                joint = fonts.Match(geometry, [.. geometry.Select(g => Recognised(g.ElementId))], pageFamily);
            }
        }

        foreach (VomElement line in lines)
        {
            FontMatch? font = joint;
            if (font is null && inputs.Fonts is FontMatcher single && inputs.Text?.Lines.FirstOrDefault(g => g.ElementId == line.Id) is TextLineGeometry g)
            {
                font = single.Match([g], [Recognised(g.ElementId)], pageFamily);
            }

            yield return Content(semanticId, line, inputs, font);
        }
    }

    private static TextContent Content(ElementId semanticId, VomElement line, SemanticInputs inputs, FontMatch? font)
    {
        RecognizedLine? recognised = inputs.Ocr?[line.Id];
        TextLineGeometry? geometry = inputs.Text?.Lines.FirstOrDefault(l => l.ElementId == line.Id);
        return new TextContent
        {
            SemanticId = semanticId,
            VomId = line.Id,
            Text = recognised is { Accepted: true } ? recognised.Text : null,
            RecognitionConfidence = recognised?.Confidence ?? 0,
            Style = new TextStyle
            {
                FontSize = font?.Size ?? (geometry is null ? null : FontMetrics.FontSize(geometry.XHeight, geometry.CapHeight)),
                FontFamily = font?.Family,
                FontWeight = font?.Weight,
                Italic = font?.Italic ?? false,
                LineHeight = font?.LineHeight,
                LetterSpacing = font?.LetterSpacing,
                FontSubstitution = font?.Substitution,
                Color = geometry?.Color ?? line.Fill,
                Alignment = geometry?.Alignment switch
                {
                    LineAlignment.Start => Alignment.Start,
                    LineAlignment.Center => Alignment.Center,
                    LineAlignment.End => Alignment.End,
                    _ => null,
                },
            },
        };
    }

    // Each region still open after the VOM stage gets its final disposition; regions already merged keep theirs.
    private static void Account(RegionLedger ledger, IReadOnlyList<ElementId> regions, ElementId sem, bool specialised)
    {
        foreach (ElementId region in regions)
        {
            if (ledger.CurrentDisposition(region) is null or Disposition.Recognized)
            {
                if (specialised)
                {
                    ledger.Classify(region, sem, Stage);
                }
                else
                {
                    ledger.PreserveGeneric(region, sem, Stage);
                }
            }
        }
    }

    // Text whose best candidate, at least probable, is a heading: a section title, never a field's label.
    private static bool HeadingRanked(ElementScoring s)
    {
        SemanticCandidate? top = s.Candidates.OrderByDescending(c => c.Confidence.Score).ThenBy(c => c.CandidateType, StringComparer.Ordinal).FirstOrDefault();
        return top is { CandidateType: nameof(ControlType.Heading) } && top.Confidence.State is ConfidenceState.Probable or ConfidenceState.Confirmed;
    }
}
