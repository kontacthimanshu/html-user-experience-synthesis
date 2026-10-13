using Uxc.Core.Ids;
using Uxc.Core.Ledger;

namespace Uxc.Core.Tests.Ledger;

// RegionLedger portion of tasks.md T024 (written first, for T021).
public sealed class RegionLedgerTests
{
    private static ElementId Px(int n) => new(IdStage.Px, n);

    private static ElementId Vom(int n) => new(IdStage.Vom, n);

    private static ElementId Sem(int n) => new(IdStage.Sem, n);

    private static RegionLedger WithRegions(int count)
    {
        RegionLedger ledger = new();
        IdAllocator ids = new(IdStage.Px);
        for (int i = 0; i < count; i++)
        {
            ledger.Register(ids.Next());
        }

        return ledger;
    }

    [Fact]
    public void A_fully_accounted_stage_passes()
    {
        RegionLedger ledger = WithRegions(3);
        ledger.SuppressBackground(Px(0), "page-background: largest component, no contained-control evidence", "primitives");
        ledger.Merge(Px(1), into: Px(0), "anti-aliasing speck", "primitives");
        ledger.Recognize(Px(2), Vom(0), "primitives");

        ledger.AssertComplete("primitives");
    }

    [Fact]
    public void A_region_without_an_entry_fails_the_stage_and_is_named()
    {
        RegionLedger ledger = WithRegions(3);
        ledger.Recognize(Px(0), Vom(0), "primitives");

        LedgerViolationException e = Assert.Throws<LedgerViolationException>(() => ledger.AssertComplete("primitives"));

        Assert.Equal(Uxc.Core.Errors.ExitCode.LedgerViolation, e.ExitCode);   // contracts/cli.md §8: exit 3
        Assert.Equal("primitives", e.Stage);
        Assert.Equal([Px(1), Px(2)], e.UnaccountedRegions);
        Assert.Contains("px:00001", e.Message, StringComparison.Ordinal);
        Assert.Contains("px:00002", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Entries_are_append_only_and_kept_in_order_across_stages()
    {
        RegionLedger ledger = WithRegions(1);
        ledger.Recognize(Px(0), Vom(0), "primitives");
        ledger.Classify(Px(0), Sem(0), "semantic");

        Assert.Equal(
            [Disposition.Recognized, Disposition.Classified],
            ledger.Entries.Select(e => e.Disposition));
        Assert.Equal(["primitives", "semantic"], ledger.Entries.Select(e => e.Stage));
        Assert.Equal(Disposition.Classified, ledger.CurrentDisposition(Px(0)));
        Assert.False(ledger.Entries is ICollection<LedgerEntry> { IsReadOnly: false });   // no mutation from outside
    }

    [Fact]
    public void Final_check_requires_exactly_one_terminal_disposition_per_region()
    {
        RegionLedger ledger = WithRegions(2);
        ledger.Recognize(Px(0), Vom(0), "primitives");
        ledger.Recognize(Px(1), Vom(1), "primitives");
        ledger.Classify(Px(0), Sem(0), "semantic");

        // px:00001 is only Recognized (intermediate): complete for the stage, but not final.
        ledger.AssertComplete("semantic");
        LedgerViolationException e = Assert.Throws<LedgerViolationException>(() => ledger.AssertFinal());
        Assert.Equal([Px(1)], e.UnaccountedRegions);

        ledger.PreserveGeneric(Px(1), Sem(1), "semantic");
        ledger.AssertFinal();
    }

    [Fact]
    public void A_second_terminal_disposition_is_refused()
    {
        RegionLedger ledger = WithRegions(1);
        ledger.Classify(Px(0), Sem(0), "semantic");

        LedgerViolationException e = Assert.Throws<LedgerViolationException>(() => ledger.SuppressBackground(Px(0), "late", "semantic"));
        Assert.Contains("px:00000", e.Message, StringComparison.Ordinal);
        Assert.Single(ledger.Entries);   // nothing was appended
    }

    [Fact]
    public void Unregistered_regions_cannot_be_accounted_for()
    {
        RegionLedger ledger = WithRegions(1);

        Assert.Throws<LedgerViolationException>(() => ledger.Recognize(Px(7), Vom(0), "primitives"));
        Assert.Throws<LedgerViolationException>(() => ledger.Merge(Px(0), into: Px(9), "speck", "primitives"));
    }

    [Fact]
    public void Registration_is_unique_and_px_only()
    {
        RegionLedger ledger = WithRegions(1);

        Assert.Throws<ArgumentException>(() => ledger.Register(Px(0)));
        Assert.Throws<ArgumentException>(() => ledger.Register(Vom(0)));
        Assert.Equal([Px(0)], ledger.Regions);
    }

    [Fact]
    public void Targets_must_belong_to_the_right_stage()
    {
        RegionLedger ledger = WithRegions(2);

        Assert.Throws<ArgumentException>(() => ledger.Recognize(Px(0), Sem(0), "primitives"));      // Recognized -> vom:
        Assert.Throws<ArgumentException>(() => ledger.Classify(Px(0), Vom(0), "semantic"));         // Classified -> sem:
        Assert.Throws<ArgumentException>(() => ledger.PreserveGeneric(Px(0), Vom(0), "semantic"));  // GenericPreserved -> sem:
        Assert.Throws<ArgumentException>(() => ledger.Merge(Px(0), into: Sem(0), "x", "primitives")); // Merged -> px: or vom:
        Assert.Throws<ArgumentException>(() => ledger.Merge(Px(0), into: Px(0), "x", "primitives"));  // not into itself
        Assert.Empty(ledger.Entries);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Reasons_and_stages_must_not_be_blank(string blank)
    {
        RegionLedger ledger = WithRegions(2);

        Assert.Throws<ArgumentException>(() => ledger.SuppressBackground(Px(0), blank, "primitives"));
        Assert.Throws<ArgumentException>(() => ledger.Merge(Px(1), into: Px(0), blank, "primitives"));
        Assert.Throws<ArgumentException>(() => ledger.Recognize(Px(0), Vom(0), blank));
        Assert.Throws<ArgumentException>(() => ledger.AssertComplete(blank));
    }

    [Fact]
    public void An_empty_ledger_is_trivially_complete()
    {
        RegionLedger ledger = new();

        ledger.AssertComplete("primitives");
        ledger.AssertFinal();
    }

    // T106: a region cut out of another along a latent separator.
    [Fact]
    public void A_split_registers_the_piece_names_its_source_and_still_needs_a_terminal_disposition()
    {
        RegionLedger ledger = WithRegions(1);
        ledger.Split(Px(5), from: Px(0), "nested equal-fill structure told apart by a shadow", "primitives");

        Assert.Contains(Px(5), ledger.Regions);
        Assert.Equal(Disposition.Split, ledger.CurrentDisposition(Px(5)));
        LedgerEntry entry = ledger.Entries.Single();
        Assert.Equal((Px(0), false), (entry.TargetId!.Value, entry.IsTerminal));
        Assert.Throws<LedgerViolationException>(ledger.AssertFinal);   // neither region is accounted for yet

        ledger.SuppressBackground(Px(0), "page background", "primitives");
        ledger.Recognize(Px(5), Vom(1), "primitives");
        ledger.Classify(Px(5), Sem(1), "semantic");
        ledger.AssertFinal();
    }

    [Fact]
    public void A_split_needs_a_registered_px_source_other_than_itself_and_a_reason()
    {
        RegionLedger ledger = WithRegions(1);

        Assert.Throws<LedgerViolationException>(() => ledger.Split(Px(5), from: Px(9), "why", "primitives"));
        Assert.Throws<ArgumentException>(() => ledger.Split(Px(5), from: Vom(0), "why", "primitives"));
        Assert.Throws<ArgumentException>(() => ledger.Split(Px(5), from: Px(5), "why", "primitives"));
        Assert.Throws<ArgumentException>(() => ledger.Split(Px(5), from: Px(0), " ", "primitives"));
        Assert.DoesNotContain(Px(5), ledger.Regions);   // nothing registered by a rejected split
    }

    [Fact]
    public void Violation_messages_stay_readable_for_many_regions()
    {
        RegionLedger ledger = WithRegions(500);

        LedgerViolationException e = Assert.Throws<LedgerViolationException>(() => ledger.AssertComplete("primitives"));

        Assert.Equal(500, e.UnaccountedRegions.Count);
        Assert.Contains("500 regions", e.Message, StringComparison.Ordinal);
        Assert.True(e.Message.Length < 1000, "message lists a bounded sample, not all 500 ids");
    }

    [Fact]
    public void A_region_recognised_as_a_dropped_element_fails_the_stage_and_is_named()
    {
        // T141: px:1 was recognised as vom:1, which the stage dropped; px:0 still has its element, px:2 is already merged.
        RegionLedger ledger = WithRegions(3);
        ledger.Recognize(Px(0), Vom(0), "primitives");
        ledger.Recognize(Px(1), Vom(1), "primitives");
        ledger.Merge(Px(2), Vom(1), "anti-aliasing", "primitives");

        LedgerViolationException e = Assert.Throws<LedgerViolationException>(() => ledger.AssertElements("vom", id => id == Vom(0)));
        Assert.Equal([Px(1)], e.UnaccountedRegions);
        Assert.Contains("'vom'", e.Message, StringComparison.Ordinal);
        Assert.Contains(Px(1).ToString(), e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Regions_already_accounted_for_need_no_element()
    {
        RegionLedger ledger = WithRegions(2);
        ledger.Recognize(Px(0), Vom(0), "primitives");
        ledger.Classify(Px(0), Sem(0), "semantic");
        ledger.SuppressBackground(Px(1), "page background", "primitives");

        ledger.AssertElements("containers", _ => false);   // nothing is still waiting on a VOM element
    }
}
