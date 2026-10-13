# Feature Specification: PXR UX-to-HTML Compiler

**Feature Branch**: `001-pxr-ux-to-html`

**Created**: 2026-10-05

**Status**: Draft

**Input**: User description: "UX mock-up image transformed through the existing PXR representation into a responsive, semantically meaningful, visually faithful HTML user interface."

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Convert a UX Mock-up into a Faithful Web Interface (Priority: P1)

As a developer, I want to provide a UX mock-up image and receive a runnable HTML/CSS implementation so that the resulting web page visually reproduces the mock-up without manually recreating every control and layout element.

The system accepts a supported raster UX mock-up, converts or receives it in PXR form, analyzes its visual structure, identifies controls and containers, infers layout, generates semantic HTML and Bootstrap-based responsive structure, generates fidelity CSS, renders the result in a browser, and compares that rendering with the original mock-up.

The generated result must preserve all visually meaningful regions even where the system cannot determine their exact semantic type.

**Why this priority**: This is the fundamental purpose of the system. Without end-to-end mock-up conversion there is no independently useful product.

**Independent Test**: Supply one desktop UX mock-up containing text fields, labels, buttons, panels, icons, and images. Run the complete conversion and verify that a browser-renderable HTML/CSS output is produced, all visible source regions are represented, and a fidelity report is generated.

**Acceptance Scenarios**:

1. **Given** a valid PNG, JPG, JPEG, WEBP, or equivalent supported raster mock-up, **When** the conversion pipeline executes, **Then** the system produces PXR-derived visual models, semantic UI output, HTML, CSS, and a validation report.
2. **Given** a source mock-up containing known HTML control patterns, **When** semantic confidence satisfies configured thresholds, **Then** the generated output uses appropriate semantic HTML elements.
3. **Given** a visual region whose semantic type cannot be determined reliably, **When** code generation executes, **Then** the region is preserved using a generic visual representation rather than omitted.
4. **Given** generated HTML/CSS, **When** it is rendered at the source viewport dimensions, **Then** the system captures the result and compares it with the source PXR.
5. **Given** visual differences above the configured tolerance, **When** the correction stage executes, **Then** the differences are mapped to corrective layout or CSS actions where possible.

---

### User Story 2 - Recognize UI Controls from Visual Evidence (Priority: P1)

As a developer, I want the system to recognize controls from their complete visual and spatial context rather than from single shapes or colors so that textboxes, buttons, radio buttons, checkboxes, selects, text areas, toggles, and other controls can be inferred reliably.

Recognition uses weighted evidence including geometry, boundaries, colors, content, surrounding text, repetition, sibling relationships, container context, relative spacing, and alignment.

**Why this priority**: Generating semantic HTML requires reliable control recognition. Pure visual reproduction without semantic reconstruction does not satisfy the product objective.

**Independent Test**: Supply a PXR representation containing several independently identifiable controls and verify candidate types, confidence scores, evidence, counter-evidence, and resulting semantic classifications.

**Acceptance Scenarios**:

1. **Given** a rectangular region with input-like dimensions, nearby label, consistent padding, sibling inputs, and form alignment, **When** inference executes, **Then** the region may be classified as a text input with an evidence-based confidence score.
2. **Given** only a rectangle without sufficient contextual evidence, **When** inference executes, **Then** the system does not automatically classify it as a textbox.
3. **Given** a small circle next to text with an inner dot, **When** surrounding context supports radio-group semantics, **Then** the system classifies it as a selected radio button.
4. **Given** a small square with adjacent text and a check-like interior glyph, **When** classification executes, **Then** it may be classified as a checked checkbox.
5. **Given** an input-like region with a right-aligned chevron, **When** form context supports selection semantics, **Then** it may be classified as a select/drop-down.
6. **Given** a capsule-shaped region containing a movable inner circle, **When** classification executes, **Then** it may be classified as a toggle with inferred state.
7. **Given** insufficient confidence for a specialized control, **When** semantic generation executes, **Then** the visual region remains represented as an unknown or generic visual control.

---

### User Story 3 - Recognize White-on-White and Borderless Controls (Priority: P1)

As a developer, I want controls whose backgrounds match their surrounding white canvas or container to remain detectable so that minimalist UX designs are reconstructed correctly.

The system must infer latent boundaries from context such as whitespace, text placement, label relationships, sibling dimensions, repetition, padding, and container topology.

**Why this priority**: White controls on white backgrounds are a primary failure mode of naive image segmentation and are explicitly required by the project constitution.

**Independent Test**: Use a mock-up containing borderless or extremely low-contrast textboxes and text areas placed on a white form.

**Acceptance Scenarios**:

1. **Given** a white textbox on a white background with no visible border, **When** repeated sibling structure, label placement, padding, and dimensions indicate an input field, **Then** the system identifies a latent control boundary.
2. **Given** a large white region inside a form, **When** multiline geometry and form relationships indicate a text area, **Then** the system does not incorrectly discard the region as page background.
3. **Given** the largest white region in an image, **When** nested white structures are present, **Then** the system does not assume that all matching white pixels belong to one background region.
4. **Given** a candidate whose fill color equals its parent fill color, **When** contextual evidence exceeds the configured threshold, **Then** the candidate can still be recognized as a semantic control.
5. **Given** insufficient contextual evidence, **When** latent-boundary inference remains ambiguous, **Then** the candidate is preserved without forcing an incorrect semantic classification.

---

### User Story 4 - Infer Containers and Hierarchical Structure (Priority: P1)

As a developer, I want the system to identify pages, sections, cards, forms, form groups, toolbars, navbars, sidebars, rows, columns, grids, lists, tables, modals, and related containers so that generated HTML reflects the structural organization of the UX rather than a flat collection of objects.

**Why this priority**: Control meaning depends heavily on containment and neighboring structures, and maintainable responsive HTML requires hierarchy.

**Independent Test**: Provide a form mock-up containing a card, heading, repeated form groups, and button group and inspect the resulting hierarchy.

**Acceptance Scenarios**:

1. **Given** a visually bounded region containing a title and repeated form controls, **When** hierarchy inference executes, **Then** the system may identify a card or form container.
2. **Given** multiple labels and corresponding inputs, **When** spatial analysis identifies repeated label-to-control relationships, **Then** the system creates form-group structures.
3. **Given** a large rectangle without meaningful contained structure, **When** container inference executes, **Then** the system does not classify it as a container solely because of its size.
4. **Given** nested containers, **When** hierarchy is generated, **Then** parent-child relationships are retained in the VOM and Semantic UI Model.
5. **Given** overlapping regions, **When** container and layering inference executes, **Then** required z-order information is retained.

---

### User Story 5 - Infer Layout Independently from Control Type (Priority: P1)

As a developer, I want the system to infer horizontal, vertical, grid, flow, nested, and overlay layouts separately from control semantics so that responsive layout generation is based on relationships rather than arbitrary source coordinates.

**Why this priority**: Responsiveness cannot be generated correctly from semantic control classification alone.

**Independent Test**: Supply a screen containing vertical form groups, a horizontal two-column section, and a repeated card grid.

**Acceptance Scenarios**:

1. **Given** elements sharing comparable Y coordinates and consistent horizontal spacing, **When** layout inference executes, **Then** a horizontal layout candidate is created.
2. **Given** elements sharing comparable X coordinates and consistent vertical spacing, **When** layout inference executes, **Then** a vertical layout candidate is created.
3. **Given** repeated row and column alignments, **When** layout inference executes, **Then** a grid layout may be inferred.
4. **Given** control semantics change while geometry remains identical, **When** layout inference executes, **Then** the inferred layout remains independent of the semantic control type.
5. **Given** an overlay, badge, floating icon, or other layered structure, **When** layout inference executes, **Then** the system may use an absolute overlay representation without converting the whole page to absolute positioning.

---

### User Story 6 - Preserve Absolute and Relational Geometry (Priority: P1)

As a developer, I want the system to retain exact source coordinates while also deriving semantic spatial relationships so that it can achieve both fidelity and responsiveness.

**Why this priority**: Absolute geometry is required for validation; relational geometry is required for maintainable responsive layout.

**Independent Test**: Inspect a generated VOM and spatial graph for a source containing two aligned textboxes.

**Acceptance Scenarios**:

1. **Given** a detected control, **When** VOM creation completes, **Then** X, Y, Width, and Height are preserved.
2. **Given** two aligned controls, **When** spatial graph creation executes, **Then** relationships such as `AlignedLeftWith`, `SameWidthAs`, `Above`, or `Below` are recorded.
3. **Given** a relational layout has been inferred, **When** code generation begins, **Then** absolute source geometry remains available for fidelity validation.
4. **Given** a page whose layout can be represented using normal flow, flexbox, Bootstrap grid, or CSS grid, **When** HTML is generated, **Then** absolute positioning is not used as the default page-layout mechanism.

