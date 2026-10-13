using Uxc.Testing.Builders;

namespace Uxc.Grammar.Tests.Rules.Containers;

// Per-rule tests for rules/containers/table.rule.json and grid.rule.json (T113; FR-107–FR-109; spec edge case "table
// resembles CSS grid"), on the full rule test matrix (ContainerRuleTests). Written first: fail until T113 adds the rules.

// A header row and four rows on rules, striped, with columns aligned row to row; rows whose cells start at different x are
// no table (irregular columns are counter-evidence), nor is a grid of cards; a header and a single row are ambiguous.
[Trait("Story", "US4")]
public sealed class TableRuleTests : ContainerRuleTests
{
    protected internal override string File => "containers/table.rule.json";

    protected internal override string Target => "Table";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Tables(style);

    protected internal override string[] Positives => ["table"];

    protected internal override string[] Negatives => ["ragged", "grid"];

    protected internal override string[] Ambiguous => ["short"];
}

// Two rows of three equal cards with even gaps; ragged rows are no grid; a table, which resembles a grid, keeps the grid
// reading without confirming it.
[Trait("Story", "US4")]
public sealed class GridRuleTests : ContainerRuleTests
{
    protected internal override string File => "containers/grid.rule.json";

    protected internal override string Target => "Grid";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Tables(style);

    protected internal override string[] Positives => ["grid"];

    protected internal override string[] Negatives => ["ragged"];

    protected internal override string[] Ambiguous => ["table"];
}
