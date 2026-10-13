# Follow-ups

Gaps found while covering the spec, each needing work beyond the task that found it. A test that cannot assert something yet
skips with a reason naming the follow-up here (for example `tests/Uxc.Golden.Tests/EdgeCaseTests.cs`, tasks.md T204).
Close an entry by adding the golden or behaviour and removing the skip.

## FU-1 — Floating label golden

Spec Edge Case: "A floating label crosses the boundary of an input." No golden draws a floating label (a label sitting on the
input's top border, breaking it). Add a synthetic golden, for example a Material-style field, with the label recorded as
`Label` with `labelFor` and the input as a `TextInput` whose box excludes the label. Then map the edge case to an assertion.

## FU-2 — Button with text and an icon

Spec Edge Case: "A button contains both text and an icon." No golden has a button holding both. Add one, for example
"Download" with a download glyph, to a matrix golden. Expect one `Button` whose text is the word, with the glyph inside it
(substituted by a Bootstrap icon or preserved), not a separate `Icon` control.

## FU-3 — Partially clipped control text

Spec Edge Case: "A control's text is partially clipped." No golden clips a control's text, for example a value longer than
its field cut off at the padding edge. Add one and assert the field stays a `TextInput`. The recognised text is the
visible part, and the generated field keeps the overflow hidden.

## FU-4 — Visually disabled control

Spec Edge Case: "A control is visually disabled but its semantic type is otherwise unclear." No golden draws a disabled
control (greyed fill, low-contrast text). Add a disabled field and a disabled button. Assert their types, and record a
`disabled` state where the evidence supports it, or keep them generic when it does not.

## FU-5 — Font-relative scale from the text-line x-height (closed)

Found in T210; closed 2026-10-12. Touching letters in small bold captions made the primitive `Text.XHeight` (the median
glyph-blob height) report the full ink height. `ContentClassifier` now measures the x-height from ink columns
(`ColumnXHeight`), excluding marks above the baseline. It takes the lower lowercase band when the commonest top is the
highest, and uses the column figure only when it does not exceed the blob figure, so pill arcs cannot inflate it. The
x-height-relative thresholds were recalibrated in the same change, by about ×1.4:
- `GroupProposer.XHeightUnit` is 1.4.
- The button's `minRatio` is 4.5 and its `maxHeight` 4.0.
- The tag-chip and status-label `minRatio` is 5.3.
- The icon's `smallRelativeSize` `maxRatio` is 3.5.
- `Field.Of` is 3.9 x-heights.

Acceptance: Grammar 5465/5465. Golden failures fell from 53 to 49, with none new.
