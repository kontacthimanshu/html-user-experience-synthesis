# Architecture

`uxc` is one .NET 10 solution (`Uxc.slnx`) with one assembly per constitution subsystem. Each assembly has its own test
project. Dependencies point one way, down the pipeline, and `tests/Uxc.Architecture.Tests` enforces that mechanically.
The plan's rationale is in [plan.md](../specs/001-pxr-ux-to-html/plan.md) (Project Structure, Complexity Tracking).

## Assembly map

| Assembly | Responsibility | Owns |
| --- | --- | --- |
| `Uxc.Core` | Shared value types and infrastructure | `Box`, `Color`, `ElementId`, `Confidence`, evidence, configuration, `RegionLedger`, canonical JSON, exit codes, run manifest |
| `Uxc.Ingestion` | Input → pixel matrix → PXR | Decoding via cssimg, plus a WEBP/BMP/GIF/TIFF adapter; PXR input |
| `Uxc.Primitives` | The only per-pixel pass | Tolerant segmentation, boundary evidence, shape fitting, text/icon/image classification |
| `Uxc.Vom` | Visual Object Model | Element tree, nesting, z-order, overlaps (`vom.json`) |
| `Uxc.Spatial` | Relations between elements | Spatial relationship graph, relational geometry (`spatial-graph.json`) |
| `Uxc.Text` | Text | Line detection, OCR (`ITextRecognizer`, Tesseract adapter), font metrics and matching, text effects |
| `Uxc.Grammar` | Recognition | Rule loader/validator, feature-extractor registry, candidate scoring, latent boundaries, repetition, states (`candidates.json`) |
| `Uxc.Containers` | Container inference | `ContainerNode` hierarchy from rules of kind `container` |
| `Uxc.Layout` | Layout inference | `LayoutNode`: horizontal, vertical, grid, flow, absolute overlay. Independent of control semantics |
| `Uxc.Semantic` | The framework-neutral IR | Semantic UI Model, form relations, design tokens, overrides (`semantic-model.json`, `layout.json`) |
| `Uxc.Generation.Html` | HTML | Typed HTML node tree, encoder-backed emitter, accessibility, source map |
| `Uxc.Generation.Css` | CSS | PXR-derived rule model, consolidation, custom properties, raster crops |
| `Uxc.Generation.Bootstrap` | Bootstrap mapping | Semantic UI Model → Bootstrap 5.3 structure (profile `bootstrap-5.3`), responsive policy |
| `Uxc.Rendering` | Browser | Owned DevTools-Protocol client over pinned Chrome; render → screenshot → PXR |
| `Uxc.Validation` | Fidelity | Render-VOM matching, error model, similarity, hard gate, report, text-effect verification |
| `Uxc.Correction` | Correction loop | Attributed differences → CSS corrections, bounded iterations |
| `Uxc.Diagnostics` | Explainability | Explanations, diagnostic overlays |
| `Uxc.Cli` | `uxc` | Commands and the compile, generate, validate and golden-run pipelines |

## Dependency direction

The project references, as they stand (each line references the one above it):

```text
Uxc.Core
  └─ Uxc.Ingestion                      (+ cssimg Core, Pxr, Decoding)
       ├─ Uxc.Primitives
       │    └─ Uxc.Vom
       │         └─ Uxc.Spatial
       │              └─ Uxc.Text
       │                   └─ Uxc.Grammar
       │                        └─ Uxc.Containers
       │                             └─ Uxc.Layout
       │                                  └─ Uxc.Semantic
       │                                       ├─ Uxc.Generation.Html ─┐
       │                                       └─ Uxc.Generation.Css ──┼─ Uxc.Generation.Bootstrap
       └─ Uxc.Rendering                 (+ cssimg Verification)        │
            └─ Uxc.Validation  ◄── Uxc.Generation.Css                  │
                 └─ Uxc.Correction ◄──────────────────────────────────┘
                      └─ Uxc.Diagnostics
                           └─ Uxc.Cli
```

The architecture tests check these rules:
- **Every reference points downward** in the layer order, both in the projects and in the compiled assemblies
  (`Project_references_point_downward`, `Compiled_references_point_downward_too`).
