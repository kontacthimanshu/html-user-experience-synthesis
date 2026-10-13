using Uxc.Core.Ids;

namespace Uxc.Core.Tests.Ids;

// ElementId portion of tasks.md T024 (written first, for T017).
public sealed class ElementIdTests
{
    [Theory]
    [InlineData(IdStage.Px, 0, "px:00000")]
    [InlineData(IdStage.Vom, 42, "vom:00042")]
    [InlineData(IdStage.Sem, 42, "sem:00042")]
    [InlineData(IdStage.Lay, 7, "lay:00007")]
    [InlineData(IdStage.Diff, 99999, "diff:99999")]
    [InlineData(IdStage.Px, 123456, "px:123456")]
    public void Formats_stage_prefix_and_zero_padded_ordinal(IdStage stage, int ordinal, string expected)
    {
        ElementId id = new(stage, ordinal);

        Assert.Equal(expected, id.Value);
        Assert.Equal(expected, id.ToString());
    }

    [Fact]
    public void Ordinal_must_not_be_negative()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ElementId(IdStage.Vom, -1));
    }

    [Fact]
    public void Stage_must_be_defined()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ElementId((IdStage)99, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new IdAllocator((IdStage)99));
    }

    [Theory]
    [InlineData("px:00000", IdStage.Px, 0)]
    [InlineData("vom:00042", IdStage.Vom, 42)]
    [InlineData("diff:00003", IdStage.Diff, 3)]
    [InlineData("px:123456", IdStage.Px, 123456)]
    public void Parses_canonical_ids(string text, IdStage stage, int ordinal)
    {
        Assert.Equal(new ElementId(stage, ordinal), ElementId.Parse(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("vom:42")]          // not padded
    [InlineData("vom:000042")]      // over-padded: two spellings of one id are not allowed
    [InlineData("VOM:00042")]       // prefixes are lower-case
    [InlineData("node:00042")]      // unknown stage
    [InlineData("vom00042")]
    [InlineData("vom:-0042")]
    [InlineData("vom:+0042")]
    [InlineData("vom:0004a")]
    [InlineData(" vom:00042")]
    public void Refuses_non_canonical_text(string text)
    {
        Assert.False(ElementId.TryParse(text, out _));
        Assert.Throws<FormatException>(() => ElementId.Parse(text));
    }

    [Fact]
    public void Compares_by_stage_then_number()
    {
        ElementId[] ids =
        [
            new(IdStage.Vom, 2), new(IdStage.Px, 99999), new(IdStage.Px, 100000), new(IdStage.Px, 5), new(IdStage.Vom, 1),
        ];

        Array.Sort(ids);

        Assert.Equal(["px:00005", "px:99999", "px:100000", "vom:00001", "vom:00002"], ids.Select(i => i.Value));

        ElementId low = new(IdStage.Px, 99999), high = new(IdStage.Px, 100000);
        Assert.True(low < high && high > low && low <= high && high >= low && low <= new ElementId(IdStage.Px, 99999) && low >= new ElementId(IdStage.Px, 99999));
        Assert.False(high < low || low > high);
    }

    [Fact]
    public void String_ordinal_order_matches_numeric_order_up_to_99999()
    {
        ElementId a = new(IdStage.Vom, 9);
        ElementId b = new(IdStage.Vom, 10);
        ElementId c = new(IdStage.Vom, 99999);

        Assert.True(string.CompareOrdinal(a.Value, b.Value) < 0);
        Assert.True(string.CompareOrdinal(b.Value, c.Value) < 0);
        Assert.True(a < b && b < c);
    }

    [Fact]
    public void Derived_ids_keep_the_ordinal_across_stages()
    {
        // research.md R-014: semantic ids are derived from the VOM id (contracts/cli.md: vom:00042 -> sem:00042).
        Assert.Equal("sem:00042", new ElementId(IdStage.Vom, 42).WithStage(IdStage.Sem).Value);
    }

    [Fact]
    public void Allocator_hands_out_consecutive_ids_from_zero()
    {
        IdAllocator allocator = new(IdStage.Px);

        Assert.Equal("px:00000", allocator.Next().Value);
        Assert.Equal("px:00001", allocator.Next().Value);
        Assert.Equal(2, allocator.Count);
        Assert.Equal(IdStage.Px, allocator.Stage);
    }

    [Fact]
    public void Allocators_are_independent_and_deterministic()
    {
        string[] first = Enumerable.Range(0, 3).Select(_ => new IdAllocator(IdStage.Vom)).Select(a => a.Next().Value).ToArray();

        Assert.All(first, v => Assert.Equal("vom:00000", v));
    }
}
