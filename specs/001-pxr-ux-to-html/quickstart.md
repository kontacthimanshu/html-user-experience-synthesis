# Quickstart: validating the PXR UX-to-HTML Compiler

**Feature**: `001-pxr-ux-to-html` | Runnable checks that prove the feature end to end. Commands and
outputs are defined in [contracts/cli.md](./contracts/cli.md); artefact formats in
[contracts/run-artifacts.md](./contracts/run-artifacts.md).

## 1. Prerequisites

- .NET SDK `10.0.302` (pinned in `global.json`).
- Git with submodules (the PXR implementation lives at `external/cssimg`).
- Windows x64 or Linux x64 (pinned Chrome for Testing build; macOS once its hash is recorded).
- Tesseract traineddata (OCR is on by default), fetched and hash-verified by `tools/fetch-tessdata.ps1`.
- Linux only: the Tesseract 5 and Leptonica native libraries at the versions recorded in `docs/dependencies.md` (e.g. `sudo apt-get install libtesseract5 liblept5`). Windows natives ship with the OCR package.
- `OMP_THREAD_LIMIT=1` is set by `uxc` itself; there is no need to export it.

## 2. Setup

```powershell
git submodule update --init --recursive
pwsh external/cssimg/tools/fetch-chrome.ps1          # pinned Chrome 153.0.8010.52, hash-verified
pwsh tools/fetch-tessdata.ps1                         # pinned eng.traineddata, hash-verified
dotnet build Uxc.slnx -c Release
function uxc { dotnet run --no-build -c Release --project src/Uxc.Cli -- @args }
```

Expected: build succeeds with zero warnings (warnings are errors). `uxc rules validate rules/` exits `0`.

## 3. Scenario A — end-to-end conversion

```powershell
uxc golden render tests/golden/synthetic/login-basic/fixture.html --out out/login.png
uxc generate out/login.png --out out/login --diagnostics
```

### A1 — MVP check (Setup + Foundational + US1, tasks T001–T079)

Expected:
- Exit `0` or `1` (never `3`). The report shows `visualSimilarity`, the threshold and `hardGateFailures`. The MVP target is `Accepted` with similarity ≥ 0.99, but `1` with reported, attributed differences is a valid MVP outcome.
- `out/login/index.html` contains two `<input class="form-control">`, one `<button>`, `<label for>` elements linked to their inputs (simple nearest-aligned association; no `<label>` without `for`), a heading, and the decorative logo as a `pxr-visual-region`.
- The label, heading and button texts are real HTML text (OCR, default on).
- `artifacts/source-map.json` resolves every generated element to `sem:`, `vom:` and `px:` ids.
- `artifacts/ledger.json` has `"complete": true`; every `px:` region has one disposition (SC-001).
- `artifacts/semantic-model.json` contains no `form-control`, `btn` or `<` tags (SC-008).
- Serving `out/login/` (for example `python -m http.server -d out/login`) and opening it in a browser shows the
  mock-up. Opened straight from disk (`file://`), Chrome refuses the SRI-pinned vendored Bootstrap and the page
  renders without it (research R-008, amendment).

### A2 — Full check (adds US4 containers/forms and US7 generation; run after those stories)

Expected, in addition to A1:
- Exit `0` and `Accepted`.
- The inputs sit inside a `<form>` within a card container (US4).
- Each input has a `<label for>`/`id` pair (US4 form structure + US7 accessibility).
- Narrowing the window below 768 px stacks the side-by-side fields (US7 responsive policy).
- Tab traversal reaches every input and the button in DOM order (SC-021).

## 4. Scenario B — white-on-white and borderless controls (US3)

```powershell
uxc generate tests/golden/synthetic/white-minimal-form/mockup.png --out out/white
uxc explain out/white --at 640,288      # the borderless Email field
uxc explain out/white --at 640,610      # the borderless About text area
```

Expected: the borderless input and text area are `Confirmed` by the latent rules (`latent-text-input`,
`latent-text-area`) with `labelAboveWeight`, `whitespaceBoundaryWeight` ("1 of its outline is the colour around it") and
the column evidence (`leftAlignmentWeight`, `siblingWidthWeight`, `repetitionWeight`); neither is listed as
`SuppressedBackground` in the ledger (the only suppressed region is the page itself).

## 5. Scenario C — unknown widget preservation (US8)

```powershell
uxc generate tests/golden/synthetic/unknown-widget/mockup.png --out out/unknown
```

Expected: the custom widget is `GenericPreserved` (`pxr-visual-region`), visible in the render, and the
report states the raster-fallback area ratio. No missing-region hard-gate failure.

## 6. Scenario D — text and fonts (US9)

```powershell
uxc generate tests/golden/synthetic/typography/mockup.png --out out/type
uxc generate tests/golden/synthetic/typography/mockup.png --out out/type-noocr --ocr none
```

