# Contract: Run artefacts (serialised intermediate models)

**Feature**: `001-pxr-ux-to-html` | **Status**: Normative

Field-level semantics are in [data-model.md](../data-model.md); this contract fixes the **wire
format** so artefacts can be diffed, regression-tested and reprocessed (FR-200–FR-204).

## 1. Common encoding rules

- UTF-8 JSON, no BOM, `\n` line endings, 2-space indentation, object keys in **ordinal-sorted** order,
  arrays in the deterministic order defined by the data model (R-014).
- Numbers: integers as-is; doubles rounded to 1/64 (geometry) or 4 decimals (scores), invariant culture,
  no exponent notation.
- Colours: `"#RRGGBB"` or `"#RRGGBBAA"` (upper-case hex).
- Every artefact has a top-level envelope:

```json
{ "schema": "uxc/<artefact>@1", "runId": "…", "producedBy": "uxc 0.1.0", "inputDigest": "sha256:…", "payload": { } }
```

- Unknown fields are refused by readers of the same major schema version (strict), so drift is detected.

## 2. Artefacts

| File | Schema id | Payload |
| --- | --- | --- |
| `vom.json` | `uxc/vom@1` | `{ width, height, scaleFactor, elements: VOMElement[], boundaryEvidence` and the container inferrer's `groupEvidence` (T114: each proposed group's box, generator, best container reading and outcome: BoundaryEvidence[] }` — one evidence record per latent-boundary proposal, kept (`elementId` set) or not (evidence only; data-model §6) |
| `spatial-graph.json` | `uxc/spatial-graph@1` | `{ nodes: ElementId[], edges: SpatialRelationship[] }` |
| `candidates.json` | `uxc/candidates@1` | `{ byElement: { [vomId]: SemanticCandidate[] } }` — all candidates, not only winners |
| `semantic-model.json` | `uxc/semantic-model@1` | SemanticUIModel — must contain **no** HTML tag names or Bootstrap class names (checked by a contract test) |
| `layout.json` | `uxc/layout@1` | `LayoutModel[]` |
| `design-tokens.json` | `uxc/design-tokens@1` | DesignTokenSet (may be empty) |
| `ledger.json` | `uxc/ledger@1` | `{ regions: RegionLedgerEntry[], counts: { recognized, merged, classified, suppressedBackground, genericPreserved }, complete: bool }`; a region cut out of another along a latent separator (T106) also carries `splitFrom` (`px:`) and `splitReason` |
| `explanations.json` | `uxc/explanations@1` | `{ [semanticId]: { vomId, type, winner, competing[], sourceRegions[], ledger, overrides[] } }` — `winner`: `{ type, ruleId, ruleVersion, score, state, propagatedFrom?, evidence[], counterEvidence[] }` (null without a candidate), each evidence item `{ feature, value, weight, contribution, detail }`; `competing`: the other candidates sorted by score (then rule id), each `{ type, ruleId, ruleVersion, score, state }`; `sourceRegions`: the `px:` ids; `ledger`: the regions' disposition, `"px:00117 Classified → sem:00042"` (several joined by `; `) (T170/T171) |
| `validation-report.json` | `uxc/validation-report@1` | ValidationReport incl. `iterations[]`, `unresolvedDifferences[]`, and `disclaimer: "Visual similarity is a measured score, not a claim of perceptual equivalence."` |
| `run-manifest.json` | `uxc/run-manifest@1` | RunManifest (versions + digests needed to reproduce, FR-187) |
| `generation-inputs.json` | `uxc/generation-inputs@1` | `{ textLines: [{ elementId, bounds, baseline, xHeight, capHeight, strokeWidth, wordSpacing, alignment, color, background }], crops: [{ semanticId, vomId, path, source, usage, reason, masks[] }], covered: ElementId[], icons: [{ semanticId, glyph, codepoint, fontSize, offsetX, offsetY, ink }] }` — every input generation took from the pixels (T198), so `uxc regenerate` regenerates without reading any (FR-122, SC-009); written by compile, not by analyze |
| `source-map.json` | `uxc/source-map@1` | `{ entries: [{ node: "<html node path>", id: "<element id>", tag, selector: ".<css class>" or "#<id>", classes: [], semanticId?, vomId?, regionIds: ["px:…"] }] }` — every body element appears, the body included, in document order; every one has an `id` (a styled element's is its `sem-NNNNN`, any other's `<ancestor id>-<tag>-<n>`); layout wrappers and options have no `semanticId`, rows derived from layout alone no `vomId`; enables SC-025 traceability |

## 3. Minimal examples

```json
{ "schema": "uxc/ledger@1", "runId": "r-7f3a", "producedBy": "uxc 0.1.0", "inputDigest": "sha256:ab12…",
  "payload": {
    "complete": true,
    "counts": { "classified": 41, "genericPreserved": 3, "merged": 12, "recognized": 0, "suppressedBackground": 1 },
    "regions": [
      { "disposition": "SuppressedBackground", "reason": "page-background: largest component, no contained-control evidence", "regionId": "px:00000", "stage": "primitives" },
      { "disposition": "Classified", "regionId": "px:00117", "stage": "semantic", "targetId": "sem:00042" }
    ] } }
