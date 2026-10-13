# Dependencies

This file records every external dependency of the PXR UX-to-HTML Compiler (`uxc`): what is pinned,
where, and why. It also tracks follow-ups that live outside this repository.

See `specs/001-pxr-ux-to-html/research.md` for the full decision records.

## PXR implementation — `external/cssimg` (git submodule)

| Item | Value |
| --- | --- |
| Repository | `https://github.com/kontacthimanshu/css-approximation-of-an-image.git` |
| Path | `external/cssimg` |
| Pinned commit | `876c7ce6361732a84136ca0c8383f298a4b4682e` (`origin/main`, 2026-10-05, "Pin the linux64 Chrome for Testing SHA-256"). It is `71e1f51` plus only that one-line pin change |
| Projects referenced by `uxc` | `Cssimg.Core`, `Cssimg.Pxr`, `Cssimg.Decoding`, `Cssimg.Verification` (for `PinnedChrome` only) |
| SDK at this commit | .NET SDK `10.0.302` (`global.json`) |
| Browser pin at this commit | Chrome for Testing `153.0.8010.52`; `win64` and `linux64` SHA-256 recorded (`win32` and mac still empty) |
| Imaging library at this commit | `SixLabors.ImageSharp` `[3.1.12]` |

**Why a submodule** (research R-001): it gives an exact, reproducible PXR converter version, so FR-185
(determinism) holds and the run manifest can record it. It also allows in-process reuse of the PXR
codec (FR-003) while keeping the transformer an independent, separately tested subsystem (FR-004). A
sibling-folder reference would depend on each developer's folder layout and on uncommitted state.
No NuGet feed exists yet.

**Why this commit**: it is the latest pushed `origin/main`. The submodule may only point at pushed
commits. The local nested copy under `css-approximation-of-a-video/img-transformer/…` has an
unpushed commit, `d42a4bf` ("Make PXR pixel-format inference public API"), plus uncommitted work.
`uxc` does not depend on it, because the ingestion stage chooses RGB or RGBA itself.

**Verified at this commit** (2026-10-05): `PinnedChrome.TryLocate`, `PxrEncoder`, `PxrDecoder`,
`PxrRoundTripVerifier`, `ImageSharpDecoder`, `PixelMatrix`, `tools/chrome-version.json` and
`tools/fetch-chrome.ps1` all exist as the plan assumes.

**Updating the pin**: run `git -C external/cssimg fetch && git -C external/cssimg checkout <pushed-commit>`,
re-run the full test and golden suite, and update this table. If the new commit changes the
`SixLabors.ImageSharp` pin, change the direct reference in `src/Uxc.Ingestion/Uxc.Ingestion.csproj` to
the same version in the same commit. The WEBP/BMP/GIF/TIFF adapter (`ImageIngestor`, research R-003)
must decode with exactly the version that cssimg uses for PNG/JPEG, and it records that version in
its `decoderVersion` (`uxc-ingestion/<uxc>+imagesharp-<version>`). A pin change changes the
`cssimgCommit` recorded in every run manifest, and `uxc validate` reports it as environment drift.

## Vendored output assets — `vendor/` (see `vendor/manifest.json`)

| Package | Version | Source and verification | Files |
| --- | --- | --- | --- |
| Bootstrap | `5.3.8` (latest stable on 2026-10-05; no stable 6.x exists) | npm tarball `bootstrap-5.3.8.tgz`, verified against the registry's `sha512` integrity; minified files cross-checked byte-for-byte against jsDelivr | `bootstrap.min.css`, `bootstrap.bundle.min.js`, `LICENSE` (MIT) |
| Bootstrap Icons | `1.13.1` (latest stable on 2026-10-05) | npm tarball `bootstrap-icons-1.13.1.tgz`, verified against the registry's `sha512` integrity; files cross-checked byte-for-byte against jsDelivr; `file://` font loading smoke-tested in headless Chromium | `bootstrap-icons.min.css`, `fonts/bootstrap-icons.woff2`, `LICENSE` (MIT). The stylesheet's `.woff` fallback is deliberately not vendored: Chromium always uses the `.woff2` |
| Fallback fonts: Inter, Roboto, Source Serif 4, JetBrains Mono | `5.3.0` Fontsource packages (published 2026-07-19) | npm tarballs `@fontsource/{inter,roboto,source-serif-4,jetbrains-mono}`, each verified against the registry's `sha512` integrity; every face loaded and checked in headless Chromium (both subsets, including a `latin-ext`-only character) | Weights 400/500/600/700, normal style, subsets `latin` + `latin-ext` (32 WOFF2 files, 700 KB) plus each family's `LICENSE` (all SIL OFL-1.1). Each font file's manifest entry carries `fontFamily`, `fontWeight`, `fontStyle`, `subset` and `unicodeRange` for generated `@font-face` rules |
| Fallback font: Arimo | `5.3.0` Fontsource package (published 2026-07-19), added 2026-10-12 | npm tarball `@fontsource/arimo`, verified against the registry's `sha512` integrity; every face loaded in the pinned Chromium by `tools/Uxc.Tools.FontMetrics` (which refuses a fallback face) | Weights 400/500/600/700, normal style, subsets `latin` + `latin-ext` (8 WOFF2 files, 264 KB) plus its `LICENSE` (SIL OFL-1.1). Metric-compatible with Arial (the same advances, ascent and descent), so mock-ups drawn in Arial, which cannot be bundled, match it. Last in the default fallback order |