---

### User Story 7 - Generate Semantic Bootstrap-Based HTML (Priority: P1)

As a web developer, I want generated output to use semantic HTML and the latest stable supported Bootstrap release so that the resulting implementation is responsive and maintainable.

Bootstrap must provide responsive structure while custom PXR-derived CSS retains visual fidelity.

**Why this priority**: The user explicitly requires Bootstrap-based responsive output rather than image-like absolute positioning.

**Independent Test**: Convert a form mock-up and inspect generated HTML for semantic controls, Bootstrap row/column structure, and generated custom CSS.

**Acceptance Scenarios**:

1. **Given** a confirmed text-input classification, **When** HTML is generated, **Then** an `<input>` element is preferred over a generic `<div>`.
2. **Given** a confirmed text-area classification, **When** HTML is generated, **Then** a `<textarea>` is produced.
3. **Given** a confirmed button classification, **When** HTML is generated, **Then** a `<button>` is produced.
4. **Given** two equal-width desktop controls arranged side by side, **When** responsive structure is generated, **Then** Bootstrap-compatible row/column behavior may be generated so that the controls can stack at a configured smaller breakpoint.
5. **Given** Bootstrap default styles differ from the source PXR appearance, **When** CSS generation executes, **Then** custom PXR-derived CSS overrides the Bootstrap visual defaults.
6. **Given** a semantic type with no suitable native HTML representation, **When** generation executes, **Then** an appropriate generic element and accessibility metadata may be used.

---

### User Story 8 - Preserve Unknown Visual Regions (Priority: P1)

As a developer, I want every visually meaningful region to survive conversion even when the recognition engine does not understand it so that the output never silently loses part of the mock-up.

**Why this priority**: No silent information loss is a non-negotiable constitutional requirement.

**Independent Test**: Add a custom, unknown decorative or control-like component to a mock-up.

**Acceptance Scenarios**:

1. **Given** an unidentified visual component, **When** semantic classification ends, **Then** it is marked as `UnknownControl` or `UnknownVisualRegion`.
2. **Given** an unknown region, **When** code generation runs, **Then** its position, size, shape, color, border, radius, internal appearance, and relationships are preserved as far as the visual model supports.
3. **Given** an intentionally suppressed background region, **When** diagnostics are inspected, **Then** the suppression is explicit and reproducible.
4. **Given** any source region, **When** the transformation pipeline finishes, **Then** the system can account for whether it was recognized, merged, classified, explicitly suppressed, or generically represented.

---

### User Story 9 - Detect Text, Fonts, Images, and Icons (Priority: P2)

As a developer, I want text, font characteristics, images, icons, logos, illustrations, and control indicators to be recognized independently so that content and styling can be reconstructed without corrupting source geometry.

**Why this priority**: High-quality interface reconstruction requires more than geometric control detection. Baseline text recognition ships with end-to-end conversion (User Story 1, OCR on by default). This story adds the more sophisticated content interpretation: font inference and substitution, difficult or low-confidence text, and image/icon/logo classification and substitution.

**Independent Test**: Use a mock-up containing headings, labels, body text, an icon, an avatar, and a photographic region.

**Acceptance Scenarios**:

1. **Given** a text-like region, **When** recognition executes, **Then** text recognition is performed independently of control geometry detection.
2. **Given** recognized text, **When** OCR or glyph analysis returns content, **Then** the recognized text does not alter the authoritative source geometry.
3. **Given** font characteristics, **When** the exact font cannot be determined, **Then** the nearest configured fallback is recorded as a substitution.
4. **Given** an image-like region, **When** classification executes, **Then** the system distinguishes photographic images, illustrations, logos, icons, glyphs, decorative elements, and control indicators where evidence permits.
5. **Given** an icon that can be reproduced using SVG, Bootstrap Icons, CSS, or another configured source without meaningful fidelity loss, **When** generation executes, **Then** the semantic representation may be substituted.
6. **Given** an image or icon that cannot be faithfully reconstructed semantically, **When** generation executes, **Then** its original visual representation is preserved.

---

### User Story 10 - Infer Repeated Patterns and Design Tokens (Priority: P2)

As a developer, I want repeated controls, spacing, colors, radii, fonts, and other visual patterns to be detected so that the generated code is cleaner and semantic inference improves through repetition.

**Why this priority**: Repetition improves both classification confidence and generated code maintainability.

**Independent Test**: Convert a mock-up containing multiple visually identical form fields and repeated cards.

**Acceptance Scenarios**:

1. **Given** several geometrically and visually similar form fields, **When** repetition analysis executes, **Then** they are grouped as repeated structures.
2. **Given** one high-confidence classification inside a repeated group, **When** sibling candidates are materially similar, **Then** the classification may increase their semantic confidence.
3. **Given** a sibling whose evidence materially differs, **When** propagation is evaluated, **Then** the classification is not blindly inherited.
4. **Given** recurring colors, border radii, shadows, control heights, fonts, or spacing, **When** design-token inference executes, **Then** shared tokens may be generated.
5. **Given** visually inconsistent values in the original mock-up, **When** token inference runs, **Then** the generator does not normalize them merely to create artificial consistency.

---

### User Story 11 - Validate Visual Fidelity in a Browser (Priority: P1)

As a developer, I want generated HTML/CSS to be rendered in a real browser and compared with the source mock-up so that fidelity is measured rather than assumed.

**Why this priority**: Visual correctness is a core success criterion and cannot be proved from generated source code alone.

**Independent Test**: Generate a page, render it in Chromium at the source resolution, convert the screenshot to PXR, and compare source and generated PXR.

**Acceptance Scenarios**:

1. **Given** generated HTML/CSS, **When** validation runs, **Then** the output is rendered by a real browser engine.
2. **Given** the source viewport size, **When** fidelity validation executes, **Then** rendering uses the same viewport dimensions.
3. **Given** the browser screenshot, **When** validation proceeds, **Then** the screenshot is transformed to PXR.
4. **Given** source PXR and generated PXR, **When** comparison runs, **Then** a measurable visual error and similarity score are produced.
5. **Given** a configured fidelity threshold, **When** similarity meets or exceeds the threshold, **Then** the conversion may be accepted.
6. **Given** similarity below the configured threshold, **When** correction is enabled, **Then** detected differences are mapped to candidate changes in layout or CSS.
7. **Given** unresolved differences after correction policy limits are reached, **When** processing completes, **Then** those differences are explicitly reported rather than hidden.

---

### User Story 12 - Explain Every Semantic Inference (Priority: P2)

As a developer debugging the compiler, I want to inspect why each element was classified as a particular control so that incorrect rules and thresholds can be corrected.

**Why this priority**: The system must remain deterministic, debuggable, and extensible rather than becoming an opaque image-to-code process.

**Independent Test**: Inspect diagnostics for a recognized textbox and an ambiguous unknown control.

**Acceptance Scenarios**:

1. **Given** a recognized control, **When** diagnostics are requested, **Then** the system reports candidate type, confidence score, evidence, counter-evidence, and source regions.
2. **Given** an ambiguous control, **When** diagnostics are requested, **Then** competing candidate classifications can be inspected.
3. **Given** a rule threshold change, **When** the same input is processed, **Then** changed classifications can be traced back to rule configuration.
4. **Given** a deterministic run configuration, **When** the same input is processed repeatedly, **Then** explanations and classifications are identical across runs.

---

### User Story 13 - Configure and Extend the Visual Grammar (Priority: P2)

As a developer extending the compiler, I want new control recognition rules to be added through data-driven grammar definitions wherever practical so that new controls do not require redesigning the recognition engine.

**Why this priority**: UI libraries and design systems evolve continuously.

**Independent Test**: Add a new externally configured control rule and verify that it participates in inference without modifying unrelated recognizers.

**Acceptance Scenarios**:

1. **Given** a grammar configuration containing evidence weights and confidence thresholds, **When** the engine starts, **Then** those values are loaded without being hardcoded into unrelated inference code.
2. **Given** a new control type, **When** its grammar rule is introduced, **Then** existing control recognizers remain unaffected unless shared grammar primitives intentionally change.
3. **Given** the same control at different source resolutions, **When** inference executes, **Then** proportional and contextual measurements prevent resolution-specific misclassification.
4. **Given** absolute pixel thresholds, **When** grammar evaluation executes, **Then** they serve as secondary rather than sole evidence wherever practical.
5. **Given** visual tolerance requirements, **When** geometry differs slightly from canonical proportions, **Then** recognition uses tolerance ranges rather than requiring exact equality.

