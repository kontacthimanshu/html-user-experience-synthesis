# Research: PXR UX-to-HTML Compiler

**Feature**: `001-pxr-ux-to-html` | **Date**: 2026-10-05 | **Plan**: [plan.md](./plan.md)

Each decision resolves a Technical Context unknown or fixes a choice the spec deliberately left to
planning (spec Assumptions: numeric defaults). Format: Decision / Rationale / Alternatives considered.

---

## R-001 — Where the "existing PXR implementation" is, and what it is

**Decision**: Treat the `cssimg` solution — `github.com/kontacthimanshu/css-approximation-of-an-image`
— as the existing PXR implementation. Consume it as a **git submodule** at `external/cssimg`, pinned
to a pushed commit, and reference its projects `Cssimg.Core` (PixelMatrix, Rgba, Rectangle),
`Cssimg.Pxr` (PxrEncoder/PxrDecoder/PxrParser, PxrLimits) and `Cssimg.Decoding` (ImageSharpDecoder)
via `ProjectReference`. The pinned submodule commit is recorded in every run manifest as the
"PXR converter version" (FR-185, SC-013).

**Key facts established by inspection** (local copies at `../css-approximation-of-an-image` and
`../css-approximation-of-a-video/img-transformer/css-approximation-of-an-image`):

- .NET 10 SDK `10.0.302` pinned in `global.json`, C# 14, `Deterministic`, `TreatWarningsAsErrors`,
  `InvariantGlobalization` (Directory.Build.props).
- PXR (`PXR1`) is a **lossless pixel-matrix serialization** — header, optional palette, run-length
  tokens. It has, by its own constitution (Principle IV), **no regions, shapes, gradients or
  structure**. "PXR regions" in our constitution are therefore produced by *this* project's
  Primitive Detector from the decoded `PixelMatrix`, not read from the file.
- `Cssimg.Decoding.ImageSharpDecoder` accepts **PNG and JPEG only** (ImageSharp 3.1.12, exact version).
- `Cssimg.Verification` contains a pinned **Chrome for Testing 153.0.8010.52** (`tools/chrome-version.json`,
  `tools/fetch-chrome.ps1`), a public `PinnedChrome.TryLocate`, and an **internal** DevTools-Protocol
  `CdpClient` (viewport, background, set content, screenshot).
- `Cssimg.Structure` contains exact-colour `RunDetector`, `RectangleDetector`, `RegionDetector`
  (no tolerance).
- The two local copies diverge: the nested copy has an **unpushed** commit `d42a4bf`
  (`PxrPixelFormatSelector` made public) plus uncommitted work. `origin/main` is `71e1f51`.

**Rationale**: Constitution Architecture § Reuse of the Existing PXR Implementation; FR-003/FR-004.
A submodule gives an exact, reproducible version (unlike a sibling-path reference), and keeps the
transformer an independent subsystem with its own tests (FR-004).

**Alternatives considered**:
- *Relative `ProjectReference` to a sibling checkout* — rejected: depends on each developer's folder
  layout and on whichever uncommitted state that checkout is in; breaks determinism.
- *Publish cssimg as NuGet packages* — preferred long-term, but no feed exists today; revisit once
  the PXR API is stable. The submodule can be swapped for packages without touching our code.
- *Re-implement PXR read/write* — rejected: violates FR-003 and the constitution's reuse rule.

**Follow-ups**: (1) we do not depend on `d42a4bf`; pixel format is chosen by our ingestion stage
(RGBA iff any alpha < 255). (2) Any upstream change we need (WEBP decoding, public CDP client) is
proposed upstream as a separate change in the cssimg repo; until merged we adapt locally (R-003, R-008).

---

## R-002 — Implementation language and runtime

**Decision**: C# 14 on .NET 10 (SDK `10.0.302`, `rollForward: latestPatch`), mirroring cssimg's
`global.json` and `Directory.Build.props` (Deterministic, warnings-as-errors, invariant
globalization, nullable enabled, `LangVersion` pinned).

**Rationale**: Direct in-process reuse of `PixelMatrix`/PXR types (no serialization hop per stage),
one toolchain across both repos, and the same determinism guarantees cssimg already proved.

**Alternatives considered**: Python (rich CV/OCR ecosystem, but would call cssimg out-of-process and
re-decode PXR, doubling the surface for nondeterminism); TypeScript/Node (natural for browser
rendering, weak for pixel analysis and no PXR reuse).

---

## R-003 — Raster input formats (FR-001: PNG, JPG, JPEG, WEBP, equivalent)

**Decision**: An ingestion adapter (`Uxc.Ingestion`) that:
- delegates **PNG/JPEG** to `Cssimg.Decoding.ImageSharpDecoder` unchanged (so our matrices are
  bit-identical to `cssimg pxr encode`);
- decodes **WEBP, BMP, GIF (first frame only, reported), TIFF** with the *same pinned*
  ImageSharp `3.1.12`, configured with only the needed format modules, and builds a `PixelMatrix`
  through its public constructor with a `decoderVersion` that names the adapter;
- refuses anything else with a stated reason (no guessing, mirrors cssimg Principle VII);
- applies the cssimg size limit (`PxrLimits`, default 4096 per side) before allocation, configurable.

Upstream contribution of WEBP support to `Cssimg.Decoding` is proposed; when merged the adapter
collapses to pure delegation.

**Rationale**: FR-001 requires WEBP; FR-006 forbids changing PXR for anything other than exposing
visual information — decoding a new container format does not touch the PXR format at all.

