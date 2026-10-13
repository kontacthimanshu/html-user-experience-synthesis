# Data Model: PXR UX-to-HTML Compiler

**Feature**: `001-pxr-ux-to-html` | **Date**: 2026-10-05 | **Spec**: [spec.md](./spec.md) |
**Research**: [research.md](./research.md)

Entities follow the spec's Key Entities. Types are logical (C# records in implementation). All
coordinates are source pixels, origin top-left, `x` right, `y` down. Every collection has a
deterministic order (R-014). Serialised forms are defined in [contracts/run-artifacts.md](./contracts/run-artifacts.md).

---

## 1. Common value types

| Type | Fields | Rules |
| --- | --- | --- |
| `Box` | `x, y, width, height` (int) + `subPixel` (`dx, dy, dw, dh`, double, 1/64 px) | `width, height ≥ 1`; `minX=x`, `maxX=x+width−1` (same for Y) are derived, never stored separately (FR-017) |
| `Color` | `r, g, b, a` (byte) | Original value always kept (FR-152); hex `#RRGGBB[AA]` in JSON |
| `ElementId` | string, stage-prefixed: `px:`, `vom:`, `sem:`, `lay:`, `diff:`, `ctr:` (container hierarchy node, T114) + zero-padded ordinal | Stable for identical inputs (R-014) |
| `Confidence` | `score` ∈ [0,1], `state` ∈ {Confirmed, Probable, Ambiguous, Unknown} | `state` derived from score + thresholds (§7) |
| `EvidenceItem` | `feature` (string), `value` [0,1], `weight`, `contribution`, `detail` (string) | `contribution = value × weight` (negative for counter-evidence) |

---

## 2. UXMockup

| Field | Type | Notes / validation |
| --- | --- | --- |
| `id` | string | SHA-256 of file bytes (first 16 hex) |
| `sourceFormat` | enum PNG, JPEG, WEBP, BMP, GIF, TIFF, PXR | Others refused (FR-001) |
| `width`, `height` | int | ≤ `maxDimension` (default 4096) checked before allocation |
| `scaleFactor` | double | Default 1; > 0 (R-004) |
| `sourceViewport` | `width/scale × height/scale` | Derived |
| `sourcePath` | string | As given |
| `digest` | string | Full SHA-256 |

## 3. PXRDocument

| Field | Type | Notes |
| --- | --- | --- |
| `id` | string | Digest of PXR bytes |
| `mockupId` | string | → UXMockup (or `null` when PXR was the input, FR-005) |
| `pxrVersion` | string | `PXR1` |
| `pixelFormat` | RGB / RGBA | RGBA iff any alpha < 255 |
| `width`, `height` | int | |
| `converter` | `{ repo, commit, decoderVersion }` | From cssimg submodule (FR-008) |
| `matrix` | `PixelMatrix` (in memory only) | Never serialised into JSON; the `.pxr` file is the artefact |

Validation: decoded matrix must round-trip (`PxrRoundTripVerifier`) before analysis proceeds.

## 4. VisualPrimitive / VOMElement

`VisualPrimitive` is the detector output; `VOMElement` is the node it becomes in the VOM. One-to-one
except inferred (latent) elements, which have no detector primitive.