---

### User Story 14 - Manually Correct Ambiguous Results (Priority: P3)

As a developer or reviewer, I want to override ambiguous control, layout, text, or responsive interpretations so that edge cases can be corrected without hand-editing generated HTML.

**Why this priority**: Some mock-ups are inherently ambiguous, and manual intervention is preferable to unreliable guessing.

**Independent Test**: Override an ambiguous region from `UnknownControl` to `TextInput` and regenerate output.

**Acceptance Scenarios**:

1. **Given** an ambiguous control, **When** the reviewer overrides its type, **Then** the correction is applied to the semantic model or grammar layer.
2. **Given** an incorrect layout inference, **When** a reviewer changes the layout type, **Then** regenerated HTML reflects the correction.
3. **Given** OCR text is incorrect, **When** the reviewer supplies corrected text, **Then** source geometry remains unchanged.
4. **Given** a responsive behavior override, **When** regeneration occurs, **Then** the updated responsive policy is reflected without manual editing of generated HTML where practical.

---

### User Story 15 - Preserve Styled Non-Interactive Text Semantics (Priority: P2)

As a developer, I want text that is styled decoratively with CSS to be recognised as non-interactive text, keep its styling, and receive correct semantics. This covers tags, chips, pills, status labels, ribbons, eyebrow or overline text, watermarks, and headings with gradient, outline, shadow, rotation or vertical text. The generated page must then neither invent false buttons and form labels nor lose the text to images.

Many UIs use plain text elements with backgrounds, borders, radii and text effects that make them look like controls. A mock-up image cannot show whether such text was interactive, so the system must decide from contextual evidence. When the evidence is insufficient, it must prefer non-interactive, visually faithful output over a false interactive affordance.

**Why this priority**: False buttons and orphaned `<label>` elements damage accessibility and maintainability, and rasterising styled text loses content. Basic conversion still works without this story, because unclassified text is preserved visually, so it follows the P1 stories.

**Independent Test**: Convert a mock-up containing:
- tag chips;
- a dismissible chip;
- status pills in a table column;
- a corner ribbon;
- uppercase eyebrow text;
- a watermark;
- a gradient heading;
- outlined text;
- an underlined and a struck-through price;
- a text-shadowed hero title;
- vertical sidebar text;
- one status label that is shaped exactly like a nearby real button.

Then verify the semantic classification, the HTML elements, the ARIA attributes and the CSS text effects.

**Acceptance Scenarios**:

1. **Given** short, pill-shaped text regions repeated with varied non-action wording inside card bodies or table cells, **When** classification executes, **Then** they are classified as tags or status labels and are not emitted as buttons.
2. **Given** a status label visually identical in shape and colour to a nearby real button, **When** contextual evidence places it in a data column, metadata row or card body, **Then** it is emitted as non-interactive text with its full visual styling. **And when** the evidence is insufficient either way, **Then** it is emitted as non-interactive generic text, never as an interactive control.
3. **Given** a chip that contains a dismiss glyph (×), **When** classification executes, **Then** the chip text is non-interactive and only the dismiss glyph is emitted as an interactive button with an accessible name.
4. **Given** label-like text with no reliable association to a form control, **When** HTML is generated, **Then** it is emitted as a non-form text element and never as `<label>`.
5. **Given** purely decorative text such as a watermark or oversized background lettering, **When** HTML is generated, **Then** it is preserved visually as real text where OCR permits, and is hidden from assistive technology.
6. **Given** text rendered with underline, strikethrough, uppercase, shadow, outline stroke, gradient fill, rotation, or vertical writing, **When** CSS is generated, **Then** the effect is reproduced with CSS text properties. **And when** an effect cannot be reproduced within the fidelity threshold, **Then** that text region is raster-preserved and the fallback is reported.
7. **Given** a corner ribbon with rotated text, **When** layout and generation execute, **Then** it is emitted as an overlay with rotated text, without converting its container to absolute positioning.

---

### Edge Cases

- A white textbox is placed on a white form over a white page and has no explicit border.
- A text area has no border, no placeholder, and no visible resize indicator.
- Two adjacent rectangles are visually identical but one is a button and the other is a decorative badge.
- A rectangle contains text but represents a card rather than an input.
- An input field and a select box have identical geometry except for a subtle chevron.
- A radio button has a non-standard appearance using a filled outer circle rather than a conventional center dot.
- A checkbox uses a rounded rectangle rather than a square.
- Custom controls use shapes not defined by the initial grammar.
- A page contains multiple nested regions with exactly the same background color.
- A shadow is the only visible boundary between a card and the page background.
- An icon visually overlaps a text field.
- A floating label crosses the boundary of an input.
- A button contains both text and an icon.
- A control contains a prefix or suffix icon.
- A mock-up uses placeholder text but no visible label.
- A control's text is partially clipped.
- A design uses very low contrast that is technically distinguishable in PXR but difficult perceptually.
- Two controls overlap deliberately.
- A modal overlays the main page and includes semitransparent backdrop regions.
- The mock-up contains a photographic image inside a card.
- The same visual pattern appears once as a button and elsewhere as a non-interactive label.
- A desktop mock-up gives no explicit evidence about intended mobile stacking behavior.
- A grid has inconsistent spacing intentionally.
- OCR cannot confidently identify text.
- The exact font used by the mock-up is not available.
- Browser font rendering produces small glyph differences despite equivalent CSS.
- The browser renders sub-pixel dimensions differently from source geometry.
- The PXR converter changes between source and validation runs.
- A region disappears because it is incorrectly treated as page background.
- An unknown region contains children that are themselves recognizable.
- One member of a repeated pattern differs materially from its siblings.
- A layout can be represented either as grid or flexbox with visually identical results.
- A page is visually faithful at the source viewport but behaves poorly at smaller Bootstrap breakpoints.
- A Bootstrap component's default style conflicts with source appearance.
- A control is visually disabled but its semantic type is otherwise unclear.
- A table visually resembles a CSS grid.
- A decorative horizontal line resembles a slider track.
- A status pill in a table cell has exactly the same shape and colour as an action button elsewhere on the page.
- A tag chip contains a dismiss glyph, making only part of it interactive.
- Text appears above an input but belongs to a section heading rather than labelling the field.
- An eyebrow line is rendered in uppercase letters, so its original casing cannot be known from the image.
- A watermark or oversized background word sits behind other content at very low contrast.
- A heading uses a gradient fill, outline stroke, or text shadow that standard font properties cannot express.
- Text is rotated (corner ribbon) or set vertically (sidebar caption).
- A price is struck through next to a discounted price.
- A circular avatar resembles a radio button but is much larger and contains image content.
- A search icon inside an input could be mistaken for an independent control.
- A large blank region could be a textarea, panel, or intentionally empty whitespace.
- A border radius is only one or two pixels and may be lost during approximation.
- Similarity is numerically high even though one semantically important element is missing.
- Similarity is numerically lower because of antialiasing despite structurally correct output.

## Requirements *(mandatory)*

### Functional Requirements

#### Input and PXR Integration

- **FR-001**: The system MUST accept UX mock-ups supplied as PNG, JPG, JPEG, WEBP, or equivalent supported raster formats.
- **FR-002**: The system MUST use the existing PXR representation as the authoritative visual source for downstream analysis.
- **FR-003**: The existing PXR image transformation implementation MUST be reused wherever technically appropriate.
- **FR-004**: The PXR transformer MUST remain an independently testable subsystem.
- **FR-005**: The system MUST support consuming pre-existing valid PXR input without requiring unnecessary re-transformation.
- **FR-006**: Changes to the PXR format MUST only be introduced when required to expose visual information needed for UI inference.
- **FR-007**: Backward compatibility with existing valid PXR data SHOULD be retained where practical.
- **FR-008**: Each processing run MUST retain enough source metadata to associate generated artifacts with the source image and PXR representation.

#### Visual Primitive Extraction

- **FR-009**: The system MUST identify at least Rectangle, RoundedRectangle, Circle, Ellipse, Line, Polygon, TextRegion, IconRegion, ImageRegion, GradientRegion, CompositeRegion, and UnknownRegion primitives.
- **FR-010**: Primitive extraction MUST support both explicit and inferred boundaries.
- **FR-011**: Primitive detection MUST support tolerance ranges and MUST NOT depend exclusively on exact geometric equality.
- **FR-012**: The system MUST retain primitive geometry at sufficient precision to reproduce the source.
- **FR-013**: The system MUST retain detected fill, border, radius, opacity, gradient, edge, and relevant foreground information where present.
- **FR-014**: Visually meaningful primitives MUST NOT silently disappear between PXR parsing and VOM creation.