**Alternatives considered**: SkiaSharp (second imaging library, different colour handling →
matrices could differ from cssimg's for the same PNG); System.Drawing (Windows-only).

---

## R-004 — Source viewport and device-scale factor

**Decision**: `sourceViewport = pixelSize / scaleFactor`, with `--scale` (default `1`) supplied by
the user or by config. Fidelity rendering uses `deviceScaleFactor = scaleFactor` and CSS viewport
`sourceViewport`, so the screenshot has exactly the source pixel dimensions (FR-162). `@2x`/`@3x`
file-name suffixes are accepted as a hint and reported, never silently applied.

**Rationale**: Mock-ups are commonly exported at 2×; rendering a 2× export at DSF 1 would double all
CSS lengths and make every comparison fail.

**Alternatives considered**: Infer scale from text height statistics — rejected as the default
(nondeterministic-looking failure mode), kept as a diagnostic suggestion only.

---

## R-005 — Visual primitive extraction from a pixel matrix (FR-009–FR-014, FR-032–FR-042)

**Decision**: An owned, deterministic, region-based pipeline in `Uxc.Primitives`:

1. **Tolerant colour segmentation**: connected-component labelling with a configurable ΔE00 tolerance
   (default 2.0) over 4-connectivity, scanning row-major (deterministic order). Anti-aliased edge
   pixels are attached to the adjacent component with the smallest ΔE, and recorded as edge pixels.
2. **Edge/boundary evidence**: per-component border analysis (1–3 px rings of distinct colour →
   explicit border; colour ramp outside the component → shadow; smooth monotone ramp inside →
   gradient; ΔE to parent below tolerance → *no explicit boundary*).
   - Faint borders and shadows (decided 2026-10-12; login-basic's card): a faint 1 px border beside a soft shadow chains
     through the shadow's ramp into the page, step by step within the tolerance, so it is no ring region of its own. It is
     then read from the pixels. On every side most rays cross 1–3 px of one colour (ΔE ≤ 1), the four sides agree on it, and
     it is not a blend of the fill and what lies beyond. A shadow's own first pixels differ by side, because they are darker
     on its offset side. The box spans the border, and its outer corners are measured on the pixels.
   - Shadow fit: the shadow's parameters come from a fit of how Blink (Skia) paints it, measured against renders in the
     pinned browser. The border box is offset by (dx, dy) and blurred:
     - A square box's blur is an exact Gaussian of σ = 0.52·blur. Renders of 4–24 px blurs fit 0.517–0.537.
     - A rounded box's blur is three box blurs of width ⌊0.94·blur + 0.5⌋, Skia's 3·√(2π)/4·σ with σ = blur / 2.
     - It is composited in 8 bits: an 8-bit coverage mask m, the integer alpha A scaled by it rounding down, and each
       channel rounded down, ⌊v·(255 − ⌊A·m/255⌋)/255⌋. This reproduces login-basic's shadow exactly.

     Both blur models are fitted to the four sides' median pixels, by least squares over a coarse grid, then pixel level
     by pixel level. On a tie the box's own model wins (a low alpha leaves several blurs drawing alike), and a box blur's
     width reports the whole pixel nearest the middle of its range.

     History and results:
     - Reading only where each ramp faded read login-basic's card as `0 4px 5px` at 0.15. A smooth Gaussian read it as
       10.5 px. Both missed the drawn `0 4px 12px` at 0.08, which now reads exactly, as alpha 20/255.
     - Large blurs on rounded boxes fit less closely: a 24 px one reads 23.
3. **Shape fitting** with tolerance: rectangle / rounded rectangle (corner-radius fit from the
   anti-aliased corner profile), circle/ellipse (radial variance), line (aspect ≥ 8 and thickness
   ≤ 3 px relative to page scale), polygon, otherwise `CompositeRegion`/`UnknownRegion`.
4. **Text/icon/image classification** of components by stroke statistics, colour count, and
   fill-ratio features (see R-009), producing `TextRegion`, `IconRegion`, `ImageRegion`.
5. **Latent-boundary pass** (R-006) runs after the spatial graph exists, adding *inferred* primitives
   whose fill equals the parent.

`Cssimg.Structure`'s exact-colour detectors are evaluated as a fast seed for perfectly flat regions
(golden synthetic mock-ups) but are not the primary path, because real exports are anti-aliased.

**Rationale**: Constitution Principle XI requires tolerance ranges; Principle X requires
deterministic algorithms; Dependency Policy keeps the core visual grammar owned by the project.

**Alternatives considered**: OpenCV (OpenCvSharp) — powerful but a large native dependency whose
results vary across builds/CPU paths; kept as a possible later accelerator behind the same interface.
ML segmentation (SAM-style) — nondeterministic and opaque; constitution allows ML only as an assist.

---

## R-006 — Latent-boundary and white-on-white inference

**Decision**: A post-graph pass that proposes **latent candidate boxes** where no explicit boundary
exists, scored with the weighted evidence of constitution § White-on-White (LabelAbove, LeftAlignment,
StandardHeight, SiblingWidth, Repetition, InnerText, WhitespaceBoundary). Proposal generators:

- *Label-anchored*: for each text line that looks like a label, hypothesise a box below/right of it
  whose width is the modal width of sibling explicit inputs (or the column width) and whose height is
  the modal single-line control height (≈ 2.0–2.8 × label x-height, resolution-independent).
- *Placeholder-anchored*: a text run with low-contrast colour and left padding typical of inputs
  implies a box enclosing it with symmetric vertical padding.
- *Whitespace-gap*: the whitespace profile between stacked labels shows a constant-height hole
  aligned with siblings.

A latent box is kept only if its score ≥ the rule's `probable` threshold; otherwise the evidence is
still recorded and the text inside remains a plain text region (US3 scenario 5). Background
suppression is a ledger entry with a reason, never an implicit drop (FR-042).

*Background classification* (T105; FR-040–FR-042): at the primitive stage, every large uniform region (≥ 16 × 16 px,
modal colour ≥ 80 % of its pixels, no gradient) is classified page background (it shows in ≥ 50 % of the image frame, or
≥ 25 % while covering ≥ 20 % of the image), control interior (≤ 64 px tall holding 1–4 items, a run of identical items
counting once; or empty but bordered or repeated), container background (≥ 2 items inset ≥ 8 px), or empty region. Only
page and container backgrounds are recorded `SuppressedBackground`, with the measured evidence as the reason; their
primitives remain. Because a soft shadow or a sub-tolerance border chains nested white panels and fields into the page
region, the classifier also traces *nested equal-fill structures* inside page and container backgrounds: hollow rings of
the region's own pixels ≥ 0.5 ΔE00 from its fill, on ≥ 3 sides, enclosing content and mostly the region's own pixels
(a 1–2 px ring is a faint border, included in the structure; a wider one a shadow, the structure lying on its steeper
side). T106 splits the region along them: `ToleranceSegmenter.Split` gives each structure's pixels (and a faint border's
ring, kept as a *separator* that anti-aliasing never absorbs and the boundary analyser reads as a border from ΔE00 0.5) new
`px:` ids, registered with a `Split` ledger entry naming the source region and the reason; anti-aliasing, boundaries,
shapes, content and backgrounds are then computed again on the split segmentation (the first pass resolves anti-aliasing
against a scratch ledger, whose merges are replayed only when nothing is split).

**Rationale**: FR-034–FR-041, Principle IV. Proposals are anchored on observable evidence so they are
explainable and reproducible.

**Alternatives considered**: Pure gradient-magnitude search for faint borders — insufficient when
there is literally no border; retained as one explicit-boundary signal.

---

## R-007 — Grammar rule format and engine (FR-043–FR-073, FR-188–FR-192)

**Decision**: Rules are **external JSON files** (`rules/*.rule.json`) validated against a published
JSON Schema ([contracts/grammar-rule.schema.json](./contracts/grammar-rule.schema.json)), parsed with
in-box `System.Text.Json` (comments and trailing commas allowed). Each rule declares `target`,
`requires` (hard structural predicates), weighted `evidence` and `counterEvidence` referencing named
**feature extractors**, `thresholds` (`probable`, `confirmed`), `tolerances`, and optional `state`
rules. The engine:

- evaluates every rule against every eligible VOM element (rule order and element order are fixed:
  rule id ordinal, element id ordinal);
- `confidence = clamp(Σ w·f(evidence) − Σ w·f(counter), 0, 1)` with feature values in `[0,1]`;
- keeps **all** candidates (for explanation, FR-184) and selects the winner by highest confidence,
  ties broken by rule priority then rule id;
- maps confidence to state: `≥ confirmed` → Confirmed, `≥ probable` → Probable, a competing candidate
  within `ambiguityMargin` (default 0.05) → Ambiguous, otherwise Unknown;
- emits a specialised semantic control only for Confirmed (default; `emitProbable` configurable).

Feature extractors are C# classes registered by name; adding a rule that reuses existing extractors
needs no code change. A new extractor is additive and touches no other rule (FR-191).

**Rationale**: Constitution § Data-Driven Grammar Rules; Dependency Policy — YAML would need a new
dependency (YamlDotNet) for a purpose not on the policy's list, while JSON is in-box.

**Alternatives considered**: YAML (matches the constitution's illustrative example; rejected for the
dependency reason — the constitution example is explicitly illustrative); a C# fluent DSL (not
"external configuration"); a Prolog/Datalog engine (overkill, opaque to contributors).

