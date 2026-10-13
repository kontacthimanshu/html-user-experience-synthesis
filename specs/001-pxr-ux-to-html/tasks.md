---
description: "Task list for the PXR UX-to-HTML Compiler (uxc)"
---

# Tasks: PXR UX-to-HTML Compiler

**Input**: Design documents from `specs/001-pxr-ux-to-html/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md),
[data-model.md](./data-model.md), [contracts/](./contracts/), [quickstart.md](./quickstart.md)

**Tests**: REQUIRED. The spec mandates automated tests: SC-014 (per-rule positive/negative/ambiguous/
white-on-white/multi-resolution), SC-016 (browser-screenshot visual regression), Definition of Done
#25, and Constitution Principle XII. Within each story, test tasks come first and must fail before
the implementation tasks are done.

**Organization**: Tasks are grouped by user story (spec priority order: P1 stories US1–US8, US11;
then P2 US9, US10, US12, US13; then P3 US14) so each story is an independently testable increment.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an incomplete task)
- **[Story]**: the user story the task belongs to (US1…US14)
- All paths are relative to the repository root

## Conventions every task must follow

- Target: C# 14 / .NET 10 (`global.json` SDK 10.0.302). Warnings are errors. Nullable is enabled.
  Invariant globalization. No `Dictionary` iteration order may leak into any output; sort by
  explicit keys (research R-014).
- Namespaces match project names (`Uxc.Primitives`, …). Public types are `sealed` records/classes
  unless extension is intended.
- Rule files are JSON (`*.rule.json`) and must validate against
  `specs/001-pxr-ux-to-html/contracts/grammar-rule.schema.json`.
- Every stage registers dispositions in the `RegionLedger` (data-model §16). A stage must never drop
  a `px:` region without a ledger entry.
- Test projects use xUnit 2.9.3, Microsoft.NET.Test.Sdk 17.14.1 and coverlet.collector 6.0.4.
- **Rule test matrix** (constitution § Testing Requirements: every grammar rule MUST have automated
  tests). Every rule file gets a test class covering all of these axes, generated with `MatrixBuilder`
  style parameters (T034):
  - positive, negative and ambiguous examples;
  - white-on-white, for input-like and container rules;
  - resolutions 1× and 2×;
  - at least two border colours (including none);
  - radii 0, 4, 12 and pill;
  - a Bootstrap-like palette and a custom (non-Bootstrap) palette.

  Any task that says "per the rule test matrix" means this list.
- **Curated mock-up prerequisite** (constitution v1.1.0, § Task Prerequisite: Curated Mock-ups): before starting any task
  that changes recognition, layout inference or generation, at least one curated mock-up must exist in
  `tests/golden/curated/` (the first is `projectmock`). The task's tests must run against every curated mock-up whose
  `expected.json` items have `assertFrom` at or before the task's story. While `review.status` is `draft`, passes are
  reported as **provisional**. If no curated mock-up exists, stop and ask for one.
- **Golden fixture set**: goldens live in `tests/golden/synthetic/<name>/` or `tests/golden/curated/<name>/`.
  For curated goldens, `mockup.png` and `source.pxr` are owner-supplied inputs (not rendered or blessed), and
  `expected.json` boxes are measured from the pixel-exact PXR render.
  Authoring a golden means producing these files:
  - `fixture.html`: the authored source (synthetic only);
  - `mockup.png`: rendered once by the pinned browser with `uxc golden render` and **committed**. It is
    never regenerated per platform; re-render only deliberately and review the diff;
  - `expected.json`: expected controls, containers, layout and states, plus metrics
    (`minSimilarity` against the source, `snapshotSimilarity` against the blessed platform render
    with default 0.999, and per-component maximum errors), per the format defined in T047;
  - the snapshots blessed by the golden harness (T055) after human review: `source.pxr`,
    `expected-primitives.json`, `expected.html` (normalised structural snapshot) and one
    `expected-render.<platform>.png` per CI platform (`win-x64`, `linux-x64`). Each render snapshot is
    blessed on its own platform. The other snapshots are platform-independent and are blessed once.

  This satisfies constitution § Golden Mock-ups.
- **Re-blessing**: any task whose change legitimately alters generated output, primitives or renders
  (for example US4 adding `<form>`, or US7 adding `<label for>`) must re-bless the affected goldens
  (`UXC_GOLDEN_BLESS=1`) **in the same change**. The snapshot diff is reviewed as part of that change.
  Never re-bless to silence an unexplained difference.
- **OCR default**: text recognition is **on by default** (`--ocr tesseract`), and text is real HTML text
  wherever OCR confidence is sufficient. `--ocr none` is an explicit opt-out that the report flags
  (research R-009).

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: repository, toolchain, solution skeleton, vendored assets.

- [X] T001 Add the PXR implementation as a git submodule at `external/cssimg` from `https://github.com/kontacthimanshu/css-approximation-of-an-image.git`, pinned to the current `origin/main` commit, and record the commit hash and the reason in `docs/dependencies.md` (research R-001)
- [X] T002 [P] Create `global.json` pinning SDK `10.0.302` with `rollForward: latestPatch`, copying the `$comment` rationale style of `external/cssimg/global.json`
- [X] T003 [P] Create `Directory.Build.props` with `Deterministic=true`, `TreatWarningsAsErrors=true`, `InvariantGlobalization=true`, `Nullable=enable`, `ImplicitUsings=enable`, `LangVersion=14.0`, and CI-only `ContinuousIntegrationBuild`, as in `external/cssimg/Directory.Build.props`
- [X] T004 Create the class-library projects `src/Uxc.Core`, `src/Uxc.Ingestion`, `src/Uxc.Primitives`, `src/Uxc.Vom`, `src/Uxc.Spatial`, `src/Uxc.Text`, `src/Uxc.Grammar`, `src/Uxc.Containers`, `src/Uxc.Layout` and `src/Uxc.Semantic` (each `<Name>.csproj`, `net10.0`), with ProjectReferences pointing only downward per the dependency order in plan.md § Structure Decision. Use `Uxc.Ingestion → external/cssimg/src/Cssimg.Core, Cssimg.Pxr, Cssimg.Decoding`
- [X] T005 Create the projects `src/Uxc.Generation.Bootstrap`, `src/Uxc.Generation.Html`, `src/Uxc.Generation.Css`, `src/Uxc.Rendering`, `src/Uxc.Validation`, `src/Uxc.Correction`, `src/Uxc.Diagnostics` and `src/Uxc.Cli` (the Cli has `OutputType=Exe` and `AssemblyName=uxc`). `Uxc.Rendering` references `external/cssimg/src/Cssimg.Verification` (for `PinnedChrome`) and `Cssimg.Decoding`; all other references point downward only
- [X] T006 Create the test projects `tests/Uxc.<Subsystem>.Tests` (one per src project in T004/T005), plus `tests/Uxc.Architecture.Tests`, `tests/Uxc.Contract.Tests` and `tests/Uxc.Golden.Tests`, with the xUnit package versions from Conventions. Also create the shared non-test library `tests/Uxc.Testing` (matrix builders, golden helpers), referenced by the test projects
- [X] T007 Create `Uxc.slnx` containing all src, test and referenced cssimg projects (cssimg under a `/external/` solution folder), and verify `dotnet build Uxc.slnx` succeeds with zero warnings
- [X] T008 [P] Extend `.gitignore` with `out/`, `**/bin/`, `**/obj/`, `tests/golden/**/out/`, `tools/tessdata/` and `*.actual.*`
- [X] T009 [P] Download the latest stable Bootstrap 5.3.x dist (`bootstrap.min.css`, `bootstrap.bundle.min.js`, LICENSE) into `vendor/bootstrap/`. Compute SHA-384 hashes and write `vendor/manifest.json` (`{ name, version, files[{path, sha384}] }`) (research R-010)
- [X] T010 [P] Download Bootstrap Icons 1.13.x (`bootstrap-icons.min.css`, `fonts/bootstrap-icons.woff2`, LICENSE) into `vendor/bootstrap-icons/` and add them to `vendor/manifest.json`
- [X] T011 [P] Add the WOFF2 files and licences for Inter, Roboto, Source Serif 4 and JetBrains Mono (regular, medium, semibold and bold weights) to `vendor/fonts/`, and add them to `vendor/manifest.json` (research R-009)
- [X] T012 [P] Create `tools/fetch-tessdata.ps1` and `tools/tessdata-version.json`, modelled on `external/cssimg/tools/fetch-chrome.ps1`. The script downloads the pinned `tessdata_best` `eng.traineddata` (version 4.1.0) into `tools/tessdata/` (git-ignored), records its SHA-256 on first fetch (`-RecordHash`) and verifies it afterwards, refusing on mismatch (research R-009). `tessdata-version.json` also carries two fields that start empty and are filled in by T067: `engineVersion` (the single Tesseract engine version required on every platform) and `linuxPackages` (the pinned Ubuntu Tesseract/Leptonica package versions). The T013 guards read both and stay lenient (warn or skip, never use unverified inputs) until they are set
- [X] T013 [P] Create `.github/workflows/ci.yml`: checkout with submodules, set up .NET from `global.json`, run `external/cssimg/tools/fetch-chrome.ps1` and `tools/fetch-tessdata.ps1`, `dotnet build -c Release`, `dotnet test -c Release`, with `CI=true` and `OMP_THREAD_LIMIT=1`. Use a matrix of `windows-latest` and `ubuntu-latest`. Each guard is staged so CI is green from the first commit and never trusts unverified inputs:
  - **Chrome hash guard** (in the `prepare` job, before the build matrix): read the `sha256` for each matrix platform from `external/cssimg/tools/chrome-version.json`. A platform with an empty hash is **excluded from the matrix**, with an explicit workflow notice ("linux64 Chrome hash not yet pinned — Linux leg skipped"). It is never run with an unverified browser. Windows (win64, hash already pinned) runs from day one.

    As part of this task, run `external/cssimg/tools/fetch-chrome.ps1 -RecordHash` once on a linux64 machine (or WSL), open the upstream cssimg change that adds the hash, and record the change link in `docs/dependencies.md`. The Ubuntu leg activates automatically when the submodule is advanced to the pushed commit containing the hash;
  - **Linux OCR natives**: the Ubuntu leg installs the Tesseract 5 and Leptonica packages listed in `tools/tessdata-version.json` (`linuxPackages`, pinned versions). The list starts empty, and T067 fills it once the shipped natives are verified. While it is empty, the Ubuntu leg's OCR-dependent tests are skipped with an explicit notice;
  - **OCR version guard**: after the build, run `dotnet test --filter FullyQualifiedName~OcrEngineVersionTests` (the test is added by T067). While `engineVersion` in `tools/tessdata-version.json` is empty, the step emits a warning ("OCR engine version not yet pinned") and passes. Once T067 records `engineVersion`, the test fails whenever `TessVersion()` on the runner differs, which keeps OCR text identical across platforms.
- [X] T014 [P] Copy `specs/001-pxr-ux-to-html/contracts/grammar-rule.schema.json` to `rules/grammar-rule.schema.json`, and add `rules/README.md` explaining the rule file layout (`rules/controls/`, `rules/containers/`, `rules/text/`, `rules/media/`)

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: shared types, ingestion, primitives, VOM, spatial graph, grammar engine, semantic IR,
browser rendering, CLI skeleton and golden harness. Every story depends on these.

**⚠️ CRITICAL**: no user-story work can begin until this phase is complete.

### Core types (src/Uxc.Core)

- [X] T015 [P] Implement `Box` (int x, y, width, height plus a sub-pixel record `dx, dy, dw, dh` rounded to 1/64 px), with derived `MinX/MaxX/MinY/MaxY`, `Area`, `Intersect`, `Union`, `IoU` and `Contains`, in `src/Uxc.Core/Geometry/Box.cs` (data-model §1)
- [X] T016 [P] Implement `Color` (RGBA bytes, `#RRGGBB[AA]` parse/format), sRGB→CIELAB conversion and CIEDE2000 `DeltaE00`, in `src/Uxc.Core/Color/Color.cs` and `src/Uxc.Core/Color/DeltaE.cs`
- [X] T017 [P] Implement `ElementId` (stage prefixes `px:`, `vom:`, `sem:`, `lay:`, `diff:`, zero-padded 5-digit ordinals, ordinal comparison) and `IdAllocator` in `src/Uxc.Core/Ids/ElementId.cs`
- [X] T018 [P] Implement `Confidence`, `ConfidenceState` (Confirmed, Probable, Ambiguous, Unknown) and `EvidenceItem` (feature, value, weight, contribution, detail) in `src/Uxc.Core/Inference/Confidence.cs`
- [X] T019 [P] Implement `UxcConfig`, a strongly typed config record whose defaults exactly match `contracts/run-artifacts.md` §6, and `UxcConfigLoader` (System.Text.Json, comments allowed, unknown keys refused with exit 4), in `src/Uxc.Core/Configuration/`
- [X] T020 [P] Implement `CanonicalJson`, in `src/Uxc.Core/Serialization/CanonicalJson.cs`:
  - writer with ordinal-sorted keys, 2-space indent and `\n` line endings;
  - doubles rounded to 1/64 (geometry) or 4 decimals (scores), invariant culture;
  - `ArtifactEnvelope<T>` (`schema`, `runId`, `producedBy`, `inputDigest`, `payload`);
  - a strict reader that refuses unknown fields.
- [X] T021 [P] Implement `RegionLedger` in `src/Uxc.Core/Ledger/RegionLedger.cs`:
  - entries hold `regionId`, a `disposition` (Recognized, Merged, Classified, SuppressedBackground, GenericPreserved), `targetId?`, `reason?` and `stage`;
  - entries are append-only;
  - `AssertComplete(stage)` throws `LedgerViolationException` when any registered `px:` id has no entry (research R-015).
