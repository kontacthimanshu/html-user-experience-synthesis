using Uxc.Core.Errors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Semantic.Model;
using Uxc.Vom;

namespace Uxc.Semantic.Invariants;

/// <summary>
/// The semantic model lost a source box: a semantic element or layout child no longer resolves to the absolute geometry it
/// came from. An internal defect (exit code 6, contracts/cli.md §8): fidelity validation would compare against nothing.
/// </summary>
public sealed class GeometryInvariantException : UxcException
{
    /// <summary>Creates the exception.</summary>
    public GeometryInvariantException(IReadOnlyList<string> problems)
        : base("The semantic model does not keep every element's source geometry (FR-089, SC-010): " + string.Join("; ", problems.Take(10))
            + (problems.Count > 10 ? $"; and {problems.Count - 10} more" : string.Empty))
    {
        Problems = problems;
    }

    /// <inheritdoc />
    public override ExitCode ExitCode => ExitCode.InternalError;

    /// <summary>Every problem found, in model order.</summary>
    public IReadOnlyList<string> Problems { get; }
}

/// <summary>
/// Absolute geometry stays available after relational inference (tasks.md T127; FR-087, FR-089, SC-010): every semantic
/// element resolves to a source box.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>A control carries <c>sourceGeometry</c>, its VOM element exists, and the two boxes are equal.</item>
/// <item>A container drawn in the source (with a <c>vomId</c>) likewise; a layout-derived container (a row, column or flex
/// group, FR-074) has no element of its own, so it carries its <c>sourceGeometry</c> and the <c>lay:</c> node it derives from.</item>
/// <item>Every layout child's box is its VOM element's box when it names one, else the box of the layout-derived container
/// it is.</item>
/// </list>
/// <para>The compile pipeline runs it on the model it publishes.</para>
/// </remarks>
public static class GeometryInvariant
{
    /// <summary>Every violation in <paramref name="model"/> against <paramref name="vom"/>, in model order; empty when it holds.</summary>
    public static IReadOnlyList<string> Problems(SemanticUiModel model, Uxc.Vom.Vom vom)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(vom);
        Dictionary<ElementId, Box> bounds = vom.Elements.ToDictionary(e => e.Id, e => e.Bounds);
        Dictionary<ElementId, Box?> derived = model.Containers.Where(c => c.VomId is null).ToDictionary(c => c.Id, c => c.SourceGeometry);
        List<string> problems = [];

        void Resolves(ElementId id, ElementId vomId, Box? box)
        {
            if (box is not Box b)
            {
                problems.Add($"{id}: no sourceGeometry");
            }
            else if (!bounds.TryGetValue(vomId, out Box drawn))
            {
                problems.Add($"{id}: {vomId} is not in the VOM");
            }
            else if (b != drawn)
            {
                problems.Add($"{id}: sourceGeometry {b} is not {vomId}'s box {drawn}");
            }
        }

        foreach (SemanticControl c in model.Controls)
        {
            Resolves(c.Id, c.VomId, c.SourceGeometry);
        }

        foreach (SemanticContainer c in model.Containers)
        {
            if (c.VomId is ElementId v)
            {
                Resolves(c.Id, v, c.SourceGeometry);
            }
            else if (c.SourceGeometry is null || c.LayoutNodeId is null)
            {
                problems.Add($"{c.Id}: a container without a VOM element needs its sourceGeometry and layoutNodeId");
            }
        }

        foreach (LayoutNode node in model.Layout)
        {
            foreach (ChildGeometry g in node.SourceGeometry)
            {
                if (g.VomId is ElementId v)
                {
                    if (!bounds.TryGetValue(v, out Box drawn) || drawn != g.Box)
                    {
                        problems.Add($"{node.Id}: child {g.Id}'s box {g.Box} is not {v}'s");
                    }
                }
                else if (!derived.TryGetValue(g.Id, out Box? own) || own != g.Box)
                {
                    problems.Add($"{node.Id}: child {g.Id} resolves to neither a VOM element nor a layout-derived container's box");
                }
            }
        }

        return problems;
    }

    /// <summary>Throws <see cref="GeometryInvariantException"/> unless <paramref name="model"/> keeps every source box.</summary>
    public static void Assert(SemanticUiModel model, Uxc.Vom.Vom vom)
    {
        IReadOnlyList<string> problems = Problems(model, vom);
        if (problems.Count > 0)
        {
            throw new GeometryInvariantException(problems);
        }
    }
}