#### Visual Object Model

- **FR-015**: The system MUST construct a framework-neutral Visual Object Model.
- **FR-016**: Each VOM element MUST support a stable identifier.
- **FR-017**: A VOM element MUST support X, Y, Width, Height, MinX, MaxX, MinY, and MaxY where applicable.
- **FR-018**: A VOM element MUST support fill color, border color, border thickness, border radius, opacity, and gradient information where applicable.
- **FR-019**: A VOM element MUST support parent, child, and sibling relationships.
- **FR-020**: A VOM element MUST support source-PXR traceability.
- **FR-021**: A VOM element MUST support confidence metadata where applicable.
- **FR-022**: The VOM MUST remain independent of HTML and Bootstrap.
- **FR-023**: The VOM MUST support overlapping elements and an estimated z-order where relevant.

#### Spatial Relationship Graph

- **FR-024**: The system MUST construct a spatial relationship graph after visual primitives are available.
- **FR-025**: Relevant VOM elements MUST be represented as graph nodes.
- **FR-026**: The graph MUST support relationships including Contains, ContainedBy, Above, Below, LeftOf, RightOf, AlignedLeftWith, AlignedRightWith, AlignedTopWith, AlignedBottomWith, CenteredWith, SameWidthAs, SameHeightAs, Overlaps, Touches, Near, and RepeatedWith.
- **FR-027**: Spatial relationships MUST be available to control inference.
- **FR-028**: Spatial relationships MUST be available to layout inference.
- **FR-029**: Spatial relationships MUST be available to container inference.
- **FR-030**: Spatial relationships MUST be available to repetition detection.
- **FR-031**: Spatial relationships MUST be available to responsive-layout synthesis.

#### Boundary Recognition

- **FR-032**: The system MUST distinguish explicit boundaries from latent boundaries.
- **FR-033**: Explicit boundary detection MUST consider border-color transitions, contrast, lines, shadows, outlines, gradient transitions, and equivalent visible evidence.
- **FR-034**: Latent-boundary inference MUST consider whitespace isolation, expected padding, repeated layout, adjacent labels, sibling alignment, relative dimensions, content placement, container topology, and neighboring control dimensions.
- **FR-035**: Absence of a visible border MUST NOT be treated as proof that a control does not exist.
- **FR-036**: Control recognition MUST NOT rely solely on fill-color difference.

#### White-on-White Recognition

- **FR-037**: Controls whose background color equals the parent background color MUST remain eligible for recognition.
- **FR-038**: White-on-white recognition MUST use contextual evidence.
- **FR-039**: Candidate scoring MAY include label proximity, alignment, expected height, sibling widths, repetition, internal text, and whitespace-boundary evidence.
- **FR-040**: Large white regions MUST be evaluated as possible page backgrounds, container backgrounds, control interiors, or empty regions.
- **FR-041**: The largest white region MUST NOT automatically suppress nested white regions.
- **FR-042**: Background suppression MUST be explicit and reproducible.

#### Semantic Control Inference

- **FR-043**: The initial grammar MUST support Text Input, Password Input, Numeric Input, Search Input, Text Area, Button, Link, Checkbox, Radio Button, Select/Drop-down, Toggle/Switch, Slider, Progress Bar, List Box (single- and multi-select), Label, Heading, Paragraph, Badge, Image, Icon, Avatar, Card, Panel, Form, Form Group, Navbar, Sidebar, Toolbar, Tabs, Accordion, Table, List, Pagination, Breadcrumb, Modal, Dialog, Alert, Tooltip-like element, Tag/Chip, Status Label, Ribbon, Eyebrow/Overline Text, Decorative Text, and Unknown visual control.
- **FR-044**: A specialized semantic control MUST NOT be classified from a single visual characteristic alone.
- **FR-045**: Control inference MUST support weighted multi-signal evidence.
- **FR-046**: Evidence SHOULD include geometry, boundary characteristics, color, relative dimensions, internal content, adjacent text, whitespace, alignment, repetition, sibling controls, parent context, position, visual state, and relative spacing as applicable.
- **FR-047**: Each semantic candidate MUST expose CandidateType, ConfidenceScore, Evidence, CounterEvidence, and SourceRegions.
- **FR-048**: The system MUST support at least Confirmed, Probable, Ambiguous, and Unknown confidence states.
- **FR-049**: Specialized semantic HTML MUST only be generated when the configured semantic-confidence threshold is satisfied.
- **FR-050**: Confidence weights MUST be configurable.
- **FR-051**: Recognition thresholds SHOULD be externally configurable where practical.

#### Text Input Recognition

- **FR-052**: Text-input inference MUST support evidence such as rectangle-like geometry, single-line height, explicit or latent boundary, internal text, left padding, nearby label, consistent sibling widths, consistent vertical spacing, repeated form patterns, rounded corners, and placeholder-like content.
- **FR-053**: Text inputs MUST NOT require every possible evidence item simultaneously.
- **FR-054**: Input classification MUST be confidence-based rather than binary-shape-based.

#### Text Area Recognition

- **FR-055**: Text-area inference MUST consider input-like geometry, greater height, aspect ratio, multiline content, large writable area, surrounding form context, and resize affordance where visible.
- **FR-056**: A large empty white rectangle MUST NOT automatically be classified as a generic container when contextual evidence supports a text area.

#### Radio Button Recognition

- **FR-057**: Radio-button inference MUST support outer-circle geometry.
- **FR-058**: The system MUST detect selected and unselected radio states where center-dot evidence permits.
- **FR-059**: Adjacent label evidence MUST contribute to radio-button inference.
- **FR-060**: Repeated sibling circles in vertical or horizontal groups MUST increase classification confidence where appropriate.

#### Checkbox Recognition

- **FR-061**: Checkbox inference MUST support square and rounded-square variants.
- **FR-062**: The system MUST consider adjacent text, tick-like internal glyphs, empty state, filled state, and indeterminate state.
- **FR-063**: Repeated checkbox siblings MUST contribute contextual evidence.

#### Button Recognition

- **FR-064**: Button inference MUST consider bounded geometry, centered text or icon content, short control height, horizontal/vertical padding, contrast, border, nearby form controls, and button-group repetition.
- **FR-065**: Primary, secondary, danger, outlined, icon-only, and link-style visual variants MUST be supported as visual variants rather than separate hardcoded recognition engines.

#### Select Recognition

- **FR-066**: Select/drop-down inference MUST consider an input-like body plus text or selected value and a right-aligned select indicator.
- **FR-067**: Supported select indicators SHOULD include arrow, chevron, triangle, and equivalent icons.
- **FR-068**: Select recognition MUST consider surrounding form context.

#### List Box Recognition

- **FR-218**: List-box inference MUST recognise stacked option rows inside one bordered or latent region, using as evidence: the row-selection highlight (one row = single-select, several rows = multi-select), a scrollbar affordance, option rows aligned to a common left edge, and form context. It MUST distinguish a list box from a select (a select shows one value and a chevron), from a plain list (a list has no selection affordance and no field label), and from a textarea containing lines of text (a textarea has no per-row selection).

#### Toggle Recognition

- **FR-069**: Toggle inference MUST support capsule-like outer geometry and an internal circular element.
- **FR-070**: The relative left/right position of the internal circle SHOULD be used to infer on/off state.
- **FR-071**: Toggle geometry MUST support configurable tolerance.

#### Slider Recognition

- **FR-072**: Slider inference MUST support track, thumb/knob, optional filled progress region, and optional numeric label.
- **FR-073**: A long horizontal line MUST NOT automatically be considered a slider without supporting evidence.

#### Container Recognition

- **FR-074**: Container recognition MUST support Page, Section, Card, Panel, Form, Fieldset, Toolbar, Navbar, Sidebar, Modal, List, Grid, Table, Row, Column, Flex Group, and Unknown Container.
- **FR-075**: Containers MUST be inferred before or concurrently with their children.
- **FR-076**: Container inference MUST consider child regions, padding, shared backgrounds, shared borders, shadow, title placement, repeated arrangement, alignment, and whitespace enclosure.
- **FR-077**: Large geometry alone MUST NOT be sufficient to classify a region as a container.

#### Repetition Detection

- **FR-078**: The system MUST detect repeated form fields, table rows, cards, menu items, radio groups, checkbox groups, buttons, list items, tabs, and navigation items where present.
- **FR-079**: High-confidence classification of one repeated member MAY influence sufficiently similar siblings.
- **FR-080**: Classification MUST NOT propagate blindly when sibling evidence materially differs.

#### Layout Inference