- [X] T022 [P] Implement the `ExitCode` enum (0–6, per contracts/cli.md §8) and its severity ordering, and `UxcRefusal` exceptions carrying Found/Required/Instead text, in `src/Uxc.Core/Errors/`
- [X] T023 [P] Implement `RunManifest` (data-model §16) and `Digest` helpers (SHA-256 over files, canonical JSON and directory trees), in `src/Uxc.Core/Run/RunManifest.cs` and `src/Uxc.Core/Run/Digest.cs`
- [X] T024 [P] Unit tests for T015–T023 in `tests/Uxc.Core.Tests/`:
  - `DeltaE00` against the Sharma 2005 CIEDE2000 reference pairs;
  - canonical JSON byte-stability and key ordering;
  - ledger completeness failure;
  - config defaults equal to the contract;
  - unknown config key refused.

### Ingestion (src/Uxc.Ingestion)

- [X] T025 Implement `ImageIngestor` in `src/Uxc.Ingestion/ImageIngestor.cs` (research R-003, R-004):
  - detect the format by magic bytes;
  - decode PNG/JPEG through `Cssimg.Decoding.ImageSharpDecoder`;
  - decode WEBP, BMP, GIF (first frame, reported) and TIFF through ImageSharp `[3.1.12]` configured with only those modules, building a `PixelMatrix` via its public constructor with `decoderVersion = "uxc-ingestion/<ver>+imagesharp-3.1.12"`;
  - enforce `limits.maxDimension` before allocation;
  - refuse other formats (exit 2), naming the supported formats.
- [X] T026 Implement `PxrSource` in `src/Uxc.Ingestion/PxrSource.cs`:
  - encode the matrix with `Cssimg.Pxr.PxrEncoder`, using RGBA iff any alpha < 255;
  - verify the round trip with `PxrRoundTripVerifier`;
  - write `artifacts/source.pxr`;
  - accept `.pxr` input directly via `PxrDecoder` without re-encoding (FR-005);
  - produce the `UXMockup` and `PXRDocument` records (data-model §2–3), including the cssimg submodule commit read from `external/cssimg` (git HEAD file) at build time and embedded as an assembly attribute.
- [X] T027 [P] Unit tests in `tests/Uxc.Ingestion.Tests/`:
  - PNG/JPEG matrices are identical to cssimg's decoder output;
  - a WEBP/BMP/TIFF decode test using small fixtures in `tests/Uxc.Ingestion.Tests/fixtures/`;
  - oversize refusal;
  - SVG refusal (exit 2);
  - PXR input passthrough;
  - scale-factor viewport derivation.

### Primitives (src/Uxc.Primitives) — research R-005

- [X] T028 Implement `ToleranceSegmenter` in `src/Uxc.Primitives/Segmentation/ToleranceSegmenter.cs`:
  - deterministic row-major 4-connected component labelling over the `PixelMatrix`;
  - merge when `DeltaE00 ≤ segmentation.deltaE00Tolerance`;
  - output components with pixel sets (run-length per row), bounds, mean colour and pixel count;
  - assign `px:` ids in (y, x, area) order and register each in the RegionLedger.
- [X] T029 Implement `AntiAliasResolver` in `src/Uxc.Primitives/Segmentation/AntiAliasResolver.cs`: attach components smaller than `minRegionArea` or one pixel thick whose colour lies between two neighbours to the neighbour with the smallest ΔE, recording a `Merged` ledger entry and marking them as edge pixels. Then merge same-colour components (ΔE00 ≤ tolerance) that are joined only through those attached edge pixels or by a diagonal step. Anti-aliased rounded strokes break 4-connectivity there: the curated `projectmock` list box's ring is split at (540,514)/(541,515) after T028. Each outlined control in `projectmock` MUST then be one component (`ProjectmockSegmentationTests` baseline)
- [X] T030 Implement `BoundaryAnalyzer` in `src/Uxc.Primitives/Boundaries/BoundaryAnalyzer.cs`:
  - detect 1–3 px border rings of a distinct colour (explicit border, with widths per side);
  - detect outer colour ramps (shadow: dx, dy, blur, colour);
  - detect inner monotone ramps (gradient: kind, angle, stops);
  - flag "no explicit boundary" when ΔE to the parent is below tolerance;
  - output `edges { explicit, kinds[] }`.
- [X] T031 Implement `ShapeFitter` in `src/Uxc.Primitives/Shapes/ShapeFitter.cs`:
  - fit Rectangle and RoundedRectangle, deriving the per-corner radius from the anti-aliased corner profile and preserving 1–2 px radii;
  - fit Circle and Ellipse by radial variance;
  - fit Line (aspect ≥ 8 and thickness ≤ 3 px relative to page scale);
  - fit Polygon;
  - fall back to `CompositeRegion` or `UnknownRegion`;
  - all tests use tolerance ranges from config.