| Field | Type | Notes |
| --- | --- | --- |
| `id` | `vom:NNNNN` | |
| `primitiveType` | Rectangle, RoundedRectangle, Circle, Ellipse, Line, Polygon, TextRegion, IconRegion, ImageRegion, GradientRegion, CompositeRegion, UnknownRegion | FR-009 |
| `bounds` | Box | Absolute geometry, never discarded (FR-087, FR-089) |
| `fill` | Color? | |
| `gradient` | `{ kind: linear/radial, angle, stops[{offset, color}] }`? | |
| `border` | `{ color, widths{t,r,b,l}, style }`? | |
| `radius` | `{ tl, tr, br, bl }` (double px) | 1–2 px radii preserved (edge case) |
| `opacity` | double | |
| `shadow` | `{ dx, dy, blur, spread, color }[]` | Evidence + visual property |
| `edges` | `{ explicit: bool, kinds[] }` | border / contrast / line / shadow / outline / gradient |
| `boundaryKind` | Explicit, Latent | Latent only from §6 inference |
| `foregroundRegions` | ElementId[] | Internal glyphs/dots/checks |
| `parentId`, `childIds[]`, `siblingIds[]` | ElementId | Tree; siblings = same parent, ordered |
| `zOrder` | int | Estimated from occlusion/shadow (FR-023) |
| `confidence` | Confidence? | For inferred properties (latent boundary, z-order) |
| `sourceRegions` | `px:` ids | Traceability to PXR pixels (FR-020, SC-025) |
| `pixelSetDigest` | string | Hash of covered pixel set for render matching |
| `media` | PhotographicImage, Illustration, Logo, Icon, Glyph, Decorative, ControlIndicator? | IconRegion / ImageRegion only: `MediaClassifier` (T159, FR-099); the primitive also carries the measures and reason |

Validation: `childIds` bounds lie within parent bounds ± tolerance unless `Overlaps` edge exists;
every `px:` region appears in exactly one VOM element or a ledger `Merged/Suppressed` entry.

## 5. SpatialGraph / SpatialRelationship

| Field | Type | Notes |
| --- | --- | --- |
| `from`, `to` | ElementId | |
| `kind` | Contains, ContainedBy, Above, Below, LeftOf, RightOf, AlignedLeftWith, AlignedRightWith, AlignedTopWith, AlignedBottomWith, CenteredWith, SameWidthAs, SameHeightAs, Overlaps, Touches, Near, RepeatedWith | FR-026 |
| `measure` | double | Gap px, alignment delta px, or similarity |
| `tolerance` | double | Tolerance used (relative to local scale, FR-114) |

Edges are only materialised between siblings, parent–child, and k-nearest neighbours (k = 8) to keep
the graph O(n). Derived relational geometry (Gap, Padding, Margin, AlignedWith) lives here (FR-088).

## 6. ExplicitBoundary / LatentBoundary

Represented as `VOMElement.boundaryKind` plus a `BoundaryEvidence` record:
`{ elementId, kind: Explicit|Latent, evidence: EvidenceItem[], score }`. A latent boundary below the
`probable` threshold is retained as evidence only; the element is not created (US3-5).

## 7. GrammarRule (external) and SemanticCandidate

`GrammarRule` — schema: [contracts/grammar-rule.schema.json](./contracts/grammar-rule.schema.json).
Fields: `id`, `version`, `target`, `priority`, `appliesTo` (primitive types), `requires[]`,
`evidence[]` / `counterEvidence[]` (`feature`, `weight`, `params`), `thresholds {probable, confirmed}`,
`tolerances {}`, `states[]` (state rules), `resolution` (`relativeTo`: fontXHeight | siblingMedian | pageWidth).
Validation: weights ≥ 0; Σ evidence weights ≤ 1 (warning if ≠ 1); `0 < probable < confirmed ≤ 1`;
`feature` names must exist in the extractor registry; ids unique across the rule set.

`SemanticCandidate`:

| Field | Type |
| --- | --- |
| `elementId` | ElementId |
| `candidateType` | rule `target` |
| `ruleId`, `ruleVersion` | string |
| `confidence` | Confidence |
| `evidence[]`, `counterEvidence[]` | EvidenceItem |
| `sourceRegions[]` | `px:` ids |
| `propagatedFrom` | ElementId? (repetition propagation, FR-079) |

**Confidence state transition** (per element, after all rules evaluated):

