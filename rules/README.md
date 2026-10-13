# Grammar rules

This folder holds uxc's built-in **data-driven recognition grammar**: one JSON file per rule, loaded
at start-up (Constitution Principle XI; spec FR-188–FR-192; research R-007). A new UI construct is
usually supported by adding a rule file here, not by changing engine code.

## Layout

```text
rules/
├── grammar-rule.schema.json   # JSON Schema every *.rule.json must satisfy
├── controls/                  # interactive controls and form inputs
├── containers/                # structural regions
├── text/                      # text roles and styled non-interactive text
├── media/                     # images, icons, avatars
└── vocabulary/                # word lists used by feature extractors
```

| Folder | Contains (rule `kind`) | Examples (tasks that add them) |
| --- | --- | --- |
| `controls/` | `control`: input-like and interactive controls | `text-input`, `button` (T063, T064); `text-area`, `select`, `list-box`, `radio-button`, `checkbox`, `toggle`, `slider`, … (T085–T095); latent white-on-white variants (T103) |
| `containers/` | `container`: structural regions | `card`, `form`, `form-group`, `navbar`, `tabs`, `table`, `modal`, … (T111–T113) |
| `text/` | `text`: text roles and non-interactive styled text | `label`, `heading`, `paragraph` (T065); `tag-chip`, `status-label`, `ribbon`, `eyebrow-text`, `decorative-text` (T187) |
| `media/` | `media`: image-like regions | `image`, `icon`, `avatar` (T094) |
| `vocabulary/` | not rules: localisable word lists read by feature extractors | `action-verbs.en.json` (T186) |

## Rule files

- One rule per file, named `<rule-id>.rule.json` (for example `controls/text-input.rule.json`).
  The `id` inside the file must match and must be unique across the whole rule set.
- Every file must validate against [`grammar-rule.schema.json`](grammar-rule.schema.json). Check this
  with `uxc rules validate rules/`. The loader also checks rules beyond the schema:
  - `0 < probable < confirmed ≤ 1`;
  - weights are not negative;
  - every `feature` name exists in the feature-extractor registry.
- Comments and trailing commas are allowed. Files are parsed with `System.Text.Json` with comment
  skipping enabled.
- A rule declares:
  - `appliesTo`: the primitive types it inspects;
  - `requires`: hard predicates;
  - weighted `evidence` and `counterEvidence`, which reference named feature extractors;
  - `thresholds` (`probable`, `confirmed`) and optional `tolerances` and `resolution`;
  - visually grounded `states`;
  - `propagation` settings;
  - `interactive`, which is `false` for `kind: "text"`. When an interactive and a non-interactive
    candidate are within the ambiguity margin, the non-interactive candidate wins (FR-212).
- Measurements are relative (`resolution.relativeTo`: font x-height, sibling median, page width or
  local density). Absolute pixel features count as secondary evidence only (FR-114–FR-117):
  - the extractors that measure in CSS px (`absoluteSmallSize`, `absoluteControlHeight`) are marked
    `SecondaryOnly`, and the validator warns when a rule requires one or weighs one above 0.15;
  - relative features that blend in a CSS-px band (`smallRelativeSize`, `singleLineHeight`) cap
    its share at 15 %;
  - `resolution.allowAbsolutePx: false` removes absolute px from a rule entirely.

## Precedence

Rule directories are loaded in order: this built-in folder first, then each `--rules <dir>` passed
to `uxc` in the order given. A later file with the same `id` replaces the earlier one, and the
override is reported as a warning. The effective rule set's digest is recorded in every run
manifest, so a rule change appears as environment drift in `uxc validate`.

## Tests are mandatory

The constitution requires every grammar rule to have automated tests (§ Testing Requirements). Every
rule file needs a test class following the **rule test matrix** (tasks.md, Conventions):

- positive, negative and ambiguous examples;
- white-on-white, for input-like and container rules;
- 1× and 2× resolutions;
- at least two border colours (including none);
- radii 0, 4, 12 and pill;
- a Bootstrap-like palette and a custom palette.

Rules that recognise constructs present in a curated mock-up (`tests/golden/curated/`) must also
pass against that mock-up's human-confirmed ground truth (constitution § Task Prerequisite: Curated
Mock-ups).

## The schema copy

`grammar-rule.schema.json` here is a byte-identical copy of
`specs/001-pxr-ux-to-html/contracts/grammar-rule.schema.json`, and a contract test (T049) enforces
this. To change the schema, edit the contract first, then copy it here unchanged.