- [X] T032 Implement `ContentClassifier` in `src/Uxc.Primitives/Content/ContentClassifier.cs`. It labels components as `TextRegion` (stroke-width consistency, baseline/x-height clustering, line grouping), `IconRegion` (small, few colours, compact) or `ImageRegion` (high colour count / texture), computing features only, with no OCR. The curated `projectmock` text is rendered with sub-pixel (ClearType-style) anti-aliasing: glyph strokes carry saturated 1 px colour fringes (e.g. #4096E5, #402234 in the heading), which segment as separate tiny regions and MUST still be grouped into the glyph or text line, not read as icons or colour content
- [X] T033 Implement `PrimitiveDetector` orchestration in `src/Uxc.Primitives/PrimitiveDetector.cs`: segmentation → AA resolution → boundaries → shapes → content classification, producing `VisualPrimitive[]` (data-model §4) in deterministic order and calling `RegionLedger.AssertComplete("primitives")`
- [X] T034 [P] Unit tests in `tests/Uxc.Primitives.Tests/`, using synthetic `PixelMatrix` builders in `tests/Uxc.Testing/Builders/MatrixBuilder.cs`, shared by all test projects, with style parameters for the rule test matrix: scale (1×/2×), border colour or none, radius (0/4/12/pill), palette (Bootstrap-like/custom) and fill-equals-parent. Cases:
  - an anti-aliased rounded rectangle;
  - 1 px and 2 px radii;
  - a 1 px border;
  - a drop shadow;
  - a linear gradient;
  - a circle with a centre dot;
  - a 1 px line;
  - a text-like stroke cluster;
  - a photo-like noise patch;
  - a determinism test (same input → identical ids and ordering).

### VOM and spatial graph (src/Uxc.Vom, src/Uxc.Spatial)

- [X] T035 Implement `VomElement` (all fields in data-model §4) and `VomBuilder` in `src/Uxc.Vom/`:
  - build a containment tree by bounds and pixel-set enclosure;
  - order siblings by (y, x);
  - estimate `zOrder` from occlusion and shadow;
  - record overlaps;
  - keep `sourceRegions`;
  - assign `vom:` ids;
  - support inserting inferred (`Latent`) elements later through `AddInferred(...)`.
- [X] T036 Implement `SpatialGraphBuilder` in `src/Uxc.Spatial/SpatialGraphBuilder.cs`:
  - produce every relationship kind in data-model §5 between siblings, parent–child pairs and the k = 8 nearest neighbours;
  - measure alignment tolerances relative to the local scale (median sibling height, or text x-height when present);
  - output ordered edges.
- [X] T037 Implement `RelationalGeometry` in `src/Uxc.Spatial/RelationalGeometry.cs`: compute Gap, Padding (child-to-parent insets), Margin and the AlignedWith groups per element (FR-088)
- [X] T038 [P] Unit tests in `tests/Uxc.Vom.Tests/` (nested containment, overlap, z-order from shadow) and `tests/Uxc.Spatial.Tests/` (alignment with tolerance, SameWidthAs, Above/Below, RepeatedWith for identical siblings, scale-relative tolerance at 1× and 2×)

### Grammar engine (src/Uxc.Grammar) — research R-007

- [X] T039 Implement the `GrammarRule` model (all schema fields) and `RuleLoader`, in `src/Uxc.Grammar/Rules/`:
  - load `*.rule.json` from ordered directories;
  - allow comments and trailing commas;
  - let a later directory override an earlier one with the same `id`, with a warning;
  - read the `interactive` flag, defaulting to `false` for `kind: "text"` rules and `true` otherwise (research R-021).
- [X] T040 Implement `RuleValidator` in `src/Uxc.Grammar/Rules/RuleValidator.cs`, checking:
  - schema constraints from `rules/grammar-rule.schema.json`;
  - `0 < probable < confirmed ≤ 1`;
  - weights ≥ 0;
  - unknown feature names against the registry;
  - duplicate ids.

  Errors name the file, rule and field (exit 4).
- [X] T041 Implement `IFeatureExtractor` (name, `Evaluate(element, context, params) → (value ∈ [0,1], detail)`), `FeatureRegistry`, and `InferenceContext` (VOM, spatial graph, relational geometry, local scale, text lines), in `src/Uxc.Grammar/Features/`
- [X] T042 Implement generic geometric feature extractors in `src/Uxc.Grammar/Features/Geometric/`: `rectangleLike`, `roundedCorners`, `circleLike`, `capsuleLike`, `smallRelativeSize`, `singleLineHeight`, `multiLineGeometry`, `aspectRatio`, `visibleBoundary`, `explicitBorderAbsent`, `fillContrastToParent`, `centeredContent`, `leftInnerPadding`, `expectedPadding`, `innerText`, `adjacentTextRight`, `labelAbove`, `labelLeft`, `repeatedSibling`, `alignedFormStructure`, `sameWidthAsSiblings`, `insideForm`. Each must use a relative scale (fontXHeight / siblingMedian / pageWidth) per rule `resolution`
- [X] T043 Implement `CandidateScorer` in `src/Uxc.Grammar/Scoring/CandidateScorer.cs`:
  - evaluate the `requires` predicates;
  - compute `score = clamp(Σw·f − Σw·counter, 0, 1)`;
  - keep every candidate;
  - pick the winner by score, then priority, then rule id;
  - map the state using thresholds and `ambiguityMargin` (data-model §7);
  - apply the **non-interactive tie policy**: when the top interactive and the top non-interactive candidate are within `ambiguityMargin`, the non-interactive candidate wins, and both stay in `candidates.json` with the reason `nonInteractivePreferred` (FR-212, research R-021);
  - evaluate in a deterministic order (rule id ordinal × element id ordinal).
- [X] T044 [P] Unit tests in `tests/Uxc.Grammar.Tests/Engine/`:
  - loader override precedence;
  - every validator error case;
  - scorer arithmetic;
  - tie-breaking;
  - state mapping, including Ambiguous;
  - a determinism test.

### Semantic IR, serialization, architecture guards

- [X] T045 [P] Implement the framework-neutral Semantic UI Model types in `src/Uxc.Semantic/Model/`: `SemanticControl`, `SemanticContainer`, `PatternGroup`, `LayoutNode`, `DesignTokenSet`, `SemanticUiModel`, the control/container type enums covering every FR-043 and FR-074 type, and control state flags (data-model §8–10). There must be no HTML tag names or CSS/Bootstrap strings
- [X] T046 [P] Implement System.Text.Json source-generated contexts and artefact writers/readers for `vom.json`, `spatial-graph.json`, `candidates.json`, `semantic-model.json`, `layout.json`, `design-tokens.json` and `ledger.json`, using `CanonicalJson` envelopes, in `src/Uxc.Semantic/Serialization/ArtifactSerializer.cs` (contracts/run-artifacts.md §2)
- [X] T047 [P] Define the golden expectation format, with its loader and matchers, in `tests/Uxc.Golden.Tests/Harness/GoldenExpectation.cs`:
  - `expected.json`: controls[{type, box, state?, text?}], containers[], layouts[], and metrics {minSimilarity, snapshotSimilarity (default 0.999), maxComponentErrors{…}}, plus optional semantic precision targets. Match boxes at IoU ≥ 0.7 and compute per-type precision/recall;
  - `expected-primitives.json`: primitive counts per type ±10 % and the key boxes;
  - `expected.html`: a normalised structural snapshot (tag tree, key Bootstrap classes and ARIA attributes, with ids and generated class numbers stripped);
  - `expected-render.<platform>.png` (`win-x64` or `linux-x64`): the blessed render for that platform, because Chrome's font rasterisation differs between operating systems. On each platform, the current render is compared **only** with that platform's own snapshot, through the validation error model:
    - pass when similarity ≥ `metrics.snapshotSimilarity` (default 0.999, with the `aaFloorDeltaE` anti-aliasing floor applied) and there are no hard-gate failures;
    - when a platform's snapshot is missing, the comparison is skipped with an explicit test notice, never a silent pass. The source-vs-render check (`minSimilarity` against `mockup.png`) still runs on every platform.
- [X] T048 [P] Architecture tests in `tests/Uxc.Architecture.Tests/ArchitectureTests.cs`:
  - all project references point downward per plan.md;
  - `Uxc.Vom`, `Uxc.Spatial`, `Uxc.Grammar`, `Uxc.Containers`, `Uxc.Layout` and `Uxc.Semantic` do not reference any `Uxc.Generation.*`, `Uxc.Rendering` or `Uxc.Validation` assembly;
  - `Uxc.Layout` has no reference to the `SemanticControl` type field (reflection over the IL member references);
  - no string literal `"btn"`, `"form-control"`, `"col-"` or `"<"` + tag name appears in the IR assemblies;
  - no `Uxc.Generation.*` assembly references `Uxc.Rendering` or `Uxc.Validation`. Results that generation needs, such as text-effect reproducibility, reach it only through the semantic model (research R-021).
- [X] T049 [P] Contract tests in `tests/Uxc.Contract.Tests/ArtifactContractTests.cs`:
  - every artefact round-trips;
  - unknown fields are refused;
  - the envelope schema ids match contracts/run-artifacts.md;
  - `rules/grammar-rule.schema.json` is byte-identical to the spec contract.

### Rendering, CLI skeleton, golden harness

- [X] T050 Implement `CdpBrowser` in `src/Uxc.Rendering/Cdp/CdpBrowser.cs` (research R-008):
  - locate Chrome via `Cssimg.Verification.Browser.PinnedChrome.TryLocate` (exit 5 with the fetch-script hint when missing);
  - launch it headless with `--disable-gpu`, `--font-render-hinting=none`, `--force-color-profile=srgb`, `--hide-scrollbars` and `--remote-debugging-port=0`;
  - speak DevTools Protocol over `ClientWebSocket`, supporting `Emulation.setDeviceMetricsOverride`, `Page.navigate` (file://), waiting for `document.fonts.ready` and the load event, `Page.captureScreenshot` (PNG), `Runtime.evaluate` (returning JSON values) and `Input.dispatchKeyEvent` (used by the overflow and keyboard checks).
- [X] T051 Implement `PageRenderer.RenderAsync(htmlPath, viewport, deviceScaleFactor) → (pngBytes, PixelMatrix, pxrText)` in `src/Uxc.Rendering/PageRenderer.cs`, decoding the screenshot through `Cssimg.Decoding` and encoding it with `Cssimg.Pxr`, and producing the `BrowserRender` record (data-model §12)
- [X] T052 [P] Integration test in `tests/Uxc.Rendering.Tests/PageRendererTests.cs`: rendering a fixed HTML file with a 100×50 `#336699` block at DSF 1 and DSF 2 gives exact pixel dimensions and colours, and two renders are byte-identical
- [X] T053 Implement the CLI skeleton in `src/Uxc.Cli/`:
  - `Program.cs` and `CommandLine/CommandParser.cs` covering the commands in contracts/cli.md;
  - `Output/Reporter.cs`, with a human renderer and `--json` emitting exactly one object;
  - mapping of exceptions to exit codes with severity ordering.
- [X] T054 Implement `uxc golden render <fixture.html> --out <png> [--scale]` in `src/Uxc.Cli/Commands/GoldenRenderCommand.cs` using `PageRenderer`, with the viewport read from a `<meta name="uxc-viewport" content="WxH">` in the fixture
- [X] T055 Implement `GoldenHarness` in `tests/Uxc.Golden.Tests/Harness/GoldenHarness.cs`. It compiles one golden directory through an injected pipeline delegate and returns the similarity, the expectation match against all T047 files, ledger completeness and timings. It also:
  - asserts two invariants for every golden: 100 % of emitted specialised controls carry a confidence score and at least one evidence item (SC-002), and every element in `artifacts/source-map.json` resolves through `sem:` → `vom:` → `px:` (SC-025);
  - supports a bless mode (`UXC_GOLDEN_BLESS=1`) that writes `source.pxr`, `expected-primitives.json`, `expected.html` and the current platform's `expected-render.<platform>.png` (blessing on one platform never overwrites another platform's render snapshot) for human review.

  Also write `tests/golden/README.md`, describing fixture authoring, the bless workflow, and that `mockup.png` is committed and never regenerated per platform.

**Checkpoint**: the foundation is ready. A PNG can be ingested to PXR and segmented into a VOM with a
spatial graph; rules can be loaded and scored; pages can be rendered by the pinned browser.

---

## Phase 3: User Story 1 — Convert a UX Mock-up into a Faithful Web Interface (Priority: P1) 🎯 MVP

**Goal**: `uxc compile` turns a mock-up into runnable HTML/CSS plus artefacts and a validation report.
It uses a baseline rule set (text input, button, label/heading, generic) with full per-rule tests,
text-line detection with default-on OCR (text is real HTML text), baseline vertical and horizontal
layout, generic preservation, browser rendering, a baseline error model and a bounded correction loop.

**Independent Test**: compile `tests/golden/synthetic/login-basic/mockup.png`. Check that:
- `index.html` renders in a browser;
- the ledger is complete;
- the validation report exists, with a measured similarity and threshold. The target is ≥ the threshold (`Accepted`); otherwise the differences must be reported and attributed (exit 1, never 3);
- semantic `<input>`/`<button>` are present, and their texts are real HTML text;
- an unknown decorative region is preserved.

(quickstart.md Scenario A1 — the MVP check. Scenario A2 becomes runnable after US4 and US7.)

### Tests for User Story 1

- [X] T056 [P] [US1] Author the golden `tests/golden/synthetic/login-basic/`: `fixture.html` (a 1280×800 card with a heading, two labelled inputs, a primary button and a decorative logo blob), `expected.json`, and `mockup.png` rendered via T054
- [X] T057 [P] [US1] Author the golden `tests/golden/synthetic/desktop-mixed/`: `fixture.html` with text fields, labels, buttons, a panel, an icon and a photographic image (matching the spec's US1 Independent Test), plus `expected.json` and `mockup.png`
- [X] T058 [P] [US1] End-to-end test in `tests/Uxc.Golden.Tests/US1_EndToEndTests.cs`:
  - compiling both goldens yields exit 0 or 1, never 3;
  - the output layout matches contracts/cli.md §9;
  - `ledger.complete == true`;
  - the validation report has a similarity and threshold;
  - `<input>` and `<button>` elements exist;
  - the decorative region is a `pxr-visual-region`.

  Also compile the curated golden `tests/golden/curated/projectmock` (the MVP's real-world acceptance case):
  - every `expected.json` item with `assertFrom: "US1"` matches by type and IoU ≥ 0.7: the heading, 6 labels, 3 text inputs, the help text and the button;
  - `labelFor` links resolve to `<label for>` for the three text inputs (baseline association, T068);
  - items asserted by later stories (textarea, select, list box) are **preserved**: they are present in the render with no missing-region hard-gate failure, whatever their semantic type;
  - the ledger is complete;
  - the result is reported as provisional while `review.status` is `draft`.
- [X] T059 [P] [US1] Contract test `tests/Uxc.Contract.Tests/CliCompileContractTests.cs` covering:
  - `compile` option parsing;
  - `--out` existing without `--force` → exit 4;
  - `--json` emits one object;
  - `--no-validate` produces an unmeasured report and is never `Accepted`.
- [X] T060 [P] [US1] Input-format acceptance test in `tests/Uxc.Golden.Tests/US1_InputFormatTests.cs`: the login golden re-encoded as JPG, JPEG and WEBP (fixtures committed) each compiles. The lossless WEBP produces the same VOM element count as the PNG; JPG/JPEG stay within ±10 %
- [X] T061 [P] [US1] Per-rule tests for the baseline rules, following the rule test matrix (Conventions), in `tests/Uxc.Grammar.Tests/Rules/Baseline/`: `TextInputRuleTests.cs`, `ButtonRuleTests.cs`, `LabelRuleTests.cs`, `HeadingRuleTests.cs` and `ParagraphRuleTests.cs`. They cover the rules from T063–T065, with white-on-white for text-input and the bare-rectangle negative for text-input and button (constitution § Testing Requirements)
- [X] T062 [P] [US1] OCR acceptance test in `tests/Uxc.Golden.Tests/US1_TextTests.cs`:
  - with the default `--ocr tesseract`, the login golden's heading, labels and button caption are emitted as real HTML text matching `expected.json` **exactly, on every CI platform**. This is valid because the OCR version guard in T013 pins one Tesseract engine version everywhere. If a platform ever diverges, the test fails, naming the platform and the engine versions; it is not loosened;
  - with `--ocr none`, the report carries the "text not recognised" warning and the raster-fallback ratio includes the text area;
  - a missing traineddata file with the default setting exits 5 and names `tools/fetch-tessdata.ps1`.

### Implementation for User Story 1

- [X] T063 [P] [US1] Add the baseline rule `rules/controls/text-input.rule.json`, using the evidence weights from the schema example: singleLineHeight 0.15, visibleBoundary 0.15, labelAbove 0.15, innerText 0.10, repeatedSibling 0.15, alignedFormStructure 0.20, expectedPadding 0.10; counter-evidence centeredContent 0.20; thresholds 0.60/0.80
- [X] T064 [P] [US1] Add the baseline rule `rules/controls/button.rule.json`: requires rectangleLike or roundedCorners; evidence centeredContent, short singleLineHeight, fillContrastToParent, expectedPadding, nearby form controls (`insideForm`) and repeatedSibling; counter-evidence labelAbove and leftInnerPadding
- [X] T065 [P] [US1] Add the baseline rules `rules/text/label.rule.json`, `rules/text/heading.rule.json` and `rules/text/paragraph.rule.json`, applied to `TextRegion` and using relative size rank, weight (stroke width), proximity to controls and line count
- [X] T066 [US1] Implement `TextLineDetector` in `src/Uxc.Text/Lines/TextLineDetector.cs`. It groups `TextRegion` glyph components into words and lines, computing baseline, x-height, cap height, stroke weight, advance widths, alignment and colour. Text geometry is read-only, so recognised text never alters the boxes (FR-094)
- [X] T067 [US1] Implement the `ITextRecognizer` interface and `NoOcrRecognizer` in `src/Uxc.Text/Ocr/`, and `TesseractRecognizer` in `src/Uxc.Text/Ocr/TesseractRecognizer.cs`:
  - TesseractOCR package;
  - pinned `eng.traineddata` from `tools/tessdata/` (path overridable in config), recorded with a digest in the run manifest;
  - single-threaded and deterministic: one engine instance used sequentially, with `OMP_THREAD_LIMIT=1` set in the process environment before the native library loads (and asserted at start-up, refusing with exit 5 if OpenMP threads > 1). PSM 7 per line, with word confidences;
  - accept a line when its confidence ≥ `ocr.lineAcceptance` (default 0.80);
  - it is the default engine; exit 5 with the fetch-script hint when unavailable;
  - native libraries: before implementing, verify which Tesseract/Leptonica natives the `TesseractOCR` package ships per platform (Windows x64, Linux x64). Record the result in `docs/dependencies.md`. Fill `engineVersion` and `linuxPackages` in `tools/tessdata-version.json` (T012), which switches the T013 OCR guard from warn-only to strict and enables the Ubuntu leg's OCR tests. Add `tests/Uxc.Text.Tests/OcrEngineVersionTests.cs`, which asserts `TessVersion()` equals `engineVersion`. Write the native library version into the run manifest as `versions.ocr`;
  - add `tests/Uxc.Text.Tests/TesseractDeterminismTests.cs`: recognising the same line crops twice, in one process and across two processes, gives byte-identical text and confidences;
  - measure OCR time separately (stage `ocr` in the manifest) for the R-019 budget.
- [X] T068 [US1] Implement `SemanticModelBuilder` in `src/Uxc.Semantic/SemanticModelBuilder.cs`:
  - map winners with state Confirmed to `SemanticControl`;
  - map everything else to generic/Unknown, recording `GenericPreserved` or `Classified` ledger entries;
  - build the root `SemanticPage`;
  - attach text content: OCR text when the line is accepted, otherwise a raster-preserved text span flagged `textRecognized=false` (FR-095);
  - set `interactive` per type, and resolve a baseline `labelFor`: a Label directly above or left of a TextInput, within alignment tolerance, with no competing heading-ranked text between them. US4's `FormStructureInferrer` later replaces this. A Label without `labelFor` stays plain text (FR-215);
  - call `AssertComplete("semantic")`.
- [X] T069 [US1] Implement `BaselineLayoutInferrer` in `src/Uxc.Layout/BaselineLayoutInferrer.cs`. It infers `VerticalLayout`/`HorizontalLayout` per container from the spatial graph (shared Y with consistent gaps → horizontal; shared X → vertical), never reading control types, and keeps `sourceGeometry`
- [X] T070 [US1] Implement the typed HTML node tree and `HtmlEmitter` in `src/Uxc.Generation.Html/` (`HtmlNode`, `HtmlDocumentBuilder`, `HtmlEmitter`). Every text and attribute value is encoded via `HtmlEncoder.Default`. The emitter produces the document skeleton from contracts/generated-output.md §1, including the CSP meta and the generator meta
- [X] T071 [US1] Implement the baseline `BootstrapMapper` in `src/Uxc.Generation.Bootstrap/BootstrapMapper.cs`:
  - TextInput → `<input class="form-control">`;
  - Button → `<button type="button" class="btn">`;
  - Label → `<label for>` **only** when `labelFor` resolves to a generated control; otherwise `<span>` or `<p>` (FR-215);
  - Heading → `<h1>` for the largest heading and `<h2>` for the rest (a minimal rank that T136 `HeadingRanker` replaces);
  - Paragraph → `<p>`;
  - generic → `<div class="pxr-visual-region">`;
  - VerticalLayout → flow;
  - HorizontalLayout → `.row`/`.col-*`.

  The mapper consumes only `SemanticUiModel` and `LayoutNode` (FR-122).
- [X] T072 [US1] Implement `CssGenerator` in `src/Uxc.Generation.Css/`, with a `CssRule` model and an emitter. It emits exact PXR-derived width, height, padding, margin, gap, colour, background, border, radius, shadow and typography per element, in px at the source breakpoint. One class per element in this baseline; consolidation comes in US10. Each rule ends with a `/* sem:… vom:… */` source-map comment
- [X] T073 [US1] Implement `RasterRegionExporter` in `src/Uxc.Generation.Css/RasterRegionExporter.cs`. For generic regions whose appearance is not representable in CSS (ImageRegion, IconRegion, Composite/Unknown with texture) and for text without OCR, it crops the source pixels from the PXR matrix to `assets/regions/<id>.png` and references them as `<img>` or `background-image` (research R-016)
- [X] T074 [US1] Implement `OutputWriter` in `src/Uxc.Generation.Html/OutputWriter.cs`:
  - stage into a temporary directory, then atomically move to `--out` (`--force` replaces);
  - write `index.html` and `styles/uxc.css`;
  - copy the vendored Bootstrap CSS and only the fonts actually used;
  - write the SRI `integrity` attributes from `vendor/manifest.json`;
  - write `artifacts/source-map.json` (`uxc/source-map@1`, mapping each generated node path or selector to `sem:`, `vom:` and `px:` ids; data-model §11 `sourceMap`).
- [X] T075 [US1] Implement the baseline `ValidationEngine` in `src/Uxc.Validation/`:
  - render the output at the source viewport and DSF (T051);
  - run `PrimitiveDetector` and `VomBuilder` on the render matrix;
  - match source and render VOM by Hungarian assignment on IoU plus colour ΔE (`Matching/VomMatcher.cs`);
  - compute ColorError (with `aaFloorDeltaE`), PositionError, SizeError and MissingRegionError per research R-011;
  - compute similarity `1 − E` against the threshold;
  - write `validation-report.json` with the disclaimer.
- [X] T076 [US1] Implement the baseline `CorrectionEngine` in `src/Uxc.Correction/CorrectionEngine.cs`:
  - map Position differences to layout gap/padding/margin, and Size differences to width/height/padding, on `LayoutNode` and the style model;
  - regenerate, re-render and re-validate;
  - stop after `maxIterations`, when the improvement is below `minImprovement`, when the output is accepted, or when similarity drops (revert that iteration);
  - log each correction with its `diff:` id.
- [X] T077 [US1] Implement `CompilePipeline` in `src/Uxc.Cli/Pipeline/CompilePipeline.cs`:
  - chain ingest → primitives → VOM → spatial → grammar → semantic → layout → generate → validate → correct;
  - write all artefacts and `run-manifest.json` (versions: uxc, cssimg commit, bootstrap, chrome; digests: rules, config, fonts; stage durations);
  - assert ledger completeness after every stage (exit 3 on violation).
- [X] T078 [US1] Implement the `uxc compile` command (all options in contracts/cli.md §1) in `src/Uxc.Cli/Commands/CompileCommand.cs`. Report Accepted, Not accepted or Reported with the similarity, threshold, ledger counts and output path; exit codes per §8
- [X] T079 [US1] Wire `GoldenHarness` to `CompilePipeline` in `tests/Uxc.Golden.Tests/Harness/PipelineAdapter.cs` so T058 and T060 run through the real pipeline

**Checkpoint**: MVP — a mock-up compiles end to end into faithful, partly semantic, validated HTML.

---

## Phase 4: User Story 2 — Recognize UI Controls from Visual Evidence (Priority: P1)

**Goal**: the full initial control grammar (FR-043) with weighted evidence, counter-evidence and
visually grounded states, including radio, checkbox, select, toggle, slider, text area and the input
variants.

**Independent Test**: run `analyze` on `tests/golden/synthetic/controls-gallery/`. `candidates.json`
must have the expected winners, scores, evidence and counter-evidence. A bare rectangle stays
Unknown. Low-confidence regions stay generic.

### Tests for User Story 2

- [X] T080 [P] [US2] Author the golden `tests/golden/synthetic/controls-gallery/`: `fixture.html` with text, password, search and number inputs, a textarea, buttons (primary, secondary, danger, outlined, icon-only, link-style), single- and multi-select list boxes (with highlighted selected rows and a scrollbar), checked/unchecked/indeterminate checkboxes, a selected/unselected radio group (horizontal and vertical), a select with a chevron, on/off toggles, a slider, a progress bar, a badge, a link and a bare decorative rectangle; plus `expected.json` and `mockup.png` at 1× and 2× (`mockup@2x.png`)
- [X] T081 [P] [US2] Per-rule tests in `tests/Uxc.Grammar.Tests/Rules/`, one file per rule (e.g. `RadioButtonRuleTests.cs`), following the full rule test matrix (Conventions): positive, negative, ambiguous, white-on-white where relevant, 1×/2×, border colours, radii 0/4/12/pill, and Bootstrap-like vs custom palette (SC-014). Cover every rule added in T085–T095, including the button-variant extension in T093. Also add state-detection cases for every `states[]` entry
- [X] T082 [P] [US2] Acceptance tests in `tests/Uxc.Golden.Tests/US2_ControlRecognitionTests.cs` for spec US2 scenarios 1–7:
  - input with context → TextInput with a score;
  - bare rectangle → not TextInput;
  - circle with a dot → selected RadioButton;
  - square with a check → checked Checkbox;
  - chevron → Select;
  - capsule → Toggle with state;
  - insufficient confidence → generic.

  Also assert every `assertFrom: "US2"` item of `tests/golden/curated/projectmock/expected.json`:
  - `Business purpose` is a TextArea;
  - `Default regions` is a Select with selectedValue `Central India (centralindia)`;
  - `Environments` is a multi-select ListBox with exactly `Development` and `Test` selected (FR-218, FR-102).

### Implementation for User Story 2

- [X] T083 [P] [US2] Implement control-specific feature extractors in `src/Uxc.Grammar/Features/Controls/`: `centerDotPresent`, `checkGlyphInside`, `filledInterior`, `indeterminateBar`, `selectIndicatorRight` (arrow, chevron, triangle), `optionRowsStacked`, `rowSelectionHighlight` (count of highlighted rows), `scrollbarAffordance`, `innerCircleInCapsule`, `innerCirclePosition` (left/right), `longThinTrack`, `thumbOnTrack`, `filledProgressPortion`, `resizeAffordance`, `placeholderLikeText` (low-contrast text with left padding), `maskedDots` (password), `magnifierIconLeft` (search), `numericSpinner` and `underlinedText` (link)
- [X] T084 [US2] Implement `StateEvaluator` in `src/Uxc.Grammar/Scoring/StateEvaluator.cs`. It evaluates the rule `states[]` and writes only visually grounded states (FR-102/103). The states are:
  - checked, selected, on/off, indeterminate;
  - disabled: low contrast or a greyed fill relative to sibling variants;
  - enabled: the default for buttons with no disabled evidence;
  - error: a red border or adjacent red text;
  - success: a green border or adjacent green text;
  - focused: a focus ring;
  - selected drop-down value: the OCR text inside a Select body;
  - selected list-box options: the OCR text of every row covered by the selection highlight (FR-218);
  - active tab and selected navigation item: the one sibling whose fill, underline or weight differs from its repeated siblings;
  - open/collapsed accordion: visible panel content below the header, or the chevron orientation.

  The container-level states (tab, navigation, accordion) are consumed by the T112 container rules.
- [X] T085 [P] [US2] Add `rules/controls/text-area.rule.json` (multiLineGeometry, aspect ratio, large writable area, form context, resize affordance; counter-evidence: contained child controls)
- [X] T086 [P] [US2] Add `rules/controls/password-input.rule.json`, `rules/controls/search-input.rule.json` and `rules/controls/numeric-input.rule.json`, each extending the text-input evidence with its distinguishing feature and with a higher `priority` than text-input
- [X] T087 [P] [US2] Add `rules/controls/radio-button.rule.json` (SmallCircle requires circleLike + smallRelativeSize; adjacentTextRight; repeatedSibling in a vertical or horizontal group; state selected ⇐ centerDotPresent)
- [X] T088 [P] [US2] Add `rules/controls/checkbox.rule.json` (square or rounded-square small control, adjacentTextRight, repeated siblings; states checked ⇐ checkGlyphInside or filledInterior, indeterminate ⇐ indeterminateBar)
- [X] T089 [P] [US2] Add `rules/controls/select.rule.json` (input-like body + selectIndicatorRight + form context; counter-evidence: centeredContent)
- [X] T090 [P] [US2] Add `rules/controls/toggle.rule.json` (capsuleLike + innerCircleInCapsule; state on/off ⇐ innerCirclePosition; configurable tolerance)
- [X] T091 [P] [US2] Add `rules/controls/slider.rule.json` (longThinTrack + thumbOnTrack, optional filledProgressPortion and numeric label; counter-evidence: a line with no thumb, FR-073)
- [X] T092 [P] [US2] Add `rules/controls/progress-bar.rule.json`, `rules/controls/badge.rule.json`, `rules/controls/link.rule.json` and `rules/controls/list-box.rule.json`. The list-box rule (FR-218) uses `optionRowsStacked`, `rowSelectionHighlight`, `scrollbarAffordance` and form context as evidence, and `selectIndicatorRight` and a single text line as counter-evidence. Its `states[]` set `multiple` when more than one row is highlighted
- [X] T093 [P] [US2] Extend `rules/controls/button.rule.json` with variant detection (primary/secondary/danger/outlined/icon-only/link-style) as `states` values written to `SemanticControl.variant`, keeping one rule (FR-065)
- [X] T094 [P] [US2] Add `rules/media/image.rule.json`, `rules/media/icon.rule.json` and `rules/media/avatar.rule.json` (avatar: circle with image content and a large relative size; counter-evidence for radio when the circle is large or textured — spec edge case)
- [X] T095 [P] [US2] Add `rules/controls/unknown-control.rule.json` documenting the fallback (no evidence; the engine assigns Unknown when no rule reaches `probable`), and ensure `SemanticModelBuilder` emits `UnknownControl` for control-like geometry
- [X] T096 [US2] Extend `BootstrapMapper` and `CssGenerator` for the new controls, per contracts/generated-output.md §2:
  - textarea;
  - input types `password`, `search` and `number`;
  - `form-check`/`form-check-input`, and `form-switch` for toggles;
  - `form-select` with an `<option selected>`;
  - list box: `<select multiple size="<rows>">` or `<select size="<rows>">`, with `selected` on every highlighted option;
  - `form-range`;
  - `progress`;
  - badge;
  - `<a>`.

  Also map states to `checked`, `selected`, `disabled` and `aria-invalid` attributes, and use `indeterminate` via a CSS-only visual where possible (no script).

**Checkpoint**: the control vocabulary is complete; US1 output now uses rich semantic controls.

---

## Phase 5: User Story 3 — Recognize White-on-White and Borderless Controls (Priority: P1)

**Goal**: latent-boundary inference, contextual scoring and nested-white background handling, so that
borderless or low-contrast controls are recognised or preserved and never discarded.

**Independent Test**: run `compile tests/golden/synthetic/white-minimal-form/mockup.png`. The borderless
inputs and textarea are Confirmed via latent boundaries, and nothing they contain is
`SuppressedBackground` (quickstart Scenario B).

### Tests for User Story 3

- [X] T097 [P] [US3] Author the golden `tests/golden/synthetic/white-minimal-form/`: a white page containing a white card containing borderless white inputs and a borderless textarea with labels above, one input with placeholder text and no label, and one ambiguous blank region; plus `expected.json` and `mockup.png`
- [X] T098 [P] [US3] Author the golden `tests/golden/synthetic/low-contrast-ui/`: inputs with a ΔE00 ≈ 1.5 border and nested panels of identical fill separated only by a shadow; plus `expected.json` and `mockup.png`
- [X] T099 [P] [US3] Acceptance tests in `tests/Uxc.Golden.Tests/US3_WhiteOnWhiteTests.cs` for spec US3 scenarios 1–5 and the matching edge cases:
  - a white textbox with no border;
  - a borderless textarea that is not page background;
  - the largest white region does not swallow nested regions;
  - fill equal to the parent is still recognised;
  - an ambiguous candidate is preserved without a forced class.
- [X] T100 [P] [US3] Unit tests in `tests/Uxc.Grammar.Tests/Latent/LatentBoundaryTests.cs` for each proposal generator and scoring component, at 1× and 2×. Also add rule-file tests `tests/Uxc.Grammar.Tests/Rules/Latent/LatentTextInputRuleTests.cs` and `LatentTextAreaRuleTests.cs` for the T103 rules, following the rule test matrix (Conventions)

### Implementation for User Story 3

- [X] T101 [US3] Implement `LatentBoundaryProposer` in `src/Uxc.Grammar/Latent/LatentBoundaryProposer.cs`. It has three generators (research R-006):
  - label-anchored: a box below or right of a label, width from the sibling-input modal width or the column, height ≈ 2.0–2.8 × x-height;
  - placeholder-anchored;
  - whitespace-gap.

  It produces candidate boxes with their evidence.
- [X] T102 [US3] Implement white-on-white feature extractors in `src/Uxc.Grammar/Features/Latent/`: `labelAboveWeight`, `leftAlignmentWeight`, `standardHeightWeight`, `siblingWidthWeight`, `repetitionWeight`, `innerTextWeight` and `whitespaceBoundaryWeight` (constitution § White-on-White)
- [X] T103 [US3] Add `rules/controls/latent-text-input.rule.json` and `rules/controls/latent-text-area.rule.json` (`appliesTo: ["Latent"]`, target TextInput/TextArea, evidence = the T102 features, thresholds 0.60/0.80)
- [X] T104 [US3] Integrate the latent pass into `CompilePipeline` after the spatial graph:
  - score proposals;
  - insert kept ones via `VomBuilder.AddInferred` with `boundaryKind = Latent`;
  - re-parent enclosed text;
  - recompute affected spatial edges;
  - record below-threshold proposals as `BoundaryEvidence` only.
- [X] T105 [US3] Implement `BackgroundClassifier` in `src/Uxc.Primitives/Background/BackgroundClassifier.cs`:
  - classify large uniform components as page background, container background, control interior or empty region, using contained content, boundaries, whitespace structure, layout relationships and repetition;
  - never assume the largest white component is the only background;
  - record `SuppressedBackground` with an explicit reason only for page and container backgrounds (FR-040–FR-042).
- [X] T106 [US3] Extend `ToleranceSegmenter` so a component can be split along latent separators when the T105 classification finds nested equal-fill structures, keeping the ledger merge and split entries

**Checkpoint**: minimalist designs keep all their controls.

---

## Phase 6: User Story 4 — Infer Containers and Hierarchical Structure (Priority: P1)

**Goal**: container recognition and hierarchy assembly, form groups, tables and layering, so the
generated HTML mirrors the UX structure.

**Independent Test**: run `analyze tests/golden/synthetic/form-card/`. `semantic-model.json` shows
Card → Heading + Form → FormGroups(Label + Input) + ButtonGroup, with z-order kept for overlaps.

### Tests for User Story 4

- [X] T107 [P] [US4] Author the goldens `tests/golden/synthetic/form-card/` (a card with a heading, three repeated form groups and a Cancel/Save button group), `tests/golden/synthetic/data-table/` (header row, striping, aligned cells), `tests/golden/synthetic/navigation-screen/` (navbar, sidebar, tabs) and `tests/golden/synthetic/modal-dialog/` (modal over a page with a semitransparent backdrop), each with `expected.json` and `mockup.png`
- [X] T108 [P] [US4] Acceptance tests in `tests/Uxc.Golden.Tests/US4_ContainerTests.cs` for spec US4 scenarios 1–5:
  - a bounded region with a title → Card/Form;
  - label–input pairs → FormGroups;
  - a large empty rectangle → not a container;
  - nested hierarchy preserved in the VOM and semantic model;
  - overlap z-order retained.

  Also assert the `assertFrom: "US4"` containers of `tests/golden/curated/projectmock`: one Form and six FormGroups. The Environments group includes its help text (`helpFor` relation, FR-105).
- [X] T109 [P] [US4] Per-rule tests in `tests/Uxc.Grammar.Tests/Rules/Containers/` for every container rule from T111–T113, following the full rule test matrix (Conventions): positive, negative, ambiguous, white-on-white (e.g. a borderless card on a white page), 1×/2×, border colours, radii and both palettes. Include state cases for active tab, selected navigation item and open/collapsed accordion

### Implementation for User Story 4

- [X] T110 [P] [US4] Implement container feature extractors in `src/Uxc.Grammar/Features/Containers/`: `containsChildRegions`, `uniformInnerPadding`, `sharedBackground`, `sharedBorder`, `hasShadow`, `titleAtTop`, `repeatedChildArrangement`, `whitespaceEnclosure`, `spansPageWidthTop` (navbar), `spansHeightSide` (sidebar), `rowColumnGrid` (table), `headerRowDistinct`, `stripedRows`, `sharedBaselines`, `overlaysWithBackdrop` (modal)
- [X] T111 [P] [US4] Add the rules `rules/containers/card.rule.json`, `panel.rule.json`, `section.rule.json`, `form.rule.json`, `fieldset.rule.json` and `form-group.rule.json`, all requiring `containsChildRegions` (FR-077: size alone is never enough)
- [X] T112 [P] [US4] Add the rules `rules/containers/navbar.rule.json`, `sidebar.rule.json`, `toolbar.rule.json`, `tabs.rule.json`, `accordion.rule.json`, `breadcrumb.rule.json`, `pagination.rule.json`, `list.rule.json`, `modal.rule.json`, `dialog.rule.json`, `alert.rule.json` and `tooltip-like.rule.json`. Give `tabs` and `navbar`/`sidebar` an active-item state, `pagination` an active page, `breadcrumb` a current item, and `accordion` per-item open/collapsed state (T084)
- [X] T113 [P] [US4] Add `rules/containers/table.rule.json` (repeated rows, consistent columns, header row, borders, striping, cell alignment, shared baselines; counter-evidence: irregular column widths across rows) and `rules/containers/grid.rule.json` (FR-107–FR-109; spec edge case "table resembles CSS grid")
- [X] T114 [US4] Implement `ContainerInferrer` in `src/Uxc.Containers/ContainerInferrer.cs`:
  - evaluate container rules top-down, before or together with children (FR-075);
  - assemble a framework-neutral **container hierarchy** owned by `Uxc.Containers`: `ContainerNode` in `src/Uxc.Containers/Model/ContainerNode.cs`, holding `vomId`, container type, winning candidate and confidence, child node ids and visually grounded state;
  - create `Unknown Container` nodes for structural groups below the threshold;
  - keep parent–child links consistent with the VOM;
  - `Uxc.Containers` must **not** reference `Uxc.Semantic`, which sits above it. In `src/Uxc.Semantic/Containers/ContainerMapper.cs`, extend `SemanticModelBuilder` to map each `ContainerNode` to a `SemanticContainer`, preserving ids, hierarchy, confidence, state and `sourceGeometry`. Downstream `Uxc.Layout` (T120) consumes `ContainerNode`, not semantic types.
- [X] T115 [US4] Implement `FormStructureInferrer` in `src/Uxc.Semantic/Forms/FormStructureInferrer.cs`. It infers label→field, field→help text, validation message/icon, prefix/suffix and attached button from the spatial graph, recording only reliable relations (FR-104–FR-106)
- [X] T116 [US4] Extend `BootstrapMapper` with every container row of contracts/generated-output.md §2:
  - `<form>`, `<fieldset>`, `<nav>`, `<aside>`, `role="toolbar"`;
  - `<table><thead><tbody>` with the `table` class;
  - `<ul>`/`<ol>`;
  - a static open `role="dialog"` with the backdrop as a generic overlay region;
  - card/panel wrappers;
  - Tabs → `nav nav-tabs` with `role="tablist"`/`role="tab"` and `aria-selected`;
  - Accordion → `accordion`/`accordion-item`/`accordion-button` with `collapsed` and `aria-expanded`, and the panel shown or hidden statically per state;
  - Pagination → `<nav aria-label>` with `pagination`/`page-item`/`active`;
  - Breadcrumb → `<nav aria-label="breadcrumb">` with `breadcrumb`/`breadcrumb-item` and `aria-current="page"`;
  - Alert → `alert` with `role="alert"`;
  - Tooltip-like → a static `<div role="tooltip">` styled by uxc.css (no JS).

  Map z-order to `z-index` in `CssGenerator` (FR-023, constitution § Layering).

**Checkpoint**: output is hierarchical rather than flat.

---

## Phase 7: User Story 5 — Infer Layout Independently from Control Type (Priority: P1)

**Goal**: the full layout grammar (Horizontal, Vertical, Grid, Flow, AbsoluteOverlay, Nested),
computed only from geometry and relations.

**Independent Test**: run `analyze tests/golden/synthetic/layout-mix/`. Vertical form groups, a
two-column section and a 3×2 card grid are inferred. Swapping the control types in the semantic
model leaves `layout.json` unchanged.

### Tests for User Story 5

- [X] T117 [P] [US5] Author the goldens `tests/golden/synthetic/layout-mix/` (vertical groups, a horizontal two-column section, a repeated card grid, a floating badge overlay) and `tests/golden/synthetic/overlay-heavy/`, each with `expected.json` and `mockup.png`
- [X] T118 [P] [US5] Acceptance tests in `tests/Uxc.Golden.Tests/US5_LayoutTests.cs` for spec US5 scenarios 1–5. Scenario 4 holds the geometry fixed and, at test level, mutates every `SemanticControl.type` in the in-memory `SemanticUiModel` before re-running `LayoutInferrer` (no dependency on US14 overrides), then asserts `layout.json` is byte-identical. Also assert the curated `projectmock` layouts: a VerticalLayout form, the two-column Environments | Default regions row (`col-12 col-md-6`), and the right-aligned button row
- [X] T119 [P] [US5] Unit tests in `tests/Uxc.Layout.Tests/` for each layout kind, tolerance handling, inconsistent intentional grid spacing (no forced uniform gap) and grid-vs-flex equivalence choice determinism

### Implementation for User Story 5

- [X] T120 [US5] Replace `BaselineLayoutInferrer` with `LayoutInferrer` in `src/Uxc.Layout/LayoutInferrer.cs`:
  - Horizontal: similar Y, consistent horizontal gaps, comparable heights;
  - Vertical: similar X, consistent vertical gaps;
  - Grid: row and column alignment with repeated widths, heights and spacing, giving `tracks`;
  - Flow: wrapping rows of similar items;
  - AbsoluteOverlay: elements overlapping siblings whose removal leaves a valid flow layout;
  - Nested: recursion.

  Output `LayoutNode` with alignment, gaps, padding and `sourceGeometry` (FR-081–FR-086).
- [X] T121 [US5] Implement `LayoutChoicePolicy` in `src/Uxc.Layout/LayoutChoicePolicy.cs`: when Grid and Flex are both valid, choose deterministically (prefer a Bootstrap 12-column mapping when the spans fit within ±1 px, else CSS grid), recording the reason in the layout node
- [X] T122 [US5] Extend `SemanticModelBuilder` in `src/Uxc.Semantic/Layout/LayoutContainerMapper.cs` to materialise layout-derived groups as containers (FR-074): a HorizontalLayout or a GridLayout row becomes `SemanticRow`; each track cell becomes `SemanticColumn`; FlowLayout becomes `SemanticFlexGroup`. Each records its `lay:` node id and `sourceGeometry` and is never created from control types. Add an acceptance assertion to `tests/Uxc.Golden.Tests/US5_LayoutTests.cs`
- [X] T123 [US5] Extend `BootstrapMapper` and `CssGenerator`: GridLayout → `.row`/`.col` when the tracks map to 12 columns, else CSS grid in `uxc.css`; FlowLayout → flex-wrap; AbsoluteOverlay → a `position:relative` parent plus a `position:absolute` child for that overlay only (contracts/generated-output.md §3)

**Checkpoint**: responsive structure comes from relations, not coordinates.

---

## Phase 8: User Story 6 — Preserve Absolute and Relational Geometry (Priority: P1)

**Goal**: absolute geometry stays available end to end, alongside relational geometry. Absolute
positioning is never the default page mechanism.

**Independent Test**: for `tests/golden/synthetic/two-aligned-inputs/`:
- `vom.json` holds exact X, Y, W and H;
- `spatial-graph.json` holds `AlignedLeftWith`, `SameWidthAs` and `Above`;
- `semantic-model.json` and `layout.json` keep `sourceGeometry`;
- the generated CSS has no `position:absolute` outside overlays.

### Tests for User Story 6

- [X] T124 [P] [US6] Author the golden `tests/golden/synthetic/two-aligned-inputs/` with `expected.json` and `mockup.png`
- [X] T125 [P] [US6] Acceptance tests in `tests/Uxc.Golden.Tests/US6_DualGeometryTests.cs` for spec US6 scenarios 1–4, including a scan of every golden's `styles/uxc.css` asserting that `position:absolute` occurs only on elements whose layout node is `AbsoluteOverlay`
- [X] T126 [P] [US6] Precision test in `tests/Uxc.Core.Tests/PrecisionTests.cs`: sub-pixel values survive the serialise→deserialise→generate round trip at 1/64 px, and coordinate normalisation keeps the mapping to source coordinates

### Implementation for User Story 6

- [X] T127 [US6] Ensure that `SemanticControl`, `SemanticContainer` and `LayoutNode` carry `sourceGeometry` (Box plus `vomId`). Add an invariant check in `src/Uxc.Semantic/Invariants/GeometryInvariant.cs`, run by `CompilePipeline`, asserting that every semantic element resolves to a VOM Box (FR-089, SC-010)
- [X] T128 [US6] Implement `PositioningPolicy` in `src/Uxc.Generation.Css/PositioningPolicy.cs`. It is the single gate that may emit `position:absolute`, allowed only for AbsoluteOverlay children, badges, floating icons, decorative shapes and the explicitly recorded "fidelity cannot otherwise be preserved" case (with a reason in the source-map comment) (FR-154–FR-156)

**Checkpoint**: fidelity and responsiveness coexist and can be verified.

---

## Phase 9: User Story 7 — Generate Semantic Bootstrap-Based HTML (Priority: P1)

**Goal**: complete semantic mapping, responsive policy, Bootstrap overriding by PXR CSS,
accessibility, the security posture, and optional interactive JS.

**Independent Test**: compile `tests/golden/synthetic/responsive-two-column/`. Check that:
- semantic `<input>`, `<textarea>` and `<button>` are present;
- equal-width fields use `col-12 col-md-6`;
- uxc.css overrides Bootstrap colours and padding;
- `<label for>` links exist;
- there is no script by default;
- at a 600 px viewport the fields stack.

### Tests for User Story 7

- [X] T129 [P] [US7] Author the goldens `tests/golden/synthetic/responsive-two-column/` and `tests/golden/synthetic/custom-designed-form/` (non-Bootstrap visual language: custom radii, colours and fonts), each with `expected.json` and `mockup.png`
- [X] T130 [P] [US7] Acceptance tests in `tests/Uxc.Golden.Tests/US7_GenerationTests.cs` for spec US7 scenarios 1–6. Scenario 4 renders the output at 600 px and asserts the two inputs are vertically stacked with no horizontal overflow. Scenario 5 asserts the computed style in the render matches PXR colours, not Bootstrap defaults
- [X] T131 [P] [US7] Contract tests in `tests/Uxc.Contract.Tests/GeneratedOutputContractTests.cs` for every row of contracts/generated-output.md §1–§5:
  - skeleton, CSP and generator meta;
  - no inline `style=` attributes and no `<style>` elements (the CSP's `style-src 'self'` would block them);
  - `uxc.css` linked after Bootstrap;
  - an element-mapping table check per semantic type;
  - no inline script, no `on*` attribute, no `javascript:` URL;
  - SRI attributes match `vendor/manifest.json`.
- [X] T132 [P] [US7] Security test in `tests/Uxc.Contract.Tests/SecurityTests.cs`: a golden whose rendered text reads `<script>alert(1)</script>` and `onclick=` (supplied through a text override) is emitted encoded. No executable content appears (FR-205–FR-207, SC-022)
- [X] T133 [P] [US7] Keyboard accessibility test in `tests/Uxc.Golden.Tests/US7_KeyboardTests.cs` (SC-021, FR-137). For the `responsive-two-column`, `controls-gallery` and `form-card` goldens, render the output with `PageRenderer`. Send repeated `Tab` via `Input.dispatchKeyEvent` and read `document.activeElement` via `Runtime.evaluate`. Assert that every Confirmed interactive control (input, textarea, select, button, link, checkbox, radio, range) is reached exactly once in DOM order, and that no generic `pxr-visual-region` receives focus

### Implementation for User Story 7

- [X] T134 [US7] Implement `ResponsivePolicy` in `src/Uxc.Generation.Bootstrap/ResponsivePolicy.cs` (research R-013):
  - breakpoints from config;
  - `stackBelow` (default md);
  - N equal columns → `col-12 col-{bp}-{12/N}`;
  - unequal widths → nearest 12-column spans, with exact widths enforced at ≥ the home breakpoint by `uxc.css`;
  - emit a `@media (max-width: home−0.02px)` block for synthesised overrides only.
- [X] T135 [US7] Implement `AccessibilityEnricher` in `src/Uxc.Generation.Html/AccessibilityEnricher.cs`:
  - add `<label for>`/`id` pairs from the form relations;
  - use `aria-label` from placeholder text when no label exists;
  - add `role`/ARIA only for Confirmed semantics without a native element;
  - images: decorative media (MediaClassifier `decorative element`, or anything whose classification is unknown) get `alt=""`. Meaningful media (photographic image, illustration, logo, avatar) get a non-empty placeholder `alt` — the OCR'd caption or adjacent label when reliable, else "Image", "Logo" or "Avatar" — plus `data-uxc-alt="todo"` for review (FR-138);
  - leave generic regions without tabindex or roles (FR-134–FR-139).
- [X] T136 [US7] Implement `HeadingRanker` in `src/Uxc.Semantic/Text/HeadingRanker.cs`, which assigns `h1`–`h6` by the relative font-size rank of the headings on the page, and `PageTitleSelector` (most prominent heading, else "Untitled")
- [X] T137 [US7] Implement the `--interactive` handling in `src/Uxc.Generation.Html/ScriptPolicy.cs`. Include `vendor/bootstrap/bootstrap.bundle.min.js` with SRI only when the flag is set and the model contains a Modal, Accordion, Tabs or Dropdown; otherwise emit no `<script>`
- [X] T138 [US7] Enforce Bootstrap-override correctness in `CssGenerator`: for every element emitted with a Bootstrap component class, write explicit PXR values for colour, background, border, radius, padding, font and shadow, so Bootstrap defaults never show through (FR-146/147). Add a `BootstrapDefaultsTable` in `src/Uxc.Generation.Css/BootstrapDefaults.cs` listing the properties each Bootstrap class sets

**Checkpoint**: the output is semantic, responsive, accessible, script-free by default and faithful.

---

## Phase 10: User Story 8 — Preserve Unknown Visual Regions (Priority: P1)

**Goal**: guaranteed preservation and accounting of anything not understood, explicit background
suppression, and raster-fallback reporting.

**Independent Test**: compile `tests/golden/synthetic/unknown-widget/`. The widget is
`UnknownVisualRegion`, is visible in the render with matching appearance, and has a ledger
disposition `GenericPreserved`. The report shows the raster-fallback ratio (quickstart Scenario C).

### Tests for User Story 8

- [X] T139 [P] [US8] Author the golden `tests/golden/synthetic/unknown-widget/` (a custom star-rating-like widget, a decorative blob, and an unknown container whose children are a recognisable button and label) with `expected.json` and `mockup.png`
- [X] T140 [P] [US8] Acceptance tests in `tests/Uxc.Golden.Tests/US8_UnknownPreservationTests.cs` for spec US8 scenarios 1–4:
  - Unknown classification;
  - position, size, shape, colour, border, radius and appearance preserved (a region-level ΔE check in the render);
  - suppression is explicit in the ledger and diagnostics;
  - every `px:` id has exactly one terminal disposition.

  Also cover the edge case "an unknown region with recognisable children": the children stay semantic.
- [X] T141 [P] [US8] Fault-injection test in `tests/Uxc.Golden.Tests/US8_LedgerFaultTests.cs`: a test-only pipeline hook drops one VOM element, and compile exits 3, naming the unaccounted `px:` id

### Implementation for User Story 8

- [X] T142 [US8] Implement `UnknownRegionEmitter` in `src/Uxc.Generation.Css/UnknownRegionEmitter.cs`:
  - when the appearance is representable (fill, border, radius, shadow, gradient), emit a CSS-only `pxr-visual-region`;
  - otherwise delegate to `RasterRegionExporter`;
  - keep the region's relationships (its parent, and its layout position in the flow) and recurse into recognisable children instead of rasterising them.
- [X] T143 [US8] Implement `LedgerReport` in `src/Uxc.Core/Ledger/LedgerReport.cs`. It computes the counts per disposition, `complete`, and `rasterFallbackAreaRatio`, warning when the ratio exceeds `output.rasterFallbackWarnRatio` (default 0.25), and the CLI report prints the summary
- [X] T144 [US8] Add the test-only `IPipelineFaultInjector` seam in `src/Uxc.Cli/Pipeline/PipelineHooks.cs`. It is internal and exposed to `Uxc.Golden.Tests` via `InternalsVisibleTo`, and is a no-op in production

**Checkpoint**: "no silent loss" is enforced by machine.

---

## Phase 11: User Story 11 — Validate Visual Fidelity in a Browser (Priority: P1)

**Goal**: the full error model, hard gate, breakpoint renders, correction mapping for every
difference category, stopping criteria and transparent reporting, plus the `uxc validate` command.

**Independent Test**: run `uxc validate` on a compiled golden with one deliberately perturbed CSS
value. The report attributes the difference and the correction fixes it. With correction disabled,
the difference is listed as unresolved. A golden with a removed element fails the hard gate even
though the similarity exceeds the threshold.

### Tests for User Story 11

- [X] T145 [P] [US11] Acceptance tests in `tests/Uxc.Golden.Tests/US11_ValidationTests.cs` for spec US11 scenarios 1–7, plus the edge cases:
  - high similarity with a missing element → `passed=false` (hard gate);
  - an antialiasing-only difference → passes thanks to `aaFloorDeltaE`;
  - a sub-pixel rendering difference is tolerated.
- [X] T146 [P] [US11] Unit tests in `tests/Uxc.Validation.Tests/ErrorModelTests.cs` for each error component formula from research R-011, the weight normalisation, threshold comparison, and the disclaimer text
- [X] T147 [P] [US11] Unit tests in `tests/Uxc.Correction.Tests/CorrectionTests.cs`:
  - each category maps to the expected property;
  - the loop stops at max iterations, at minimum improvement, on acceptance, and on a regression with revert;
  - every applied correction references a `diff:` id (SC-019).

### Implementation for User Story 11

- [X] T148 [US11] Complete `ErrorModel` in `src/Uxc.Validation/ErrorModel.cs`, adding:
  - BoundaryError: border colour, width and radius mismatch over matched elements;
  - TextError: 1 − mean glyph-mask IoU over matched text regions;
  - UnexpectedRegionError;
  - configurable weights;
  - `E = Σwₖ·Eₖ / Σwₖ`;
  - a `hardGateFailures` list.
- [X] T149 [US11] Implement `DifferenceExtractor` in `src/Uxc.Validation/DifferenceExtractor.cs`. It produces `VisualDifference` records (data-model §13) with category, region, magnitude, source and generated values, and `correctionTarget` (semantic id and property) for each matched or unmatched element
- [X] T150 [US11] Extend `CorrectionEngine` mappings in `src/Uxc.Correction/Mappings/`:
  - Boundary → border width, style, radius or colour;
  - Text position → line-height, font-size or alignment;
  - Missing region → re-emit as generic;
  - Unexpected region → remove the offending generated element only if it has no source match and no ledger link.

  Record the per-iteration history in the report.
- [X] T151 [US11] Implement breakpoint validation in `src/Uxc.Validation/BreakpointValidator.cs`. It renders at each `--breakpoints` width and reports overflow (scrollWidth > viewport), overlapping controls and clipped text as regressions, without a fidelity score because no source exists there (research R-013)
- [X] T152 [US11] Implement the `uxc validate <run-dir>` command in `src/Uxc.Cli/Commands/ValidateCommand.cs`. It reloads the artefacts, renders, compares, optionally corrects, and rewrites `validation-report.json` and `run-manifest.json`, with exit 0 when accepted and 1 when not. Before rendering, it compares the current cssimg commit, rule-set digest, Bootstrap version, Chrome version and OCR traineddata digest against `run-manifest.json`. On any difference it refuses with exit 4 and lists the drifted versions, unless `--accept-drift` is given; the drift is then recorded in the report (spec edge case "PXR converter changes between runs"). Cover this in `tests/Uxc.Golden.Tests/US11_ValidationTests.cs`
- [X] T153 [US11] Report `semanticAccuracy` (per-type precision and recall against `expected.json`) separately from `visualSimilarity` in `src/Uxc.Validation/SemanticAccuracy.cs`, only when expectations are supplied (SC-017)

**Checkpoint**: every P1 story is complete. Fidelity is measured, attributed, corrected and reported honestly.

---

## Phase 12: User Story 9 — Detect Text, Fonts, Images, and Icons (Priority: P2)

**Goal**: font metric inference with bundled fallback fonts, OCR quality on difficult text,
image/icon sub-classification and icon substitution with a fidelity check. Text-line detection and
default-on OCR already ship in US1 (T066, T067).

**Independent Test**: run `compile tests/golden/synthetic/typography/mockup.png` (OCR is on by default).
Check that:
- headings, labels and body text carry recognised text;
- font substitutions are recorded;
- low-confidence lines are raster-preserved and reported;
- the photo, avatar and icon are classified correctly;
- an icon is substituted with Bootstrap Icons only when the fidelity check passes.

(quickstart Scenario D.)

### Tests for User Story 9

- [X] T154 [P] [US9] Author the goldens `tests/golden/synthetic/typography/` (heading scale, labels, body text, mixed weights, letter-spacing, and one line in an unavailable font) and `tests/golden/synthetic/mixed-media-card/` (text, photo, icon, avatar, button), each with `expected.json` and `mockup.png`
- [X] T155 [P] [US9] Acceptance tests in `tests/Uxc.Golden.Tests/US9_TextMediaTests.cs` for spec US9 scenarios 1–6. Include the edge cases "OCR cannot confidently identify text" (preserved visually and reported) and "exact font unavailable" (substitution recorded)
- [X] T156 [P] [US9] Unit tests in `tests/Uxc.Text.Tests/` for line grouping, x-height and cap-height measurement, weight estimation, the font-matching score, and that the OCR adapter is never invoked with `--ocr none`

### Implementation for User Story 9

- [X] T157 [US9] Create the one-time tool project `tools/Uxc.Tools.FontMetrics/` (console, references `Uxc.Rendering`) and add it to `Uxc.slnx` under a `/tools/` solution folder so CI builds it. For each vendored font family and weight in `vendor/fonts/`, it renders a glyph sheet in the pinned browser and measures x-height, cap height, ascent, descent, stroke weight and per-glyph advance widths. It writes `src/Uxc.Text/Fonts/metrics/<family>-<weight>.json` (committed) with the font file's SHA-256, so no font-rasterisation dependency is needed at runtime (plan § Dependencies)
- [X] T158 [US9] Implement `FontMatcher` in `src/Uxc.Text/Fonts/FontMatcher.cs`:
  - load the committed metric tables from `src/Uxc.Text/Fonts/metrics/*.json`;
  - match the measured line ratios (x-height/cap height, stroke weight, mean advance per em) to the closest family and weight;
  - output family, size, weight, style, line-height and letter-spacing;
  - record the substitution with a reason (FR-093, FR-096).
- [X] T159 [US9] Implement `MediaClassifier` in `src/Uxc.Primitives/Content/MediaClassifier.cs`. It sub-classifies ImageRegion/IconRegion into photographic image, illustration, logo, icon, glyph, decorative element or control indicator, using colour count, edge density, size relative to text and adjacency to controls (FR-099)
- [X] T160 [US9] Implement `IconSubstitution` in `src/Uxc.Generation.Html/IconSubstitution.cs`:
  - compare an icon crop against rasterised Bootstrap Icons glyphs (pre-rendered via the pinned browser into `vendor/bootstrap-icons/raster-index.json` by a one-time tool `tools/build-icon-index.ps1`);
  - substitute only when the per-pixel ΔE and mask IoU pass the thresholds;
  - otherwise keep the crop (FR-100/101).
- [X] T161 [US9] Integrate fonts: `CssGenerator` emits typography from `FontMatcher` with `@font-face` for the bundled fonts used, replacing the US1 default family. `OutputWriter` copies those fonts. Font differences feed `TextError` (FR-097). The run report lists every font substitution

**Checkpoint**: text is real text where it is reliable, and preserved where it is not.

---

## Phase 13: User Story 10 — Infer Repeated Patterns and Design Tokens (Priority: P2)

**Goal**: pattern groups, guarded classification propagation, design tokens, and CSS consolidation
that never normalises intentional inconsistency.

**Independent Test**: compile `tests/golden/synthetic/dashboard/`. Check that:
- repeated cards and fields form PatternGroups;
- propagation raises the confidence of similar siblings but not of the outlier;
- `design-tokens.json` lists the repeated colours and radii;
- `uxc.css` uses shared classes and `--pxr-*` variables;
- the `inconsistent-design` golden keeps its differing values.

### Tests for User Story 10

- [X] T162 [P] [US10] Author the goldens `tests/golden/synthetic/dashboard/` (repeated cards, a grid, one outlier card) and `tests/golden/synthetic/inconsistent-design/` (deliberately varied gaps and radii), each with `expected.json` and `mockup.png`
- [X] T163 [P] [US10] Acceptance tests in `tests/Uxc.Golden.Tests/US10_PatternTokenTests.cs` for spec US10 scenarios 1–5 and the edge case "one member of a repeated pattern differs materially"
- [X] T164 [P] [US10] Unit tests in `tests/Uxc.Semantic.Tests/DesignTokenTests.cs`: a value needs ≥ 3 uses to become a token, tolerance clustering stays ≤ 0.5 px / ΔE ≤ 0.5, and no source value is ever replaced by a differing token value

### Implementation for User Story 10

- [X] T165 [US10] Implement `PatternGroupDetector` in `src/Uxc.Grammar/Patterns/PatternGroupDetector.cs`. It groups `RepeatedWith` siblings by structural similarity (child shape types, relative geometry, styles) and records the prototype, members, common geometry, styles and spacing, classification consistency and outliers (FR-078)
- [X] T166 [US10] Implement `ClassificationPropagator` in `src/Uxc.Grammar/Patterns/ClassificationPropagator.cs`. It applies the rule `propagation` settings (minSimilarity 0.9, bonus ≤ 0.1, maxCounterEvidence 0.2), never lifts Unknown to Confirmed in one step, and records `propagatedFrom` on the candidate (FR-079/080)
- [X] T167 [US10] Implement `DesignTokenInferrer` in `src/Uxc.Semantic/Tokens/DesignTokenInferrer.cs`, producing a `DesignTokenSet` per data-model §10 and writing `design-tokens.json`
- [X] T168 [US10] Implement `CssConsolidator` in `src/Uxc.Generation.Css/CssConsolidator.cs`:
  - merge identical declaration sets into shared `uxc-<type>-<n>` classes;
  - emit `:root` custom properties `--pxr-<role>-<n>` for tokens and repeated colours;
  - verify that the computed declarations per element are unchanged after consolidation;
  - avoid per-pixel CSS when a higher-level representation is equivalent (FR-150–FR-153).

**Checkpoint**: output is cleaner, and repetition strengthens inference safely.

---

## Phase 14: User Story 12 — Explain Every Semantic Inference (Priority: P2)

**Goal**: an inspectable explanation for every semantic element, competing candidates, traceability
to rule changes, and diagnostic overlays.

**Independent Test**: running `uxc explain out/login --element <id> --all-candidates` prints the
winner, score, evidence, counter-evidence, competitors, rule id/version and ledger disposition.
Changing a threshold in a copied rule changes a classification, and the explanation names that rule
version. `--diagnostics` writes every overlay layer.

### Tests for User Story 12

- [X] T169 [P] [US12] Acceptance tests in `tests/Uxc.Golden.Tests/US12_ExplainabilityTests.cs` for spec US12 scenarios 1–4, including threshold-change traceability (rule copied to a temp directory with an edited `confirmed`) and twice-run explanation equality
- [X] T170 [P] [US12] Contract tests in `tests/Uxc.Contract.Tests/ExplainContractTests.cs`: the human format matches the contracts/cli.md §5 sample layout, `--json` follows the `explanations.json` schema, and `--at x,y` resolves the top-most element

### Implementation for User Story 12

- [X] T171 [US12] Implement `ExplanationBuilder` and the `explanations.json` writer in `src/Uxc.Diagnostics/Explanations/ExplanationBuilder.cs`: per semantic id, list the winner, the competing candidates sorted by score, evidence and counter-evidence with contributions, the rule id and version, overrides applied, and the ledger disposition
- [X] T172 [US12] Implement the `uxc explain` command (`--element`, `--at`, `--all-candidates`, `--json`) in `src/Uxc.Cli/Commands/ExplainCommand.cs`
- [X] T173 [US12] Implement `OverlayRenderer` in `src/Uxc.Diagnostics/Overlays/OverlayRenderer.cs`. It draws the PNG layers named in contracts/run-artifacts.md §7 over the source image using ImageSharp, plus `diagnostics/index.html` with layer toggles. It is written only with `--diagnostics` and never into production paths (FR-182/183)
- [X] T174 [US12] Implement `uxc analyze` in `src/Uxc.Cli/Commands/AnalyzeCommand.cs` (it stops after the Semantic UI Model and writes the artefacts and optional diagnostics, per contracts/cli.md §2)

**Checkpoint**: every classification can be debugged.

---

## Phase 15: User Story 13 — Configure and Extend the Visual Grammar (Priority: P2)

**Goal**: rule tooling, precedence across rule directories, a rule-set digest, and proven
extensibility and resolution independence.

**Independent Test**: adding `tests/golden/rules/star-rating.rule.json` (which uses only existing
extractors) via `--rules` classifies the star-rating widget with no code change. The full golden
suite still passes. The same controls at 1× and 2× give identical classifications (quickstart
Scenario E).

### Tests for User Story 13

- [X] T175 [P] [US13] Author `tests/golden/rules/star-rating.rule.json` and the golden `tests/golden/synthetic/star-rating/` (the same widget as unknown-widget in a form context), with `expected.json` and `mockup.png`
- [X] T176 [P] [US13] Acceptance tests in `tests/Uxc.Golden.Tests/US13_ExtensibilityTests.cs` for spec US13 scenarios 1–5:
  - weights loaded from config;
  - a new rule leaves the other rules' outputs byte-identical on all goldens;
  - 1× vs 2× classification parity on controls-gallery;
  - absolute px features act only as secondary evidence (removing them changes no golden winner);
  - tolerance ranges hold under ±1 px perturbation.
- [X] T177 [P] [US13] Contract tests in `tests/Uxc.Contract.Tests/RulesCommandContractTests.cs` for `uxc rules list` and `uxc rules validate` (each validator error → exit 4 with the file, rule and field)

### Implementation for User Story 13

- [X] T178 [US13] Implement `uxc rules list` and `uxc rules validate` in `src/Uxc.Cli/Commands/RulesCommand.cs`, listing id, version, target, kind, source directory and override warnings
- [X] T179 [US13] Implement `RuleSetDigest` in `src/Uxc.Grammar/Rules/RuleSetDigest.cs`, a canonical digest of the effective rule set after precedence, recorded in `run-manifest.json`
- [X] T180 [US13] Add a `secondaryOnly` marker to absolute-px feature extractors in `FeatureRegistry`. `RuleValidator` warns when such a feature carries more than 0.15 weight or is used in `requires` (FR-115–FR-117)

**Checkpoint**: the grammar grows through data.

---

## Phase 16: User Story 15 — Preserve Styled Non-Interactive Text Semantics (Priority: P2)

**Goal**: tags, chips, status labels, ribbons, eyebrow text and decorative text are recognised as
non-interactive text, keep their CSS styling (including text effects), and get correct semantics.
There are no false buttons, no orphaned `<label>` elements and no lost text.

**Independent Test**: run `compile tests/golden/synthetic/styled-text-gallery/mockup.png` and check
that it meets spec US15 scenarios 1–7 and quickstart Scenario H:
- 0 interactive semantics on styled text;
- the dismiss glyph is the only button inside its chip;
- the watermark is `aria-hidden`;
- the text effects are rendered in CSS, or raster fallbacks are reported.

### Tests for User Story 15

- [X] T181 [P] [US15] Author the golden `tests/golden/synthetic/styled-text-gallery/` with `fixture.html`, `expected.json` and `mockup.png` (Conventions golden set). The fixture contains:
  - a card with tag chips;
  - a dismissible chip;
  - a table with a status column of pills;
  - a real primary button styled identically to one status pill, placed in the card footer;
  - a corner ribbon (rotated 45°);
  - an uppercase eyebrow above a heading;
  - a low-contrast watermark word;
  - a gradient-filled heading;
  - outlined text;
  - a text-shadowed hero title;
  - an underlined link-looking caption that is not a link;
  - a struck-through price beside a sale price;
  - vertical sidebar text.
- [X] T182 [P] [US15] Acceptance tests in `tests/Uxc.Golden.Tests/US15_StyledTextTests.cs` for spec US15 scenarios 1–7 and the US15 edge cases (FR-210–FR-217). These include:
  - text above an input that ranks as a section heading is not linked as its label;
  - the ambiguous pill resolves to non-interactive, with Button listed as a competing candidate.
- [X] T183 [P] [US15] Per-rule tests in `tests/Uxc.Grammar.Tests/Rules/Text/` for the rules `tag-chip`, `status-label`, `ribbon`, `eyebrow-text` and `decorative-text`, and for the button counter-evidence extension, following the full rule test matrix (Conventions). Add `NonInteractiveTiePolicyTests.cs` for the T043 tie policy
- [X] T184 [P] [US15] Contract tests in `tests/Uxc.Contract.Tests/StyledTextContractTests.cs`, run over **every** golden:
  - every `<label>` has a `for` resolving to a form control `id`;
  - no element of a non-interactive type carries `tabindex`, `href`, or `role` = button/link/tab;
  - every DecorativeText node has `aria-hidden="true"`;
  - every FR-214 effect found in `textEffects` is either present in `uxc.css` for that element or listed as a raster fallback in the report (SC-026, SC-027).
- [X] T185 [P] [US15] Unit tests in `tests/Uxc.Text.Tests/TextEffectDetectorTests.cs`, using `MatrixBuilder`-rendered glyph strips at 1× and 2× for each effect: underline, line-through, overline, shadow, stroke, gradient fill, rotation ±45°, vertical-rl and uppercase. Each case is checked positive and negative

### Implementation for User Story 15

- [X] T186 [P] [US15] Implement context feature extractors in `src/Uxc.Grammar/Features/Text/`: `inTableCell`, `inDataColumn`, `metadataRowPlacement`, `toolbarOrFormFooterPlacement`, `repeatedVariedShortText`, `actionWording` (OCR text against a configurable action-verb list in `rules/vocabulary/action-verbs.en.json`), `relativeSizeToControls`, `affordanceGlyph`, `dismissGlyph`, `lowContrastOversizedText` (watermark), `rotatedBaseline` and `numericOnlyContent` (separates count badges from tags) (FR-211, research R-021)
- [X] T187 [P] [US15] Add the rules `rules/text/tag-chip.rule.json`, `rules/text/status-label.rule.json`, `rules/text/ribbon.rule.json`, `rules/text/eyebrow-text.rule.json` and `rules/text/decorative-text.rule.json` (all `kind: "text"`, `interactive: false`; FR-210, FR-211), with `actionWording` and `toolbarOrFormFooterPlacement` as counter-evidence. Extend `rules/controls/button.rule.json` with `inDataColumn`, `repeatedVariedShortText` and `metadataRowPlacement` as counter-evidence. Keep `rules/controls/badge.rule.json` (US2) for numeric or count badges: add `numericOnlyContent` as its evidence and as counter-evidence in `tag-chip`/`status-label`, so the two never compete for the same region
- [X] T188 [US15] Implement `TextEffectDetector` in `src/Uxc.Text/Effects/TextEffectDetector.cs`, producing a `TextEffectSet` (data-model §8) per text region from glyph masks and line geometry: decoration lines, shadow ghost, stroke ring, gradient fill, baseline rotation, vertical stacking and uppercase. Each effect carries a confidence (FR-214)
- [X] T189 [US15] Implement `TextEffectVerifier` in `src/Uxc.Validation/TextEffectVerifier.cs` and wire both text-effect stages into `src/Uxc.Cli/Pipeline/CompilePipeline.cs`.
  - **Batch verification**: put every text region with detected effects into **one** verification page. Each region gets an isolated, fixed-size cell holding its candidate CSS from `Uxc.Generation.Css`. Render the page once in the pinned browser and compare each cell with its source crop through the error model. Set `cssReproducible` per effect; on failure, set `fallbackReason` so the region is raster-preserved (research R-021).
  - **Pipeline order** (so generation never depends on validation): semantic model → `TextEffectDetector` (T188) → `TextEffectVerifier` → the results are written into each region's `TextEffectSet` in the semantic model → final HTML/CSS generation, which reads only `TextEffectSet` → render and validate.
  - Record the stage as `textEffectVerification` in the run manifest. Skip it entirely when no effects are detected.
  - The T048 architecture rule ("no `Uxc.Generation.*` assembly references `Uxc.Rendering` or `Uxc.Validation`") must keep passing with this wiring.
- [X] T190 [US15] Extend `CssGenerator` with the text-effect properties in contracts/generated-output.md §4: `text-decoration-*`, `text-shadow`, `-webkit-text-stroke` with `paint-order`, `background-clip:text` gradients, `transform: rotate`, `writing-mode` and `text-orientation`. Emit uppercase text as recognised; use `text-transform` only when it renders identically (FR-217). Route non-reproducible regions to `RasterRegionExporter` and record them in the run report
- [X] T191 [US15] Extend `BootstrapMapper` with the US15 rows of contracts/generated-output.md §2:
  - Tag/Chip and Status Label → `<span class="badge">`;
  - a dismiss glyph → a nested `<button type="button" aria-label="Remove <text>">` (FR-213);
  - Ribbon → a rotated `<span class="uxc-ribbon">` in an AbsoluteOverlay;
  - Eyebrow → `<p>`/`<span>` before its heading;
  - DecorativeText → `<span aria-hidden="true">`.

  Also add the guard `LabelElementPolicy` in `src/Uxc.Generation.Html/LabelElementPolicy.cs`, which is the only code path allowed to create `<label>` and requires a resolved `for` (FR-215, FR-216)

**Checkpoint**: styled text keeps its look and its words, and never pretends to be interactive.

**Follow-ups**: with T181–T191 done, US15 acceptance on the real `styled-text-gallery` render is 8/23. The rest are recognition
gaps on browser-rendered text (the synthetic rule and feature tests pass); they are tracked as T210–T215 in Phase 18.

---

## Phase 17: User Story 14 — Manually Correct Ambiguous Results (Priority: P3)

**Goal**: reviewer overrides at the semantic-model or grammar layer, with regeneration and never
hand-edited HTML.

**Independent Test**: running `uxc generate out/white --overrides …/overrides.json` turns the
overridden UnknownControl into `<input>`. The explanation shows "overridden by reviewer" and
`vom.json` is unchanged (quickstart Scenario F).

### Tests for User Story 14

- [X] T192 [P] [US14] Author `tests/golden/synthetic/white-minimal-form/overrides.json`, covering one entry of each kind: controlType, containerType, layout, text, responsive and confidenceDecision
- [X] T193 [P] [US14] Acceptance tests in `tests/Uxc.Golden.Tests/US14_OverrideTests.cs` for spec US14 scenarios 1–4, plus:
  - anchor-based resolution after an id shift;
  - unresolved overrides are reported;
  - conflicting overrides → exit 4.
- [X] T194 [P] [US14] Contract tests in `tests/Uxc.Contract.Tests/OverridesContractTests.cs` for the contracts/overrides.md schema and the strict reader

### Implementation for User Story 14

- [X] T195 [US14] Implement `ManualOverride` and `OverridesLoader` (strict schema `uxc/overrides@1`) in `src/Uxc.Semantic/Overrides/`
- [X] T196 [US14] Implement `OverrideResolver` in `src/Uxc.Semantic/Overrides/OverrideResolver.cs`: resolve by id first, then by anchor IoU ≥ 0.8; detect conflicts; report unresolved overrides
- [X] T197 [US14] Implement `OverrideApplier` in `src/Uxc.Semantic/Overrides/OverrideApplier.cs`:
  - controlType/containerType → winner replaced with state Confirmed and source override;
  - layout → replace the LayoutNode;
  - text → replace the text, geometry untouched;
  - responsive → replace the hints;
  - confidenceDecision → keepGeneric or acceptProbable.

  Applied overrides are recorded in the explanations and in the manifest's overrides digest.
- [X] T198 [US14] Implement `uxc generate <run-dir> [--overrides] [--interactive]` in `src/Uxc.Cli/Commands/GenerateCommand.cs`. It loads `semantic-model.json` and `layout.json`, applies the overrides, and regenerates HTML/CSS without reading any pixels (FR-122, SC-009)

**Checkpoint**: every user story is independently functional.

---

## Phase 18: Polish & Cross-Cutting Concerns

**Purpose**: golden-suite completion, determinism, performance, documentation and upstream follow-ups.

- [X] T199 [P] Author the remaining Golden Matrix fixtures not yet covered, under `tests/golden/synthetic/`: `registration-form`, `large-text-form` (textarea vs container), `radio-form`, `checkbox-form`, `settings-panel` (toggles), `search-ui` (embedded icon, search input), each with `expected.json` and `mockup.png` at 1× and 2×, so every row of the spec's Golden Mock-up Test Matrix exists
- [ ] T200 [P] Bring the curated set to at least three (`projectmock` is the first; add at least two more) curated, non-synthetic mock-ups (hand-made in an image editor, licence-clean) under `tests/golden/curated/<name>/` with `mockup.png` and hand-written `expected.json` (SC-015)
- [X] T201 Implement `uxc golden run [<suite>] [--filter] [--twice]` in `src/Uxc.Cli/Commands/GoldenRunCommand.cs`. It reports per-golden similarity, semantic precision/recall, ledger completeness and timings; `--twice` compares artefact hashes excluding `durationMs` (contracts/cli.md §7)
- [X] T202 Add a determinism test in `tests/Uxc.Golden.Tests/DeterminismTests.cs` that runs the whole suite twice and asserts identical hashes for every artefact and output file (SC-013, FR-185)
- [X] T203 [P] Add performance benchmarks in `tests/Uxc.Golden.Tests/PerformanceTests.cs` (trait `Category=Performance`, excluded from the default run) for the research R-019 budgets:
  - 1920×1080 → semantic model ≤ 10 s, excluding OCR;
  - OCR ≤ 8 s for a 1920×1080 page with ~150 text lines (the `typography` and `dashboard` goldens);
  - text-effect verification (stage `textEffectVerification`) ≤ 3 s for the `styled-text-gallery` golden, as one batched render;
  - full compile ≤ 40 s including OCR;
  - 390×844 ≤ 5 s analysis, excluding OCR;
  - peak memory ≤ 1.5 GB at 4096². Record results in `tests/Uxc.Golden.Tests/RESULTS.md`. Add `.github/workflows/nightly.yml`, which runs `dotnet test --filter Category=Performance` on a schedule and fails when any budget is exceeded
- [X] T204 [P] Add a golden-wide edge-case sweep in `tests/Uxc.Golden.Tests/EdgeCaseTests.cs`. It maps each spec Edge Case bullet to at least one golden assertion, or to an explicit `Skip` with a reason referencing a follow-up issue
- [X] T205 [P] Write `README.md` (purpose, pipeline diagram, quick start, link to the constitution and spec) and `docs/architecture.md` (assembly map, dependency direction, IR boundaries, ledger)
- [X] T206 [P] Write `docs/authoring-rules.md`, a guide to writing `*.rule.json` with the feature-extractor catalogue generated from `FeatureRegistry`, plus a `uxc rules list --json` example
- [X] T207 Run every quickstart.md scenario (A1, A2, B–H and §11 failure modes) on a clean clone, and fix any divergence between the documentation and the behaviour in `specs/001-pxr-ux-to-html/quickstart.md`
- [X] T208 [P] Record the upstream follow-ups as issues or notes in `docs/dependencies.md`: WEBP/BMP/GIF/TIFF in `Cssimg.Decoding`, a public CDP client in `Cssimg.Verification`, and the cssimg `d42a4bf` push status. Also record the status of the linux64 Chrome hash change opened in T013 (merged, or pending with a link), and the mac hashes still to be recorded. Include the local adapters to delete when they land
- [X] T209 Run the Constitution Check gates (plan.md table) against the implemented code. Update `specs/001-pxr-ux-to-html/plan.md` Complexity Tracking with any new deviation

### US15 recognition follow-ups (real renders)

T181–T191 implement US15; the rule, feature and detector tests pass on synthetic scenes, but `US15_StyledTextTests` passes 8/23 on
the browser-rendered `styled-text-gallery`. Each task below starts by diagnosing its gap on that golden (the cause is not yet
confirmed unless stated), fixes it where it arises (detection, text lines, OCR, features or rules), and must not regress the US2
badge/button tests, the other goldens or the T189 false-positive sweep (`uxc analyze` over every golden reports only true effects).

- [X] T210 [P] [US15] Recognise the plain tags and status pills on real renders. `tag-design`, `tag-research`, `tag-remote`,
  `status-1043` and `status-1044` come out as loose Unknown text instead of Tag / StatusLabel pills; only the chip and `status-1042`
  are recognised. Find why the pill boxes lose (their detection, `captionInside`, or the context features on real fonts) and fix it.
  Also make the "Approved" pill's explanation list Button as a competing candidate (scenario 2). Passes: the five badge tests, the
  look-alike pill test and "no styled text has interactive semantics, exactly three real buttons"
  - Done 2026-10-11: tags and pills Confirmed (fill contrast `fullDeltaE 6`, field-height counter from 3.8 x-heights, a pill under an
    alike pill is not a form footer, multi-row content counts against a pill); the real "Approve" is a Confirmed Button (a card's
    footer band counts as among controls; `buttonEmphasis` full from ΔE00 12). The five badge tests and the look-alike test pass; the
    "exactly three real buttons" test first fails on the eyebrow, so it completes with T211. Scale finding: docs/follow-ups.md FU-5
- [X] T211 [P] [US15] Classify the eyebrow and keep the watermark.
  - "FEATURED" is Unknown, and so is the heading "Summer collection" below it; check `precedesHeading` and the heading rule on these
    regions so the eyebrow is EyebrowText and never a heading.
  - The low-contrast "DRAFT" watermark is not produced as text at all; keep it as a text region through detection so
    `decorative-text` applies, emitted as real text with `aria-hidden` (FR-216, SC-027).
  - Passes: the eyebrow and watermark tests
- [X] T212 [P] [US15] Keep vertical text together. The `sidebar-text` letters are detected as about a dozen separate tiny regions
  (confirmed), so there is no text region to read as vertical. Group stacked glyphs into one vertical text line in the primitive or
  text-line stage, so `TextEffectDetector` reports `writingMode` (FR-214) and the text is not read as links. Passes: the
  `sidebar-text` writing-mode and "not a link" tests
- [X] T213 [US15] Read short styled text. OCR returns nothing for the underlined caption, the struck-through old price and the ribbon
  lettering (confirmed for the caption), so their effects can only be raster-preserved and the caption is not produced as text.
  Improve the line images handed to OCR (coloured or light ink on a tint, small sizes, rotated lettering taken along its baseline)
  and detect the old price's line-through. Passes: the caption "not a link" test and the old-price decoration test
- [X] T214 [P] [US15] A section heading above a field is never its label (FR-215, research R-021). "Newsletter" is classified Label
  and linked to the email input below it (confirmed); make the heading/label competition and the form-structure blockers
  recognise a section heading there. Passes: "every label names a generated control and the section heading is not a label"
- [X] T215 [US15] The ribbon as a rotated overlay (scenario 7). Its card must be a positioned container with an AbsoluteOverlay layout
  holding only the ribbon, and the ribbon's rule must carry `transform: rotate(…)`. Today its lettering is unread, so verification
  raster-preserves the band (a knock-on from T213). Passes: the ribbon test, and with T210–T214 all 23 US15 acceptance tests

---

## Dependencies & Execution Order

### Phase dependencies

- **Setup (Phase 1)** has no dependencies. T001 comes first, because T004/T005 reference the submodule. T007 depends on T004–T006.
- **CI staging (T013)**: CI is green from the first commit. The Windows leg runs immediately. The Ubuntu leg is excluded until the linux64 Chrome hash is in the pinned cssimg submodule (recorded upstream as part of T013). Its OCR tests are skipped, and the OCR version guard only warns, until T067 fills `engineVersion` and `linuxPackages`. No guard ever runs with unverified inputs; they defer explicitly.
- **Foundational (Phase 2)** depends on Setup and blocks every story. Internal order:
  - Core (T015–T024) first;
  - then Ingestion (T025–T027) and Rendering (T050–T052) in parallel;
  - then Primitives (T028–T034) → VOM/Spatial (T035–T038) → Grammar engine (T039–T044);
  - Semantic IR, serialisation and guards (T045–T049) can start after Core;
  - CLI skeleton and golden harness (T053–T055) start after Rendering.
- **US1 (Phase 3)** depends on Foundational. It is the MVP and the baseline pipeline that later stories enrich.
- **US2, US3, US4, US5, US6, US8, US11, US9, US10, US12 and US13** each depend on Foundational + US1 (they extend the US1 pipeline and goldens). They are otherwise independent of each other, except that:
  - US3 benefits from US2's input rules, but its latent rules are self-contained;
  - US7 depends on US2: its goldens and acceptance scenario 2 need the `text-area` rule (T085), and its keyboard test uses the `controls-gallery` golden (T080). Its `form-card` keyboard case also needs US4 (T107); until US4 lands, that case is skipped with a reason.
- **US15 (Phase 16)** depends on Foundational, US1, US2 (it extends the `button` rule and must not overlap the `badge` rule, T092/T093), US4 (table and card containers feed `inDataColumn`/`metadataRowPlacement`) and US5 (ribbons use AbsoluteOverlay). Its contract test T184 runs over every golden, so earlier stories' goldens must have no orphaned `<label>` elements.
- **US14 (Phase 17)** depends on US1, US3 (its overrides fixture extends the US3 golden `white-minimal-form`, T097) and US12 (override explanations use `ExplanationBuilder`, T171).
- **Polish (Phase 18)** depends on every story it covers. T201 and T202 need all goldens authored.
- **US15 follow-ups (T210–T215)** depend only on Phase 16 (US15), and are independent of US14. T215 builds on T213 (the ribbon's
  lettering must be read before its rotation can be verified as CSS).

### Story completion order (recommended)

```text
Setup → Foundational → US1 (MVP)
      → { US2, US3, US4, US5, US6, US7, US8, US11 }   (P1, parallelisable by team)
      → { US9, US10, US12, US13, US15 }               (P2; US15 after US2, US4, US5)
      → US14                                          (P3)
      → Polish
```

### Within each story

- Goldens and tests first; they must fail.
- Then feature extractors and rules, then engine or inferrer code, then generator mapping, then CLI wiring.
- Rule files marked [P] are independent JSON files.

---

## Parallel Execution Examples

**Foundational** — after T015–T023 land:

```text
T025 ImageIngestor  ‖  T050 CdpBrowser  ‖  T045 Semantic IR types  ‖  T046 ArtifactSerializer  ‖  T048 Architecture tests
```

**US1**:
1. Goldens and tests in parallel: `T056 ‖ T057 ‖ T058 ‖ T059 ‖ T060 ‖ T061 ‖ T062`.
2. Rules in parallel: `T063 ‖ T064 ‖ T065`.
3. Text/OCR (T066 → T067) in parallel with the baseline layout (T069).
4. Then T068 → T070/T071/T072/T073 → T074 → T075 → T076 → T077 → T078 → T079.

**US2**: `T080 ‖ T081 ‖ T082`, then `T083`, then `T085 ‖ T086 ‖ T087 ‖ T088 ‖ T089 ‖ T090 ‖ T091 ‖ T092 ‖ T093 ‖ T094 ‖ T095`, then T084 → T096.

**US3**: `T097 ‖ T098 ‖ T099 ‖ T100`, then T101 → T102 → T103 → T104 → T105 → T106.

**US4**: `T107 ‖ T108 ‖ T109 ‖ T110`, then `T111 ‖ T112 ‖ T113`, then T114 → T115 → T116.

**US9**: `T154 ‖ T155 ‖ T156`, then `T157 (font-metrics tool) ‖ T159`, then T158 → T160 → T161.

**US7**: `T129 ‖ T130 ‖ T131 ‖ T132 ‖ T133`, then T134 → T135 → T136 → T137 → T138.

**US15**: `T181 ‖ T182 ‖ T183 ‖ T184 ‖ T185`, then `T186 ‖ T187`, then T188 → T189 → T190 → T191.
Follow-ups (Phase 18): `T210 ‖ T211 ‖ T212 ‖ T214`, and T213 → T215.

**Across stories** (after US1, with several developers): US2 ‖ US4 ‖ US5 ‖ US8 ‖ US11. Each touches
mostly its own rule files and projects. Shared files (`BootstrapMapper.cs`, `CssGenerator.cs`,
`CompilePipeline.cs`) are edited in small, separately merged tasks.

---

## Implementation Strategy

### MVP first (User Story 1 only)

1. Phase 1 Setup → Phase 2 Foundational.
2. Phase 3 US1: baseline rules, baseline layout, generation, rendering, baseline validation and correction.
3. **Stop and validate**: run quickstart Scenario A1 (MVP check; A2 follows after US4 and US7). The login golden must compile with a complete
   ledger, semantic inputs and button, and a validation report. Demo `uxc compile`.

### Incremental delivery

1. MVP (US1).
2. P1 hardening, each increment demoable on its own goldens:
   - US2 (controls);
   - US3 (white-on-white);
   - US4 (structure);
   - US5 (layout);
   - US6 (geometry guarantees);
   - US7 (complete semantic/responsive output);
   - US8 (unknown preservation);
   - US11 (full validation).
3. P2: US9 (text and fonts), US10 (patterns and tokens), US12 (explain and diagnostics), US13 (extensibility), US15 (styled non-interactive text).
4. P3: US14 (overrides).
5. Polish: full golden matrix, determinism, performance, documentation.

### Definition of Done reminder

A story is done only when its goldens pass through the real pipeline, the ledger is complete, the
architecture and contract tests pass, and no Constitution Check gate regresses (spec § Definition
of Done, constitution § Constitution Check Gates).
