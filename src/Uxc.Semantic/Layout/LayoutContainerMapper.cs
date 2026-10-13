using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Semantic.Model;

namespace Uxc.Semantic.Layout;

/// <summary>
/// Materialises layout-derived groups as containers (tasks.md T122; FR-074; data-model §8): structure that exists only in the
/// layout, never in the pixels and never inferred from control types (FR-081).
/// </summary>
/// <remarks>
/// <para>
/// A <see cref="LayoutKind.Grid"/> node's items, row-major, become one <see cref="ContainerType.Row"/> per grid row, each
/// holding one <see cref="ContainerType.Column"/> per track cell, each column wrapping its cell; the grid's container lists the
/// rows in place of the cells. A <see cref="LayoutKind.Flow"/> node's items become one <see cref="ContainerType.FlexGroup"/>
/// listed in their place. (A horizontal row derived from the layout alone is already a <see cref="ContainerType.Row"/> of
/// its own node, made by the projection.) Every materialised container records the <c>lay:</c> node it derives from and its
/// source geometry: a row, the union of its cells; a column, its cell; a flex group, the union of its items. The layout nodes
/// themselves are unchanged: the grid and flow nodes keep their items and geometry.
/// </para>
/// </remarks>
public static class LayoutContainerMapper
{
    /// <summary>
    /// The containers with the layout-derived rows, columns and flex groups of <paramref name="nodes"/> added and their
    /// parents' children rewired; new semantic ids come from <paramref name="nextId"/>, in node order.
    /// </summary>
    public static List<SemanticContainer> Materialise(IReadOnlyList<SemanticContainer> containers, IReadOnlyList<LayoutNode> nodes, Func<ElementId> nextId)
    {
        ArgumentNullException.ThrowIfNull(containers);
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(nextId);

        Dictionary<ElementId, SemanticContainer> byId = containers.ToDictionary(c => c.Id);
        List<SemanticContainer> added = [];
        foreach (LayoutNode node in nodes.Where(n => n.Kind is LayoutKind.Grid or LayoutKind.Flow).OrderBy(n => n.Id))
        {
            if (!byId.TryGetValue(node.ContainerId, out SemanticContainer? parent) || node.OrderedChildren.Count == 0)
            {
                continue;
            }

            Dictionary<ElementId, Box> boxes = node.SourceGeometry.ToDictionary(g => g.Id, g => g.Box);
            HashSet<ElementId> items = [.. node.OrderedChildren];
            List<ElementId> replacing = [];
            if (node.Kind == LayoutKind.Grid && node.Grid is GridSpec grid && grid.Columns > 0 && node.OrderedChildren.Count == grid.Rows * grid.Columns)
            {
                foreach (ElementId[] cells in node.OrderedChildren.Chunk(grid.Columns))
                {
                    ElementId rowId = nextId();
                    List<ElementId> columns = [];
                    foreach (ElementId cell in cells)
                    {
                        SemanticContainer column = Derived(nextId(), ContainerType.Column, node, [cell], boxes[cell]);
                        added.Add(column);
                        columns.Add(column.Id);
                    }

                    added.Add(Derived(rowId, ContainerType.Row, node, columns, Union(cells.Select(c => boxes[c]))));
                    replacing.Add(rowId);
                }
            }
            else if (node.Kind == LayoutKind.Flow)
            {
                SemanticContainer flex = Derived(nextId(), ContainerType.FlexGroup, node, node.OrderedChildren, Union(node.OrderedChildren.Select(c => boxes[c])));
                added.Add(flex);
                replacing.Add(flex.Id);
            }
            else
            {
                continue;
            }

            byId[parent.Id] = parent with { ChildIds = [.. replacing, .. parent.ChildIds.Where(c => !items.Contains(c))] };
        }

        return [.. containers.Select(c => byId[c.Id]), .. added];
    }

    private static SemanticContainer Derived(ElementId id, ContainerType type, LayoutNode node, IReadOnlyList<ElementId> children, Box box) => new()
    {
        Id = id,
        LayoutNodeId = node.Id,
        Type = type,
        ChildIds = children,
        SourceGeometry = box,
        Confidence = node.Confidence,
    };

    private static Box Union(IEnumerable<Box> boxes) => boxes.Aggregate((u, b) => u.Union(b));
}