```

```json
{ "schema": "uxc/validation-report@1", "runId": "r-7f3a", "producedBy": "uxc 0.1.0", "inputDigest": "sha256:ab12…",
  "payload": {
    "breakpoint": "source", "environmentDrift": [], "threshold": 0.99, "validated": true, "visualSimilarity": 0.9931, "passed": true, "hardGateFailures": [],
    "components": { "boundary": 0.004, "color": 0.006, "missingRegion": 0.0, "position": 0.011, "size": 0.008, "text": 0.021, "unexpectedRegion": 0.002 },
    "weights": { "boundary": 0.10, "color": 0.30, "missingRegion": 0.15, "position": 0.15, "size": 0.15, "text": 0.10, "unexpectedRegion": 0.05 },
    "iterations": [ { "correctionsApplied": [], "n": 0, "similarity": 0.9874 }, { "correctionsApplied": ["diff:00003→sem:00042.padding.left"], "n": 1, "similarity": 0.9931 } ],
    "unresolvedDifferences": [],
    "disclaimer": "Visual similarity is a measured score, not a claim of perceptual equivalence." } }
```

## 4. Validation report semantics

- `passed = validated ∧ visualSimilarity ≥ threshold ∧ hardGateFailures = []`.
- `hardGateFailures` lists every meaningful source region with no matched render region.
- `semanticAccuracy` appears only when golden expectations are supplied; it is never combined with
  `visualSimilarity` (SC-017).
- `validated: false` (from `--no-validate`) forces `passed: false` and a leading `notice` field with the
  NOT VALIDATED text from contracts/cli.md §1.
- `textEffectFallbacks[]` lists `{ semanticId, effect, fallbackReason }` for every text region whose
  FR-214 effect could not be reproduced in CSS and was raster-preserved (SC-027).
- `environmentDrift[]` lists `{ item, recorded, current }` when `uxc validate --accept-drift` ran on a
  drifted environment; otherwise it is empty.

## 5. Run manifest

```json
{ "schema": "uxc/run-manifest@1", "payload": {
  "deterministic": true,
  "digests": { "config": "sha256:…", "fonts": "sha256:…", "overrides": null, "rules": "sha256:…" },
  "inputs": { "mockup": "sha256:…", "pxr": "sha256:…", "scaleFactor": 1 },
  "versions": { "bootstrap": "5.3.8", "bootstrapIcons": "1.13.1", "chrome": "153.0.8010.52",
                "cssimgCommit": "71e1f51…", "ocr": "tesseract-5.x", "traineddata": "sha256:…", "uxc": "0.1.0" },
  "stages": [ { "artefacts": ["artifacts/source.pxr"], "durationMs": 412, "name": "ingest" } ] } }
