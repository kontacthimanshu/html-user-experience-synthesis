using Uxc.Testing.Builders;

namespace Uxc.Grammar.Tests.Rules.Containers;

// Per-rule tests for the structural container rules of T111 (rules/containers/card, panel, section, form, fieldset,
// form-group), on the full rule test matrix (ContainerRuleTests). Written first: fail until T111 adds the rules.

// A padded box holding a heading, lines and a button; a large box holding nothing is no card (FR-077); a large box holding
// one short word keeps the reading without confirming it.
[Trait("Story", "US4")]
public sealed class CardRuleTests : ContainerRuleTests
{
    protected internal override string File => "containers/card.rule.json";

    protected internal override string Target => "Card";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Boxes(style);

    protected internal override string[] Positives => ["card"];

    protected internal override string[] Negatives => ["empty"];

    protected internal override string[] Ambiguous => ["lone"];
}

// A box whose top band is a distinct header holding the title, content below; a card without a header band is no panel;
// a header band over an empty body is ambiguous.
[Trait("Story", "US4")]
public sealed class PanelRuleTests : ContainerRuleTests
{
    protected internal override string File => "containers/panel.rule.json";

    protected internal override string Target => "Panel";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Boxes(style);

    protected internal override string[] Positives => ["panel"];

    protected internal override string[] Negatives => ["empty", "card"];

    protected internal override string[] Ambiguous => ["headed"];
}

// A heading with aligned content under it, nothing drawn around them; scattered words are no section; a heading alone is
// ambiguous.
[Trait("Story", "US4")]
public sealed class SectionRuleTests : ContainerRuleTests
{
    protected internal override string File => "containers/section.rule.json";

    protected internal override string Target => "Section";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Sections(style);

    protected internal override string[] Positives => ["section"];

    protected internal override string[] Negatives => ["loose"];

    protected internal override string[] Ambiguous => ["heading-only"];
}

// Repeated label–input groups and a button row; lines without controls, or an input with no label, are no form; a single
// labelled input is ambiguous.
[Trait("Story", "US4")]
public sealed class FormRuleTests : ContainerRuleTests
{
    protected internal override string File => "containers/form.rule.json";

    protected internal override string Target => "Form";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Form(style);

    protected internal override string[] Positives => ["form"];

    protected internal override string[] Negatives => ["words", "bare"];

    protected internal override string[] Ambiguous => ["single"];
}

// A label 8 px above its input; two lines, or a row of buttons, are no form group; a label 56 px above its input is
// ambiguous.
[Trait("Story", "US4")]
public sealed class FormGroupRuleTests : ContainerRuleTests
{
    protected internal override string File => "containers/form-group.rule.json";

    protected internal override string Target => "FormGroup";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Form(style);

    protected internal override string[] Positives => ["g1", "g2", "g3"];

    protected internal override string[] Negatives => ["words", "actions"];

    protected internal override string[] Ambiguous => ["far"];
}

// An outline with its legend on the top edge, holding fields; an outlined box titled inside is no fieldset; a legend over a
// single line and no fields is ambiguous.
[Trait("Story", "US4")]
public sealed class FieldsetRuleTests : ContainerRuleTests
{
    protected internal override string File => "containers/fieldset.rule.json";

    protected internal override string Target => "Fieldset";

    protected internal override ContainerScene Scene(MatrixStyle style) => ContainerScenes.Fieldsets(style);

    protected internal override string[] Positives => ["fieldset"];

    protected internal override string[] Negatives => ["titled"];

    protected internal override string[] Ambiguous => ["legend-only"];
}
