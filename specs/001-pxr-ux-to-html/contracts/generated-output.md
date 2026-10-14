# Contract: Generated HTML/CSS output

**Feature**: `001-pxr-ux-to-html` | **Status**: Normative | Spec: FR-123–FR-159, FR-205–FR-207, FR-210–FR-217

## 1. Document skeleton

```html
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <meta name="generator" content="uxc 0.1.0; bootstrap 5.3.8">
  <meta http-equiv="Content-Security-Policy"
        content="default-src 'self'; img-src 'self' data:; style-src 'self'; font-src 'self'; script-src 'self'">
  <link rel="stylesheet" href="vendor/bootstrap/bootstrap.min.css" integrity="sha384-…">
  <!-- only when an icon is drawn by its Bootstrap Icons glyph (T160) -->
  <link rel="stylesheet" href="vendor/bootstrap-icons/bootstrap-icons.min.css" integrity="sha384-…">
  <link rel="stylesheet" href="styles/uxc.css">
  <title>…</title>
</head>
<body class="uxc-page" id="uxc-body">
  <!-- every body element has an id: a form control's (labels point at it) is kept, a styled element's
       is its sem-NNNNN, any other's <ancestor id>-<tag>-<n>, such as sem-00036-div-1 -->
  …
  <!-- only with --interactive and when the model needs it -->
  <script src="vendor/bootstrap/bootstrap.bundle.min.js" integrity="sha384-…"></script>
</body>
</html>
```

- `lang` comes from config (default `en`); `<title>` from the most prominent heading or `"Untitled"`.
- `uxc.css` is linked **after** Bootstrap so PXR-derived rules override framework defaults (FR-147).
- `uxc.css` starts with an `@font-face` block for each bundled face the text uses (T161): family `uxc-<key>` (never a host
  font name), `src: url("../fonts/<key>/<file>.woff2")`, no source-map comment. Text rules name that family with its generic
  fallback (`font-family: uxc-inter, sans-serif`); a bundled metric twin of a system face names that face first
  (`font-family: Arial, uxc-arimo, sans-serif`, research R-009), and text the font verification identified as an installed face
  names that face first, its bundled fallback after it (`font-family: Courier New, uxc-inter, sans-serif`). The WOFF2 files and
  their licences are copied under `fonts/`.
- Recognised media keep their exact pixels: an Image, Avatar or Icon is an `<img>` of its crop (FR-101). An icon is drawn
  as `<i class="bi bi-NAME …" aria-hidden="true"></i>` instead only when `IconSubstitution` finds a Bootstrap Icons glyph that
  reproduces it (soft mask IoU ≥ 0.7 and mean ΔE00 ≤ 6.5 against the crop; FR-100, T160); its rules in `uxc.css` set the
  glyph's size, colour and offset (`.uxc-…::before`). Only then are `vendor/bootstrap-icons/` (stylesheet, font, licence)
  linked and copied.
- No inline `<script>`, no `on*` attributes, no `javascript:` URLs — ever. All text and attribute values
  are HTML-encoded by the typed emitter (FR-206).
- No inline `style=` attributes and no `<style>` elements. All presentation lives in `styles/uxc.css`.
  This is required by the CSP's `style-src 'self'` and keeps the source map one-to-one with CSS rules.

## 2. Element mapping (Confirmed semantics; FR-123–FR-133)