Every file's SHA-384 Subresource-Integrity value is recorded in `vendor/manifest.json` and emitted
verbatim into generated pages (research R-010). `.gitattributes` marks `vendor/**` as `-text`, so
git line-ending conversion (`core.autocrlf=true`) can never change the bytes and break those hashes.
The minified files keep their upstream `sourceMappingURL` comments, but the `.map` files are not
vendored. Browsers request maps only when developer tools are open, so this does not affect
rendering or validation.

## OCR training data — `tools/tessdata/` (git-ignored; pin in `tools/tessdata-version.json`)

| Item | Value |
| --- | --- |
| Source | `tesseract-ocr/tessdata_best`, tag `4.1.0`, file `eng.traineddata` (15,400,601 bytes) |
| SHA-256 | `8280aed0782fe27257a68ea10fe7ef324ca0f8d85bd2fd145d1c2b560bcb66ba` (recorded 2026-10-05 by `tools/fetch-tessdata.ps1 -RecordHash`) |
| Fetch | `pwsh tools/fetch-tessdata.ps1` (or Windows PowerShell 5.1). It re-verifies an existing copy, re-downloads a corrupted one, and refuses a mismatching download with exit code 1 |
| `engineVersion`, `linuxPackages` | `5.5.0`; `libtesseract5=5.5.0-1build1`, `libleptonica6=1.86.0-1` (verified 2026-10-05, task T067; see "OCR engine" below). The CI OCR guard is strict |

`-RecordHash` edits only the `sha256` value inside the existing text, so the committed pin file is
never reformatted by `ConvertTo-Json`, which formats differently on PowerShell 5.1 and 7.

## OCR engine — `TesseractOCR` NuGet package (task T067)

