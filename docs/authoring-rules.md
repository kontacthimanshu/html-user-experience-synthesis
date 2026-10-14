# Authoring grammar rules

uxc recognises controls, containers, text roles and media through a **data-driven grammar**: one JSON rule per construct,
scored over named **feature extractors**. A new UI construct is usually supported by writing a rule file, with no engine
change (constitution principle XI; spec FR-188–FR-192; research R-007). This guide covers how to write a rule, test it
and ship it. The [feature catalogue](#feature-catalogue) at the end lists every extractor a rule can use.

The schema is [`rules/grammar-rule.schema.json`](../rules/grammar-rule.schema.json). The built-in rules and their layout
are described in [`rules/README.md`](../rules/README.md).

## Anatomy of a rule

```jsonc
{
  "id": "star-rating",                  // unique across the rule set; the file is star-rating.rule.json
  "version": "1.0.0",                   // recorded with every classification (uxc explain names it)
  "target": "StarRating",               // the candidate type it produces
  "kind": "control",                    // control | container | text | media
  "interactive": true,                  // false for kind "text"; see "Ambiguity" below
  "appliesTo": ["Rectangle", "RoundedRectangle", "CompositeRegion"],   // primitive types it inspects
  "requires": [                         // hard predicates: all must hold (feature value ≥ min, default 0.5)
    { "feature": "visibleBoundary" },
    { "feature": "centeredContent", "min": 0.75 }
  ],
  "evidence": [                         // weighted, additive; weights should sum to 1
    { "feature": "centeredContent", "weight": 0.20 },
    { "feature": "labelAbove", "weight": 0.15 }
  ],
  "counterEvidence": [                  // subtracts from the score
    { "feature": "darkFill", "weight": 0.20 }
  ],
  "thresholds": { "probable": 0.60, "confirmed": 0.80, "ambiguityMargin": 0.05 },
  "resolution": { "relativeTo": "fontXHeight", "allowAbsolutePx": true },
  "states": [ { "state": "checked", "when": { "feature": "checkGlyphInside", "min": 0.6 } } ],
  "propagation": { "enabled": true, "minSimilarity": 0.9, "bonus": 0.1, "maxCounterEvidence": 0.2 },
  "description": "One sentence: what the construct looks like."
}
```

Comments and trailing commas are allowed. Required fields: `id`, `version`, `target`, `appliesTo`, `evidence`,
`thresholds`. A feature reference may carry `params` (an object the extractor reads) and `min` (for `requires` and `when`).
Rule-level `tolerances` are named values that features read, relative to `resolution.relativeTo` unless the name ends
in `Px`.

## How a rule scores

For each VOM element whose primitive type is in `appliesTo`, and for which every `requires` predicate holds, the rule
computes:

```text
score = clamp(Σ weight × value(evidence) − Σ weight × value(counterEvidence), 0, 1)
```

Feature values lie in [0, 1]. Scoring is purely additive: no single feature decides (FR-044), and there is no OR. To
express alternatives, give each a weight. The score maps to a confidence state: **Confirmed** at or above `confirmed`,
**Probable** at or above `probable`, otherwise **Unknown**. Two candidates within `ambiguityMargin` of each other are
**Ambiguous**.

- **Ambiguity.** When an interactive and a non-interactive candidate are within the margin, the non-interactive one wins,
  so uxc never generates a false affordance (FR-212). `priority` breaks exact ties only.
- **Every candidate is kept.** `candidates.json` records every rule's score and evidence, and
  `uxc explain <run> --element <id> --all-candidates` shows them, sorted. Write counter-evidence for the near misses you
  see there.
- **Unknown is a result.** An element no rule reaches Probable on is preserved generically (CSS region or raster crop),
  never dropped.

## Measure relatively

Rules must recognise the same control at 1× and 2× and at any page size (FR-114–FR-117). Prefer features that measure
relative to the font x-height, the sibling median, the page width or the local density (`resolution.relativeTo`).
Absolute-pixel extractors are marked **secondary** in the catalogue. They are secondary evidence only:
`uxc rules validate` warns when a rule requires one or weighs one above 0.15. Set `resolution.allowAbsolutePx: false` to
exclude them from a rule entirely.

## Workflow

1. **Start from a neighbour.** Copy the closest built-in rule, or write a new file under your own directory, not in
   `rules/`.
2. **Validate:** `uxc rules validate my-rules/` checks the schema plus what the schema cannot: `0 < probable < confirmed ≤ 1`,
   non-negative weights, and every feature name registered.
3. **Load it:** `uxc generate mock.png --out out --rules my-rules/`. Directories load in order: built-in `rules/` first,
   then each `--rules` in the order given. A later file with the same `id` replaces the earlier one, with a warning.
   `uxc rules list --rules my-rules/` shows the effective set. The set's digest is recorded in the run manifest, so a rule
   change shows up as environment drift in `uxc validate`.
4. **Explain:** `uxc explain out --element vom:00012` shows the winning rule and version, each evidence item's feature,
   value, weight and contribution, and the competitors.
5. **Test** along the rule test matrix (constitution § Testing Requirements): positive, negative, ambiguous,
   white-on-white, 1× and 2×, border colours, radii, and Bootstrap-like versus custom styles. Build the cases with
   `MatrixBuilder` in `tests/Uxc.Testing`, and add a golden (`tools/golden/*.py` → `uxc golden render`) when the construct
   deserves an end-to-end check.

`tests/golden/rules/star-rating.rule.json` is a complete extension: a new control recognised with existing extractors
only (US13; quickstart Scenario E).

## Listing the effective rules

```text
uxc rules list [--rules <dir>…] [--json]
```

The human form prints one line per rule (`id version target kind directory`). `--json` gives the envelope every command
uses: `data.rules` in load order, and `data.digest`, the digest the run manifest records. An excerpt:

```json
{
  "command": "rules list",
  "data": {
    "digest": "sha256:d7d830348cc930e999d6e38bb6e1c35e6528b411ee7309ff4a59918e9507376c",
    "rules": [
      {
        "directory": "<repo>/rules",
        "file": "<repo>/rules/containers/accordion.rule.json",
        "id": "accordion",
        "kind": "container",
        "target": "Accordion",
        "version": "1.0.0"
      },
      {
        "directory": "<repo>/rules",
        "file": "<repo>/rules/controls/text-input.rule.json",
        "id": "text-input",
        "kind": "control",
        "target": "TextInput",
        "version": "1.3.0"
      }
    ]
  },
  "exitCode": 0,
  "status": "accepted",
  "warnings": []
}
```

## Feature catalogue

Generated from the feature-extractor registry by `tests/Uxc.Contract.Tests/AuthoringRulesDocTests.cs`, which fails when
this section drifts from the code. A new extractor is a public parameterless `IFeatureExtractor` in `Uxc.Grammar`,
registered automatically by name. Its class `<summary>` supplies the description below.

<!-- feature-catalogue:begin (generated by AuthoringRulesDocTests; UXC_BLESS_DOCS=1 to regenerate) -->
120 built-in features, grouped by the namespace of their extractor. **Secondary** marks an absolute-px measurement (secondary evidence only, at most 0.15).

### Absolute (2)

| Feature | What it measures | Secondary | Used by built-in rules |
| --- | --- | --- | --- |
| `absoluteControlHeight` | The height is 24–72 CSS px (a single-line control at common sizes). | yes | — |
| `absoluteSmallSize` | The longer side is 8–24 CSS px (a checkbox, radio, dot or icon at common sizes). | yes | — |

### Containers (32)

| Feature | What it measures | Secondary | Used by built-in rules |
| --- | --- | --- | --- |
| `activeItem` | (navbar, sidebar, tabs, pagination; a state): one item stands out: its colour (a text's ink, a box's fill) differs from every other item's (ΔE00 above 8), the others sharing one colour. |  | `navbar`, `pagination`, `sidebar`, `tabs` |
| `containsChildRegions` | What the candidate holds (FR-077: size alone is never enough). |  | `accordion`, `alert`, `breadcrumb`, `card`, `dialog`, `fieldset`, `form`, `form-group`, `grid`, `list`, `modal`, `navbar`, `pagination`, `panel`, `section`, `sidebar`, `table`, `tabs`, `toolbar`, `tooltip-like` |
| `currentItem` | (breadcrumb; a state): the items in a row share one colour (links) except the last, which differs (the current page, plain). |  | `breadcrumb` |
| `cutsContent` | (dialog): the candidate floats over the page: text outside it is cut off at its left or right edge (ends or starts within half a scale unit of it, at least two device px, across its height). |  | `dialog` |
| `darkFill` | (tooltip): the candidate's fill is dark (relative luminance at most 0.08). |  | `tooltip-like` |
| `hasShadow` | A drop shadow around the candidate (read by boundary analysis from the raw pixels): 1, else 0. |  | — |
| `headerBand` | (a panel): the top member is a band of its own fill, at least 35 % of the width (a pill's ends narrow it) and starting within two scale units of the top, holding text, its fill ΔE00 above 2 from what lies under and be… |  | `card`, `panel` |
| `headerRowDistinct` | (tables): the first row of text stands apart from the second: a different background behind it (ΔE00 above 0.5: stripes and header bands are subtle), a heavier rule under it than under the second, or heavier strokes (… |  | `grid`, `table` |
| `itemsOnRule` | (tabs): two or more text items in one row stand on a rule: a thin line under them (within one scale unit of their bottoms) spanning at least all of them. |  | `tabs` |
| `labelledControlPair` | (a form group): the group holds one control and one label directly above it or to its left (help text below it is allowed): the gap between them from six scale units → 0 to 1.5 → 1. |  | `form-group`, `section` |
| `labelledFieldCount` | (a form): the labelled controls below the candidate, at any depth: a box with a text directly above it (within 1.5 scale units, left-aligned) or to its left (within three, overlapping it vertically). |  | `accordion`, `form` |
| `leadingIcon` | (alert): the first row of items starts with a small mark (at most three scale units, roughly square) followed by text. |  | `alert` |
| `legendOnTopEdge` | (a fieldset): a line of text straddles the top edge (its middle within its own half height of the edge, plus a device pixel), starting inside the left half of the width: 1, else 0. |  | `card`, `fieldset` |
| `openItem` | (accordion; a state): among stacked boxes, one directly under another (within half a scale unit) is at least 1.5 times as tall as the others' median: an item's body is open. |  | `accordion` |
| `overlaysWithBackdrop` | (a modal): it sits on a backdrop, a low-chroma mid-grey surround (relative luminance 0.05–0.45) at most 60 % as light as its own fill: 0.5; and it is centred across the page (its centre within 2 % of the width of the… |  | `modal` |
| `pointerTail` | (tooltip): a pointer leaves the candidate's top or bottom edge: its own fill continues past the box in a narrow tail (at most 30 % of its width, at most 40 % of its height deep), within its pixels or as a small piece… |  | `tooltip-like` |
| `repeatedChildArrangement` | Members repeat (FR-078): the largest set of one size (box members when two or more, else text; thin rules are not members that repeat): three or more score 1, two 0.5, none 0. |  | `accordion`, `form`, `grid`, `list`, `navbar` |
| `rowColumnGrid` | (tables, grids; FR-107): cells (equal box members, else text) in two or more rows and columns, each sharing its left or right edge with a cell of another row: the share of such cells, when there are at least two rows… |  | `grid`, `table` |
| `rowOfEqualBoxes` | (toolbar, pagination): boxes of one size in one row, each 1.5 to six scale units tall and at least 1.5 wide (buttons, not separator marks): three or more score 1, two 0.5, else 0. |  | `pagination`, `toolbar` |
| `separatedItems` | (breadcrumb): text items in one row with a small mark (at most 1.5 scale units wide and the items' height) between each neighbouring pair: two or more separators score 1, one 0.5, none 0. |  | `breadcrumb` |
| `sharedBackground` | The candidate's own fill differs from what surrounds it (ΔE00 above 2): its members share it. |  | `alert`, `card`, `section` |
| `sharedBaselines` | (tables, toolbars): text sharing a row shares its baseline (within 0.15 scale units, at least a device pixel): the share of text in rows of two or more that does; 0 when no row holds two. |  | `table` |
| `sharedBorder` | A border ring, the candidate's own outline, or thin outline pieces along at least two of its edges, inside it or hugging it from outside (a 1 px outline around a pill is detected as its straight runs, apart from the f… |  | `card`, `fieldset`, `panel`, `section` |
| `singleColumnStack` | (list): two or more items stacked in one column: the share sharing the first item's left edge (within half a scale unit), times the evenness of the gaps between them (smallest over largest, 0.3 → 0 to 0.7 → 1). |  | `list`, `sidebar` |
| `singleRowContent` | (alert, tooltip): the text below the candidate in one row: 1; two rows 0.5; more 0. |  | `alert`, `tooltip-like` |
| `spansHeightSide` | (a sidebar): at least 85 % of the page height (60 % → 0), against the left or right edge (within 1 % of the width; 5 % → 0), and narrow (at most 30 % of the width; 40 % → 0). |  | `sidebar` |
| `spansPageWidthTop` | (a navbar): at least 95 % of the page width (70 % → 0), at the top (within 2 % of the height; 10 % → 0), and a bar (at most 15 % of the height; 25 % → 0). |  | `navbar` |
| `stackedChevronHeaders` | (accordion): boxes holding a small mark (at most 60 % of their height) in their right fifth, a disclosure chevron: two or more score 1, one 0.5, none 0. |  | `accordion`, `list` |
| `stripedRows` | (tables): the backgrounds behind the body rows alternate: each differs from the next (ΔE00 above 0.5) and matches the one after it. |  | `grid`, `table` |
| `titleAtTop` | The topmost member (under an eyebrow leading it) is a line of text alone on its row (or a band holding one, as a panel header), with content below it: its left edge aligned with something below scores 0.4, its size ag… |  | `card`, `dialog`, `modal`, `section` |
| `uniformInnerPadding` | The content (its members' union) keeps its distance from the left, top and bottom edges (the right edge follows the text): the smallest of the three insets from 0 → 0 to one scale unit → 1, times the evenness of the t… |  | `card` |
| `whitespaceEnclosure` | Whitespace on every side: the smallest gap to a sibling beside it (overlapping it across that side), or to its parent's edge, from 0 → 0 to 1.5 scale units → 1. |  | `card`, `form-group`, `grid`, `panel`, `section` |

### Controls (28)

| Feature | What it measures | Secondary | Used by built-in rules |
| --- | --- | --- | --- |
| `amongControls` | The element sits among controls: inside a form (as `insideForm`), or in a row of other boxes (vertical centres within a quarter of their height; for a box, heights within 25 %; for text, boxes 2–5 times its height: bu… |  | `button` |
| `buttonEmphasis` | What makes a button stand out from its surroundings: a fill that differs from them (ΔE00 2 → 0 to 15 → 1, as `fillContrastToParent`) or an outline that does (its edge colour, ΔE00 5 → 0 to 15 → 1), whichever is higher… |  | `button` |
| `buttonVariant` | Whether the element looks like the variant named by the `variant` param (FR-065): `primary` (a chromatic fill, chroma ≥ 30, not red), `danger` (a red fill), `secondary` (a grey fill, chroma < 15), `outlined` (no fill… |  | `button` |
| `captionInside` | A caption drawn inside the element. |  | `badge`, `status-label`, `tag-chip` |
| `centerDotPresent` | A compact round mark at the centre of a small control (a selected radio's dot): the largest mark blob is centred (within 15 % of the control's size), 20–65 % of its width, round (squareness ≥ 0.7) and solid (≥ 60 % of… |  | `checkbox`, `radio-button` |
| `checkGlyphInside` | A check-like stroke inside a small control: the marks span at least 40 % of the interior in both directions, roughly as wide as tall (0.55–1.8), yet are sparse (10–55 % of their box), as a stroke is, unlike a solid do… |  | `badge`, `checkbox`, `radio-button` |
| `containsChildControls` | The element holds control-like boxes of its own: children that are boxes (rectangles, rounded rectangles, latent boundaries) or circles at least 1.2 local scale units in both directions. |  | `dialog`, `fieldset`, `form`, `latent-text-area`, `modal`, `text-area` |
| `enclosingOutline` | An outline encloses the element close to every side, as a checkbox's square or a radio's circle does: of the twelve inward edge rays (EdgeRays), the share stopping within 15 % of the element's size, 0.75 → 0 to 1 → 1. |  | `icon` |
| `filledInterior` | A small control filled with a colour that stands out from its surroundings (ΔE00 12 → 0 to 25 → 1), as a checked checkbox or a selected control is. |  | `checkbox` |
| `filledProgressPortion` | The track is in two colours, a filled part and the rest (ΔE00 ≥ 15 between them), changing once, each at least 5 % of its length; the thumb, if any, is skipped. |  | `progress-bar`, `slider` |
| `indeterminateBar` | A short solid horizontal bar centred in a small control: aspect ≥ 2.5, at most 30 % of the interior tall, 35–85 % of it wide, solid (≥ 70 %), centred within 15 %. |  | `badge`, `checkbox`, `radio-button` |
| `innerCircleInCapsule` | A capsule-shaped control (aspect 1.3–3.6) holding a round knob 40–95 % of its height. |  | `badge`, `button`, `toggle` |
| `innerCirclePosition` | The knob sits at the end named by the `side` param (`left` or `right`, default right: "on"): its centre beyond 65 % of the width from the other end scores 1, the middle 0. |  | `toggle` |
| `longThinTrack` | A long, thin horizontal track: length ÷ thickness 5 → 0 to 10 → 1, and the thickness at most 1.6 local scale units (2.5 → 0), and evenly thick along most of it (60 % of its columns within 20 % of the thickness → 1, 40… |  | `progress-bar`, `slider` |
| `magnifierIconLeft` | (its lens must be enclosed: the unmarked pixels inside it never reach the mark's box edge): a magnifier at the left of a field: the leftmost mark starts in the left 25 %, is about square (≥ 0.75), 25–75 % of the inter… |  | `latent-text-input`, `search-input`, `select`, `text-input` |
| `maskedDots` | A masked value (password masking) in any mask character and of any length: a run of at least four copies of one glyph inside a field. |  | `latent-text-input`, `password-input`, `select`, `text-input` |
| `mediaKind` | The MediaClassifier put the element in the kind named by the `kind` parameter (a MediaKind name): 1 when it did, else 0 (tasks.md T159; FR-099). |  | `icon` |
| `numericSpinner` | An up/down spinner at the right of a field: in the last 15 % (at most 1.2 heights), two marks stacked one above the centre and one below, close together (a gap of at most 1.5 arrow heights: a scrollbar's arrows at the… |  | `latent-text-input`, `numeric-input`, `select`, `text-input` |
| `optionRowsStacked` | Three or more lines of text stacked inside a box at a regular pitch (variation ≤ 0.2 → 1, 0.4 → 0) and left-aligned (spread of their left edges ≤ 0.5 scale units → 1, 1 → 0), as list options are. |  | `latent-text-area`, `list-box`, `panel`, `text-area` |
| `photographicTexture` | The element holds photographic content: many distinct colours (each channel quantised to 16 levels) among its pixels inside its shape (within a round shape's circle), 16 → 0 to 48 → 1. |  | `avatar`, `icon`, `image`, `radio-button` |
| `placeholderLikeText` | The field's first inner text is low-contrast against the field (WCAG contrast 5 → 1 to 7.5 → 0; below 1.5 it is not text at all), darker than a light field (a white caption on a filled button is not a hint), and start… |  | `latent-text-input`, `search-input`, `text-input` |
| `resizeAffordance` | A resize grip in the bottom-right corner of a tall field: marks in a corner square of 1.4 local scale units (6–18 CSS px) while the bottom-left and top-right corners of the same size stay clear (at most a quarter as m… |  | `text-area` |
| `rowSelectionHighlight` | The number of text rows lying on a highlight band (a full-width row colour, from the box's left edge, that differs from the box's own, by ΔE00 ≥ 8). |  | `card`, `latent-text-area`, `list-box`, `text-area` |
| `sameSizeSiblings` | Non-text siblings of the element's width and height (each within 10%, at least one device pixel) that share its left edge (a vertical group) or its top edge (a horizontal group), within a quarter of its size. |  | `checkbox`, `icon`, `radio-button`, `toggle` |
| `scrollbarAffordance` | A scrollbar thumb at the right edge of a box: a mark in the right 15 % that is narrow (≤ 10 % of the width and ≤ 1.5 scale units), at least 2.5 times as tall as wide and at least 20 % of the height, scores 1; with no… |  | `card`, `latent-text-area`, `list-box` |
| `selectIndicatorRight` | A small single indicator (a chevron, arrow or triangle) in the right zone of a field (the last quarter, at most 1.5 heights): at most 60 % of the interior tall, wider than tall (1.1–3.5), vertically centred within 20… |  | `latent-text-input`, `list-box`, `select`, `text-input` |
| `thumbOnTrack` | A thumb on the track: columns where it is at least 1.5 times its thickness, forming a roughly square bulge (squareness 0.6 → 0 to 0.85 → 1) whose height is 1.4 → 0 to 1.8 → 1 times the thickness (a thumb barely wider… |  | `progress-bar`, `slider` |
| `underlinedText` | A line under the element's text: a pixel row from just inside its bottom to 0.6 local scale units below it whose longest run of ink spans at least 85 % of the element's width, thin (at most 2 CSS px or a quarter scale… |  | `button`, `link` |

### Geometric (22)

| Feature | What it measures | Secondary | Used by built-in rules |
| --- | --- | --- | --- |
| `adjacentTextRight` | The nearest element to the right is text, close (default up to 2 x-heights, gone at 5), and vertically centred with the element (the label of a checkbox, radio or toggle). |  | `avatar`, `badge`, `checkbox`, `icon`, `radio-button`, `toggle` |
| `alignedFormStructure` | The element belongs to a left- (or right-) aligned sibling column that mixes text and boxes, as label/control stacks do. |  | `list-box`, `numeric-input`, `password-input`, `search-input`, `select`, `text-area`, `text-input` |
| `aspectRatio` | Width ÷ height within [`min`, `max`] (params; defaults 2 and ∞: wider than tall, as fields are), falling off over `softness` (default 0.5 of the bound) outside. |  | `checkbox`, `icon`, `text-area` |
| `capsuleLike` | A pill: fully rounded ends (radius ≈ half the shorter side) on an elongated box. |  | `badge`, `toggle` |
| `centeredContent` | The content (inner text, else all children, else an opaque region's marks) is centred in the element (a text element is its own content and scores 1): horizontally (offset ≤ the `center` tolerance × scale, default 0.5… |  | `button`, `password-input`, `search-input`, `select`, `status-label`, `text-input` |
| `circleLike` | A circle, or a near-square ellipse or fully rounded square. |  | `avatar`, `checkbox`, `icon`, `image`, `radio-button` |
| `expectedPadding` | Content sits inside the element with control-like insets: the smallest inset is within the band (default 0.5–5 x-heights) and the top and bottom insets roughly match (ratio 0.3 → 0 to 0.55 → 1; ink boxes are lowered b… |  | `button`, `numeric-input`, `password-input`, `search-input`, `select`, `text-area`, `text-input` |
| `explicitBorderAbsent` | 1 when no border ring or outline is drawn; 0 when one is. |  | — |
| `fillContrastToParent` | ΔE00 between the element's fill (composited by its opacity) and its parent's, from `minDeltaE` (default 2) → 0 to `fullDeltaE` (default 15) → 1. |  | `badge`, `image`, `ribbon`, `status-label`, `tag-chip` |
| `innerText` | Text drawn inside the element (a value, placeholder or caption). |  | `select`, `text-input`, `toggle` |
| `insideForm` | The element sits among labelled controls: box-shaped siblings with a label above or to the left (`labelAbove` or `labelLeft` ≥ 0.5). |  | — |
| `labelAbove` | The nearest element above is text, close (gap in the band; default up to 2.5 x-heights, gone at 6) and left-aligned with the element (\|Δx\| within tolerance → 1, falling to 0 at 2 scales). |  | `alert`, `button`, `list-box`, `numeric-input`, `password-input`, `progress-bar`, `search-input`, `select`, `slider`, `text-area`, `text-input` |
| `labelLeft` | The nearest element to the left is text, close (default up to 3 x-heights, gone at 8) and vertically centred or top-aligned with the element. |  | — |
| `leftInnerPadding` | Content starts a short inset from the left (an inset in the band; default 0.5–4 x-heights) and leaves clearly more room on the right (right ÷ left inset 1.5 → 0 to 3 → 1), as typed text does. |  | `button` |
| `multiLineGeometry` | Taller than a single line — several lines of height against the local scale — or holding two or more rows of text. |  | `latent-text-area`, `list-box`, `status-label`, `tag-chip`, `text-area` |
| `rectangleLike` | A rectangle, a rounded rectangle whose radius is small against its shorter side, or a latent (inferred) boundary. |  | — |
| `repeatedSibling` | Siblings repeating the element (same type, size, colours and radius; the spatial graph's `RepeatedWith`): one repeat scores 0.75, two or more 1, times the mean similarity. |  | `button`, `checkbox`, `form-group`, `password-input`, `radio-button`, `search-input`, `text-input` |
| `roundedCorners` | A visible corner radius, judged against the shorter side and against the local scale. |  | — |
| `sameWidthAsSiblings` | Other box-shaped siblings with the element's width (within tolerance): one scores 0.75, two or more 1. |  | `numeric-input`, `text-area` |
| `singleLineHeight` | The height of one line of text plus padding, against the local scale; contained text in more than one row lowers it. |  | `button`, `card`, `numeric-input`, `panel`, `password-input`, `search-input`, `select`, `status-label`, `tag-chip`, `text-input` |
| `smallRelativeSize` | The longer side is small against the local scale (checkbox, radio, dot, icon). |  | `avatar`, `badge`, `button`, `checkbox`, `icon`, `image`, `radio-button`, `toggle` |
| `visibleBoundary` | The strongest drawn edge: a border ring or outline (1), a drop shadow (0.8), a gradient (0.6), or a fill contrasting with the parent (ΔE00 2 → 0, 10 → 1). |  | `list-box`, `numeric-input`, `password-input`, `search-input`, `select`, `text-area`, `text-input`, `unknown-control` |

### Latent (7)

| Feature | What it measures | Secondary | Used by built-in rules |
| --- | --- | --- | --- |
| `innerTextWeight` | Text inside the box (a value or a placeholder): any text element it contains scores 1. |  | `latent-text-area`, `latent-text-input` |
| `labelAboveWeight` | A text line directly above the box, left-aligned with it: its bottom 0–1.5 scale units above the box's top scores 1 (3 units → 0), its left edge within half a unit of the box's, and no wider than the box. |  | `latent-text-area`, `latent-text-input` |
| `leftAlignmentWeight` | The box's left edge is a column the page shares: other labels and field-like boxes start within half a scale unit of it. |  | `latent-text-area`, `latent-text-input` |
| `repetitionWeight` | The box repeats down its column: other field-like boxes of its size (width and height within 10 %) starting on its left edge (within half a scale unit). |  | `latent-text-input` |
| `siblingWidthWeight` | Other field-like boxes have the box's width (within 5 %, at least a device pixel or two): two or more score 1, one 0.75, none 0. |  | `latent-text-area`, `latent-text-input` |
| `standardHeightWeight` | The box has a single-line field's height: the modal height of the page's other field-like boxes, else 4.5 scale units. |  | `latent-text-area`, `latent-text-input` |
| `whitespaceBoundaryWeight` | The box's edges run through whitespace: no drawn element crosses them (text and marks lie wholly inside or wholly outside), and its one-pixel outline is the colour around it (ΔE00 < 5) along 90 % → 0 to 99 % → 1 of it… |  | `latent-text-area`, `latent-text-input` |

### Text (14)

| Feature | What it measures | Secondary | Used by built-in rules |
| --- | --- | --- | --- |
| `actionWording` | The recognised caption is a command: its first word (or the whole caption) is in the action-verb list (`rules/vocabulary/action-verbs.en.json`, or the rule's `verbs` parameter). |  | `status-label`, `tag-chip` |
| `affordanceGlyph` | A chevron or arrow at the element's right end: a sparse mark 0.6–2.5 x-heights tall, set apart. |  | — |
| `dismissGlyph` | A × — either the element itself (a small, square-ish mark) or a mark set apart at its right end (a chip's dismiss glyph). |  | `tag-chip` |
| `inDataColumn` | In a column of at least two alike peers (the same kind, similar height), on rows with other cells. |  | `button`, `status-label`, `tag-chip` |
| `inTableCell` | On a row of at least three peers, with another such row above or below it in its column (a grid). |  | `status-label` |
| `lowContrastOversizedText` | A watermark — text at least 1.6× (full at 2.5×) the page's body x-height, whose ink contrasts with its background by at most 1.8:1 (full at 1.25:1). |  | `decorative-text`, `heading`, `section-heading` |
| `marksInsideFill` | Ink set inside the element's own fill (a ribbon's lettering, tasks.md T187): on each row of its box, pixels other than its fill colour lying between that row's first and last fill pixels. |  | `ribbon` |
| `metadataRowPlacement` | Beside small text on its row (within three x-heights), inside a container rather than on the page, and not under a field: a card's line of date, author or status. |  | `button`, `status-label` |
| `numericOnlyContent` | The recognised text is a number or count (digits with separators, a sign, % or +). |  | `badge`, `status-label`, `tag-chip` |
| `precedesHeading` | An eyebrow's placement (tasks.md T187; FR-210): the nearest text line or control below the element, aligned with it (overlapping horizontally, or left edges within one x-height), is text clearly larger than it (1.3× i… |  | `eyebrow-text`, `section-heading` |
| `relativeSizeToControls` | Smaller than the page's interactive controls: its height at most three quarters of their median height (1), at least 95 % of it (0). |  | — |
| `repeatedVariedShortText` | At least two alike peers along its row or its column (whichever holds more), each with short text, whose texts are not all the same (by recognised words, else by the words' width). |  | `button`, `tag-chip` |
| `rotatedBaseline` | The element's ink runs along a slanted axis: the principal axis of its mark pixels is 20–70° from horizontal (full 30–60°) and clearly elongated. |  | `ribbon` |
| `toolbarOrFormFooterPlacement` | Under a field it lines up with and is unlike (a form footer, or a separator rule above it), or on a row of at least two other alike boxes at the top of its container (a toolbar). |  | `status-label`, `tag-chip` |

### TextRoles (15)

| Feature | What it measures | Secondary | Used by built-in rules |
| --- | --- | --- | --- |
| `belowControl` | The nearest element above is a control box, close (≤ 2.5 x-heights → 1, 6 → 0): help or validation text. |  | `paragraph` |
| `bodySizedText` | X-height near the page median (0.75–1.15× → 1, falling to 0 a quarter beyond). |  | `eyebrow-text`, `label`, `link`, `paragraph`, `vertical-text` |
| `heavierThanBodyText` | Stroke width above the page median (1.15× → 0 to 1.5× → 1): bold or display text. |  | `heading`, `section-heading` |
| `insideControl` | The text is drawn inside a control box (a value, placeholder or caption), not beside it. |  | `decorative-text`, `eyebrow-text`, `heading`, `label`, `paragraph`, `section-heading`, `vertical-text` |
| `labelsControl` | Proximity to a control it can label: the nearest element below is a control box, close (≤ 2.5 x-heights → 1, 6 → 0) and left-aligned with it; or the nearest element to the right is a control box, close (≤ 3 → 1, 8 → 0… |  | `button`, `decorative-text`, `eyebrow-text`, `heading`, `label`, `link`, `paragraph` |
| `largerThanBodyText` | X-height above the page's body-text median (1.1× → 0 to 1.4× → 1). |  | `button`, `decorative-text`, `eyebrow-text`, `heading`, `label`, `paragraph` |
| `leadsContainer` | The line is the first thing in its container: no sibling lies above it (wholly above its top), graphics apart; or it leads a section: right above it is text at least 1.2× its x-height, left-aligned with it, and right… |  | `heading` |
| `longText` | A long line, a sentence (length 8 x-heights → 0 to 16 → 1). |  | `paragraph` |
| `regularWeightText` | Stroke width no heavier than the page median (the complement of `heavierThanBodyText`). |  | `link`, `paragraph` |
| `sectionHeadingAboveControl` | The text over a single-line control ranks as a section heading rather than the control's label (T214; FR-215, research R-021). |  | `section-heading` |
| `shortText` | A short line, a few words (length 6 x-heights → 1 to 14 → 0). |  | `eyebrow-text`, `label`, `link`, `section-heading` |
| `singleTextLine` | No same-size line stacked directly above or below (the complement of `stackedTextLines`). |  | `decorative-text`, `eyebrow-text`, `heading`, `label`, `list-box`, `section-heading`, `vertical-text` |
| `stackedTextLines` | The line count of a block: 1 when another text line of the same size sits directly above or below (gap ≤ 1 x-height), left-aligned and overlapping, so the line is part of a multi-line paragraph; else 0. |  | `paragraph` |
| `textSizeRank` | The relative size rank among the page's body text lines (outside controls): the share of other lines with a smaller x-height (lines within 5 % count as ties, half each). |  | `heading` |
| `verticalText` | The line runs top to bottom (vertical writing-mode, a sidebar caption; T212): at least three times taller than wide and four x-heights long. |  | `vertical-text` |

<!-- feature-catalogue:end -->