---

## R-008 — Browser rendering (FR-160–FR-165)

**Decision**: Use the **same pinned Chrome for Testing** as cssimg (located with the public
`PinnedChrome.TryLocate`, fetched by `external/cssimg/tools/fetch-chrome.ps1`). Drive it with an owned
minimal DevTools-Protocol client in `Uxc.Rendering` (launch headless with `--disable-gpu`,
`--font-render-hinting=none`, `--force-color-profile=srgb`, `--hide-scrollbars`; `Emulation.setDeviceMetricsOverride`;
`Page.navigate` to a `file://` URL of the generated output so relative vendor assets resolve;
wait for `document.fonts.ready` and network idle; `Page.captureScreenshot` PNG). The screenshot is
decoded by `Cssimg.Decoding` and encoded to PXR with `Cssimg.Pxr` (FR-164) — the same path as source.

**Amendment (T096, 2026-10-07)**: navigation is to `http://127.0.0.1:<port>/…`, not `file://`. The renderer serves the
output folder read-only on the loopback interface (`LoopbackSite`). Chrome checks subresource integrity only on
CORS-capable fetches, which a `file://` page never makes, so with the SRI-pinned vendored Bootstrap
(contracts/generated-output.md §1) every `file://` render had no Bootstrap at all; served from one origin, the page and
its vendored files are same-origin and the check passes. The contract is unchanged. Pages opened straight from disk
in Chrome hit the same limit, so the quickstart serves them.

