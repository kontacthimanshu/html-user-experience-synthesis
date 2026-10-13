using System.Text.Json;
using Uxc.Containers.Model;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Grammar.Features;
using Uxc.Grammar.Features.Containers;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Spatial;
using Uxc.Vom;

namespace Uxc.Containers;

/// <summary>
/// Container inference (tasks.md T114; spec US4; FR-074–FR-079): proposes the structural groups that have no box of their own,
/// keeps the ones a container rule finds credible as inferred group elements, then evaluates every element top-down and
/// assembles the framework-neutral container hierarchy (<see cref="ContainerNode"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Groups.</b> Each <see cref="GroupProposer"/> proposal is inserted alone into a trial VOM (as an inferred
/// <see cref="PrimitiveType.CompositeRegion"/> whose fill is the colour showing through it; it adopts what it encloses) and scored by every rule of kind
/// <c>container</c> that applies to inferred elements. Proposals are taken by best score (then larger first, then
/// position): one is kept when its best reading reaches that rule's Probable threshold, it does not repeat a kept group or a
/// drawn element (IoU ≥ 0.9), and it does not partly overlap a kept group (nesting is allowed). The kept groups are
/// inserted together and the spatial graph and geometry rebuilt. A kept group a container rule then does not confirm among
/// its neighbours is taken out again (it would stand as an Unknown container over structure layout already reads). Every
/// proposal leaves <see cref="GroupEvidence"/>.
/// </para>
/// <para>
/// <b>Hierarchy.</b> Every element is then scored with the whole rule set (that scoring is returned for the grammar stage):
/// the elements found before grouping keep the scoring of the ungrouped page (a group must not change what a control is),
/// and the inserted groups are scored in the grouped page. The page is the root node. An element whose Confirmed winner is a container rule's
/// becomes a node of that type, with the winning rule's states that hold; an element holding other elements that no rule
/// confirmed (as a control or a container) becomes an <c>Unknown</c> node, an Unknown Container (structural groups below
/// the threshold included). Each node's children are the nearest nodes below it in the VOM, so the hierarchy keeps the
/// VOM's parent–child links. Deterministic: proposals, insertion and node ids follow fixed orders.
/// </para>
/// </remarks>
public sealed class ContainerInferrer
{
    private readonly FeatureRegistry _features;
    private readonly GroupProposer _proposer = new();

    /// <summary>Creates the inferrer, scoring with <paramref name="features"/>.</summary>
    public ContainerInferrer(FeatureRegistry features)
    {
        ArgumentNullException.ThrowIfNull(features);
        _features = features;
    }

    /// <summary>Runs container inference over <paramref name="context"/> with <paramref name="rules"/>.</summary>
    public ContainerHierarchy Run(InferenceContext context, RuleSet rules)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(rules);
        CandidateScorer scorer = new(_features);
        GrammarRule[] groupRules = [.. rules.Rules.Select(r => r.Rule).Where(r => r.Kind == RuleKind.Container && r.AppliesTo.Contains(RuleTarget.Latent))
            .OrderBy(r => r.Id, StringComparer.Ordinal)];

        // Each proposal on its own.
        IReadOnlyList<GroupProposal> proposals = _proposer.Propose(context);
        List<(GroupProposal Proposal, int Order, SemanticCandidate? Best, GrammarRule? Rule)> judged = [];
        for (int i = 0; i < proposals.Count; i++)
        {
            InferenceContext trial = With(context, [proposals[i].Bounds]);
            VomElement element = Inserted(context, trial).Single();
            (SemanticCandidate? best, GrammarRule? rule) = groupRules
                .Select(r => (Candidate: scorer.Evaluate(r, element, trial), Rule: r))
                .Where(x => x.Candidate is not null)
                .OrderByDescending(x => x.Candidate!.Confidence.Score).ThenBy(x => x.Rule.Id, StringComparer.Ordinal)
                .Select(x => (x.Candidate, (GrammarRule?)x.Rule)).FirstOrDefault();
            judged.Add((proposals[i], i, best, rule));
        }

