# Contract: `uxc` command-line interface

**Feature**: `001-pxr-ux-to-html` | **Status**: Normative

`uxc` is the UX compiler's only user-facing entry point. Every command writes a human report to stdout
by default and exactly one JSON object with `--json`. Errors go to stderr and always name what was
found, what was required, and a way forward (mirrors cssimg's refusal style).

---

## 1. `uxc generate`

```text
uxc generate <input.(png|jpg|jpeg|webp|bmp|gif|tif|tiff|pxr)> --out <dir>
            [--scale <n>] [--config <file.json>] [--rules <dir>]... [--overrides <file.json>]
            [--threshold <0..1>] [--no-validate] [--no-correct] [--max-iterations <n>]
            [--breakpoints sm,md,lg,...] [--interactive] [--ocr tesseract|none]
            [--diagnostics] [--minify] [--internals] [--deterministic] [--force] [--json]
```

| Option | Default | Meaning |
| --- | --- | --- |
| `--out` | required | Output directory. An existing one that is empty or an earlier uxc output (holds `artifacts/run-manifest.json` or `artifacts/source-map.json`) is replaced atomically; any other existing path is refused (exit 4) unless `--force` |
| `--scale` | `1` | Device scale factor of the mock-up (research R-004) |
| `--config` | built-in defaults | Processing configuration ([run-artifacts.md §6](./run-artifacts.md)) |
| `--rules` | built-in `rules/` | Additional rule directories; later directories override same `id` with a reported warning |
| `--overrides` | none | Manual overrides ([overrides.md](./overrides.md)) |
| `--threshold` | `0.99` | Fidelity acceptance threshold (FR-170) |
| `--no-validate` | off | Skip browser validation. The run can never be `Accepted`, exits `1`, and the report begins with `NOT VALIDATED — output has not been browser-rendered and compared; it does not meet the Definition of Done (constitution Principle IX).` |
| `--no-correct` | off | Disable correction loop |
| `--max-iterations` | `5` | Correction bound (FR-179) |
| `--breakpoints` | none | Extra breakpoints rendered for regression checks (FR-163) |
| `--interactive` | off | Include vendored Bootstrap JS when the model needs it |
| `--ocr` | `tesseract` | Text recognizer (pinned traineddata, research R-009). Lines below the acceptance confidence are preserved visually. `none` is an explicit opt-out: the report warns "text not recognised", text area counts toward the raster-fallback ratio, and labels have no accessible name |
| `--diagnostics` | off | Write diagnostic overlays (separate folder, FR-183) |
| `--minify` | off | Omit source-map comments from `uxc.css` and whitespace from HTML. `artifacts/source-map.json` is still written |
| `--internals` | off | Also write the analysis artefacts: `source.pxr`, `vom.json`, `spatial-graph.json`, `candidates.json`, `semantic-model.json`, `layout.json`, `ledger.json`, `explanations.json`, `design-tokens.json`, `generation-inputs.json`, `run-manifest.json`, the render `.pxr` files, the full `validation-report.json` and `source-map.json`, and the CSS source-map comments. Without it the output is the published set of §9. `uxc regenerate`, `validate` and `explain` need a run written with it |
| `--deterministic` | on | Forces deterministic mode for every component (FR-186); `--no-deterministic` permits parallel stages |

Pipeline: ingest → primitives → VOM → spatial graph → inference → layout → semantic model →
generate → render → validate → (correct → generate → render → validate)* → report.

## 2. `uxc analyze`

```text
uxc analyze <input> --out <dir> [--scale] [--config] [--rules] [--overrides] [--diagnostics] [--force] [--json]
```

Stops after the Semantic UI Model. Writes `artifacts/` and their report pages (`reports/`) only, no generated page. Used for grammar development.
The artefacts are those of a compile up to the model, byte-identical to a compile's (`source.pxr`,
`vom.json`, `spatial-graph.json`, `candidates.json`, `semantic-model.json`, `layout.json`,
`design-tokens.json`, `ledger.json`, `explanations.json`, `run-manifest.json`); there is no
`validation-report.json`, no render and no page. `--diagnostics` adds `diagnostics/` (no
differences layer), `--force` replaces an existing `--out` as for generate, and the output is a valid
`<run-dir>` for `uxc explain`. Exit 0 on success.

## 3. `uxc regenerate`

```text
uxc regenerate <run-dir> [--overrides <file>] [--interactive] [--json]
```

Regenerates HTML/CSS from the run's serialized Semantic UI Model (plus overrides). Proves the
generator does not need pixels (FR-122, SC-009).