- **FR-081**: Layout inference MUST remain logically separate from semantic control classification.
- **FR-082**: The system MUST support HorizontalLayout, VerticalLayout, GridLayout, FlowLayout, AbsoluteOverlay, and NestedLayout.
- **FR-083**: Horizontal-layout inference SHOULD consider shared Y alignment, horizontal gaps, and comparable heights.
- **FR-084**: Vertical-layout inference SHOULD consider shared X alignment and vertical gaps.
- **FR-085**: Grid inference SHOULD consider row alignment, column alignment, repeated widths, repeated heights, and repeated spacing.
- **FR-086**: Nested layouts MUST support parent-child layout structures.

#### Dual Geometry

- **FR-087**: The system MUST retain absolute X, Y, Width, and Height.
- **FR-088**: The system MUST derive relational geometry such as Above, Below, LeftOf, RightOf, ContainedBy, AlignedWith, SameWidth, SameHeight, CenteredWith, Gap, Padding, and Margin.
- **FR-089**: Absolute geometry MUST remain available after relational layout inference.
- **FR-090**: Relational geometry MUST drive responsive layout generation where practical.

#### Text Recognition

- **FR-091**: Text-region analysis MUST remain logically separate from geometric control detection.
- **FR-092**: Text analysis MAY use OCR, glyph recognition, text-line detection, and equivalent techniques.
- **FR-093**: Text inference SHOULD estimate font family, size, weight, style, line height, letter spacing, color, and alignment where practical, and MUST detect the text effects listed in FR-214 where present.
- **FR-094**: OCR output MUST NOT change authoritative source geometry.
- **FR-095**: When OCR confidence is insufficient, visual preservation MUST take precedence over guessed textual content.
- **FR-096**: Font substitutions MUST be recorded.
- **FR-097**: Font differences MUST participate in visual validation.

#### Images and Icons

- **FR-098**: Image-like regions MUST NOT be forced into HTML control classifications.
- **FR-099**: The system SHOULD distinguish photographic images, illustrations, logos, icons, glyphs, decorative elements, and control indicators.
- **FR-100**: Icons MAY be reconstructed using Bootstrap Icons, SVG, CSS, or another configured source where doing so does not materially reduce fidelity.
- **FR-101**: Original visual representation MUST be retained where semantic icon reconstruction would reduce fidelity.

#### State Recognition

- **FR-102**: The system MUST attempt to infer visually observable states including checked checkbox, selected radio, enabled button, disabled button, active tab, selected navigation item, open accordion, focused field, error field, success field, selected drop-down value, selected list-box options, and toggle state.
- **FR-103**: State inference MUST be grounded in visible evidence.

#### Form Structure

- **FR-104**: The system MUST infer reliable label-to-field relationships.
- **FR-105**: The system SHOULD infer relationships between fields and help text, validation messages, validation icons, prefixes, suffixes, and attached buttons where evidence permits.
- **FR-106**: Reliable inferred form relationships MUST be retained in generated semantics.

#### Tables

- **FR-107**: Table recognition MUST distinguish visually tabular structures from arbitrary alignment.
- **FR-108**: Table evidence MAY include repeated rows, consistent columns, header row, borders, striping, cell alignment, and shared baselines.
- **FR-109**: When table semantic confidence is sufficient, generation MUST prefer a semantic `<table>` structure.

#### Unknown Region Preservation

- **FR-110**: The grammar MUST provide `UnknownControl` and/or `UnknownVisualRegion`.
- **FR-111**: Unknown regions MUST remain in the complete processing pipeline.
- **FR-112**: Unknown regions MUST retain available position, size, color, shape, border, radius, internal appearance, and surrounding relationships.
- **FR-113**: Unknown regions MUST NOT be silently deleted.

#### Source Resolution Independence

- **FR-114**: Grammar rules MUST use proportional and contextual measurements wherever practical.
- **FR-115**: Control recognition MUST NOT depend solely on fixed pixel sizes.
- **FR-116**: Recognition SHOULD consider neighboring-control dimensions, font scale, page scale, local density, and relative proportions.
- **FR-117**: Absolute pixel thresholds MAY be used as secondary evidence.

#### Semantic UI Model

- **FR-118**: The system MUST construct a framework-neutral Semantic UI Model.
- **FR-119**: Semantic entities SHOULD include constructs such as SemanticButton, SemanticTextInput, SemanticGrid, and SemanticFormGroup.
- **FR-120**: The Semantic UI Model MUST contain sufficient information to generate hierarchy, responsive layout, control types, control states, identifiers, classes, and custom styling hooks.
- **FR-121**: The Semantic UI Model MUST remain independent of Bootstrap.
- **FR-122**: The HTML generator MUST consume the Semantic UI Model and MUST NOT independently reinterpret raw PXR.

#### HTML Generation

FR-124 to FR-132 apply only to classifications that satisfy the configured semantic-confidence threshold (FR-049; Confirmed by default). Below the threshold, FR-133 applies.

- **FR-123**: Semantic HTML MUST be preferred when classification confidence is sufficient.
- **FR-124**: Text fields MUST map to `<input>` where appropriate.
- **FR-125**: Text areas MUST map to `<textarea>`.
- **FR-126**: Buttons MUST map to `<button>` where appropriate.
- **FR-127**: Radio buttons MUST map to `<input type="radio">`.
- **FR-128**: Checkboxes MUST map to `<input type="checkbox">`.
- **FR-129**: Select controls MUST map to `<select>` when appropriate.
- **FR-130**: Headings SHOULD map to appropriate heading elements when semantics can be determined.
- **FR-131**: Navigation SHOULD map to `<nav>` when semantics can be determined.
- **FR-132**: Forms SHOULD map to `<form>` when semantics can be determined.
- **FR-133**: Generic `<div>` output MUST be used when no suitable semantic element exists or semantic confidence is insufficient.

#### Accessibility

- **FR-134**: Generated semantic output MUST preserve accessibility where it can be reliably inferred.
- **FR-135**: The generator MUST support labels and `for`/`id` relationships.
- **FR-136**: The generator MUST support appropriate ARIA attributes where native semantics are insufficient.
- **FR-137**: Generated interactive controls MUST be keyboard-accessible where applicable.
- **FR-138**: Images MUST support alt-text placeholders where meaningful text cannot be inferred.
- **FR-139**: Accessibility output MUST NOT materially alter visual fidelity.

#### Bootstrap and Responsive Generation

- **FR-140**: The default output target MUST use the latest stable Bootstrap release supported by the implementation unless explicitly configured otherwise.
- **FR-141**: The Bootstrap version MUST be identifiable for every processing run.
- **FR-142**: Bootstrap SHOULD provide responsive containers, grid, rows, columns, utilities, form semantics, spacing primitives, responsive visibility, and stacking behavior.
- **FR-143**: Responsive behavior MUST be inferred from relational layout information.
- **FR-144**: The system MUST NOT assume that a single source mock-up fully defines behavior at every possible viewport.
- **FR-145**: Responsive behavior MUST be synthesizable through configurable policies.
- **FR-146**: Bootstrap defaults MUST NOT be considered authoritative visual values.
- **FR-147**: PXR-derived CSS MUST override Bootstrap whenever required for source fidelity.

#### CSS Generation

- **FR-148**: CSS MUST be generated from the final visual model.
- **FR-149**: CSS generation MUST support source-derived width, height, min/max dimensions, margin, padding, gap, position, color, background, border, radius, shadow, font properties, line height, letter spacing, text transform, text decoration, text shadow, text stroke, gradient-filled text, transform (rotation), writing mode, opacity, alignment, overflow, and z-index as needed.
- **FR-150**: Repeated visual styles SHOULD be consolidated into shared CSS classes where doing so does not change visual output.
- **FR-151**: The generator MUST avoid unnecessary per-pixel CSS where a higher-level CSS representation produces equivalent visual output.
- **FR-152**: Colors derived from PXR MUST remain recoverable in their original values.
- **FR-153**: Repeated colors MAY be exposed as CSS variables.

#### Absolute Positioning

- **FR-154**: Absolute positioning MUST NOT be the default page-layout strategy.
- **FR-155**: Normal document flow, Bootstrap grid, CSS flexbox, and CSS grid MUST be preferred where applicable.
- **FR-156**: Absolute positioning MAY be used for overlays, badges, floating icons, decorative shapes, layered elements, and cases where fidelity cannot otherwise be preserved.

#### Design Tokens

- **FR-157**: The system SHOULD detect repeated colors, radii, spacing, font sizes, font weights, shadows, and control heights.
- **FR-158**: Statistically justified repeated values MAY be represented as shared design tokens.
- **FR-159**: Design-token generation MUST NOT alter intentionally inconsistent source visuals.

#### Visual Validation