- **Only `Uxc.Cli` depends on `Uxc.Diagnostics`**, which may read every layer.
- **The IR assemblies** (`Uxc.Vom`, `Uxc.Spatial`, `Uxc.Grammar`, `Uxc.Containers`, `Uxc.Layout`, `Uxc.Semantic`) reach
  no generation, rendering or validation assembly, directly or transitively.
- **Generation reaches neither rendering nor validation.** The generator never sees a render (T048).
- **`Uxc.Layout` never references semantic control types**, so layout is inferred from geometry alone.
- **IR string literals contain no Bootstrap classes or HTML tags.** The Semantic UI Model stays framework-neutral, and a
  contract test checks the same of `semantic-model.json`.

## IR boundaries

Each analysis layer owns its output model. Only `Uxc.Semantic` maps the layers' models into the Semantic UI Model, so no
lower layer knows a higher one's types. The boundaries are also the serialised artefacts under `artifacts/`
([run-artifacts.md](../specs/001-pxr-ux-to-html/contracts/run-artifacts.md)):

| Boundary | Model | Artefact | Read by |
| --- | --- | --- | --- |
| Pixels | `PixelMatrix` / PXR | `source.pxr` | Primitives, validation (as the reference) |
| Visual objects | VOM (`VomElement` tree with exact boxes) | `vom.json` | Spatial, grammar, overrides resolution |
| Relations | Spatial graph | `spatial-graph.json` | Grammar, containers, layout |
| Recognition | Candidates (every rule's score and evidence) | `candidates.json` | Semantic, `uxc explain`, `acceptProbable` overrides |
| Structure | `ContainerNode`, `LayoutNode` | (in the model) | Semantic |
| Semantics | Semantic UI Model + layout | `semantic-model.json`, `layout.json` | Generation, `uxc regenerate` |
| Generation inputs | Text-line measurements, crops, icon substitutions | `generation-inputs.json` | `uxc regenerate`, so it reads no pixels (FR-122) |
| Output | HTML + CSS + source map | `index.html`, `styles/uxc.css`, `source-map.json` | Rendering, validation |
| Fidelity | Validation report | `validation-report.json` | Correction, the run report |

Geometry is dual: every element keeps its exact source box (absolute) alongside its relations. Layout and semantics never
replace the source geometry they were inferred from (US6, `GeometryInvariant`). Generation works only from the Semantic
UI Model and the generation inputs, never from pixels. `uxc regenerate` without overrides reproduces a compile's output byte
for byte.

## The region ledger

`Uxc.Core.Ledger.RegionLedger` enforces "no silent loss" (constitution principle II, research R-015). Every source region
(`px:` id) from segmentation gets an entry, and each stage moves it through the dispositions:

| Disposition | Terminal | Meaning |
| --- | --- | --- |
| `Recognized` | no | Part of a VOM element (`vom:`). |
| `Split` | no | Cut out of another region along a latent separator (records `splitFrom` and the reason). |
| `Merged` | yes | Merged into another region or element, with a reason. |
| `Classified` | yes | Part of a semantic element (`sem:`). |
| `SuppressedBackground` | yes | Page background, with an explicit reason (reported, never implicit). |
| `GenericPreserved` | yes | Not understood, so preserved visually as a CSS region or a raster crop. |

The pipeline checks the ledger after every stage. The check fails when a region is left without a disposition, when a
region points at an element that no longer exists, or when a region reaches two terminal dispositions. A failure stops
the run with **exit 3**. The final check requires every region to be terminal; `ledger.json` records `complete: true` and
the counts per disposition. The run report includes the raster-fallback share, with a warning above 25 % (Principle II).
`IPipelineFaultInjector` drops an element in tests to prove the check fires (`US8_LedgerFaultTests`).

## Determinism and environment

Stages run sequentially over ordered collections. Ids are stable, and JSON is canonical. The run manifest records every
version input: cssimg commit, Chrome, Bootstrap, OCR engine and traineddata, rules, config and override digests. Only stage
durations are exempt from byte-identical output. `DeterminismTests` compiles every golden twice and compares every output
file. `uxc validate` refuses a run whose environment drifted (exit 4) unless `--accept-drift`.