- **Reads** `semantic-model.json`, `vom.json` (to resolve overrides by id, then anchor), `candidates.json` (the Probable reading
  `acceptProbable` accepts), `generation-inputs.json` (what the compile's generation took from the pixels), `source-map.json`
  (source regions), `explanations.json`, and the crops under `assets/regions/` as opaque bytes. Never `source.pxr`, the mock-up
  or a render. A directory without these (not a compile output, one written without `--internals`, or one from before `generation-inputs.json`) → exit 4.
- **Overrides** are read and checked before the run (invalid → exit 4), resolved against the VOM; a conflict → exit 4 before
  anything is written. Unresolved or inapplicable overrides are warnings (exit 0). A crop of an element an override made specific
  is dropped (generated live); a newly generic element gets no crop (none can be made without pixels), and that is reported.
- **Writes in place** `index.html`, `styles/uxc.css`, the vendored files and crops the page uses (stale crops removed),
  `semantic-model.json`, `layout.json`, `explanations.json` (types and `overrides[]` updated), `source-map.json` and
  `run-manifest.json` (a `generate` stage appended, `digests.overrides` set). `vom.json`, `candidates.json`, the source and the
  other analysis artefacts are untouched; `validation-report.json` describes the compile's page until `uxc validate` runs.
- Without overrides, the output is byte-identical to the compile's (only the manifest gains a stage, and with it its report
  page, `reports/run-manifest.html`).

## 4. `uxc validate`

```text
uxc validate <run-dir> [--threshold] [--breakpoints] [--no-correct] [--max-iterations] [--accept-drift] [--json]
```

Renders the existing output, compares it, optionally corrects it, and rewrites
`artifacts/validation-report.json`.

Before rendering, it compares the environment against `run-manifest.json`: cssimg commit, rule-set
digest, Bootstrap version, Chrome version and OCR traineddata digest. Any drift is refused with exit
`4`, listing each drifted item with its recorded and current values. With `--accept-drift` the run
proceeds and the drift is recorded in the report.

**Implementation (T152).** It reloads `source.pxr`, `vom.json` (restored as-is, inferred elements included) and
`semantic-model.json`; nothing is re-analysed. Correction regenerates `styles/uxc.css` through the same stylesheet builder as
`uxc generate`, and rewrites the file only when a correction improved the output. It also rewrites:

- `validation-report.json`;
- `render/page-at-source-width.*` and `render/<breakpoint>.*`;
- `run-manifest.json`, with the current versions and an appended `validate` stage.

Exit is `0` when accepted, `1` when not, and `4` for drift or for a directory that is not a compile output written with
`--internals`.

## 5. `uxc explain`

```text
uxc explain <run-dir> (--element <id> | --at <x>,<y>) [--all-candidates] [--json]
```

Prints the explanation for one element: winning candidate, confidence and state, evidence and
counter-evidence with weights, competing candidates (`--all-candidates`, FR-184), rule id/version,
ledger disposition, overrides applied. `--element` takes a `sem:` id, the `vom:` id it was built from, or a
`px:` source region that ends in it; `--at` takes the top-most explained element at the point (deepest in the
VOM, then smallest). With `--json` the element's `explanations.json` entry is printed itself, not wrapped in the
envelope. An unknown id, or a point outside the image or on no explained element, exits 4. Human format:

```text
vom:00042  →  sem:00042  Classified as: TextInput   Confidence: 0.94 (Confirmed)
rule: text-input@1.2.0
Evidence:
  + 0.15 singleLineHeight      height 38px = 2.4× label x-height
  + 0.15 labelAbove            "Email" 6px above, left-aligned (Δx 0px)
  ...
Counter-evidence:
  - 0.05 explicitBorderAbsent  no border ring detected
Competing: Select 0.41 (Unknown), Button 0.12 (Unknown)
Ledger: px:00117 Classified → sem:00042
```

## 6. `uxc rules`

```text
uxc rules list [--rules <dir>]... [--json]
uxc rules validate <dir|file>... [--json]
```

`validate` checks files against [grammar-rule.schema.json](./grammar-rule.schema.json) and the
extractor registry (unknown feature names, threshold ordering, duplicate ids).

`list` loads the built-in `rules/` and then each `--rules` directory in order, and prints every
effective rule once, sorted by id, then a count line:

```text
text-input  1.3.0  TextInput  control  C:\repo\rules
star-rating  1.0.0  StarRating  control  C:\repo\tests\golden\rules
45 rules from 2 directories.
```

Columns are id, version, target, kind and the full path of the rule directory it came from,
separated by two spaces. A later directory overrides the same id: the later rule is listed and a
warning naming the rule and both files goes to stderr. With `--json`, `data` is
`{ rules: [{ id, version, target, kind, directory, file }], digest }`, where `digest` is the
rule-set digest recorded in `run-manifest.json`. A missing directory exits `4`.

`validate` takes rule directories (searched recursively for `*.rule.json`) and single rule files.
When everything is valid it prints `Valid: N rule file(s) in M path(s).` and exits `0`; warnings
(evidence weights summing to less than 1) go to stderr. Otherwise it exits `4` with every error on
stderr, one per line, naming the file, the rule id and the field (`evidence[0].feature`,
`thresholds`, ...); a structurally invalid file (unknown property, wrong type, malformed JSON)
names the file and the JSON path. Nothing goes to stdout on failure, and with `--json` the
envelope's `error.message` carries the errors. A missing path or a file that is not
`*.rule.json` exits `4`. (T177)