| Semantic type | Element | Bootstrap structural classes |
| --- | --- | --- |
| TextInput / Password / Numeric / Search | `<input type="text\|password\|number\|search">`; recognised text is its `value`, or its `placeholder` when the field shows a hint (the Placeholder state), coloured by a `.uxc-…::placeholder` rule in the source ink; a password's masked value is never text: a field with a `mask` gets one `placeholder` bullet (U+2022) per mask character, its marks are the field's own (no region of their own), and its rule sizes, spaces and places the bullets on the source's (the face's bullet metrics) | `form-control` |
| TextArea | `<textarea>` with its text as content, or as `placeholder` when a hint | `form-control` |
| Button (all variants) | `<button type="button">` | `btn` (+ variant hook class only; colours come from uxc.css) |
| Link | `<a href="#">` | — |
| Checkbox / Radio / Toggle | `<input type="checkbox\|radio">` | `form-check`, `form-check-input`, `form-switch` for Toggle |
| Select | `<select>` with one `<option selected>` per visible value | `form-select` |
| Slider | `<input type="range">` | `form-range` |
| List Box | `<select multiple size="<visible rows>">` (multi-select) or `<select size="<visible rows>">` (single-select), one `<option>` per visible row, `selected` on highlighted rows | `form-select` |
| Progress Bar | `<div role="progressbar" aria-valuenow…>` | `progress`, `progress-bar` |
| Heading | `<h1>`–`<h6>` by relative size rank | — |
| Paragraph | `<p>` | — |
| Label **with** a reliable control association (FR-104) | `<label for="<control id>">` | `form-label` |
| Label-like text **without** a control association (FR-215) | `<span>` (inline) or `<p>` (block); `<strong>` when visibly bold and emphasised | — |
| Tag / Chip | `<span class="badge">` (rounded pill styling from uxc.css); a dismiss glyph becomes a nested `<button type="button" aria-label="Remove <tag text>">` (FR-213) | `badge` |
| Status Label | `<span class="badge">` (colours from uxc.css; no `bg-*` default) | `badge` |
| Ribbon | `<span class="uxc-ribbon">` inside a `position:relative` container, rotated via uxc.css; AbsoluteOverlay layout | — |
| Eyebrow / Overline Text | `<p>` or `<span>` immediately before its heading; never a heading itself | — |
| Decorative Text | `<span aria-hidden="true">` with real text when OCR is accepted, else a raster crop with `alt=""` (FR-216) | — |
| Form / Form Group / Fieldset | `<form>` / `<div>` / `<fieldset>` | `mb-*` only if gap matches, else uxc.css |
| Navbar / Sidebar / Toolbar | `<nav>` / `<aside>` / `<div role="toolbar">` | `navbar`, `nav` |
| Table | `<table><thead><tbody>` | `table` |
| List | `<ul>`/`<ol>` | `list-unstyled` |
| Modal / Dialog | `<div role="dialog" aria-modal="true">` (static, open) | `modal d-block position-static`-equivalent via uxc.css |
| Tabs | `<ul class="nav nav-tabs" role="tablist">` › `<li class="nav-item" role="presentation">` › `<button class="nav-link[ active]" role="tab" aria-selected="true\|false" type="button">` | `nav`, `nav-tabs`, `nav-link`, `active` |
| Accordion | `<div class="accordion">` › `<div class="accordion-item">` › `<h2 class="accordion-header"><button class="accordion-button[ collapsed]" aria-expanded="…" type="button">` + `<div class="accordion-collapse collapse[ show]">` (open/closed statically, per the visible state) | `accordion*`, `collapse`, `show` |
| Pagination | `<nav aria-label="Pagination"><ul class="pagination"><li class="page-item[ active]"><a class="page-link" href="#"[ aria-current="page"]>` | `pagination`, `page-item`, `page-link` |
| Breadcrumb | `<nav aria-label="breadcrumb"><ol class="breadcrumb"><li class="breadcrumb-item[ active]"[ aria-current="page"]>` | `breadcrumb`, `breadcrumb-item` |
| Alert | `<div class="alert" role="alert">` (colours from uxc.css, no `alert-*` variant default) | `alert` |
| Tooltip-like | `<div role="tooltip">`, static, positioned as an AbsoluteOverlay when it overlays content; no Bootstrap tooltip JS | — |
| Badge | `<span class="badge">` | `badge` |
| Image / Avatar / Logo (meaningful) | `<img src="assets/regions/…" alt="Image\|Avatar\|Logo\|<OCR caption>" data-uxc-alt="todo">` | — |
| Decorative media | `<img src="assets/regions/…" alt="">` or a CSS `background-image` on a generic region | — |
| Icon | `<i class="bi bi-…">` only if fidelity check passes, else `<img>` crop | — |
| Unknown / generic | `<div class="pxr-visual-region">` | — |