**Rationale**: cssimg's `CdpClient` is `internal` and uses `SetContent` (no file assets); proposing it
public upstream is a follow-up, but we need `file://` navigation now. Sharing the browser pin keeps
one browser version for both projects (FR-185).

**Alternatives considered**: Playwright for .NET (excellent, but downloads its own browser builds and
adds a Node driver — a second browser pin); PuppeteerSharp (adds a dependency to do what ~300 lines
of CDP over `ClientWebSocket` already do in cssimg).

---

## R-009 — Text recognition and fonts (FR-091–FR-097)

**Decision**:
- **Text-region detection** is owned and geometric (stroke-width consistency, baseline alignment,
  x-height clustering, line grouping) and always runs.
- **OCR** is a pluggable `ITextRecognizer`, **on by default** (`--ocr tesseract`) and part of the MVP
  (US1).
  - Reference adapter: Tesseract 5 via the `TesseractOCR` NuGet package, with a pinned
    `eng.traineddata` (tessdata_best 4.1.0) fetched and hash-verified by `tools/fetch-tessdata.ps1`.
  - It runs single-threaded, `--psm 7` per line, with a confidence per word. Tesseract parallelises
    internally with OpenMP, so `OMP_THREAD_LIMIT=1` is set before the native library loads and is
    asserted at start-up. A determinism test compares two recognitions byte for byte.
  - Native libraries differ by platform. The Tesseract/Leptonica natives shipped by the package are
    verified per platform, Linux installs the matching distro packages (pinned versions in CI), and the
    native version (`TessVersion()`) is recorded in the run manifest. One engine version is required on
    every platform (`engineVersion` in `tools/tessdata-version.json`, guarded in CI), so OCR text is
    identical across operating systems and golden text expectations stay exact.
  - The per-line acceptance threshold defaults to 0.80. Below it, the line is preserved **visually**
    (raster crop) and reported (FR-095).
  - `--ocr none` is an explicit opt-out for analysis or debugging only. The report then states "text
    not recognised", text area counts toward the raster-fallback ratio, and labels carry no accessible
    name, so the run is flagged as not meeting the accessibility requirements (FR-134/135).