- **FR-160**: Generated HTML/CSS MUST be rendered using a real browser engine.
- **FR-161**: The reference implementation SHOULD support Chromium-compatible rendering.
- **FR-162**: Fidelity validation MUST render at the exact source viewport dimensions.
- **FR-163**: Validation MUST support additional configured Bootstrap breakpoints.
- **FR-164**: The rendered screenshot MUST be converted to PXR.
- **FR-165**: Source PXR and generated PXR MUST be compared.
- **FR-166**: The system MUST compute measurable visual error.
- **FR-167**: Visual-error analysis SHOULD account for color, position, dimension, border, border radius, font, text position, spacing, missing regions, and unexpected regions.
- **FR-168**: Visual-error component weights MUST be configurable.
- **FR-169**: The system MUST calculate a visual-fidelity score.
- **FR-170**: A configurable acceptance threshold MUST determine whether the rendered output is visually acceptable.
- **FR-171**: Similarity thresholds such as 99%, 99.5%, and 99.9% SHOULD be configurable where meaningful.
- **FR-172**: A numerical similarity percentage MUST NOT be described as absolute perceptual equivalence.

#### Correction Engine

- **FR-173**: The validation subsystem MUST map detected visual differences back to candidate UI properties where possible.
- **FR-174**: Position differences SHOULD map to layout, margin, padding, alignment, or coordinate corrections.
- **FR-175**: Size differences SHOULD map to width, height, padding, or related geometry corrections.
- **FR-176**: Border differences SHOULD map to border width, style, radius, or color corrections.
- **FR-177**: Text-position differences SHOULD map to typography or alignment corrections.
- **FR-178**: Correction logic MUST prefer modifications to inferred structure and layout over arbitrary pixel-level patches when practical.
- **FR-179**: Correction iteration MUST be bounded by configurable stopping criteria.
- **FR-180**: Remaining unresolved visual differences MUST be reported.

#### Explainability and Diagnostics

- **FR-181**: Every inferred semantic control MUST provide an inspectable explanation.
- **FR-182**: Diagnostics SHOULD support overlays for detected boundaries, latent boundaries, primitive IDs, containers, classifications, confidence scores, alignment guides, layout groups, unknown regions, and visual-difference regions.
- **FR-183**: Diagnostic output MUST be separable from production output.
- **FR-184**: The system MUST permit inspection of evidence and counter-evidence for ambiguous candidates.

#### Determinism

- **FR-185**: Given the same source image, PXR converter, grammar configuration, Bootstrap version, browser environment, OCR engine and data, and processing configuration, the system MUST produce byte-identical artefacts and output files, excluding timing fields (e.g. stage durations).
- **FR-186**: Any intentionally nondeterministic component MUST provide a deterministic test mode.
- **FR-187**: Processing metadata MUST identify configuration values required to reproduce a run.

#### Grammar Configuration and Extensibility

- **FR-188**: New control grammar rules MUST be introducible without redesigning the whole parser.
- **FR-189**: New recognition rules SHOULD be data-driven where practical.
- **FR-190**: Evidence weights and thresholds SHOULD be external configuration where practical.
- **FR-191**: Adding one control grammar MUST NOT require modification of unrelated control recognizers.
- **FR-192**: The core grammar MUST remain independent of Bootstrap.
- **FR-193**: The architecture MUST permit future output generators for additional CSS frameworks, design systems, Angular, React, Vue, Blazor, and equivalent technologies.

#### Manual Review

- **FR-194**: The system MUST permit manual override of ambiguous control types.
- **FR-195**: The system MUST permit manual override of ambiguous container types.
- **FR-196**: The system MUST permit manual override of layout interpretation.
- **FR-197**: The system MUST permit text correction.
- **FR-198**: The system MUST permit responsive-behavior override.
- **FR-199**: Manual corrections SHOULD be applied at the grammar or semantic-model layer rather than requiring direct manual modification of generated HTML.

#### Serialization

- **FR-200**: The VOM SHOULD be serializable.
- **FR-201**: The Spatial Relationship Graph SHOULD be serializable.
- **FR-202**: The Semantic UI Model SHOULD be serializable.
- **FR-203**: The Validation Report SHOULD be serializable.
- **FR-204**: Serialization MUST support debugging, regression testing, manual inspection, reprocessing, and future tooling.

#### Security

- **FR-205**: Processing a mock-up MUST NOT require execution of arbitrary scripts embedded in input content.
- **FR-206**: Generated output MUST NOT contain executable JavaScript originating from untrusted image content.
- **FR-207**: JavaScript required for Bootstrap or interactive behavior MUST originate from trusted dependencies or controlled code generation.

#### Dependencies

- **FR-208**: New dependencies MUST be justified by material benefit to image analysis, OCR, browser rendering, HTML generation, CSS processing, Bootstrap support, or testing.
- **FR-209**: Core visual grammar MUST remain owned by the project rather than delegated entirely to opaque third-party image-to-code systems.

#### Styled Non-Interactive Text

- **FR-210**: The system MUST distinguish interactive controls from visually similar non-interactive styled text, namely tags, chips, pills, status labels, ribbons, eyebrow or overline text, and decorative text. A styled text region MUST NOT be classified as an interactive control on visual similarity alone.
- **FR-211**: Evidence for non-interactive styled text SHOULD include placement in table cells or data columns, placement in metadata rows or card bodies rather than toolbars or form footers, repetition with varied short non-action wording, size relative to adjacent interactive controls, and the absence of affordance cues. Evidence for interactivity SHOULD include action wording, placement in toolbars, button groups or form footers, and affordance glyphs such as chevrons or dismiss marks.
- **FR-212**: When the interactive and non-interactive interpretations of styled text remain ambiguous, the system MUST emit the region as non-interactive, visually faithful text and record both candidates for explanation (FR-184) and possible manual override (FR-194).
- **FR-213**: A dismiss glyph inside a chip or tag MUST be treated as a separate interactive affordance, emitted as a button with an accessible name. The chip text itself stays non-interactive.
- **FR-214**: The system MUST detect and reproduce these text effects where present: uppercase rendering, underline, line-through, overline, text shadow, text outline stroke, gradient-filled text, rotation, and vertical writing mode. An effect that cannot be reproduced within the configured fidelity threshold MUST cause raster preservation of that text region, which MUST be reported.
- **FR-215**: The generator MUST emit a `<label>` element only for text with a reliable association to a form control (FR-104). All other label-like text MUST be emitted as non-form text elements.
- **FR-216**: Purely decorative text, such as watermarks, oversized background lettering and ornamental text, MUST be preserved visually and MUST be hidden from assistive technology. Where OCR permits, it MUST remain real text.
- **FR-217**: Uppercase-rendered text MUST be emitted with the recognised characters as displayed, unless a manual override supplies different casing (FR-197). CSS `text-transform` MAY be used only when it produces identical rendering.

### Key Entities *(include if feature involves data)*

