using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Grammar.Features;
using Uxc.Grammar.Rules;
using Uxc.Grammar.Scoring;
using Uxc.Primitives;
using Uxc.Primitives.Shapes;
using Uxc.Spatial;
using Uxc.Vom;

namespace Uxc.Grammar.Latent;

/// <summary>
/// The evidence for one latent-boundary proposal (data-model §6; tasks.md T104): its box and generator, the best reading the
/// latent-capable rules gave it, and the element it became, or none when it stayed below its rule's Probable threshold or
/// lost to an overlapping proposal (then it is retained as evidence only; US3 scenario 5).
/// </summary>
/// <param name="ElementId">The latent element the proposal became, or null when it was not kept.</param>
/// <param name="Bounds">The proposed box.</param>
/// <param name="Kind">Always <see cref="BoundaryKind.Latent"/>: an inferred boundary.</param>
/// <param name="Generator">The generator that proposed it.</param>
/// <param name="Anchor">The label or text run it was anchored on, if any.</param>
/// <param name="CandidateType">The best reading's type, or null when no latent-capable rule applied.</param>
/// <param name="RuleId">The best reading's rule.</param>
/// <param name="Score">The best reading's score.</param>
/// <param name="State">The best reading's confidence state under its rule's thresholds.</param>
/// <param name="Evidence">The best reading's evidence and counter-evidence.</param>
/// <param name="Outcome">Why it was kept or not, for explanations.</param>
public sealed record BoundaryEvidence(
    ElementId? ElementId, Box Bounds, BoundaryKind Kind, LatentGenerator Generator, ElementId? Anchor, string? CandidateType, string? RuleId,
    double Score, ConfidenceState State, IReadOnlyList<EvidenceItem> Evidence, string Outcome);

/// <summary>The result of the latent pass: the context with the kept latent elements, and the evidence for every proposal.</summary>
/// <param name="Context">The inference context over the VOM with the kept latent elements, its spatial graph rebuilt.</param>
/// <param name="Evidence">One entry per proposal, in proposal order.</param>
public sealed record LatentPassResult(InferenceContext Context, IReadOnlyList<BoundaryEvidence> Evidence);

/// <summary>
/// The latent-boundary pass (tasks.md T104; research R-006): proposes latent boxes (<see cref="LatentBoundaryProposer"/>),
/// scores each with the rules that apply to latent elements, inserts the kept ones as <see cref="BoundaryKind.Latent"/>
/// elements and rebuilds the spatial graph and relational geometry around them.
/// </summary>
/// <remarks>
/// <para>
/// <b>Scoring.</b> Each proposal is scored on its own: inserted alone into a trial VOM (which adopts the text it encloses),
/// with that VOM's spatial graph and geometry, by every rule whose <c>appliesTo</c> includes <c>Latent</c>. Its best
/// reading (highest score, then rule id) decides it.
/// </para>
/// <para>
/// <b>Keeping.</b> A proposal is kept when its best reading reaches that rule's Probable threshold and it overlaps no
/// proposal kept before it; proposals are taken by score (highest first), then generator, then position. Kept boxes are
/// inserted together, with the colour the box shows (its commonest pixel) as their fill, and the graph is rebuilt once:
/// the grammar stage then scores the latent elements with the rest of the page, among siblings that now include each
/// other. Everything else is retained as <see cref="BoundaryEvidence"/> only: no element is created (US3 scenario 5).
/// </para>
/// </remarks>
public sealed class LatentPass
{
    private readonly FeatureRegistry _features;
    private readonly LatentBoundaryProposer _proposer = new();

    /// <summary>Creates the pass, scoring with <paramref name="features"/>.</summary>
    public LatentPass(FeatureRegistry features)
    {
        ArgumentNullException.ThrowIfNull(features);
        _features = features;
    }

    /// <summary>Runs the pass over <paramref name="context"/> with the latent-capable rules of <paramref name="rules"/>.</summary>
    public LatentPassResult Run(InferenceContext context, RuleSet rules)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(rules);
        GrammarRule[] latentRules = [.. rules.Rules.Select(r => r.Rule).Where(r => r.AppliesTo.Contains(RuleTarget.Latent) && r.Target != CandidateScorer.FallbackTarget)
            .OrderBy(r => r.Id, StringComparer.Ordinal)];
        IReadOnlyList<LatentProposal> proposals = _proposer.Propose(context);
        CandidateScorer scorer = new(_features);