```text
           score ≥ confirmed ─────────────► Confirmed ──► emit specialised control
 evaluate ─ score ≥ probable ─────────────► Probable  ──► generic + semantic hint (emit if emitProbable)
           top-2 within ambiguityMargin ──► Ambiguous ──► generic, both candidates kept
           otherwise ─────────────────────► Unknown   ──► UnknownControl / UnknownVisualRegion
 ManualOverride (any state) ──────────────► Confirmed (source = override)
 Repetition propagation: +bonus only if sibling structural similarity ≥ 0.9 and no counter-evidence
   exceeds 0.2 (FR-079/080); never crosses from Unknown to Confirmed in one step.
```

## 8. SemanticControl / SemanticContainer / PatternGroup / LayoutModel

`SemanticControl`: `id (sem:)`, `vomId`, `sourceGeometry` (its VOM element's Box, T127), `type` (SemanticTextInput … SemanticLabel, plus all FR-043
control types), `state` (checked, selected, indeterminate, on/off, enabled/disabled, active, focused,
error, success, open/collapsed, placeholder (a text field showing a hint, not a value; names an unlabelled field for
accessibility, T135), selectedValue, selectedOptions (list box) — only when visually grounded, FR-102/103), `text`,
`textRecognized` (bool; false ⇒ text preserved as raster, FR-095), `interactive` (bool), `mask` (a text-entry field showing a masked value — a password's dots, asterisks or any repeated glyph: `count`, `extent`, `ink`, `pitch`; its marks belong to the field, and it is never text). The
non-interactive styled-text types (SemanticTag, SemanticStatusLabel, SemanticRibbon,
SemanticEyebrowText, SemanticDecorativeText) are always `interactive = false`. A chip's dismiss glyph is
a separate child SemanticButton (FR-213). `textEffects` (TextEffectSet, below). `labelFor` (sem id;
a SemanticLabel without a resolved `labelFor` is emitted as plain text, FR-215). `relations`
(helpText, validationMessage, prefix, suffix, attachedButton — FR-104/105; `dismiss` — a tag's or status label's
dismiss button, nested in it and named "Remove <text>", FR-213, T191), `variant`
(primary/secondary/danger/outlined/icon-only/link-style for buttons), `confidence`, `explanationId`.
`headingLevel` (headings only: 1–6 by relative font size on the page — `HeadingRanker`, sizes within 8 % or 1.5 px
share a level, largest = 1, capped at 6; T136).

`TextEffectSet` (per text region, FR-214):
`{ uppercase, decoration { underline, lineThrough, overline, color, thickness }?, shadow { dx, dy, blur, color }[],
stroke { width, color }?, gradientFill { angle, stops[] }?, rotation { deg, band { length, thickness, shiftX, shiftY, fill }? }?, writingMode (horizontal | vertical-rl |
vertical-lr), confidence per effect, cssReproducible (bool per effect), fallbackReason? }`. An effect with
`cssReproducible = false` makes the whole text region raster-preserved, recorded with `fallbackReason`. A rotation's `band` (T215) is the band a corner ribbon's lettering is drawn on, in source device px:
a `length × thickness` box at the region's top-left corner, moved by `(shiftX, shiftY)` and rotated about its centre; the lettering
read upright on it is the control's text, its typography a `TextContent` on the control's own VOM element.

`ContainerNode` (owned by `Uxc.Containers`, the analysis-layer model): `{ id (ctr:), vomId, type, candidate, confidence, childIds[], state, inferred }`; `state` maps each holding state of the winning rule (`activeItem`, `currentItem`, `openItem`) to the `vom:` id of the item it names, else to its declared value. `Uxc.Semantic` maps each node 1:1 to a `SemanticContainer`. `Uxc.Containers` never references the semantic model (layering, plan.md).
Structural containers with no box of their own (form groups, forms, rows of items, stacks, tables, grids) are proposed by
`GroupProposer` and inserted as inferred `CompositeRegion` group elements (no fill) only when a container rule confirms them;
each proposal leaves `GroupEvidence { bounds, generator, candidateType?, score, vomId?, outcome }`, published in `vom.json`.
Elements found before grouping keep the candidate scoring of the ungrouped page (a group must not change what a control is).

`SemanticContainer`: `id`, `vomId?`, `layoutNodeId?`, `containerNodeId?`, `type` (SemanticPage … SemanticTable,
SemanticRow, SemanticColumn, SemanticFlexGroup, Unknown Container), `childIds[]`, `title` (sem id?),
`state` (active item, open/collapsed, current page — visually grounded; the active item is the semantic element of the node's named item, or of the control owning it when it is a text line), `confidence`.
SemanticRow, SemanticColumn and SemanticFlexGroup are created **only** from LayoutModel nodes
(Horizontal or Grid row → Row, track cell → Column, Flow → FlexGroup). They carry `layoutNodeId`
and `sourceGeometry`, never a control-type dependency (FR-074, FR-081). A derived horizontal row has its own node; a grid's rows and
cells, and a flow's group, record the grid or flow node they derive from, and their container lists them in place of
the items (LayoutContainerMapper, T122).

`PatternGroup`: `id`, `prototypeId`, `memberIds[]`, `commonGeometry`, `commonStyle`, `commonSpacing`,
`classificationConsistency` (0–1), `outlierIds[]`.

`LayoutModel` (node per container): `id (lay:)`, `containerId`, `kind` (HorizontalLayout,
VerticalLayout, GridLayout{rows, cols, tracks}, FlowLayout, AbsoluteOverlay, NestedLayout),
`orderedChildren[]`, `alignment {main, cross}`, `gaps {row, column}`, `padding {t,r,b,l}`,
`responsiveHints {stackBelow, spans per breakpoint}`, `realisation {kind: Linear|TwelveColumns|Tracks, spans[], reason}`
(T121, deterministic; none for an overlay), `sourceGeometry` (Box of each child, with the child's `vomId`
when it is drawn in the source — kept, FR-089), `confidence`. Layout is computed from the VOM + spatial graph only; it never reads
`SemanticControl.type` (FR-081, enforced by architecture test). An AbsoluteOverlay node is keyed to the overlaying element (its
`containerId`, with that element as its only child) and sits beside that element's own flow node, if any; consumers index
flow nodes by container and overlay nodes apart (T120).

**Geometry invariant** (T127; FR-089, SC-010): every control, container and layout child resolves to a source Box — a
drawn element's equals its VOM element's; a layout-derived container carries its own Box and `layoutNodeId`. The compile
pipeline asserts it on the published model (`GeometryInvariant`; a violation is an internal error, exit 6).

## 9. SemanticUIModel

`{ id, mockupId, page: SemanticContainer(root), controls[], containers[], layout[], patterns[],
textContent[], accessibility { labelLinks[], ariaAttributes[] }, styleRefs[], designTokens?,
unknownRegions[], overridesApplied[], title }`. Each `textContent` entry carries a `style { fontFamily, fontSize, fontWeight,
italic, lineHeight, letterSpacing, color, alignment, fontSubstitution }`: family, weight, size, letter spacing and a paragraph's
line height come from `FontMatcher` over the bundled fonts (T158/T161); `fontSubstitution` is the reason when the face is the
nearest bundled one rather than a match (FR-096), and every substitution is listed in the run report. `title` is the most prominent recognised heading's first line (largest,
then topmost, then lowest id), else `Untitled` (`PageTitleSelector`, T136). No HTML tag names, Bootstrap classes, or CSS text appear in
this model (FR-121, SC-008).

## 10. DesignTokenSet

`{ colors[{name, value, usageCount}], spacing[], radii[], shadows[], fontSizes[], fontWeights[], controlHeights[] }`.
A value becomes a token only if used ≥ 3 times with exact equality (after tolerance clustering ≤ 0.5 px
or ΔE00 ≤ 0.5); tokens never replace a differing source value (FR-159).

## 11. GeneratedUI

`{ id, semanticModelId, generatorProfile ("bootstrap-5.3"), bootstrapVersion, iconsVersion, files[{path,
sha256}], cssClassCount, rasterFallbackAreaRatio (includes unrecognised text area), sourceMap[{node,
selector?, semanticId, vomId, regionIds[]}], configDigest }`. `sourceMap` is serialised as
`artifacts/source-map.json` (contracts/run-artifacts.md §2). Every generated element except pure
layout wrappers has an entry that resolves through `sem:` → `vom:` → `px:` (SC-025).
`files[]` holds `vendor/bootstrap/bootstrap.bundle.min.js` (linked last, SRI-pinned) only when `--interactive` is on **and**
the model has a Modal, Accordion or Tabs container (`ScriptPolicy`, T137); otherwise the page has no `<script>`.

## 12. BrowserRender

`{ id, generatedUiId, chromeVersion, viewport {width, height, deviceScaleFactor}, screenshotPath,
renderPxrPath, environmentDigest, breakpoint ("source" | "sm" | …) }`.

## 13. VisualDifference

`{ id (diff:), category (Color, Position, Size, Boundary, Text, MissingRegion, UnexpectedRegion),
region Box, magnitude [0,1], sourceValue, generatedValue, sourceVomId?, renderVomId?,
correctionTarget { semanticId, property }?, resolved (bool), resolvedByIteration? }`.
Extracted by `DifferenceExtractor` (T149) for each matched pair, missing and unexpected meaningful region:

| Category | When | Correction property |
| --- | --- | --- |
| Position | centroid offset ≥ 1 px | `margin` |
| Size | width or height changes | `width` or `height` |
| Color | fill ΔE00 ≥ 5 | `color` (text), else `background-color` |
| Boundary | the borders differ | `border-width`, `border-color` or `border-radius` |
| Text | glyph IoU < 0.9 | `font-size`, `line-height` or `text-align` |
| MissingRegion | source with no match | `emit-generic` |
| UnexpectedRegion | render with no match | `remove`, on the smallest covering source element's semantic element |

The target is set when validation is given the Semantic UI Model; a VOM element without its own semantic element resolves
to its nearest VOM ancestor that has one.

## 14. ValidationReport

`{ id, runId, sourcePxr, renderPxr, breakpoint, components { color, position, size, boundary, text,
missingRegion, unexpectedRegion }, weights {…}, error E, visualSimilarity, threshold, hardGateFailures[]
(missing meaningful regions), passed (bool), semanticAccuracy? (only when golden expectations exist),
iterations[{n, similarity, correctionsApplied[]}], unresolvedDifferences[], validated (bool),
notice? (string; present when `validated = false`, the NOT VALIDATED text), environmentDrift[{item,
recorded, current}] (non-empty only after `uxc validate --accept-drift`), textEffectFallbacks[{semanticId,
effect, fallbackReason}] (FR-214, SC-027), disclaimer }`.

`passed = validated ∧ visualSimilarity ≥ threshold ∧ hardGateFailures = ∅`.

`breakpoints[]` (T151; research R-013): one entry per `--breakpoints` name, rendered at that width and the source height
(`render/<name>.png` / `.pxr`):

`{ name, width, height, scrollWidth, overflow, overlappingControls[], clippedText[], renderPng, regressions[] }`

- `overflow` is `scrollWidth > viewport`.
- Controls overlap by more than 1 px², neither inside the other.
- Text is clipped when an element's own text content exceeds its box by more than 1 px.

There is no fidelity score at a breakpoint, and `breakpoints` never changes `passed`.

`semanticAccuracy?` (T153; SC-017), only when golden expectations are supplied (the golden harness passes an
`expected.json`):

`{ expectations, perType[{ type, truePositives, expected, actual, precision, recall }] }`

- Expected items are the golden's controls and the containers that have a box.
- Produced items are the model's controls and containers, boxed by their VOM element, or by source geometry for a
  layout-derived container.
- Items are matched one-to-one at IoU ≥ 0.7, highest first, regardless of type; a match counts when both sides have the type.
- Precision and recall are each 1 when their denominator is 0.

It is never combined with `visualSimilarity`. The run report prints one line per
breakpoint, and `--breakpoints` with `--no-validate` is skipped with a note.

## 15. ManualOverride

`{ targetId, anchor Box, kind (controlType | containerType | layout | text | responsive | confidenceDecision),
value, author?, note? }` — schema in [contracts/overrides.md](./contracts/overrides.md).
Validation: target must resolve by id or by anchor IoU ≥ 0.8; unresolved overrides are reported, not
ignored silently.

## 16. RegionLedger and Run

`RegionLedgerEntry`: `{ regionId (px:), disposition (Recognized | Merged | Classified | SuppressedBackground | GenericPreserved | Split), targetId?, reason?, stage }`.
`Split` (T106) is intermediate, like `Recognized`: a region cut out of another along a latent separator registers with it,
naming the source `px:` region and the reason; it still needs exactly one terminal disposition. In `ledger.json` a split
region's row adds `splitFrom` and `splitReason`.
Invariant: after every stage each `px:` id has ≥ 1 entry; at end each has exactly one terminal disposition (R-015).
After each stage that produces the VOM (vom, latent, containers), every region still only `Recognized` must name a `vom:`
element that exists: a stage that drops an element is a ledger violation naming its regions (T141), not a later crash.

`LedgerReport` (T143; `Uxc.Core.Ledger`): `{ recognized, split, merged, classified, suppressedBackground, genericPreserved,
complete, rasterFallbackAreaRatio, rasterFallbackWarnRatio }`, each region counted once by its latest disposition. Above
`output.rasterFallbackWarnRatio` (default 0.25) it carries a warning. The compile report prints its summary
(`Ledger: complete, N regions — …` and `Raster fallback: x % of the page area (within|above the y % warning level)`), the
`--json` data adds `ledger.regions`, `ledger.complete`, `rasterFallbackWarnRatio` and `rasterFallbackExceeded`, and
`ledger.json`'s counts come from it.

`Run` lifecycle:

```text
Created → Ingested → Primitives → VOM → SpatialGraph → Inferred(controls, containers, text, patterns)
  → LayoutInferred → SemanticModel → Generated → Rendered → Validated
      ├─ passed ─────────────────────────────────────────────► Accepted
      ├─ failed ∧ correction enabled ∧ budget left → Corrected → Generated (loop)
      └─ failed ∧ (no correction ∨ budget exhausted) ────────► Reported (unresolved differences listed)
 any stage: ledger invariant violation ──────────────────────► Failed (exit 3)
```

`RunManifest` (payload of `uxc/run-manifest@1`; the run id is in the artefact envelope; serialised shape in
contracts/run-artifacts.md §5): `{ deterministic (bool), digests { config, fonts (font set), overrides?, rules },
inputs { mockup, pxr, scaleFactor }, versions { bootstrap, bootstrapIcons, chrome, cssimgCommit, ocr (default
"tesseract"; "none" when off), traineddata? (digest; null when OCR is off), uxc }, stages[{name, durationMs, artefacts[]}] }`.
No wall-clock start time is recorded: the manifest is a byte-identical output and only `durationMs` is exempt (FR-185; FR-187). `uxc validate`
compares `versions` and `digests.rules` with the current environment and refuses on drift unless
`--accept-drift` is given.

---

## Entity relationships

```text
UXMockup 1──1 PXRDocument 1──* VisualPrimitive 1──1 VOMElement *──* SpatialRelationship
VOMElement 1──* SemanticCandidate ──(winner)──► SemanticControl | SemanticContainer | Unknown
SemanticControl/Container *──1 PatternGroup?      SemanticContainer 1──1 LayoutModel node
{Controls, Containers, Layout, Patterns, Tokens?, Overrides*} ──► SemanticUIModel 1──* GeneratedUI
GeneratedUI 1──* BrowserRender (source + breakpoints) 1──* VisualDifference ──► ValidationReport
RegionLedger spans PXRDocument → SemanticUIModel; RunManifest spans the whole Run.
```