- **Font metrics** are measured (cap height, x-height, stroke weight, advance widths) and mapped to
  CSS `font-size`, `font-weight`, `line-height` and `letter-spacing`.
  - The family is chosen from a configurable **bundled** fallback set — default Inter, Roboto, Source Serif 4, JetBrains Mono and Arimo (metric-compatible
    with Arial, the commonest mock-up face, which cannot be bundled), all SIL OFL-1.1, vendored as WOFF2 (`latin` + `latin-ext` subsets, weights 400–700) — by best match of the measured
    ratios.
  - The reference metrics for each bundled font are generated **once** by a tool
    (`tools/Uxc.Tools.FontMetrics`). It renders glyph sheets in the pinned browser and commits the
    results as JSON tables, so no font-rasterisation library (e.g. ImageSharp.Drawing) is needed at
    runtime.
  - Substitution is recorded (FR-096). Host system fonts are never relied upon (determinism), with one exception
    (decided 2026-10-12): a bundled face that is a metric-compatible twin of a system face names that face first —
    Arimo is emitted as `font-family: Arial, uxc-arimo, sans-serif`. Where Arial is installed (Windows, macOS) the text is
    drawn in the mock-up's own outlines (login-basic: 0.985 → 0.9953); elsewhere Arimo draws it with the same advances, so
    the layout is the same and only the outlines differ. Validation scores of such pages therefore depend on the host.
  - **Verification by rendering** (stage `fontVerification`, when the run validates): a few pixels of height, stroke
    and width barely tell faces apart at UI sizes (Arial from Inter) or sizes a pixel apart, so each recognised line is
    rendered in every plausible family (its estimate within χ² 4 of the best), at the estimated size and the whole pixel
    sizes within 8 %, at the estimated weight and the next bundled ones, in one batched page in the pinned browser. Each
    cell is compared with the source crop by the text-effect verification's glyph error. The page's family is the one
    with the least total error over its lines, compared by ink coverage (each pixel's ink share, so anti-aliasing tells
    weights and sizes apart); a line takes another family only at under half the page family's error. Lines of one text
    style (role, cap height, colour: a form's labels) take one typography by their summed error. On login-basic (Arial)
    this chose Arimo at the drawn sizes and weights: similarity 0.9547 → 0.985.
  - **Placement and spacing in verification** (decided 2026-10-12, typography 0.972 → 0.9998):
    - Placement: each candidate starts on a whole pixel, as text set from a whole-pixel edge does. A centred or end-aligned
      line is also drawn at ¼, ½ and ¾ px, since its box can put it there. The generated box centres it the same way. (Centred
      cells had started text at arbitrary fractions, so estimates like 16.1 px beat the drawn 16 px.)
    - Fractional sizes: a size between whole pixels must err at least 0.06 less than the whole sizes. Hinting draws 16 and
      16.1 px in the same glyphs, but the line sits a pixel apart.
    - Letter spacing: a letter-spaced line is fitted per candidate face and size, spanning its measured ink width beyond the
      face's advances, and also tried at the nearest whole and half pixel. A spacing a few hundredths off drifts the line's
      end by a pixel.
    - Baseline: a single line's `line-height` puts its baseline on the measured one, matching the browser's whole-pixel
      layout. The browser rounds the ascent A and the descent D and floors the half-leading, so L = 2b − A + D. The
      unrounded 2b − (a − d)·S put Inter at 18–32 px a pixel high (login-basic's heading). On its first output, login-basic
      went from 0.9953 to 0.9998.
    - Ink colour: a line's ink is its colour cluster's commonest exact colour when that holds at least half the cluster. A
      mean of the cluster came out a level light (`#22252A` for `#212529`), splitting one text colour into two tokens.
  - **Not identified → installed faces → graceful fallback** (decided 2026-10-12). A line whose best bundled match still
    errs more than 0.4 is not identified. Only then are the installed faces of `fonts.systemFaces` (default: Arial,
    Helvetica, Helvetica Neue, Segoe UI, Verdana, Tahoma, Trebuchet MS, Calibri, Georgia, Times New Roman, Cambria,
    Courier New, Consolas) tried, by name, in a second batched render: one probe per face (beside the bare monospace and
    serif generics) tells which are installed; each is tried at the whole sizes from 80 % to 135 % of the bundled choice's,
    regular and bold. A face matching within 0.4, better than the bundled choice, is named first with the bundled choice as
    its fallback (`font-family: Courier New, uxc-inter, sans-serif`) and the run notes it ("installed font: …"). Otherwise
    the line keeps the closest bundled face and the run says so ("font substitution: … the font could not be identified …"),
    naming the installed faces tried, those not installed, and the remedy: install the font and list it in
    `fonts.systemFaces`, or correct its `font-family` in `styles/uxc.css`. No learned model: the user corrects the rest.

**Rationale**: OCR is on the constitution's dependency list. Making it default-on keeps text as real,
accessible HTML text and keeps default output from drifting toward a bitmap recreation (constitution
Mission). Accepting text only above a confidence threshold preserves "visual preservation over
guessed text". A pinned traineddata file and single-threaded execution keep it deterministic.

**Alternatives considered**: Windows.Media.Ocr (Windows-only); PaddleOCR via ONNX Runtime (better on
UI text, heavier native dependency and nondeterministic threading by default — candidate for a later
adapter behind the same interface).

---

## R-010 — Output framework: Bootstrap version and assets (FR-140–FR-147, FR-207)

**Decision**: Target **Bootstrap 5.3.x** — the latest stable 5.3 patch at implementation time
(5.3.8 at the time of research; the implementer re-checks and records the exact version) — and
**Bootstrap Icons 1.13.x**. Both are **vendored** into `vendor/` with SHA-384 SRI hashes recorded in
`vendor/manifest.json`, copied into every output, and never loaded from a CDN. The version is written
into the run manifest and the generated HTML `<meta name="generator">` (FR-141). JavaScript:
`bootstrap.bundle.min.js` is included **only** when the Semantic UI Model contains an interactive
component that needs it (modal, accordion, tabs, dropdown) and `--interactive` is on; default output
contains no scripts. A CSP `<meta>` restricts `script-src 'self'` (FR-205–FR-207).

**Rationale**: Determinism (identical assets offline), security (no remote script), FR-140 "latest
stable supported by the implementation unless configured".

**Alternatives considered**: CDN links (non-deterministic, network-dependent, remote script);
Bootstrap 6 (not a stable release as of research; the mapper is version-parameterised so a later
major is a new mapper profile, not a redesign).

---

## R-011 — Visual error model, fidelity score, defaults (FR-166–FR-172, SC-017, SC-018)

**Decision**: Comparison is done on matrices (source PXR vs render PXR) **and** on structures:
the generated render is passed back through `Uxc.Primitives` to produce a render VOM, which is
matched to the source VOM by Hungarian assignment on IoU + colour distance. Elements within a text line
(the background its letters enclose, anti-aliasing specks) and within a field's masked value (its dots, drawn by the
browser as characters that segment differently) are compared as part of that whole, not matched one by one.

| Component | Definition (each normalised to [0,1]) | Default weight |
| --- | --- | --- |
| ColorError | mean over pixels of `min(ΔE00, 20)/20`, ignoring ΔE00 < `aaFloor` (default 1.0) | Wc = 0.30 |
| PositionError | area-weighted mean centroid offset / element diagonal, capped at 1 | Wp = 0.15 |
| SizeError | area-weighted mean `|Δw|/w + |Δh|/h` / 2, capped at 1 | Ws = 0.15 |
| BoundaryError | border colour/width/radius mismatch rate over matched elements | Wb = 0.10 |
| TextError | 1 − mean glyph-mask IoU over matched text regions | Wt = 0.10 |
| MissingRegionError | unmatched source area / meaningful source area | Wm = 0.15 |
| UnexpectedRegionError | unmatched render area / page area | Wu = 0.05 |

`E = Σ wₖ·Eₖ / Σ wₖ`, `VisualSimilarity = 1 − E`. Tolerances (T148): two borders differ on presence, colour
ΔE00 ≥ 5, any side's width ≥ 1 px or any corner's radius ≥ 2 px. A glyph-mask pixel is ink when it is ΔE00 ≥ 10 from
the union box's commonest colour, and two empty masks agree. Unexpected area is the union of unmatched meaningful render
elements, so nested ones count once. With all weights 0, the seven are weighted 1/7 each. Text rendered in a substituted
font overlaps its source glyphs only partly (login-basic: TextError ≈ 0.51, similarity ≈ 0.947), so pages stay below
0.99 until font inference (US9) matches the source faces. Defaults: **acceptance threshold 0.99**
(alternatives 0.995 and 0.999 selectable, FR-171). **Hard gate**: any unmatched meaningful source
region fails acceptance regardless of the score — this closes the edge case "similarity numerically
high although an important element is missing". Semantic accuracy is reported separately (against
golden expectations), never folded into `VisualSimilarity` (SC-017). Reports always say the score is
not a claim of perceptual equivalence (FR-172).