```

`durationMs` is excluded from determinism hashing.

`stages` lists the stages in run order. `text` (lines and OCR) runs right after `vom`, before scoring, so the grammar sees the
recognised words (T187). `fontVerification` (the estimated typography rendered and compared, `FontVerifier`) and then
`textEffectVerification` (T189) sit between `semantic` and `generate`. `fontVerification` appears when the run validates and
the model holds recognised text with an estimated face. It appears only when the
model holds a text effect that needs rendering (anything but uppercase) and the run validates; with `--no-validate` the
detected effects stand unverified, and a run note says so.

`digests.rules` is the canonical digest of the effective rule set (T179, `RuleSetDigest`): the rules
in effect after directory precedence, in id order, serialised as canonical JSON of their parsed
content. It changes with any value that can change a result (id, version, target, evidence, weights,
thresholds, tolerances, states, propagation) and not with a file's location, name, comments,
whitespace, key order or `description`. `uxc rules list --json` reports the same value.

## 6. Processing configuration (`--config`)

```json
{
  "schema": "uxc/config@1",
  "segmentation": { "deltaE00Tolerance": 2.0, "minRegionArea": 4, "meaningfulContrastDeltaE": 3.0 },
  "grammar": { "emitProbable": false, "ambiguityMargin": 0.05 },
  "latentBoundaries": { "enabled": true },
  "responsive": { "stackBelow": "md", "breakpoints": { "sm": 576, "md": 768, "lg": 992, "xl": 1200, "xxl": 1400 } },
  "validation": { "threshold": 0.99, "aaFloorDeltaE": 1.0, "textEffectMaxError": 0.25,
                  "weights": { "color": 0.30, "position": 0.15, "size": 0.15, "boundary": 0.10, "text": 0.10, "missingRegion": 0.15, "unexpectedRegion": 0.05 } },
  "correction": { "maxIterations": 5, "minImprovement": 0.001 },
  "fonts": { "fallbacks": ["Inter", "Roboto", "Source Serif 4", "JetBrains Mono", "Arimo"],
             "systemFaces": ["Arial", "Helvetica", "Helvetica Neue", "Segoe UI", "Verdana", "Tahoma", "Trebuchet MS", "Calibri",
                             "Georgia", "Times New Roman", "Cambria", "Courier New", "Consolas"] },
  "ocr": { "engine": "tesseract", "lineAcceptance": 0.80, "traineddata": "tools/tessdata/eng.traineddata" },
  "output": { "rasterFallbackWarnRatio": 0.25, "interactive": false },
  "limits": { "maxDimension": 4096 }
}
```

Every value has a built-in default equal to the above; unknown keys are refused (exit 4).

## 7. Diagnostics (`--diagnostics`, FR-182/183)

`diagnostics/` holds PNG overlays over the source image, one per layer: `boundaries-explicit.png`,
`boundaries-latent.png`, `primitive-ids.png`, `containers.png`, `classifications.png` (type + score
labels), `alignment.png`, `layout-groups.png`, `unknown-regions.png`, `differences-<breakpoint>.png`,
plus `index.html` that toggles layers. Diagnostics never appear in `index.html`/`styles/` of the
production output.

Each layer is drawn over a lightened copy of the source image; labels use a built-in bitmap font, so the
files are byte-stable (FR-185). Labels show id numbers (`vom:` and `sem:` ids share them), types, and
type with score. `differences-source.png` (the source viewport) is written only for a validated run; the
breakpoint renders have no source to compare with, so `index.html` lists their regressions instead of a
`differences-<breakpoint>.png`. `index.html` toggles layers with plain CSS: no script, nothing fetched.
The run manifest records a `diagnostics` stage with the files written. (T173)