- **UXMockup**: The original design asset supplied for conversion. Key attributes: identifier, source format, width, height, source viewport, source file reference, processing metadata.
- **PXRDocument**: Canonical, lossless visual representation of the source mock-up as a pixel matrix. Key attributes: document identifier, source mock-up identifier, dimensions, PXR version, pixel format, the row-major pixel colours (coordinates are implied by row-major order), and transformation metadata (converter version). PXR itself carries no regions, shapes or structure. Visual regions, boundaries and primitives are **derived** from the pixel matrix by the Visual Primitive Extraction stage (FR-009–FR-014) and are entities of the VOM, not of PXR.
- **VisualPrimitive**: Lowest-level meaningful visual structure derived from PXR. Representative types: Rectangle, RoundedRectangle, Circle, Ellipse, Line, Polygon, TextRegion, IconRegion, ImageRegion, GradientRegion, CompositeRegion, UnknownRegion.
- **VOMElement**: A node in the Visual Object Model. Key attributes: identifier, primitive type, absolute bounds, fill, border, border radius, opacity, gradient, detected edges, parent, children, siblings, z-order, confidence, source PXR regions.
- **SpatialRelationship**: A geometric or structural relation between VOM objects. Representative types: Contains, ContainedBy, Above, Below, LeftOf, RightOf, AlignedLeftWith, AlignedRightWith, AlignedTopWith, AlignedBottomWith, CenteredWith, SameWidthAs, SameHeightAs, Overlaps, Touches, Near, RepeatedWith.
- **ExplicitBoundary**: Boundary supported directly by visual changes. Possible evidence: border, line, contrast transition, shadow, outline, gradient transition.
- **LatentBoundary**: Boundary inferred from contextual structure where no explicit visible edge exists. Possible evidence: whitespace isolation, label placement, expected padding, sibling consistency, alignment, repetition, dimensions, parent topology.
- **SemanticCandidate**: A possible semantic classification for a visual object. Key attributes: candidate type, confidence score, confidence state, evidence, counter-evidence, source region references, grammar rule identifier.
- **SemanticControl**: A VOM object whose semantic type has reached a configured acceptance threshold. Representative types: SemanticTextInput, SemanticTextArea, SemanticButton, SemanticCheckbox, SemanticRadioButton, SemanticSelect, SemanticToggle, SemanticSlider, SemanticImage, SemanticLabel. Non-interactive styled-text types: SemanticTag, SemanticStatusLabel, SemanticRibbon, SemanticEyebrowText, SemanticDecorativeText. Each control records whether it is interactive.
- **TextEffectSet**: Detected text effects for a text region: uppercase, underline, line-through, overline, shadow, outline stroke, gradient fill, rotation angle, and writing mode. Each carries a confidence and whether it is reproducible in CSS within the fidelity threshold.
- **SemanticContainer**: A semantically interpreted structural region. Representative types: SemanticPage, SemanticSection, SemanticCard, SemanticPanel, SemanticForm, SemanticFormGroup, SemanticNavbar, SemanticSidebar, SemanticToolbar, SemanticModal, SemanticGrid, SemanticRow, SemanticColumn, SemanticList, SemanticTable.
- **LayoutModel**: Framework-neutral structural representation of layout. Representative types: HorizontalLayout, VerticalLayout, GridLayout, FlowLayout, NestedLayout, AbsoluteOverlay. Key attributes: child elements, ordering, alignment, gaps, padding, responsive hints, source geometry.
- **SemanticUIModel**: Framework-neutral intermediate representation consumed by output generators. Key attributes: hierarchy, semantic controls, semantic containers, layout model, control states, text content, accessibility relationships, styling references, responsive hints, unknown regions.
- **GrammarRule**: Externally configurable definition for recognizing a semantic pattern. Key attributes: rule identifier, target candidate type, required conditions, evidence rules, evidence weights, counter-evidence rules, probable threshold, confirmed threshold, tolerances, resolution-independent constraints.
- **PatternGroup**: A set of repeated visually similar structures. Key attributes: prototype, members, common geometry, common styles, common spacing, classification consistency, outlier members.
- **DesignTokenSet**: Optional collection of repeated visual values. Possible tokens: colors, spacing, border radii, shadows, font sizes, font weights, control heights.
- **GeneratedUI**: One generated implementation. Key attributes: Semantic UI Model reference, Bootstrap version, HTML, CSS, additional trusted assets, generation configuration, source mapping.
- **BrowserRender**: Rendered result of a GeneratedUI. Key attributes: browser engine/version, viewport, screenshot, generated PXR, rendering environment metadata.
- **VisualDifference**: A difference between source and generated rendering. Key attributes: region, difference category, magnitude, source value, generated value, suggested correction target.
- **ValidationReport**: Result of closed-loop visual validation. Key attributes: source PXR, generated PXR, overall fidelity score, color error, position error, dimension error, border error, typography error, spacing error, missing-region error, unexpected-region error, unresolved differences, threshold, pass/fail status.
- **ManualOverride**: Explicit reviewer correction. Possible targets: control type, container type, layout, text, responsive behavior, semantic-confidence decision. Manual overrides MUST remain separate from raw generated HTML wherever practical.

**Entity relationships**: A UXMockup produces one PXRDocument; a PXRDocument yields many VisualPrimitives, each realized as a VOMElement; VOMElements are linked by SpatialRelationships and bounded by Explicit or Latent Boundaries; GrammarRules evaluate VOMElements into SemanticCandidates, the accepted ones becoming SemanticControls or SemanticContainers, grouped by PatternGroups and arranged by a LayoutModel; together these form one SemanticUIModel (optionally with a DesignTokenSet and ManualOverrides), which produces a GeneratedUI, rendered as a BrowserRender, compared into VisualDifferences summarized by a ValidationReport.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: For every processed mock-up, 100% of visually meaningful source regions are accounted for as recognized, merged, explicitly suppressed, or generically preserved; no region may disappear silently.
- **SC-002**: 100% of specialized semantic controls emitted by the system have an associated confidence score and inspectable evidence.
- **SC-003**: White-on-white controls included in the golden test set remain detectable through latent-boundary/contextual analysis without requiring fill-color contrast.
- **SC-004**: Generated pages render successfully in the configured browser environment without requiring manual modification of generated HTML or CSS for 100% of the supported golden test cases.
- **SC-005**: Every generated page receives a measurable visual-fidelity score derived from browser-rendered output compared against source PXR.
- **SC-006**: The fidelity threshold is configurable per project or processing run.
- **SC-007**: Unknown semantic regions remain visible in generated output.
- **SC-008**: The generated Semantic UI Model contains no required dependency on Bootstrap or HTML-specific classes.
- **SC-009**: Bootstrap can be replaced by another future code-generation target without rerunning image/PXR recognition.
- **SC-010**: Absolute geometry remains recoverable for every recognized visual region after responsive layout inference.
- **SC-011**: Responsive structure is generated from relational geometry rather than converting the complete source page into an absolutely positioned pixel recreation.
- **SC-012**: Adding a new externally defined grammar rule does not require modification of unrelated recognition logic.
- **SC-013**: Processing the same golden mock-up twice with identical converter, rules, configuration, framework version, OCR data, and browser environment produces byte-identical VOM, semantic classifications, generated output, and fidelity results (timing fields excluded) for 100% of goldens.
- **SC-014**: Every initial grammar rule has positive, negative, ambiguous, white-on-white, and multi-resolution automated test coverage where relevant.
- **SC-015**: Golden test data includes difficult non-Bootstrap and low-contrast interfaces rather than only conventional Bootstrap-looking forms, and includes at least one curated real mock-up with human-confirmed ground truth that is part of the MVP acceptance tests (constitution v1.1.0).
- **SC-016**: Visual regression tests compare browser-rendered screenshots rather than validating generated HTML source alone.
- **SC-017**: Semantic control accuracy and visual fidelity are reported as distinct quality measures.
- **SC-018**: Remaining differences below the configured acceptance threshold are accepted only according to explicit project policy; differences above the threshold are reported.
- **SC-019**: Any correction performed by the correction engine can be associated with a detected visual difference.
- **SC-020**: Generated HTML uses semantic elements for high-confidence native controls instead of generic `<div>` representations.
- **SC-021**: Generated interactive controls support keyboard accessibility where the inferred semantic type permits it.
- **SC-022**: No executable JavaScript from untrusted mock-up content appears in generated output.
- **SC-023**: Diagnostics can visually expose detected boundaries, inferred latent boundaries, control classifications, layouts, and unresolved fidelity differences for development builds.
- **SC-024**: Manual overrides can correct ambiguous semantic or layout inference without requiring direct hand-editing of generated HTML in the supported workflow.
- **SC-025**: The complete processing pipeline can trace generated visual elements back to source PXR regions.
- **SC-026**: Across the golden suite, 0 non-interactive styled-text regions are emitted with interactive semantics (button, link, tabindex or interactive ARIA role), and 0 `<label>` elements lack an association to a form control.
- **SC-027**: Across the golden suite, 100% of decorative text regions are hidden from assistive technology. 100% of text regions with the effects in FR-214 are either reproduced as real text within the fidelity threshold or raster-preserved with a reported reason.

## Assumptions

- The existing PXR converter is already capable of representing the source mock-up with sufficient visual fidelity for downstream recognition.
- The existing PXR converter is available to this project as an external, independently versioned subsystem (it is not present in this repository at the time of writing).
- The compiler is not required to infer the original designer's hidden design-source metadata.
- One supplied screenshot represents one observable viewport state.
- Responsive behavior outside that source viewport must therefore be synthesized from structural relationships and configurable policies.
- Exact original font identification may not always be possible.
- Small browser-rendering differences caused by antialiasing or font rasterization may remain even when HTML/CSS geometry and semantics are correct.
- The first implementation may use a Chromium-compatible browser for validation.
- Bootstrap is the default output framework, not a dependency of the VOM, grammar, layout model, or Semantic UI Model.
- Visual fidelity has higher precedence than forcing a specialized semantic interpretation.
- A generic but visually correct element is preferable to an incorrectly classified semantic element.
- Image recognition, OCR, or machine-learning assistance may be introduced, but deterministic intermediate representations remain authoritative for processing and validation.
- OCR is enabled by default, so recognised text is emitted as real HTML text from the first deliverable (User Story 1) onward. Text whose recognition confidence is below the configured acceptance level is preserved visually and reported (FR-095). Disabling OCR is an explicit opt-out that the run report flags. User Story 9 builds on this baseline with font inference, harder OCR cases, and image/icon classification.
- Default numeric values (fidelity acceptance threshold, confidence thresholds, evidence weights, correction iteration limits, and processing-time budgets) are configuration defaults to be chosen during planning and calibrated against the golden suite; the spec fixes only that they are configurable and reported.
- The primary users are developers and reviewers operating the compiler locally or in automation; no multi-user access control is required for the initial feature.