`Uxc.Text` recognises text through [`TesseractOCR`](https://github.com/Sicos1977/TesseractOCR) 5.5.2 (Apache-2.0),
a .NET wrapper over the Tesseract C API. What the package ships was checked by unpacking the `.nupkg` (2026-10-05):

| Platform | Native libraries | Engine (`TessVersion()`) | OpenMP |
| --- | --- | --- | --- |
| Windows x64 / x86 | Shipped in the package: `x64/tesseract55.dll`, `x64/leptonica-1.85.0.dll` (and `x86/`), copied to the output by its `build/TesseractOCR.targets`. They need the Visual C++ 2015–2022 runtime (`vcruntime140.dll`, `msvcp140.dll`), present on GitHub's Windows runners | **5.5.0** (measured; the package description says 5.5.1, but the native reports 5.5.0) | Not linked (no `vcomp` import): single-threaded by construction |
| Linux x64 | **Not shipped.** The package's loader looks for `x64/libtesseract55.dll.so` and `x64/libleptonica-1.85.0.dll.so`, and imports `libdl` (glibc ships `libdl.so.2` only) | From the distribution: Ubuntu 26.04 `libtesseract5` **5.5.0-1build1** with `libleptonica6` 1.86.0-1 | `libtesseract5` links `libgomp1`: limited to one thread (below) |
| macOS | Not shipped; not a CI platform | — | — |

- **One engine everywhere.** Ubuntu 24.04 (the current `ubuntu-latest`) ships Tesseract 5.3.4, so the Linux CI leg runs on
  `ubuntu-26.04`, the release whose Tesseract equals the Windows engine. `tools/tessdata-version.json` pins
  `engineVersion: 5.5.0` and the apt packages, and `OcrEngineVersionTests` fails on any runner whose `TessVersion()`
  differs.
- **Leptonica differs** (1.85.0 on Windows, 1.86.0 on Ubuntu 26.04; no Ubuntu release ships 1.85.0). Leptonica only holds
  the image here. `uxc` builds each line image itself, as a clean 8-bit dark-on-white image, and fills the Pix in memory,
  so no Leptonica decoding or thresholding of colour input is involved. The exact-text acceptance test (T062) is the
  arbiter: if recognised text ever diverges between platforms, it fails, naming the platform and both engine versions.
- **Linux loading** is arranged by `OcrNatives`: a private directory whose `x64/` holds symbolic links with the loader's
  names to the installed `libtesseract.so.5` and `libleptonica.so.6` is set as the loader's custom search path, and
  `libdl` is resolved to `libdl.so.2`. Missing libraries are refused with exit 5, naming the packages.
- **Single-threaded.** `OMP_THREAD_LIMIT=1` is set in the *native* environment (libc `setenv`; .NET's setter does not
  reach `getenv` on Unix) before the libraries load. A user-set value other than 1 is refused with exit 5, and on Linux
  the loaded OpenMP runtime's `omp_get_thread_limit()` is asserted to be 1. CI also sets `OMP_THREAD_LIMIT=1`.
- **Determinism** is tested by `TesseractDeterminismTests`: the golden mock-ups' lines recognised twice by one engine,
  by a second engine and by a second process give byte-identical text and confidences.

## Upstream follow-ups (tracked here, see task T208)

These live in the cssimg repository (`https://github.com/kontacthimanshu/css-approximation-of-an-image`). This
repository only points the submodule at pushed commits, so each one lands by advancing the submodule (see "Updating the
pin" above). Status as of 2026-10-11:

| Follow-up | Status | Local workaround until it lands |
| --- | --- | --- |
| Record and push the `linux64` Chrome for Testing SHA-256 in cssimg `tools/chrome-version.json` (needed by the T013 CI hash guard) | **Done** 2026-10-05: [`876c7ce`](https://github.com/kontacthimanshu/css-approximation-of-an-image/commit/876c7ce6361732a84136ca0c8383f298a4b4682e), pushed to cssimg `main` (`e66f66d4802a46d4a022667e668aa950e277cadbfbed4b3777915b47413a0ef9`, verified by two independent downloads). Submodule advanced to it | None. The Ubuntu CI leg is active |
| Record the `mac-x64` and `mac-arm64` Chrome for Testing SHA-256 (and `win32`, if a 32-bit leg is ever wanted) | **Open.** All three are still `""` in `tools/chrome-version.json` at `876c7ce`. Record each on a machine of that platform with `tools/fetch-chrome.ps1 -RecordHash`, from two independent downloads, then push to cssimg `main` and advance the submodule | macOS is unsupported until then: the CI hash guard (`.github/workflows/ci.yml`) leaves out any platform whose hash is empty, and `fetch-chrome.ps1` refuses to run unverified |
| Add WEBP/BMP/GIF/TIFF decoding to `Cssimg.Decoding` (research R-003) | **Open**, not yet proposed upstream | The format adapter in `src/Uxc.Ingestion/ImageIngestor.cs`: its own ImageSharp decoder for those four formats (`AdapterOptions`, `AdapterDecoderVersion`, the frame-count note), and the direct `SixLabors.ImageSharp` `[3.1.12]` reference in `src/Uxc.Ingestion/Uxc.Ingestion.csproj` |
| Make a DevTools-Protocol client in `Cssimg.Verification` public, with navigation to a URL and full-page screenshots (research R-008) | **Open**, not yet proposed upstream. cssimg's `CdpClient` is `internal` and only supports `SetContent` | The owned client `src/Uxc.Rendering/Cdp/CdpBrowser.cs` (~640 lines). `LoopbackSite.cs` stays: it serves the output over 127.0.0.1 so the SRI-pinned Bootstrap loads, which `file://` blocks (research R-008, amendment) |
| Move `SixLabors.ImageSharp` past `3.1.12`, which NuGet flags with security advisories (NU1902/NU1903, so a fresh restore fails under warnings-as-errors) | **Open, awaiting the owner's decision**: bump the pin in cssimg first, then here in the same change (the adapter must decode with cssimg's version), or suppress the advisories | Builds pass `-p:WarningsNotAsErrors="NU1902%3BNU1903"` |
| Push `d42a4bf` ("Make PXR pixel-format inference public API", `PxrPixelFormatSelector`), or confirm it is not needed | **Open, not needed by `uxc`.** Still unpushed on 2026-10-11: the local copy under `css-approximation-of-a-video/img-transformer/css-approximation-of-an-image` is ahead 1 / behind 1 of `origin/main`, with uncommitted spec edits. `uxc` never calls `PxrPixelFormatSelector`, because ingestion chooses RGB or RGBA itself | None |

When a follow-up lands, do the following in one change:
1. Advance the submodule.
2. Delete the workaround listed above.
3. Re-run the full test and golden suites (the determinism test included).
4. Update this table.

Deleting the ImageIngestor adapter also changes the `decoderVersion` recorded for those formats, and so the run
manifest.