**Rationale**: Mirrors constitution § Visual Error Model; the anti-aliasing floor addresses the edge
case "similarity lower because of antialiasing despite correct structure".

**Alternatives considered**: SSIM/PSNR alone (no per-region attribution, cannot drive correction);
pure pixel-exact comparison as in cssimg (unattainable for text rendered with substituted fonts).

---

## R-012 — Correction loop (FR-173–FR-180)

**Decision**: Each `VisualDifference` carries a `correctionTarget` (element id + property). Corrections
are applied to the **Semantic UI Model / layout model** (gap, padding, margin, size, border, radius,
typography), then HTML/CSS are regenerated. Stopping criteria (configurable): max **5** iterations;
stop when ΔSimilarity < **0.001**; stop on acceptance; stop if an iteration lowers similarity (revert
it). Every applied correction is logged with the difference id that caused it (SC-019).

Mappings (T076, T150). Corrections are style adjustments that regenerate `uxc.css`:

| Difference | Correction |
| --- | --- |
| Position | `gap.*` / `padding.*` (`GeometryMapping`, relative to the flow) |
| Size | `width` / `height` |
| Boundary | the source's border colour, widths (or none) and colour, or radii (`AppearanceMapping`) |
| Text | `font-size` × ink-height ratio, `line-height` + 2 × vertical offset, or `text-indent` against the horizontal offset |
| MissingRegion | `emit-generic`: drawn with its measured appearance, visibly |
| UnexpectedRegion | `remove`: `visibility: hidden`, keeping its place in the flow |

`remove` applies only to a target with no source match and no ledger link (a layout-derived container whose box matches no
source element); anything linked to the source is never removed.

A Text offset (`line-height`, `text-indent`) is not corrected on an axis where the same pass's geometry corrections already
close that source element's offset. They close it either by the element's own `gap`/`padding` or by moving it with its
reference. Correcting both moved a line twice: it overshot by the same pixel and the pass regressed (typography: 0.972 →
0.9998). Text drawn inside a control is its own source element, so the control's move does not close it.

**Rationale**: Constitution § Correction Engine prefers layout-model adjustments over pixel patches.

**Alternatives considered**: Per-pixel CSS nudging (violates the preference and produces
unmaintainable CSS); unbounded optimisation (non-terminating, nondeterministic).

---

## R-013 — Responsive policy defaults (FR-143–FR-145)

**Decision**: Bootstrap default breakpoints (sm 576, md 768, lg 992, xl 1200, xxl 1400). Default policy
`stack-below: md` — a horizontal layout of N equal-width columns becomes `col-12 col-md-{12/N}`;
unequal widths map to the nearest 12-column spans with exact widths enforced at ≥ source breakpoint by
PXR-derived CSS. Source viewport determines the "home" breakpoint; behaviour below it is synthesised
and validated at configured extra breakpoints (FR-163) only for overflow/overlap regressions, not for
pixel fidelity (no source exists there).