        // Keep the credible ones that repeat and cross nothing kept.
        List<(GroupProposal Proposal, int Order)> kept = [];
        Dictionary<int, string> outcome = [];
        Box[] drawn = [.. context.Vom.Elements.Where(e => e.Id != context.Vom.Root.Id).Select(e => e.Bounds)];
        foreach ((GroupProposal p, int order, SemanticCandidate? best, GrammarRule? rule) in judged
            .OrderByDescending(j => j.Best?.Confidence.Score ?? 0).ThenByDescending(j => j.Proposal.Bounds.Area)
            .ThenBy(j => j.Proposal.Bounds.Y).ThenBy(j => j.Proposal.Bounds.X).ThenBy(j => j.Order))
        {
            Box b = p.Bounds;
            if (best is null || rule is null || best.Confidence.Score < rule.Thresholds.Probable)
            {
                outcome[order] = best is null ? "no container rule applies" : $"below {rule!.Id}'s probable threshold ({best.Confidence.Score:0.##})";
            }
            else if (kept.Any(k => k.Proposal.Bounds.IoU(b) >= 0.9) || drawn.Any(d => d.IoU(b) >= 0.9))
            {
                outcome[order] = "repeats a kept group or a drawn element";
            }
            else if (kept.FirstOrDefault(k => k.Proposal.Bounds.Intersect(b) is not null && !k.Proposal.Bounds.Contains(b) && !b.Contains(k.Proposal.Bounds)) is { Proposal: not null } rival)
            {
                outcome[order] = $"partly overlaps the kept group at {rival.Proposal.Bounds}";
            }
            else
            {
                kept.Add((p, order));
                outcome[order] = $"kept: {best.CandidateType} {best.Confidence.Score:0.####} ({rule.Id})";
            }
        }

        Box[] keptBoxes = [.. kept.Select(k => k.Proposal.Bounds).OrderBy(b => b.Y).ThenBy(b => b.X).ThenByDescending(b => b.Area)];
        InferenceContext result = keptBoxes.Length == 0 ? context : With(context, keptBoxes);
        Dictionary<Box, ElementId> inserted = Inserted(context, result).ToDictionary(e => e.Bounds, e => e.Id);
        GroupEvidence[] groups = [.. judged.Select(j => new GroupEvidence(j.Proposal.Bounds, j.Proposal.Generator, j.Best?.CandidateType, j.Best?.Confidence.Score ?? 0,
            kept.Any(k => k.Order == j.Order) ? inserted[j.Proposal.Bounds] : null, outcome[j.Order]))];

        // Elements keep the scoring of the page they were found in: a group must not change what a control is (sibling-based
        // evidence such as repetition would otherwise see only the group); the inserted groups are scored in the grouped page.
        CandidateScoring baseline = scorer.Score(rules, context);
        CandidateScoring scoring = keptBoxes.Length == 0 ? baseline : baseline.Over(scorer.Score(rules, result));

        // A group stays only when a container rule confirms it among its neighbours: an unconfirmed group would stand as an
        // Unknown container over structure layout inference already reads (a row of buttons).
        Dictionary<string, GrammarRule> byId = rules.Rules.ToDictionary(r => r.Rule.Id, r => r.Rule, StringComparer.Ordinal);
        bool Confirmed(ElementId id) => scoring[id] is { Winner: { } w, Confidence.State: ConfidenceState.Confirmed } && byId.TryGetValue(w.RuleId, out GrammarRule? r) && r.Kind == RuleKind.Container;
        ElementId[] unconfirmed = [.. inserted.Values.Where(id => !Confirmed(id))];
        if (unconfirmed.Length > 0)
        {
            Box[] confirmedBoxes = [.. keptBoxes.Where(b => Confirmed(inserted[b]))];
            InferenceContext pruned = confirmedBoxes.Length == 0 ? context : With(context, confirmedBoxes);
            Dictionary<Box, ElementId> reinserted = Inserted(context, pruned).ToDictionary(e => e.Bounds, e => e.Id);
            groups = [.. groups.Select(g => g.VomId is ElementId id && unconfirmed.Contains(id)
                ? g with { VomId = null, Outcome = $"not confirmed among its neighbours ({scoring[id].Winner?.CandidateType} {scoring[id].Confidence})" }
                : g.VomId is not null ? g with { VomId = reinserted[g.Bounds] } : g)];
            (result, inserted) = (pruned, reinserted);
            scoring = confirmedBoxes.Length == 0 ? baseline : baseline.Over(scorer.Score(rules, result));
        }

