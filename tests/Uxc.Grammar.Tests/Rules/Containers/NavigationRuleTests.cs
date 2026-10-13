using Uxc.Testing.Builders;

namespace Uxc.Grammar.Tests.Rules.Containers;

// Per-rule tests for the navigation container rules of T112 (rules/containers/navbar, sidebar, tabs, toolbar, breadcrumb,
// pagination), on the full rule test matrix (ContainerRuleTests), with their visually grounded states: the active link,
// sidebar item, tab and page, and the current breadcrumb item (T112). Written first: fail until T112 adds the rules.

// A full-width bar at the top holding a brand and links; a short column, or a row of words, is no navbar; a full-width bar
// at the bottom is ambiguous (a footer). State: activeItem holds when a link is visibly active.
[Trait("Story", "US4")]
public sealed class NavbarRuleTests : ContainerRuleTests
{
    private const string Rule = "containers/navbar.rule.json";

    protected internal override string File => Rule;

    protected internal override string Target => "Navbar";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Navigation(style);

    protected internal override string[] Positives => ["navbar"];

    protected internal override string[] Negatives => ["column", "linkrow"];

    protected internal override string[] Ambiguous => ["footer"];

    [Theory]
    [MemberData(nameof(ContainerRules.StateStyles), MemberType = typeof(ContainerRules))]
    public void Its_active_link_is_a_state(MatrixStyle style)
    {
        ContainerScene s = ContainerScenes.Navigation(style);
        ContainerRules.AssertState(Rule, "activeItem", s.Context, s.Element("navbar"), s.Element("footer"), style.ToString());
    }
}

// A full-height column on the left holding stacked items; a bar at the bottom, or a row of words, is no sidebar; a short
// narrow box holding two items is ambiguous. State: activeItem holds when an item is highlighted.
[Trait("Story", "US4")]
public sealed class SidebarRuleTests : ContainerRuleTests
{
    private const string Rule = "containers/sidebar.rule.json";

    protected internal override string File => Rule;

    protected internal override string Target => "Sidebar";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Navigation(style);

    protected internal override string[] Positives => ["sidebar"];

    protected internal override string[] Negatives => ["footer", "linkrow"];

    protected internal override string[] Ambiguous => ["column"];

    [Theory]
    [MemberData(nameof(ContainerRules.StateStyles), MemberType = typeof(ContainerRules))]
    public void Its_selected_item_is_a_state(MatrixStyle style)
    {
        ContainerScene s = ContainerScenes.Navigation(style);
        ContainerRules.AssertState(Rule, "activeItem", s.Context, s.Element("sidebar"), s.Element("column"), style.ToString());
    }
}

// Labels in a row on a rule, one active (accent, underlined); words in a row, or icon buttons, are no tabs; labels on a rule
// with none active are ambiguous. State: activeItem holds on the tabs with an active tab, not on the flat ones.
[Trait("Story", "US4")]
public sealed class TabsRuleTests : ContainerRuleTests
{
    private const string Rule = "containers/tabs.rule.json";

    protected internal override string File => Rule;

    protected internal override string Target => "Tabs";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Navigation(style);

    protected internal override string[] Positives => ["tabs"];

    protected internal override string[] Negatives => ["linkrow", "toolbar"];

    protected internal override string[] Ambiguous => ["flat-tabs"];

    [Theory]
    [MemberData(nameof(ContainerRules.StateStyles), MemberType = typeof(ContainerRules))]
    public void Its_active_tab_is_a_state(MatrixStyle style)
    {
        ContainerScene s = ContainerScenes.Navigation(style);
        ContainerRules.AssertState(Rule, "activeItem", s.Context, s.Element("tabs"), s.Element("flat-tabs"), style.ToString());
    }
}

// A row of equal icon buttons; words in a row, or a breadcrumb, are no toolbar; two icon buttons are ambiguous.
[Trait("Story", "US4")]
public sealed class ToolbarRuleTests : ContainerRuleTests
{
    protected internal override string File => "containers/toolbar.rule.json";

    protected internal override string Target => "Toolbar";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Navigation(style);

    protected internal override string[] Positives => ["toolbar"];

    protected internal override string[] Negatives => ["linkrow", "breadcrumb"];

    protected internal override string[] Ambiguous => ["pair"];
}

// Items separated by slashes, the earlier ones links and the last plain; words without separators, or tabs, are no
// breadcrumb; two items and one slash are ambiguous. State: currentItem holds when the last item is plain, not when every
// item is a link.
[Trait("Story", "US4")]
public sealed class BreadcrumbRuleTests : ContainerRuleTests
{
    private const string Rule = "containers/breadcrumb.rule.json";

    protected internal override string File => Rule;

    protected internal override string Target => "Breadcrumb";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Navigation(style);

    protected internal override string[] Positives => ["breadcrumb"];

    protected internal override string[] Negatives => ["linkrow", "tabs"];

    protected internal override string[] Ambiguous => ["crumb2"];

    [Theory]
    [MemberData(nameof(ContainerRules.StateStyles), MemberType = typeof(ContainerRules))]
    public void Its_current_item_is_a_state(MatrixStyle style)
    {
        ContainerScene s = ContainerScenes.Navigation(style);
        ContainerRules.AssertState(Rule, "currentItem", s.Context, s.Element("breadcrumb"), s.Element("crumb2"), style.ToString());
    }
}

// A row of numbered page boxes, one active (filled); icon buttons, or words, are no pagination; page boxes with none active
// are ambiguous. State: activeItem holds on the pagination with an active page.
[Trait("Story", "US4")]
public sealed class PaginationRuleTests : ContainerRuleTests
{
    private const string Rule = "containers/pagination.rule.json";

    protected internal override string File => Rule;

    protected internal override string Target => "Pagination";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Navigation(style);

    protected internal override string[] Positives => ["pagination"];

    protected internal override string[] Negatives => ["toolbar", "linkrow"];

    protected internal override string[] Ambiguous => ["pages-flat"];

    [Theory]
    [MemberData(nameof(ContainerRules.StateStyles), MemberType = typeof(ContainerRules))]
    public void Its_active_page_is_a_state(MatrixStyle style)
    {
        ContainerScene s = ContainerScenes.Navigation(style);
        ContainerRules.AssertState(Rule, "activeItem", s.Context, s.Element("pagination"), s.Element("pages-flat"), style.ToString());
    }
}