Probable/Ambiguous/Unknown semantics emit the generic element with `data-uxc-candidate="<type>"` and
`data-uxc-confidence="<score>"` hooks only when `--diagnostics` is on.

## 3. Layout mapping

| LayoutModel | Output |
| --- | --- |
| VerticalLayout | normal flow; gaps via `uxc.css` `display:flex;flex-direction:column;gap` when uniform |
| HorizontalLayout | `.row` + `.col-12 .col-{bp}-{span}` per responsive policy (R-013) |
| GridLayout | `.row` of `.col` when tracks map to 12 columns; otherwise CSS grid in uxc.css |
| FlowLayout | flex-wrap |
| NestedLayout | recursion |
| AbsoluteOverlay | `position:relative` parent + `position:absolute` child **only** for that overlay (FR-154–FR-156) |

`position:absolute` is written only through `PositioningPolicy` (T128), which grants it for an AbsoluteOverlay node, a
badge, floating icon or decorative shape that overlaps another element, or a recorded fidelity fallback — never the page.
A fallback's reason is appended to the rule's source-map comment: `/* sem:00042 vom:00042 absolute: <reason> */`.

## 4. CSS conventions (uxc.css)

- Class naming: `uxc-<semanticType>-<n>` for consolidated styles; `pxr-visual-region` for generic
  regions; colours as `--pxr-<role>-<n>` custom properties on `:root` when used ≥ 3 times (FR-153).
- Consolidation (T168, `CssConsolidator`): the members of a pattern group also carry `uxc-pattern-<k>`; the appearance
  declarations they all share (whole property families: background, border, shadow, colour, font, letter spacing, opacity,
  text) move to one rule of the same selector shape for that class, written first; geometry stays per element. `:root`
  (source map `sem:00000`) declares `--pxr-text|bg|border|shadow|color-<n>` for colours used ≥ 3 times and
  `--pxr-radius-<n>` / `--pxr-spacing-<n>` for the design tokens; a declaration uses a variable only where its value is
  exactly the variable's (FR-152, FR-159). Every element computes exactly what it did before consolidation (verified).
- Values: exact source values in `px` at the source breakpoint, colours exact (FR-152); no rounding
  beyond 1/64 px.
- A media query block `@media (max-width: <stacking breakpoint − 0.02px>)` (`responsive.stackBelow`, default `md`) holds
  synthesised responsive overrides that stack each row's columns; source-breakpoint rules are never altered by it. Down
  to that breakpoint the exact source layout applies (a narrower window scrolls, as the source page would).
- Every rule carries a trailing comment `/* sem:00042 vom:00042 */` (source map, SC-025) unless
  `--minify`.