With `--ocr none`, the report warns "text not recognised" and the raster-fallback ratio rises.

Expected: headings map to `<h1>`–`<h3>` by size rank; font substitutions listed in the run report;
low-confidence lines preserved as raster crops and reported, never guessed.

## 7. Scenario E — explainability and extensibility (US12, US13)

```powershell
uxc explain out/login --element vom:00009 --all-candidates      # the Email field
New-Item -ItemType Directory -Force rules-extra | Out-Null
Copy-Item tests/golden/rules/star-rating.rule.json rules-extra/
uxc rules validate rules-extra/
uxc generate tests/golden/synthetic/star-rating/mockup.png --out out/rating --rules rules-extra
uxc explain out/rating --element vom:00008                        # the rating panel
```

Expected: the explanation lists the winning rule and version, evidence/counter-evidence with contributions, and
competing candidates. The new rule wins the rating panel (`star-rating@1.0.0`, Confirmed) without any code change, and
every other rule's output is unchanged (`US13_ExtensibilityTests`). The Semantic UI Model keeps the widget a generic
region, since `StarRating` is not one of its types.

## 8. Scenario F — manual override (US14)

```powershell
uxc regenerate out/white --overrides tests/golden/synthetic/white-minimal-form/overrides.json
```

Expected: the overridden region becomes `<input>`; `explanations.json` shows "overridden by reviewer";
source geometry in `vom.json` is unchanged.

## 9. Scenario G — determinism and the golden suite (SC-013–SC-016)

```powershell
uxc golden run tests/golden --twice
dotnet test Uxc.slnx -c Release
```

Expected: every golden reports similarity (accepted or not), semantic precision/recall (per type with `--json`), ledger
completeness and wall time; each run manifest times OCR as its own `ocr` stage. `--twice` reports each golden
deterministic (identical file hashes, `durationMs` excluded). The command exits `0` only when every golden is accepted.
Architecture tests confirm IR neutrality and downward-only references; `DeterminismTests` repeats the twice-run check
in the test suite.

## 10. Scenario H — styled non-interactive text (US15)

```powershell
uxc generate tests/golden/synthetic/styled-text-gallery/mockup.png --out out/styled
uxc explain out/styled --at 520,506 --all-candidates      # the "Approved" status pill of order #1042
```

Expected:
- Tag chips and status pills are emitted as `<span class="badge">`, not buttons. The table status pill that looks exactly like the page's real button is non-interactive, and `uxc explain` shows Button as a competing candidate together with the contextual evidence (`inDataColumn`, `repeatedVariedShortText`).
- The dismissible chip's text is a `<span>`; only its × is a `<button aria-label="Remove …">`.
- The watermark is real text with `aria-hidden="true"`.
- The ribbon text is rotated via CSS inside a relatively positioned card.
- The gradient heading, outlined text, shadowed hero title, struck-through price and vertical caption use CSS text effects. Any effect that failed its fidelity check is listed in the report with a raster fallback.
- No `<label>` exists without a `for` that resolves to a control (SC-026).

## 11. Failure modes worth seeing

| Action | Expected |
| --- | --- |
| Delete `external/cssimg/tools/chrome` and `generate` | exit `5`, message names the fetch script |
| Delete `tools/tessdata` and `generate` (default OCR) | exit `5`, message names `tools/fetch-tessdata.ps1` |
| `uxc validate` a run after changing a rule file | exit `4`, lists the drifted rule-set digest; `--accept-drift` proceeds and records it |
| `generate --no-validate` | exit `1`, report begins with `NOT VALIDATED` |
| `generate` a `.svg` | exit `2`, lists supported formats |
| Rule with `probable ≥ confirmed` | `uxc rules validate` exit `4`, names the rule and field |
| Force a dropped region (test hook) | exit `3`, ledger shows the unaccounted `px:` id |

## 12. Status of these scenarios (T207, 2026-10-11)

Every command above was run on the working tree (Debug build, the pinned Chrome and traineddata); the steps, ids,
coordinates and failure modes match the behaviour as written. The **Expected** lines are the feature's targets. These
differ today because of known recognition gaps, not documentation errors:

- A: exit `1` (similarity 0.95). The heading is not produced, and the password field is generated as `type="text"`.
- D: only the top heading becomes `<h1>`; the smaller headings are not yet ranked into `<h2>`/`<h3>`.
- E: `StarRating` wins the panel but is not a Semantic UI Model type, so the generated page keeps it generic.
- H: only some tags and pills are generated as badges, and the watermark is not yet real text (tasks T210–T215).
- G: no golden is accepted yet (similarity 0.66–0.98), so `uxc golden run` exits `1`. All 29 goldens are deterministic.