## Non-Functional Requirements

### Determinism

- The same inputs, fixed configuration and the same environment must produce byte-identical outputs, excluding timing fields (FR-185).
- Browser version, Bootstrap version, PXR format/version, grammar configuration, and relevant runtime configuration must be identifiable.
- Nondeterministic assistance, if introduced, must support deterministic test execution.

### Performance

- Full-screen desktop and mobile mock-ups must be processable without requiring per-pixel algorithms for stages where region-oriented processing is sufficient.
- Intermediate artifacts may be cached.
- Performance optimizations must not silently alter recognition results or visual fidelity.

### Maintainability

- Image-to-PXR conversion, PXR parsing, primitive detection, VOM generation, spatial graph generation, control grammar, container inference, layout inference, text recognition, Semantic UI Model, Bootstrap mapping, HTML generation, CSS generation, browser rendering, visual comparison, and correction must remain independently testable.
- Changing one subsystem should not require unrelated subsystems to be redesigned.

### Extensibility

The architecture must allow later support for:

- additional HTML control libraries,
- additional CSS frameworks,
- custom design systems,
- Material-style output,
- Tailwind output,
- Angular components,
- React components,
- Vue components,
- Blazor components,
- native component metadata.

### Explainability

Classification must remain inspectable. An explanation should support structures equivalent to:

```text
Classified as: TextInput
Confidence: 0.94

Evidence:
+ rectangle-like geometry
+ form-standard single-line height
+ label immediately above
+ repeated same-width sibling inputs
+ expected left content padding

Counter-evidence:
- explicit border absent

Result:
Confirmed TextInput
```

## Dependencies

The feature depends logically on the following project capabilities:

1. Existing Image-to-PXR Transformer
2. PXR Parser
3. Browser Rendering Capability
4. Screenshot Capture Capability
5. Bootstrap distribution supported by the implementation

Additional dependencies may be introduced for OCR, image analysis, browser automation, CSS processing, HTML processing, visual comparison, and automated testing, but must comply with the project's dependency policy.

## Out of Scope for Initial Feature

The following are not required for the first complete implementation unless separately specified:

- inferring application business logic from a screenshot,
- implementing backend APIs,
- implementing database access,
- inferring navigation destinations not visible in the mock-up,
- inferring validation business rules not visually represented,
- inferring JavaScript event behavior not visible from the static state,
- recreating hidden states for which no mock-up or visual evidence exists,
- recovering the original designer's Figma, Sketch, Adobe XD, or equivalent source document,
- generating framework-specific Angular, React, Vue, or Blazor output in the initial Bootstrap HTML implementation,
- identifying exact copyrighted commercial fonts when they are unavailable to the runtime,
- guessing textual content when text recognition confidence is inadequate,
- claiming that a numerical fidelity score proves absolute perceptual equivalence.

## Validation Strategy

### Stage 1 - Source Validation

Verify: source format is supported; dimensions are available; source viewport is known or derived; PXR representation is valid.

### Stage 2 - Primitive Validation

Verify: visual primitives are produced; source-region mapping exists; no visually meaningful source region disappears silently.

### Stage 3 - VOM Validation

Verify: absolute geometry exists; parent/child relationships are valid; visual attributes are retained; overlapping and nested elements remain representable.

### Stage 4 - Spatial Graph Validation

Verify: containment relationships; alignment relationships; relative positions; repeated patterns; proximity relationships.

### Stage 5 - Semantic Validation

Verify: every specialized semantic classification has sufficient confidence; evidence is inspectable; low-confidence regions remain unknown or generic; white-on-white examples are not lost.

### Stage 6 - Layout Validation

Verify: layout inference is independent of control classification; absolute and relational geometry coexist; global absolute positioning has not been used as an unnecessary shortcut.

### Stage 7 - Code Generation Validation

Verify: Semantic UI Model is framework-neutral before mapping; Bootstrap structure is generated from layout relationships; semantic HTML is preferred where reliable; PXR-derived CSS preserves visual appearance; accessibility relationships exist where reliably inferable.

### Stage 8 - Browser Validation

Verify: generated page loads; configured Bootstrap version loads; required trusted assets load; no untrusted image-derived executable content exists.

### Stage 9 - Fidelity Validation

Verify: rendering occurs at source viewport; screenshot is transformed to PXR; generated PXR is compared with source PXR; errors are categorized; fidelity score is calculated.

### Stage 10 - Correction Validation

Verify: corrections map to identified differences; corrections prefer structural/layout adjustments; correction iteration obeys configured limits; unresolved differences are reported.

## Golden Mock-up Test Matrix

The golden suite must eventually contain representative examples of:

| Mock-up Type | Required Challenge |
|---|---|
| Basic login form | labels, inputs, button |
| Registration form | repeated form groups |
| White minimalist form | white-on-white controls |
| Large text form | textarea vs container |
| Radio form | selected/unselected states |
| Checkbox form | checked/unchecked/indeterminate |
| Settings panel | toggles and labels |
| Search UI | search input and embedded icon |
| Dashboard | cards, grids, repeated patterns |
| Data table | rows, headers, alignment |
| Navigation screen | navbar/sidebar/tabs |
| Modal dialog | z-order and backdrop |
| Responsive two-column form | Bootstrap layout inference |
| Custom-designed form | non-Bootstrap visual language |
| Low-contrast UI | latent boundaries |
| Mixed media card | text, image, icon, button |
| Unknown custom widget | fallback preservation |
| Overlay-heavy screen | absolute overlay handling |
| Typography-heavy page | OCR/font/style inference |
| Inconsistent design | avoid false token normalization |
| Curated real form (`tests/golden/curated/projectmock`) | non-Bootstrap palette, multi-select list box, textarea, select, pre-filled inputs, help text, two-column row, right-aligned button |
| Styled-text gallery | chips, dismissible chip, status pills, ribbon, eyebrow, watermark, text effects, button-shaped status label |

## Definition of Done

A mock-up conversion is complete only when all applicable conditions below are satisfied:

1. The source image has a valid PXR representation.
2. All visually meaningful regions are accounted for.
3. Visual primitives have been extracted.
4. VOM objects have been created.
5. Spatial relationships have been constructed.
6. Containers and controls have been inferred where evidence permits.
7. White-on-white candidates have been evaluated using latent-boundary/contextual rules.
8. Unknown regions have been preserved.
9. Absolute and relational geometry are retained.
10. Layout structures have been inferred independently from control semantics.
11. A framework-neutral Semantic UI Model has been generated.
12. Bootstrap-based responsive HTML has been generated.
13. PXR-derived fidelity CSS has been generated.
14. Semantic HTML has been used for sufficiently confident controls.
15. Relevant accessibility metadata has been generated.
16. Output has been rendered using a real browser.
17. Rendering has occurred at the source viewport for fidelity validation.
18. The rendered screenshot has been converted to PXR.
19. Source and rendered PXR have been compared.
20. Visual-error metrics have been calculated.
21. A fidelity score has been produced.
22. The configured acceptance threshold has been achieved, or unresolved differences have been explicitly reported.
23. No known source element has been silently omitted.
24. Semantic classifications expose confidence and evidence.
25. Tests covering the affected grammar and pipeline stages pass.
26. Constitution Check gates pass or permitted complexity violations are explicitly recorded.

## Constitution Alignment

This specification must be implemented under the following non-negotiable priorities (Constitution v1.0.0, Governance § Precedence of values):

1. No silent loss of visual information.
2. Fidelity to the PXR visual source of truth.
3. Semantic correctness.
4. Responsive behavior.
5. Maintainability of generated code.

Where these goals conflict, the higher-ranked concern takes precedence.

The feature remains a **UX compiler**:

```text
UX Mock-up
    ↓
PXR
    ↓
Visual Parsing
    ↓
Structural Grammar
    ↓
Semantic Inference
    ↓
Layout Inference
    ↓
Framework-Neutral Semantic UI Model
    ↓
Bootstrap Mapping
    ↓
HTML/CSS Generation
    ↓
Browser Rendering
    ↓
PXR Comparison
    ↓
Correction / Acceptance
```

The generated output is not considered complete merely because HTML has been produced. Completion requires visual accounting, semantic inference where reliable, responsive structure, browser rendering, measurable comparison against source PXR, and explicit handling of any unresolved differences.
