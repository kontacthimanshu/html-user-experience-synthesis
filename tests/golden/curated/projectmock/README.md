# Curated golden: `projectmock`

A real (not synthesised) UX mock-up of a "Create Project" form, 1099×913 px, supplied by the project
owner on 2026-10-05. It is the first curated reference mock-up required by constitution v1.1.0
(§ Golden Mock-ups).

| File | What it is |
| --- | --- |
| `mockup.png` | The source mock-up image (committed; never re-rendered) |
| `source.pxr` | The owner-supplied PXR of `mockup.png`. Verified with cssimg: decodes to identical pixels, and is byte-identical to `cssimg pxr encode mockup.png` |
| `expected.json` | Ground truth. Boxes were **measured** from the pixel-exact render, not estimated. `review.status` stays `draft` until a human confirms it |

## What this mock exercises

- Text inputs: empty (`Name`) and pre-filled (`Currency` = `USD`, `Resource group`).
- A **textarea** with a visible resize grip (`Business purpose`).
- A **multi-select list box** with two selected rows (`Environments`). This mock exposed that the
  control grammar lacked this type, which is now covered in spec FR-043.
- A **select** with a chevron and a selected value (`Default regions`).
- Field help text tied to a control.
- A two-column row (Environments | Default regions) that should stack at small widths.
- A right-aligned primary button.
- Uniform orange borders on a white page, orange labels and a navy heading: a non-Bootstrap visual
  language (constitution: golden samples must include difficult, non-idealised cases).

## Confirming the ground truth

Open `mockup.png` next to `expected.json` and check each item's `type`, `text`, `state` and
relations (`labelFor`, `helpFor`). Then set:

```json
"review": { "status": "confirmed", "confirmedBy": "<name>", ... }
```

Until it is confirmed, the golden harness (tasks.md T055) reports results against it as **provisional**.