        // Each proposal on its own.
        List<(LatentProposal Proposal, int Order, SemanticCandidate? Best, GrammarRule? Rule)> judged = [];
        for (int i = 0; i < proposals.Count; i++)
        {
            LatentProposal p = proposals[i];
            InferenceContext trial = With(context, [p.Bounds]);
            VomElement element = trial.Vom.Elements.Single(e => e.BoundaryKind == BoundaryKind.Latent && e.Bounds == p.Bounds && !context.Vom.Elements.Any(o => o.Id == e.Id));
            (SemanticCandidate? best, GrammarRule? rule) = latentRules
                .Select(r => (Candidate: scorer.Evaluate(r, element, trial), Rule: r))
                .Where(x => x.Candidate is not null)
                .OrderByDescending(x => x.Candidate!.Confidence.Score).ThenBy(x => x.Rule.Id, StringComparer.Ordinal)
                .Select(x => (x.Candidate, (GrammarRule?)x.Rule)).FirstOrDefault();
            judged.Add((p, i, best, rule));
        }

        // Keep the credible ones that overlap nothing kept before them.
        List<(LatentProposal Proposal, int Order)> kept = [];
        Dictionary<int, string> outcome = [];
        foreach ((LatentProposal p, int order, SemanticCandidate? best, GrammarRule? rule) in judged
            .OrderByDescending(j => j.Best?.Confidence.Score ?? 0).ThenBy(j => j.Proposal.Generator).ThenBy(j => j.Proposal.Bounds.Y).ThenBy(j => j.Proposal.Bounds.X))
        {
            if (best is null || rule is null || best.Confidence.Score < rule.Thresholds.Probable)
            {
                outcome[order] = best is null ? "no latent-capable rule applies" : $"below {rule!.Id}'s probable threshold ({rule.Thresholds.Probable:0.##})";
            }
            else if (kept.FirstOrDefault(k => k.Proposal.Bounds.IoU(p.Bounds) > 0) is { Proposal: not null } rival)
            {
                outcome[order] = $"overlaps the kept proposal at {rival.Proposal.Bounds}";
            }
            else
            {
                kept.Add((p, order));
                outcome[order] = $"kept: {best.CandidateType} {best.Confidence.Score:0.####} ({rule.Id})";
            }
        }

        InferenceContext result = kept.Count == 0 ? context : With(context, [.. kept.OrderBy(k => k.Order).Select(k => k.Proposal.Bounds)]);
        HashSet<ElementId> before = [.. context.Vom.Elements.Select(e => e.Id)];
        Dictionary<Box, ElementId> inserted = result.Vom.Elements.Where(e => !before.Contains(e.Id)).ToDictionary(e => e.Bounds, e => e.Id);
        BoundaryEvidence[] evidence = [.. judged.Select(j => new BoundaryEvidence(
            kept.Any(k => k.Order == j.Order) ? inserted[j.Proposal.Bounds] : null,
            j.Proposal.Bounds, BoundaryKind.Latent, j.Proposal.Generator, j.Proposal.Anchor,
            j.Best?.CandidateType, j.Best?.RuleId, j.Best?.Confidence.Score ?? 0, j.Best?.Confidence.State ?? ConfidenceState.Unknown,
            j.Best is null ? [] : [.. j.Best.Evidence, .. j.Best.CounterEvidence], outcome[j.Order]))];
        return new LatentPassResult(result, evidence);
    }

    // The context with latent elements inserted at `boxes`, their graph and geometry rebuilt.
    private static InferenceContext With(InferenceContext context, IReadOnlyList<Box> boxes)
    {
        Uxc.Vom.Vom vom = context.Vom;
        VomBuilder builder = new();
        foreach (Box b in boxes)
        {
            vom = builder.AddInferred(vom, new InferredElement(PrimitiveType.Rectangle, b, FillOf(context.Pixels, b), new Confidence(0.6, ConfidenceState.Probable)));
        }

        SpatialGraph graph = new SpatialGraphBuilder().Build(vom);
        return new InferenceContext(vom, graph, new RelationalGeometryBuilder().Build(vom, graph), context.RecognizedTexts, context.Pixels);
    }

    // The colour the box shows: its commonest pixel on a coarse grid (white on white: the page's own colour).
    private static Color? FillOf(PixelMatrix? m, Box b)
    {
        if (m is null)
        {
            return null;
        }

        Dictionary<Color, int> counts = [];
        int step = Math.Max(1, Math.Min(b.Width, b.Height) / 8);
        for (int y = b.Y; y < b.Bottom && y < m.Height; y += step)
        {
            for (int x = b.X; x < b.Right && x < m.Width; x += step)
            {
                Rgba p = m[x, y];
                Color k = new(p.R, p.G, p.B);
                counts[k] = counts.GetValueOrDefault(k) + 1;
            }
        }

        return counts.Count == 0 ? null : counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key.R).ThenBy(kv => kv.Key.G).ThenBy(kv => kv.Key.B).First().Key;
    }
}