        IReadOnlyList<ContainerNode> nodes = Nodes(result, scoring, rules, [.. inserted.Values]);
        return new ContainerHierarchy(result, scoring, nodes, groups);
    }

    // The hierarchy: the page, typed containers, and Unknown Containers for unconfirmed groups of elements.
    private List<ContainerNode> Nodes(InferenceContext context, CandidateScoring scoring, RuleSet rules, HashSet<ElementId> inferred)
    {
        Uxc.Vom.Vom vom = context.Vom;
        Dictionary<string, GrammarRule> byId = rules.Rules.ToDictionary(r => r.Rule.Id, r => r.Rule, StringComparer.Ordinal);
        List<(VomElement Element, string Type, SemanticCandidate? Candidate, Confidence Confidence, Dictionary<string, string> State)> found = [];
        foreach (VomElement e in vom.Elements.OrderBy(e => e.Id))
        {
            ElementScoring s = scoring[e.Id];
            SemanticCandidate? winner = s.Winner;
            GrammarRule? rule = winner is not null && byId.TryGetValue(winner.RuleId, out GrammarRule? r) ? r : null;
            bool confirmed = winner is not null && s.Confidence.State == ConfidenceState.Confirmed;
            if (e.Id == vom.Root.Id)
            {
                found.Add((e, "Page", null, new Confidence(1, ConfidenceState.Confirmed), []));
            }
            else if (confirmed && rule?.Kind == RuleKind.Container)
            {
                found.Add((e, winner!.CandidateType, winner, s.Confidence, States(rule, e, context)));
            }
            else if (e.ChildIds.Count > 0 && !(confirmed && rule?.Kind != RuleKind.Container) && e.PrimitiveType != PrimitiveType.TextRegion)
            {
                found.Add((e, "Unknown", winner, s.Confidence, []));
            }
        }

        Dictionary<ElementId, ElementId> nodeOf = [];
        for (int i = 0; i < found.Count; i++)
        {
            nodeOf[found[i].Element.Id] = new ElementId(IdStage.Ctr, i);
        }

        // Children: the nearest node-bearing elements below, in node id order.
        List<ElementId> Below(VomElement e)
        {
            List<ElementId> ids = [];
            foreach (VomElement c in context.Children(e))
            {
                if (nodeOf.TryGetValue(c.Id, out ElementId n))
                {
                    ids.Add(n);
                }
                else
                {
                    ids.AddRange(Below(c));
                }
            }

            return ids;
        }

        return [.. found.Select(f => new ContainerNode(nodeOf[f.Element.Id], f.Element.Id, f.Type, f.Candidate, f.Confidence,
            [.. Below(f.Element).Order()], f.State, inferred.Contains(f.Element.Id)))];
    }

    // The winning rule's states that hold on the element, by name.
    private Dictionary<string, string> States(GrammarRule rule, VomElement e, InferenceContext context)
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal);
        foreach (StateRule s in rule.States)
        {
            FeatureParameters p = FeatureParameters.For(s.When, rule);
            FeatureValue v = _features.Evaluate(s.When.Feature, e, context, p);
            if (v.Value >= s.When.EffectiveMin && !states.ContainsKey(s.State))
            {
                // An item state names its item (the active tab, the current crumb, the open body) for generation (T116).
                VomElement? item = s.When.Feature switch
                {
                    "activeItem" => ContainerItemStates.ActiveItem(e, context, p),
                    "currentItem" => ContainerItemStates.CurrentItem(e, context),
                    "openItem" => ContainerItemStates.OpenItem(e, context, p),
                    _ => null,
                };
                states[s.State] = item?.Id.ToString() ?? (s.Value is JsonElement j ? (j.ValueKind == JsonValueKind.String ? j.GetString()! : j.GetRawText()) : "true");
            }
        }

        return states;
    }

    // The elements of `after` that `before` does not have.
    private static IEnumerable<VomElement> Inserted(InferenceContext before, InferenceContext after)
    {
        HashSet<ElementId> had = [.. before.Vom.Elements.Select(e => e.Id)];
        return after.Vom.Elements.Where(e => !had.Contains(e.Id));
    }

    // The context with inferred groups at `boxes`, graph and geometry rebuilt. A group draws nothing: its fill is the colour
    // that shows through it (its commonest pixel), so it shares the background of what holds it.
    private static InferenceContext With(InferenceContext context, IReadOnlyList<Box> boxes)
    {
        Uxc.Vom.Vom vom = context.Vom;
        VomBuilder builder = new();
        foreach (Box b in boxes)
        {
            vom = builder.AddInferred(vom, new InferredElement(PrimitiveType.CompositeRegion, b, FillOf(context.Pixels, b), new Confidence(0.6, ConfidenceState.Probable)));
        }

        SpatialGraph graph = new SpatialGraphBuilder().Build(vom);
        return new InferenceContext(vom, graph, new RelationalGeometryBuilder().Build(vom, graph), context.RecognizedTexts, context.Pixels);
    }

    // The commonest colour on a coarse grid over `b`, or null without pixels.
    private static Uxc.Core.Colors.Color? FillOf(Cssimg.Core.Pixels.PixelMatrix? m, Box b)
    {
        if (m is null)
        {
            return null;
        }

        Dictionary<Uxc.Core.Colors.Color, int> counts = [];
        int step = Math.Max(1, Math.Min(b.Width, b.Height) / 8);
        for (int y = b.Y; y < b.Bottom && y < m.Height; y += step)
        {
            for (int x = b.X; x < b.Right && x < m.Width; x += step)
            {
                Cssimg.Core.Pixels.Rgba p = m[x, y];
                Uxc.Core.Colors.Color k = new(p.R, p.G, p.B);
                counts[k] = counts.GetValueOrDefault(k) + 1;
            }
        }

        return counts.Count == 0 ? null : counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key.R).ThenBy(kv => kv.Key.G).ThenBy(kv => kv.Key.B).First().Key;
    }
}