## 7. `uxc golden`

```text
uxc golden run [<suite-dir>] [--filter <glob>] [--twice] [--json]
uxc golden render <fixture.html> --out <png> [--scale <n>]
```

`run` compiles every golden, compares against `expected.json`, reports per-golden visual similarity,
semantic accuracy (precision/recall per control type), ledger completeness and timings; `--twice`
also checks determinism by hashing artefacts of two runs. `render` produces synthetic golden PNGs
with the pinned browser.

`run` details (T201):

- **Suite**: `<suite-dir>` (default `tests/golden`); a golden is any directory under it holding `expected.json` and
  `mockup.png`, named by its suite-relative path (`synthetic/login-basic`), run in ordinal name order at the expectations'
  `source.scaleFactor`. `--filter` is a glob (`*`, `?`, case-insensitive) matched against the name or its last segment.
  A missing suite or a filter matching nothing → exit 4.
- **Report**: one line per golden — visual similarity (accepted / not accepted), semantic precision and recall over all
  expected types (per type in `--json`: `data.goldens[].semanticAccuracy`), ledger completeness, wall time — and a summary.
  A golden whose compile fails is reported with its exit code (its message as a warning) and the suite goes on.
- **`--twice`**: each golden is compiled again into a fresh directory and every output file compared by SHA-256;
  `run-manifest.json` is compared without its stage `durationMs` (the only field exempt, FR-185). Differing files are listed.
- **Exit**: 0 when every golden is accepted (and, with `--twice`, deterministic); 1 otherwise. Outputs go to a temporary
  directory, removed afterwards.

## 8. Exit codes

| Code | Meaning |
| --- | --- |
| `0` | Success; for `generate`/`validate`: run `Accepted` |
| `1` | Completed but **not accepted**: fidelity below threshold or hard-gate failure; differences reported |
| `2` | Input unreadable or refused (format, size, corrupt PXR) |
| `3` | Region-ledger invariant violated (a region would have been silently lost) — internal defect |
| `4` | Invalid request (arguments, config, rules, overrides schema) |
| `5` | Required environment unavailable: the pinned Chrome is missing (`external/cssimg/tools/fetch-chrome.ps1`), or the OCR traineddata is missing while `--ocr tesseract` (the default) is in effect (`tools/fetch-tessdata.ps1`) |
| `6` | Internal error |

Multiple conditions: the most severe wins, `6 > 3 > 5 > 2 > 4 > 1 > 0`.

## 9. Output directory layout (`generate`)

By default a run publishes only the page, its conversion fidelity and its source map, so the output does not expose how the
mock-up was analysed:

```text
<out>/
├── index.html                    generated page
├── input-mock-up.<ext>           the input, copied byte for byte (extension lower-cased), to compare with the page
├── styles/uxc.css                PXR-derived CSS (fidelity layer), without source-map comments
├── vendor/bootstrap/…            vendored Bootstrap CSS (+ JS only with --interactive)
├── vendor/bootstrap-icons/…      only if icons were substituted
├── fonts/…                       bundled fallback fonts actually used
├── assets/regions/<id>.png       raster-preserved regions (R-016)
├── artifacts/
│   ├── validation-report.json    conversion fidelity: visualSimilarity, threshold, passed, validated, disclaimer,
│   │                             breakpoint checks, and the category and region of each unresolved difference and
│   │                             each missing region (hardGateFailures)
│   ├── source-map.json           per element: node, id, tag, selector, classes, and region (the mock-up area it reproduces)
│   ├── render/page-at-source-width.png   the generated page rendered at the mock-up's width
│   └── render/<breakpoint>.png   only with --breakpoints
├── reports/                      index.html, validation-report.html (fidelity) and source-map.html, whose Edit names tab
│                                 renames ids and classes and edits ARIA in index.html, styles/uxc.css and
│                                 artifacts/source-map.json
├── edits/names.json              only after Edit names saved: every rename and ARIA edit (generated name → current)
└── diagnostics/                  only with --diagnostics (overlays, see run-artifacts.md §7)
```

With `--internals` the run also writes the analysis artefacts, untrimmed, and their report pages:

```text
<out>/
├── styles/uxc.css                with source-map comments (/* sem:… vom:… */)
├── artifacts/
│   ├── source.pxr                PXR of the input (or a copy of the given PXR)
│   ├── vom.json  spatial-graph.json  candidates.json  semantic-model.json  layout.json
│   ├── ledger.json  explanations.json  design-tokens.json  source-map.json  generation-inputs.json
│   ├── render/page-at-source-width.png/.pxr   the generated page rendered at the mock-up's width
│   ├── render/<breakpoint>.png  render/<breakpoint>.pxr   only with --breakpoints
│   ├── validation-report.json    the full report (error components and weights, iterations, attributed differences)
│   └── run-manifest.json
└── reports/                      one page per artifacts/*.json (a Report tab and a Field guide tab); static,
                                  self-contained, refreshed by validate and regenerate
```