**Revision (2026-10-13)**: the synthesised overrides apply below the stacking breakpoint (`stack-below`), not below the
home breakpoint. Down to the stacking breakpoint the exact source layout stands, and a window narrower than the source
scrolls, as the source page would. Releasing rows already below the home breakpoint reflowed a desktop page at a laptop's
width (desktop-1920 at 1366 px) inside containers that keep their source widths, and its rows' text ran together. Below the
stacking breakpoint each row wraps and its columns take the whole width, written in `uxc.css` itself (the row's `> *` rule
overrides Bootstrap's `col-12`, and a page opened from `file://` does not load Bootstrap).

**Rationale**: Spec assumption "one screenshot = one viewport"; constitution § Responsive Design.

**Alternatives considered**: CSS-grid-only output without Bootstrap (violates FR-140 default).

---

## R-014 — Determinism and stable identifiers (FR-185–FR-187, SC-013)

**Decision**: All collections are ordered by explicit keys (row-major position, then id ordinal);
no `Dictionary` iteration order, no parallelism in analysis stages by default (a `--parallel` flag
may parallelise independent subtrees with deterministic merge). Element ids are stable and
stage-scoped: `vom:` + zero-padded index in (y, x, area) order; semantic ids derived from the VOM id.
Floating-point: geometry kept as integer pixels plus `double` sub-pixel fields rounded to 1/64 px at
serialisation; JSON written with invariant culture and sorted keys. The run manifest records: input
digest, cssimg commit, uxc version, rule-set digest, configuration digest, Bootstrap version, Chrome
version, font set digest, OCR engine + traineddata digest. A determinism test runs each golden twice
and compares artefact hashes. **Determinism is defined as byte-identical artefacts and output files for
identical inputs and environment, excluding timing fields (`durationMs`)**; this is how the spec's
FR-185/SC-013 are verified. `uxc validate` refuses to re-validate a run whose recorded versions differ
from the current environment unless `--accept-drift` is given (spec edge case "PXR converter changes
between runs").

**Rationale**: Constitution Principle X; cssimg's proven approach (`hash-outputs.ps1`).

---

## R-015 — Region accounting ledger (FR-014, FR-110–FR-113, SC-001, SC-025)

**Decision**: A `RegionLedger` keyed by primitive id records exactly one terminal disposition per
source region — `Recognized`, `Merged(intoId)`, `Classified(semanticId)`, `SuppressedBackground(reason)`,
`GenericPreserved(semanticId)` — and every stage appends, never deletes. A ledger invariant check
runs after each stage and fails the run (exit code 3, see contracts/cli.md) if any region lacks a
disposition. "Visually meaningful" = a component with area ≥ `minRegionArea` (default 4 px at scale 1)
or contrast ΔE00 ≥ 3 to its parent; sub-threshold specks are `Merged` into their parent explicitly.

**Rationale**: Makes "no silent loss" a machine-checked invariant rather than a review item.

---

## R-016 — Preserving unknown and image regions (FR-101, FR-110–FR-113)

**Decision**: Generic regions are emitted as `<div class="pxr-visual-region">` with geometry from the
layout model and appearance from CSS when it is representable (fill, border, radius, shadow,
gradient); when it is not (photographs, complex icons, unrecognised glyphs), the region's **source
pixels are cropped from the PXR matrix** into `assets/regions/<id>.png` and used as an `<img>` (images)
or `background-image` (decorative). The run report states the **raster-fallback area ratio**; above
a configurable warning level (default 25 % of page area) the report warns that the output is drifting
toward a bitmap recreation (constitution Mission).

"Representable" is measured, not assumed (`UnknownRegionEmitter`, T142). A generic region stays CSS-only when
its shape is one the box model draws (rectangle, rounded rectangle, circle, ellipse, line, gradient box) and
the paint CSS would produce from its measured fill or gradient, border and radii matches ≥ 97 % of its own
pixels (ΔE00 ≤ 2.3, descendants, text and anti-aliased edges left out). Otherwise it is cropped. The crop is
a background layer unless the region is an image holding nothing live, so the element keeps its place in
the tree and the flow. Recognisable descendants are never rasterised: their boxes are masked out of the crop
with the colour behind them, and they draw themselves. Generic descendants the crop already shows are
*covered*: they keep their geometry and are drawn transparent. Generic text lines are never decided: their
text, or their own line crop, draws them. Crops are referenced from `styles/uxc.css` as
`url("../assets/regions/…")`, because a `url()` resolves against the stylesheet.

**Rationale**: Guarantees fidelity for anything not understood (Principle II) without hiding how much
of the page was understood.

---

## R-017 — HTML/CSS emission and serialisation

**Decision**: Owned emitters. HTML via a small typed node tree rendered with
`System.Text.Encodings.Web.HtmlEncoder` (all text and attribute values encoded; no raw HTML from
analysis ever). CSS via a typed rule model: one class per distinct style (consolidated, FR-150),
colours as CSS custom properties when repeated (FR-153), lengths in `px` at the source breakpoint and
relative units only where layout requires. Serialisation of intermediate models via `System.Text.Json`
source-generated contexts.

**Alternatives considered**: AngleSharp (an HTML parser — we only generate); Razor/Scriban templates
(templates encourage string concatenation of untrusted text; a typed tree makes FR-206 structural).

---

## R-018 — Testing strategy and golden mock-ups (SC-014–SC-016)

**Decision**: xUnit 2.9.3 (same as cssimg) with project-per-subsystem test projects, plus:
- **Architecture tests** enforcing reference direction and IR neutrality (no `Uxc.Vom`,
  `Uxc.Semantic`, `Uxc.Layout`, `Uxc.Grammar` reference to `Uxc.Generation.*` or any Bootstrap
  string constants) — a mechanical check of Constitution gates V/VIII.
- **Synthetic goldens**: authored as HTML fixtures with an `expected.json` (controls, layout, states),
  rendered to PNG by the pinned Chrome (exact ground truth), including white-on-white, low-contrast,
  non-Bootstrap custom styles, and resolutions 1×/2×. Covers every row of the spec's Golden Mock-up Test Matrix.
- **Curated goldens**: hand-made or exported mock-ups with hand-written expectations for realism.
- **Golden snapshots** (constitution § Golden Mock-ups). Each golden stores:
  - the committed `mockup.png` (never re-rendered per platform);
  - `expected.json` with controls, layout, states and fidelity metrics;
  - the human-reviewed blessed snapshots `source.pxr`, `expected-primitives.json` and
    `expected.html` (normalised structure), which are platform-independent;
  - one `expected-render.<platform>.png` per CI platform (`win-x64`, `linux-x64`). Chrome's font
    rasterisation differs between operating systems, so a render is only compared with its own
    platform's snapshot (similarity ≥ `snapshotSimilarity`, default 0.999, with the anti-aliasing
    floor). A missing platform snapshot is reported as a skipped comparison, never a silent pass.
- **Browser integrity on every CI platform**: a platform whose pinned Chrome hash is empty in cssimg's
  `tools/chrome-version.json` is excluded from the CI matrix with an explicit notice. It is never run
  with an unverified browser. The linux64 hash is recorded once and contributed upstream; the Linux leg
  activates when the submodule contains it. The OCR engine-version guard warns until the version is
  pinned (T067), then becomes strict.
- **Per-rule tests**: every rule file, built-in or added later, follows the rule test matrix:
  - positive, negative and ambiguous examples;
  - white-on-white where relevant;
  - 1× and 2× resolutions;
  - varied border colours;
  - radii 0, 4, 12 and pill;
  - Bootstrap-like and custom palettes (SC-014, constitution § Testing Requirements).
- **Determinism test**: two runs → identical artefact hashes.
- **Visual regression**: screenshot comparison through the same Validation pipeline (SC-016).

---

## R-019 — Performance targets

**Decision**: Budgets on the reference machine (recorded with results, as cssimg's `RESULTS.md`):
1920×1080 desktop mock-up → Semantic UI Model in ≤ 10 s excluding OCR; OCR ≤ 8 s for ~150 text lines
(measured as a separate `ocr` stage, since OCR is default-on, R-009); full compile including OCR, one
browser render and validation ≤ 40 s (browser warm); text-effect verification (stage `textEffectVerification`, one
batched render of all effect regions, R-021) ≤ 3 s, counted within the 40 s; 390×844 mobile ≤ 5 s analysis excluding OCR;
peak memory ≤ 1.5 GB at the 4096×4096 limit. Correction iterations each add one render (≈ 1–2 s). All stages are region-based
after segmentation; segmentation itself is the only per-pixel pass (O(pixels)).

**Rationale**: Spec NFR Performance; numbers are defaults for regression tracking, not product SLAs.

---

## R-020 — Manual overrides (FR-194–FR-199)

**Decision**: An `overrides.json` file (schema in contracts) keyed by stable element id **plus** a
bounding-box anchor (tolerance 4 px) so overrides survive minor upstream changes; applied after
inference, before layout/semantic finalisation. Overrides are recorded in the explanation
("overridden by reviewer") and in the manifest digest. Generated HTML is never edited.

---

## R-021 — Styled non-interactive text and CSS text effects (US15, FR-210–FR-217)

**Decision**:
- **Classification** uses dedicated rules of `kind: "text"`: `tag-chip`, `status-label`, `ribbon`,
  `eyebrow-text` and `decorative-text`. They share context features with the button rule, but with
  opposite weights. The features are:
  - `inTableCell` / `inDataColumn`;
  - `metadataRowPlacement` (a card body or a line of small text next to icons);
  - `toolbarOrFormFooterPlacement`;
  - `repeatedVariedShortText` (siblings alike in shape, with different words);
  - `actionWording` (the OCR text matches a configurable, localisable action-verb list, e.g. Save,
    Submit, Add, Delete, Next, Sign in);
  - `relativeSizeToControls`;
  - `affordanceGlyph` (chevron or arrow);
  - `dismissGlyph` (×).

  The button rule gains `inDataColumn`, `repeatedVariedShortText` and `metadataRowPlacement` as
  counter-evidence. The tag and status rules use `actionWording` and `toolbarOrFormFooterPlacement`
  as counter-evidence.
- **Ambiguity resolves to non-interactive** (FR-212). When button and a non-interactive text type are
  within `ambiguityMargin`, the non-interactive type wins and both are kept for `uxc explain`. This is a
  policy in `CandidateScorer` keyed on `SemanticControl.interactive`, not a rule-order hack.
- **Labels**: `<label>` is emitted only when `labelFor` resolves to a generated control (FR-215).
  - US1 already creates `labelFor` with a simple nearest-aligned-control association: a Label directly
    above or left of a TextInput, within alignment tolerance, and with no competing heading.
  - US4's form-structure inferrer replaces this with full relations.
  - Text above an input that ranks as a section heading is never linked.
- **Text-effect detection** (`Uxc.Text/Effects`) works on the glyph masks and line geometry from
  `TextLineDetector`:

  | Effect | Detection |
  | --- | --- |
  | underline / line-through / overline | a thin horizontal run spanning the line at the baseline / x-height middle / cap line |
  | shadow | a blurred, offset ghost of the glyph mask in a different colour |
  | stroke | a ring of a distinct colour around each glyph mask |
  | gradient fill | a monotone colour ramp across glyph interiors |
  | rotation | the baseline angle (corner ribbons ≈ ±45°) |
  | vertical writing | glyphs stacked in a column with a vertical advance |
  | uppercase | the OCR result plus the absence of an x-height band |

  Each effect is confirmed by rendering its candidate CSS in the pinned browser and comparing it against
  the source crop. All candidate regions are batched into **one** verification page, each in an
  isolated cell, so there is a single render per run. If the comparison fails, the region falls back
  to a raster crop and the reason is reported.

**Pipeline placement**: detection and verification run after the semantic model and before final
generation, and write their results into `TextEffectSet`. Generation reads only that model, so the
`Generation → Rendering → Validation` reference direction (architecture tests) is preserved.

**Rationale**: Mock-ups cannot show interactivity. Defaulting ambiguous styled text to
non-interactive avoids false affordances, which are worse for accessibility than a missed button. A
missed button can be corrected by an override (US14). Rendering each detected effect for confirmation
keeps the fidelity principle intact without hand-tuned thresholds per effect.

**Alternatives considered**: Classifying everything pill-shaped as a button (the false-affordance
risk the spec forbids). Always rasterising effect text (loses content and accessibility). Using
`text-transform` for every uppercase run (would need the original casing, which the image does not
contain; FR-217).

---

## Resolved Technical Context

All `NEEDS CLARIFICATION` items in plan.md are resolved by R-001–R-021. No open questions block Phase 1.