- **Bootstrap overrides (FR-146/147, T138).** An element emitted with a Bootstrap component class
  (`BootstrapDefaultsTable`, derived from the vendored stylesheet) has colour, background, border, radius,
  padding, font (size, weight, line height) and shadow all written: the measured value, else a neutral
  one (`inherit`, `transparent`, `0`, `none`). When Bootstrap's rules for its classes reach a higher
  specificity than one class (e.g. `.nav-tabs .nav-link.active`), these groups move to a second rule
  repeating the element's class (`.uxc-tab-5.uxc-tab-5.uxc-tab-5.uxc-tab-5`); geometry stays in the
  one-class rule. Framework elements inside it without a class of their own are written through it
  (`.uxc-card-3 > .card-body`; a table's cells as `.uxc-table-4.uxc-table-4 > * > * > *`). Drawn widgets
  (a check box's input, a progress track and bar) keep Bootstrap's drawing only for a background,
  border or radius the source does not measure. Hover and focus states are not overridden.
- Text effects (FR-214) are emitted only when detected, with these CSS properties:

  | Effect | CSS |
  | --- | --- |
  | underline, line-through, overline | `text-decoration-line`, `-color`, `-thickness` |
  | text shadow | `text-shadow` |
  | outline stroke | `-webkit-text-stroke` plus the standard `paint-order` fallback |
  | gradient fill | `background-image: linear-gradient(…)` + `background-clip: text` + `color: transparent` |
  | rotation | `transform: rotate(<deg>)` with `transform-origin`; on a band (a corner ribbon, T215) also the band's box (`width`, `height`, `line-height`, `background-color`, centred one-line text) and `translate` onto it |
  | vertical text | `writing-mode: vertical-rl` / `vertical-lr` (+ `text-orientation`) |
  | uppercase | the recognised characters are emitted as displayed (FR-217); `text-transform: uppercase` only when it renders identically |

  An effect whose CSS reproduction fails the fidelity check falls back to a raster crop of that text
  region, recorded in the run report with the effect name.

## 5. Accessibility (FR-134–FR-139)

- Every form control with a reliably inferred label gets `<label for>`/`id`; otherwise
  `aria-label` from placeholder text when present.
- `<label>` is emitted **only** with a `for` that resolves to a generated form control's `id`.
  Label-like text without such an association is plain text (FR-215).
- Non-interactive styled text (tags, status labels, ribbons, eyebrows) never receives `tabindex`,
  `role="button"`/`link`/`tab`, or an `href` (FR-210, SC-026). When the interactive and
  non-interactive interpretations remain ambiguous, the non-interactive form is emitted (FR-212).
- Decorative text (watermarks, background lettering) gets `aria-hidden="true"` (FR-216, SC-027).
- Generic interactive-looking regions never receive `tabindex` or ARIA roles unless the semantic is
  Confirmed (no false affordances).
- Alt text (FR-138):
  - **meaningful** media (photographic image, illustration, logo, avatar) always gets a non-empty `alt`:
    a reliable OCR'd caption or adjacent label, otherwise a type placeholder ("Image", "Logo", "Avatar"),
    plus `data-uxc-alt="todo"` for review;
  - **decorative** media gets `alt=""`.
- WAI-ARIA names and relations, written after every body element has its id (`AriaRelations`), so
  each reference resolves to an element of the page:
  - a form control (or progress bar) that nothing names is `aria-labelledby` the text element just
    before it (a check box, radio or switch: the text just after its wrapper); that text no longer
    `aria-describedby` another field. A label ending in `*` gives `aria-required="true"`;
  - `nav`, `aside`, `section`, forms, dialogs, toolbars, tab lists and tables are `aria-labelledby`
    their first heading (a tab list or table: else the heading just before it); a dialog is also
    `aria-describedby` its first text after the heading. A navigation, sidebar, dialog or toolbar
    without a heading gets a placeholder `aria-label` ("Navigation", "Sidebar", "Dialog", "Toolbar",
    numbered when repeated) with `data-uxc-aria="todo"` for review;
  - a button, link or tab with no text is named after its Bootstrap Icons glyph (`bi-x` → "Close"),
    else gets a placeholder ("Button", "Link", "Tab 1") with `data-uxc-aria="todo"`;
  - an accordion header button `aria-controls` its panel, which is `role="region"` labelled by it;
  - a `ul`/`ol` without a role gets `role="list"` (uxc.css removes list markers);
  - a disabled link gets `aria-disabled="true"`.
  No tab stop is added or removed (inactive tabs stay in the Tab order: there is no script for arrow keys).
- Every Confirmed interactive control is keyboard-reachable in DOM order (FR-137, SC-021). This
  is verified by a Tab-traversal test in the pinned browser.
- Accessibility attributes must not change rendering; this is checked because the fidelity
  validation runs on the final markup.
