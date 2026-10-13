using Uxc.Testing.Builders;

namespace Uxc.Grammar.Tests.Rules.Containers;

// Per-rule tests for the list, accordion and overlay container rules of T112 (rules/containers/list, accordion, modal,
// dialog, alert, tooltip-like), on the full rule test matrix (ContainerRuleTests), with the accordion's open/collapsed state.
// Written first: fail until T112 adds the rules.

// Four equal rows, each a bullet and a word; a heading, a line and a button are no list; two rows are ambiguous.
[Trait("Story", "US4")]
public sealed class ListRuleTests : ContainerRuleTests
{
    protected internal override string File => "containers/list.rule.json";

    protected internal override string Target => "List";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Lists(style);

    protected internal override string[] Positives => ["list"];

    protected internal override string[] Negatives => ["mixed"];

    protected internal override string[] Ambiguous => ["pair"];
}

// Stacked headers with chevrons, open or all collapsed; a list without chevrons is no accordion; a single header is
// ambiguous. State: openItem holds when a header has its body open under it, not when every item is collapsed.
[Trait("Story", "US4")]
public sealed class AccordionRuleTests : ContainerRuleTests
{
    private const string Rule = "containers/accordion.rule.json";

    protected internal override string File => Rule;

    protected internal override string Target => "Accordion";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Lists(style);

    protected internal override string[] Positives => ["accordion", "accordion-closed"];

    protected internal override string[] Negatives => ["list"];

    protected internal override string[] Ambiguous => ["one-header"];

    [Theory]
    [MemberData(nameof(ContainerRules.StateStyles), MemberType = typeof(ContainerRules))]
    public void An_open_item_is_a_state_and_an_all_collapsed_accordion_has_none(MatrixStyle style)
    {
        ContainerScene s = ContainerScenes.Lists(style);
        ContainerRules.AssertState(Rule, "openItem", s.Context, s.Element("accordion"), s.Element("accordion-closed"), style.ToString());
    }
}

// A box over a backdrop that dims the page, holding a heading, a line and buttons; a card dimmed in the page under the
// backdrop is no modal; a box over the backdrop holding one word is ambiguous.
[Trait("Story", "US4")]
public sealed class ModalRuleTests : ContainerRuleTests
{
    protected internal override string File => "containers/modal.rule.json";

    protected internal override string Target => "Modal";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Modal(style);

    protected internal override string[] Positives => ["modal"];

    protected internal override string[] Negatives => ["dim-card"];

    protected internal override string[] Ambiguous => ["empty-modal"];
}

// A box floating over page content (no backdrop) holding a heading, a line and buttons; an in-flow card overlapping nothing
// is no dialog; a floating box holding one word is ambiguous.
[Trait("Story", "US4")]
public sealed class DialogRuleTests : ContainerRuleTests
{
    protected internal override string File => "containers/dialog.rule.json";

    protected internal override string Target => "Dialog";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Dialog(style);

    protected internal override string[] Positives => ["dialog"];

    protected internal override string[] Negatives => ["card"];

    protected internal override string[] Ambiguous => ["floating-word"];
}

// A wide tinted bar holding an icon mark and a message; a card is no alert; a wide bar holding a short word and no icon is
// ambiguous.
[Trait("Story", "US4")]
public sealed class AlertRuleTests : ContainerRuleTests
{
    protected internal override string File => "containers/alert.rule.json";

    protected internal override string Target => "Alert";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Feedback(style);

    protected internal override string[] Positives => ["alert"];

    protected internal override string[] Negatives => ["card"];

    protected internal override string[] Ambiguous => ["bar"];
}

// A small dark box with a word and a pointer at a control; a dark button without a pointer, or a card, is no tooltip; a
// light box with a pointer is ambiguous.
[Trait("Story", "US4")]
public sealed class TooltipLikeRuleTests : ContainerRuleTests
{
    protected internal override string File => "containers/tooltip-like.rule.json";

    protected internal override string Target => "TooltipLike";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Feedback(style);

    protected internal override string[] Positives => ["tooltip"];

    protected internal override string[] Negatives => ["dark-button", "card"];

    protected internal override string[] Ambiguous => ["light-tip"];
}
