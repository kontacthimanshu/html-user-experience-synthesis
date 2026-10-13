# Contract: Manual overrides file

**Feature**: `001-pxr-ux-to-html` | **Status**: Normative | Spec: FR-194–FR-199, US14

Overrides correct inference at the semantic-model or grammar layer; generated HTML is never edited
by hand. Passed with `--overrides <file>` to `compile`, `analyze` or `generate`.

```json
{
  "schema": "uxc/overrides@1",
  "overrides": [
    { "target": "vom:00042", "anchor": { "x": 312, "y": 188, "width": 360, "height": 38 },
      "kind": "controlType", "value": "TextInput", "note": "borderless input, reviewer-confirmed" },
    { "target": "vom:00007", "anchor": { "x": 0, "y": 96, "width": 1440, "height": 420 },
      "kind": "layout", "value": { "kind": "GridLayout", "columns": 3 } },
    { "target": "vom:00051", "anchor": { "x": 320, "y": 160, "width": 48, "height": 16 },
      "kind": "text", "value": "E-mail" },
    { "target": "vom:00007", "anchor": { "x": 0, "y": 96, "width": 1440, "height": 420 },
      "kind": "responsive", "value": { "stackBelow": "lg" } },
    { "target": "vom:00090", "anchor": { "x": 40, "y": 700, "width": 200, "height": 44 },
      "kind": "confidenceDecision", "value": "keepGeneric" }
  ]
}
```

| `kind` | `value` | Effect |
| --- | --- | --- |
| `controlType` | control type name | Winning candidate replaced; state `Confirmed`, source `override` |
| `containerType` | container type name | Same, for containers |
| `layout` | `{ kind, columns?, rows?, gap? }` | Replaces inferred LayoutModel for that container |
| `text` | string | Replaces recognised text; geometry unchanged (US14-3) |
| `responsive` | `{ stackBelow?, spans? }` | Replaces responsive hints for that layout node |
| `confidenceDecision` | `keepGeneric` \| `acceptProbable` | Forces generic preservation or accepts a Probable candidate |

Reading (strict, T194/T195): the document has exactly `schema` (`uxc/overrides@1`) and `overrides` (an array, possibly
empty); an entry has exactly `target`, `kind`, `value` and optionally `anchor`, `author` and `note`. `target` is a VOM id
(`vom:NNNNN`); `anchor` is a box `{ x, y, width, height }` with positive width and height. `value` must have its kind's shape:
a `ControlType` / `ContainerType` name; for `layout` a `kind` among `HorizontalLayout`, `VerticalLayout`, `GridLayout`,
`FlowLayout`, `AbsoluteOverlay` with `columns`/`rows` ≥ 1 and `gap` ≥ 0; a string for `text` (data, encoded on output, never
refused for its content); for `responsive` a `stackBelow` breakpoint name (`sm`, `md`, `lg`, `xl`, `xxl`) and/or a `spans` list;
`keepGeneric` or `acceptProbable`. Anything else, an unknown or repeated property, JSON comments or trailing commas, a missing file or malformed JSON is refused with exit `4`
before any analysis, the message naming the JSON path at fault (e.g. `overrides[0].value`).

Resolution: by `target` id; if the id no longer exists, by `anchor` IoU ≥ 0.8 against current VOM
elements. Unresolved or conflicting overrides (two overrides of the same kind on one element) are
**reported** in the run report and exit code is `4` for conflicts; nothing is applied silently.
Applied overrides appear in `explanations.json` and contribute to the manifest's `overrides` digest.
