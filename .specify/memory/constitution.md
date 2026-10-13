<!--
SYNC IMPACT REPORT
==================
Version change (latest amendment): 1.0.0 → 1.1.0 (2026-10-05)

Bump rationale: MINOR — materially expanded guidance; no principle removed or redefined. The project
owner supplied a real reference mock-up and asked that real mock-ups be a prerequisite for
implementation work. Synthetic goldens alone cannot reveal real-world gaps: the first curated
mock-up immediately exposed a missing control type (multi-select list box).

Modified sections:
  - Principle XII (Separation of Concerns and Test Coverage): golden bullet now requires at least one
    curated, real mock-up with human-confirmed ground truth.
  - Validation & Quality Standards § Golden Mock-ups: added "Curated (real) mock-ups":
    human-confirmed expected.json; measured, not estimated, geometry; at least one curated mock-up
    before recognition/layout/generation work; gaps recorded in the spec; mock-ups are consumed by
    tests from disk, and loading them into an assistant's context is neither required nor sufficient.
  - Development Workflow & Quality Gates: new "Curated mock-up gate" in Constitution Check Gates; new
    § "Task Prerequisite: Curated Mock-ups".

Added sections: Development Workflow & Quality Gates § Task Prerequisite: Curated Mock-ups.
Removed sections: none.

Templates requiring updates:
  - .specify/templates/plan-template.md      ✅ no change (gates are read from this file at runtime)
  - .specify/templates/spec-template.md      ✅ no change
  - .specify/templates/tasks-template.md     ✅ no change
Dependent feature artefacts updated in the same change: specs/001-pxr-ux-to-html/{spec,plan,tasks}.md
(curated golden in US1 acceptance, FR-043 list box) and tests/golden/curated/projectmock/.

Follow-up TODOs:
  - The project owner must confirm tests/golden/curated/projectmock/expected.json (review.status).

----------------------------------------------------------------------------------------------------
Previous: (unversioned legacy draft, 68 flat sections) → 1.0.0

Bump rationale: First formal ratification in GitHub Spec Kit format. The prior document carried no
version, no ratification metadata and no Governance section, so this is the initial versioned
baseline (1.0.0) rather than an increment. No technical requirement was removed; normative
"shall/should/may" language was normalized to RFC 2119 MUST/SHOULD/MAY.

Modified principles (legacy → new):
  - Principle I  "PXR Is the Visual Source of Truth"              → I.  PXR Is the Visual Source of Truth
  - Principle II "Semantic Inference Shall Be Evidence-Based"     → III. Evidence-Based, Explainable Semantic Inference
  - Principle III "Visual Fidelity Shall Never Depend on ..."     → II.  No Silent Information Loss
  - Principle IV "Recognition Shall Be Hierarchical"              → V.   Hierarchical Recognition, Independent Layout
  - §66 Non-Negotiable Rules 1–15 → distributed into Principles I–XII (each rule cited inline)

Added principles (promoted from legacy numbered sections):
  - IV.  Latent Boundaries and White-on-White Recognition   (from §5, §6, §48)
  - VI.  Dual Geometry Preservation                          (from §20, §33, §46)
  - VII. Fidelity Over Framework                             (from §21, §22, §32)
  - VIII. Framework-Neutral Intermediate Representations     (from §3, §31, §43, §44)
  - IX.  Closed-Loop Visual Validation                       (from §34–§38)
  - X.   Determinism and Compiler Discipline                 (from §39, §64)
  - XI.  Extensible, Data-Driven, Resolution-Independent Grammar (from §7, §29, §45)
  - XII. Separation of Concerns and Test Coverage            (from §41, §56, §57)

Added sections:
  - Mission (from §1 Purpose and §68 Final Governing Principle)
  - Architecture & Pipeline Standards (§1 pipeline, §3, §17, §41, §42, §43, §44, §61, §67)
  - Visual Recognition Standards (§4–§19, §25–§28, §29, §30, §45, §48–§50, §53–§55)
  - Code Generation Standards (§21–§24, §31–§33, §46, §51, §52)
  - Validation & Quality Standards (§34–§40, §56–§60)
  - Security & Dependency Constraints (§62, §63)
  - Development Workflow & Quality Gates (§65 Definition of Done + Constitution Check gates)
  - Governance (new: amendment procedure, versioning policy, compliance review, precedence)

Removed sections: none (every legacy section §1–§68 is preserved; see mapping above).

Templates requiring updates:
  - .specify/templates/plan-template.md      ✅ no change required ("Constitution Check" gates are
                                                derived at runtime from this file; see
                                                Development Workflow § Constitution Check Gates)
  - .specify/templates/spec-template.md      ✅ no change required
  - .specify/templates/tasks-template.md     ✅ no change required
  - .specify/templates/checklist-template.md ✅ no change required

Follow-up TODOs:
  - RATIFICATION_DATE set to 2026-10-05 (date of first formal Spec Kit adoption). If the legacy
    draft was adopted earlier, amend the Ratified date (PATCH).
-->

# PXR UX-to-HTML Compiler Constitution

## Mission

The project builds a deterministic and extensible system that transforms user-experience (UX)
mock-up images into responsive, semantically meaningful, visually faithful HTML user interfaces.

- Input MUST be accepted as common raster image formats: PNG, JPG, JPEG, WEBP, or equivalent.
- The existing **PXR** image representation MUST be used as the visual source format.
- The generated UI MUST reproduce the source mock-up as closely as technically possible while
  producing maintainable, semantic, responsive HTML — never merely recreating the image as a
  bitmap or as a collection of absolutely positioned pixels.

**Final Governing Principle** — the defining objective of this project is:

> Transform a visual user-experience specification into a semantic, responsive, maintainable web
> interface while retaining the original mock-up as the authoritative definition of visual
> appearance.

Semantic understanding, Bootstrap responsiveness, and maintainable HTML are important, but none of
them justifies silently losing or materially altering visual information present in the UX
mock-up.

## Core Principles

### I. PXR Is the Visual Source of Truth (NON-NEGOTIABLE)

The PXR representation is the authoritative representation of the visual appearance of the UX
mock-up (Non-Negotiable Rule 1).

- All visual inference MUST ultimately derive from properties represented by PXR, including:
  pixel colors, regions, boundaries, coordinates, dimensions, gradients, borders, radii,
  whitespace, visual repetition, geometric relationships, text-like regions, image-like regions,
  icons, and foreground/background contrast.
- Semantic HTML inference MUST NOT discard or materially distort visual information contained in
  PXR.
- When semantic interpretation and visual fidelity conflict, the implementation MUST preserve
  visual fidelity while retaining the best available semantic representation.
- PXR geometry remains authoritative even for recognized text (see Visual Recognition Standards §
  Text Recognition).

**Rationale**: A single authoritative visual source makes every downstream decision traceable and
measurable; without it, fidelity cannot be defined, let alone validated.

### II. No Silent Information Loss (NON-NEGOTIABLE)

Every visually meaningful region of the source mock-up MUST be represented in the generated output
(Non-Negotiable Rules 2 and 9).

- Failure to identify the semantic meaning of a region MUST NOT result in omission of that region.
- When a region cannot reliably be converted into a known HTML control, it MUST be preserved using
  a generic visual representation, e.g.:

  ```html
  <div class="pxr-visual-region"></div>
  ```

- The fallback order is fixed. The system MUST prefer:

  ```text
  Semantic HTML + visual accuracy
  ```

  and MUST fall back to:

  ```text
  Generic HTML + visual accuracy
  ```

  rather than emitting either:

  ```text
  Incorrect semantic HTML
  ```

  or:

  ```text
  Missing UI element
  ```

- Every transformation stage MUST account for all input regions. A region MAY be recognized,
  merged, classified, suppressed as background, or represented generically — but MUST NEVER
  silently disappear.
- Background suppression MUST itself be explicit and reproducible.
- The grammar MUST contain an explicit `UnknownControl` / `UnknownVisualRegion` classification
  that is carried through the full pipeline (see Visual Recognition Standards § Unknown-Control
  Preservation).

**Rationale**: An output that looks complete but has dropped an element is worse than an output
that is honestly generic; silent loss is undetectable by users and defeats fidelity validation.

### III. Evidence-Based, Explainable Semantic Inference

No HTML control may be identified solely from one visual characteristic (Non-Negotiable Rules 4
and 11). For example, a rectangle MUST NOT automatically be classified as a textbox.

- Control inference MUST consider multiple forms of evidence, including:

  ```text
  Geometry
  Boundary characteristics
  Color
  Relative dimensions
  Internal content
  Adjacent text
  Whitespace
  Alignment
  Repetition
  Sibling controls
  Parent-container context
  Position
  Visual state
  Relative spacing
  ```

- Every inferred control MUST be associated with a confidence score.
- The system MUST support at least the following confidence states:

  ```text
  Confirmed
  Probable
  Ambiguous
  Unknown
  ```

- A control MUST only be emitted as a specialized semantic HTML control when the confidence
  threshold configured for that control type has been satisfied.
- Every inferred semantic control MUST be explainable: its candidate type, score, evidence,
  counter-evidence and source regions MUST be inspectable (see Validation & Quality Standards §
  Explainability).
- Visual fidelity and semantic correctness MUST be independently measurable (Non-Negotiable
  Rule 14).

**Rationale**: Single-feature heuristics misclassify routinely; weighted, inspectable evidence
makes errors debuggable and thresholds tunable.

### IV. Latent Boundaries and White-on-White Recognition (NON-NEGOTIABLE)

A white control on a white background MUST remain inferable (Non-Negotiable Rule 3).

- The recognition system MUST distinguish **explicit boundaries** (visually drawn) from **latent
  boundaries** (inferred from context).
- The absence of a visible border MUST NEVER be interpreted as evidence that no control exists.
- No algorithm may rely exclusively on fill-color difference for control detection.
- The largest white region MUST NOT automatically be assumed to be the only background; nested
  white regions MUST remain detectable.

Detailed rules are in Visual Recognition Standards § Explicit and Latent Boundaries, §
White-on-White Control Recognition, and § Background Recognition.

**Rationale**: Modern UIs routinely place white inputs and cards on white pages; naive color
segmentation would erase exactly the controls users care most about.

### V. Hierarchical Recognition, Independent Layout

The system MUST infer a user interface in hierarchical stages; control detection MUST NOT operate
only on isolated geometric shapes. Layout MUST be inferred separately from control semantics
(Non-Negotiable Rule 5).

- The minimum interpretation hierarchy is:

  ```text
  Pixels
      ↓
  PXR regions
      ↓
  Visual primitives
      ↓
  Composite visual objects
      ↓
  Containers
      ↓
  Controls
      ↓
  Control groups
      ↓
  Layout structures
      ↓
  Page
  ```

- The system MUST recognize parent-child relationships, e.g.:

  ```text
  Card
   ├── Heading
   ├── Form
   │   ├── Form Group
   │   │   ├── Label
   │   │   └── Input
   │   ├── Form Group
   │   │   ├── Label
   │   │   └── Textarea
   │   └── Button Group
   │       ├── Cancel Button
   │       └── Save Button
  ```

- Structural inference MUST be treated as equally important as individual control inference.
- Containers MUST be identified before or concurrently with child controls.

**Rationale**: Meaning in UIs is contextual — a rectangle is an input because of the label above it
and the form around it; hierarchy is what carries that context.

### VI. Dual Geometry Preservation (NON-NEGOTIABLE)

Absolute source geometry MUST be preserved even when responsive relationships are inferred
(Non-Negotiable Rule 6).

- The representation MUST preserve both **absolute geometry** (X, Y, Width, Height) and
  **relational geometry** (Above, Below, LeftOf, RightOf, ContainedBy, AlignedWith, SameWidth,
  SameHeight, CenteredWith, Gap, Padding, Margin).
- Absolute geometry preserves source fidelity; relational geometry drives responsive HTML
  generation.
- Absolute source geometry MUST NOT be discarded after a relational layout has been inferred.
- Absolute positioning MUST NOT be the default page-layout mechanism (see Code Generation
  Standards § Absolute Positioning Policy).

**Rationale**: Responsiveness needs relations; fidelity validation needs coordinates. Losing either
makes the other unverifiable.

### VII. Fidelity Over Framework

Bootstrap is the default responsive framework, not the visual source of truth (Non-Negotiable
Rules 7 and 8).

- Bootstrap defaults MUST NEVER be treated as authoritative visual values.
- Generated, PXR-derived CSS MAY — and MUST, when necessary — override Bootstrap to achieve source
  fidelity.
- The preferred generation model is:

  ```text
  Semantic HTML
  +
  Bootstrap structural classes
  +
  Generated PXR-derived CSS
  ```

**Rationale**: Frameworks impose their own visual opinions; the mock-up, not the framework, defines
the look.

### VIII. Framework-Neutral Intermediate Representations

The intermediate semantic model MUST remain independent of Bootstrap (Non-Negotiable Rule 12).

- The Visual Object Model (VOM) MUST remain independent of Bootstrap and HTML.
- The Semantic UI Model MUST be framework-neutral (e.g. `SemanticButton`, `SemanticTextInput`,
  `SemanticGrid`, `SemanticFormGroup`) and only later converted into Bootstrap HTML.
- The HTML generator MUST consume the Semantic UI Model rather than raw PXR, and MUST NOT
  independently reinterpret pixels.
- The core visual grammar MUST NOT depend on Bootstrap-specific assumptions. Bootstrap is the
  default output target, not the grammar itself.

**Rationale**: Neutral IRs let future generators (Tailwind, React, Vue, Blazor, …) target other
frameworks without repeating image analysis.

### IX. Closed-Loop Visual Validation (NON-NEGOTIABLE)

Generated output MUST be browser-rendered and visually compared with the source (Non-Negotiable
Rule 10). Initial HTML generation is NOT sufficient proof of correctness.

- Rendering MUST use a real browser engine, at the exact source viewport dimensions when
  validating fidelity.
- The rendered screenshot MUST be converted back to PXR and compared against the source PXR.
- The system MUST compute a visual error and a measurable fidelity score against a
  project-configurable acceptance threshold.
- Visual differences MUST be used to refine generated HTML/CSS, preferring adjustments to the
  inferred layout model over arbitrary pixel patches.

Detailed rules are in Validation & Quality Standards.

**Rationale**: Only a measured comparison against the source can prove fidelity; anything else is
an assertion.

### X. Determinism and Compiler Discipline

The project MUST be treated as a UX compiler, not merely an image-to-HTML converter or an image
captioning system (Non-Negotiable Rule 15).

- Given the same source image, PXR converter, grammar rules, configuration, Bootstrap version and
  browser-rendering environment, the system MUST produce substantially deterministic output.
- Any intentionally nondeterministic subsystem MUST expose a deterministic mode for automated
  testing.
- The implementation MUST favor deterministic algorithms, explicit grammar, measurable evidence,
  inspectable intermediate representations, and repeatable code generation over opaque
  uncontrolled guesses.
- Machine-learning-based subsystems MAY assist individual stages but MUST NOT eliminate the
  deterministic intermediate representation and validation pipeline.

**Rationale**: Compilers are trusted because they are repeatable and inspectable; the same
discipline makes regressions detectable and fixes provable.

### XI. Extensible, Data-Driven, Resolution-Independent Grammar

The implementation MUST support extension with new grammar rules and control types
(Non-Negotiable Rule 13).

- The control grammar MUST be extensible without redesigning the entire parser.
- New UI control grammar rules MUST be introducible without modifying unrelated inference logic.
- Where practical, control grammar rules, evidence weights and thresholds MUST be externally
  configurable rather than embedded in source code.
- Grammar implementations MUST support tolerance ranges rather than exact geometric equality.
- Rules MUST NOT assume one fixed screenshot resolution; proportional and contextual measurements
  MUST be used wherever possible, with absolute pixel thresholds only as secondary evidence.

**Rationale**: UI vocabularies grow and vary by design system and device; hardcoded, pixel-exact
rules would make every new mock-up a code change.

### XII. Separation of Concerns and Test Coverage

Every subsystem MUST be independently testable, and every grammar rule MUST have automated tests.

- No subsystem may require unrelated stages to be rewritten when its implementation changes.
- Tests MUST cover positive, negative, ambiguous, white-on-white, multi-resolution and
  custom-style cases (see Validation & Quality Standards § Testing Requirements).
- The project MUST maintain golden reference mock-ups, including difficult cases and at least one
  curated, real mock-up with human-confirmed ground truth (§ Golden Mock-ups).

**Rationale**: A multi-stage compiler is only as reliable as its weakest stage; isolation and
golden data keep stages honest as they evolve.

## Architecture & Pipeline Standards

### Transformation Pipeline

The overall transformation pipeline MUST be:

```text
UX Mock-up Image
    ↓
PXR Representation
    ↓
Visual Primitive Extraction
    ↓
Spatial and Structural Analysis
    ↓
Control Inference
    ↓
Layout Inference
    ↓
Semantic UI Model
    ↓
Bootstrap-based HTML
    ↓
Generated CSS
    ↓
Rendered Browser Output
    ↓
Visual Comparison
    ↓
Iterative Correction
```

Conceptually, as a compiler:

```text
Source UX Image
    ↓
Lexical representation: PXR
    ↓
Visual parsing
    ↓
Structural grammar
    ↓
Semantic model
    ↓
Code generation
    ↓
Validation
```

### Canonical Architecture

The canonical architecture conceptually consists of:

```text
                    ┌─────────────────────┐
                    │  UX Mock-up Image   │
                    └──────────┬──────────┘
                               │
                               ▼
                    ┌─────────────────────┐
                    │   PXR Transformer   │
                    └──────────┬──────────┘
                               │
                               ▼
                    ┌─────────────────────┐
                    │     PXR Parser      │
                    └──────────┬──────────┘
                               │
                               ▼
                    ┌─────────────────────┐
                    │ Primitive Detector  │
                    └──────────┬──────────┘
                               │
                               ▼
                    ┌─────────────────────┐
                    │ Visual Object Model │
                    └──────────┬──────────┘
                               │
                ┌──────────────┴──────────────┐
                ▼                             ▼
      ┌────────────────────┐       ┌────────────────────┐
      │ Spatial Graph      │       │ Text/Icon Analysis │
      └──────────┬─────────┘       └──────────┬─────────┘
                 └──────────────┬──────────────┘
                                ▼
                     ┌─────────────────────┐
                     │ Visual Grammar      │
                     │ / Control Inference │
                     └──────────┬──────────┘
                                │
                                ▼
                     ┌─────────────────────┐
                     │ Layout Inference    │
                     └──────────┬──────────┘
                                │
                                ▼
                     ┌─────────────────────┐
                     │ Semantic UI Model   │
                     └──────────┬──────────┘
                                │
                 ┌──────────────┴─────────────┐
                 ▼                            ▼
      ┌─────────────────────┐      ┌─────────────────────┐
      │ Bootstrap Mapper    │      │ CSS Fidelity Engine │
      └──────────┬──────────┘      └──────────┬──────────┘
                 └──────────────┬──────────────┘
                                ▼
                     ┌─────────────────────┐
                     │ HTML/CSS Generator  │
                     └──────────┬──────────┘
                                │
                                ▼
                     ┌─────────────────────┐
                     │ Browser Renderer    │
                     └──────────┬──────────┘
                                │
                                ▼
                     ┌─────────────────────┐
                     │ Screenshot → PXR    │
                     └──────────┬──────────┘
                                │
                                ▼
                     ┌─────────────────────┐
                     │ Visual Comparator   │
                     └──────────┬──────────┘
                                │
                       difference detected
                                │
                                ▼
                     ┌─────────────────────┐
                     │ Correction Engine   │
                     └──────────┬──────────┘
                                │
                                └───────→ regenerate
```

### Independently Testable Subsystems

The implementation MUST keep the following subsystems independently testable:

```text
Image-to-PXR conversion

PXR parser

Primitive detector

Visual Object Model

Spatial graph builder

Control grammar engine

Container inference engine

Layout inference engine

Text recognition engine

Semantic UI model

Bootstrap mapper

HTML generator

CSS generator

Browser renderer

Visual comparator

Correction engine
```

### Visual Object Model (VOM)

The implementation MUST define an intermediate visual representation independent of HTML, referred
to as the **Visual Object Model** (**VOM**).

A VOM element MUST support, where applicable:

```text
Identifier
X coordinate
Y coordinate
Width
Height
Minimum X
Maximum X
Minimum Y
Maximum Y
Fill color
Border color
Border thickness
Border radius
Opacity
Gradient information
Detected edges
Internal foreground regions
Parent
Children
Sibling relationships
Z-order estimate
Confidence
Source PXR region
```

The VOM MUST permit visual relationships such as:

```text
Contains
ContainedBy
Above
Below
LeftOf
RightOf
AlignedLeftWith
AlignedRightWith
AlignedTopWith
AlignedBottomWith
CenteredWith
SameWidthAs
SameHeightAs
Overlaps
Touches
Near
RepeatedWith
```

The VOM MUST support overlapping elements (see Visual Recognition Standards § Layering and
Z-Order). The VOM MUST remain independent of Bootstrap and HTML.

### Spatial Relationship Graph

After visual primitives are constructed, the system MUST build a spatial relationship graph.

- Every relevant VOM object MUST be represented as a node.
- Relationships MUST be represented as graph edges, e.g.:

  ```text
  Input1 BELOW Label1
  Input1 ALIGNED_LEFT Label1
  Input2 BELOW Label2
  Input2 SAME_WIDTH Input1
  Button RIGHT_OF CancelButton
  Form CONTAINS Input1
  ```

- The spatial graph MUST be used for:

  ```text
  control inference
  layout inference
  container inference
  repetition detection
  responsive-layout synthesis
  ```

### Semantic UI Model

The Semantic UI Model MUST remain framework-neutral, e.g.:

```text
SemanticButton
SemanticTextInput
SemanticGrid
SemanticFormGroup
```

which are converted later into:

```text
Bootstrap HTML
```

It MUST contain sufficient information to produce the HTML hierarchy, Bootstrap layout, control
type, control state, classes, identifiers, responsive structure, and custom CSS hooks.

### Serialization

The major intermediate models SHOULD be serializable. At minimum:

```text
Visual Object Model
Spatial Graph
Semantic UI Model
Validation Report
```

Serialization MUST enable:

```text
debugging
regression testing
manual inspection
reprocessing
future tooling
```

### Reuse of the Existing PXR Implementation

- The existing PXR image transformation code MUST be reused wherever technically appropriate.
- The UX-to-HTML project MUST treat the existing image transformer as an independent subsystem.
- Changes to the PXR format MUST be made only when required to expose visual information necessary
  for UI inference.
- Backward compatibility with valid existing PXR representations SHOULD be maintained where
  practical.

### Extensibility Targets

The architecture MUST permit future support for:

```text
additional control libraries
additional CSS frameworks
custom enterprise design systems
Material UI-like patterns
Tailwind-based output
Angular components
React components
Vue components
Blazor components
native component metadata
```

The core visual grammar therefore MUST NOT depend on Bootstrap-specific assumptions.

## Visual Recognition Standards

### Visual Primitive Grammar

The system MUST support a grammar of low-level visual primitives. At minimum:

```text
VisualPrimitive
    ::= Rectangle
      | RoundedRectangle
      | Circle
      | Ellipse
      | Line
      | Polygon
      | TextRegion
      | IconRegion
      | ImageRegion
      | GradientRegion
      | CompositeRegion
      | UnknownRegion
```

A primitive MAY be created from explicit boundaries or inferred boundaries. The grammar
implementation MUST support tolerance ranges rather than depending exclusively on exact geometric
equality.

### Explicit and Latent Boundaries

The recognition system MUST distinguish between an **Explicit Boundary** and a **Latent Boundary**.

An explicit boundary is visually observable through one or more of: border color, color
transition, contrast, line, shadow, outline, or gradient change.

A latent boundary is inferred when an element is visually distinguishable through context even
though its boundary is not explicitly drawn. Latent-boundary detection MUST consider:

```text
Whitespace isolation
Expected padding
Repeated layout
Adjacent labels
Sibling alignment
Relative dimensions
Content placement
Container topology
Nearby control dimensions
```

This requirement is mandatory because white controls may appear on a white page or container. The
absence of a visible border MUST NEVER be interpreted as evidence that no control exists.

### White-on-White Control Recognition

The system MUST explicitly support identification of controls whose:

```text
background color == parent background color
```

or whose contrast is too small for naive region segmentation.

A white-on-white candidate MUST be evaluated using contextual evidence, for example:

```text
Candidate Textbox Confidence =
    LabelAboveWeight
  + LeftAlignmentWeight
  + StandardHeightWeight
  + SiblingWidthWeight
  + RepetitionWeight
  + InnerTextWeight
  + WhitespaceBoundaryWeight
```

No algorithm may rely exclusively on fill-color difference for control detection.

### Background Recognition

Large uniform areas MUST be analyzed as potential: page background, container background, control
interior, or empty region.

The largest white region MUST NOT automatically be assumed to be the only background. Nested white
regions MUST remain detectable through boundaries, whitespace structure, contained content, layout
relationships, and repetition.

### Layering and Z-Order

The system MUST infer z-order where practical using:

```text
occlusion
shadow
border continuity
overlap
foreground continuity
```

Generated HTML/CSS MUST reproduce required layering using appropriate layout and `z-index`.

### Shadows and Elevation

Shadows MUST be treated as both visual evidence and visual properties. They MAY assist in
identifying cards, dialogs, floating menus, buttons, modals, and tooltips. Shadow inference MUST
NOT alone determine semantic control type.

### Control Grammar

The control grammar MUST initially support at least:

```text
Text Input
Password Input
Numeric Input
Search Input
Text Area
Button
Link
Checkbox
Radio Button
Select / Drop-down
Toggle / Switch
Slider
Progress Bar
Label
Heading
Paragraph
Badge
Image
Icon
Avatar
Card
Panel
Form
Form Group
Navbar
Sidebar
Toolbar
Tabs
Accordion
Table
List
Pagination
Breadcrumb
Modal
Dialog
Alert
Tooltip-like element
Unknown visual control
```

The grammar MUST be extensible without redesigning the entire parser. The per-control rules below
are illustrative minimums; all use weighted evidence (Principle III).

#### Text Input Recognition

A text-input candidate MAY include evidence such as:

```text
Rectangle-like geometry
Single-line height
Visible or latent boundary
Inner textual content
Left inner padding
Nearby label
Consistent control width
Consistent vertical spacing
Repeated form pattern
Rounded corners
Placeholder-like text
```

An input MUST NOT require all characteristics simultaneously; the inference engine MUST use
weighted evidence.

```text
TextInput
    ::= InputLikeRegion
        SingleLineGeometry
        InputContext
        [InnerText]
        [VisibleBorder]
        [RoundedCorners]
```

#### Text Area Recognition

A text area MUST be distinguishable from a standard input primarily through: height, aspect ratio,
multiline content, large writable region, surrounding form context, and resize affordance when
present.

```text
TextArea
    ::= InputLikeRegion
        MultiLineGeometry
        InputContext
```

A large empty white rectangular region MUST NOT automatically be treated as a generic container
when evidence indicates a text area.

#### Radio Button Recognition

Radio button recognition MUST support: outer circle, inner dot, empty center, adjacent label,
repeated sibling circles, horizontal group, and vertical group.

```text
RadioButton
    ::= SmallCircle
        [CenterDot]
        AdjacentLabel
```

State inference:

```text
CenterDotPresent  → Selected
CenterDotAbsent   → Unselected
```

Group context MUST strengthen confidence.

#### Checkbox Recognition

Checkbox recognition MUST consider: small square or rounded square, adjacent label, tick-like
internal glyph, filled state, empty state, indeterminate mark, and repeated sibling controls.

```text
Checkbox
    ::= SmallRectangularControl
        [CheckGlyph | FilledState | IndeterminateState]
        AdjacentLabel
```

#### Button Recognition

Button inference MUST consider: bounded rectangular or rounded region, centered text, centered
icon, short control height, horizontal and vertical padding, fill contrast, border, nearby form
controls, and button-group repetition.

```text
Button
    ::= ButtonLikeRegion
        CenteredContent
        ActionGeometry
```

Visual variants — primary, secondary, danger, outlined, icon-only, and link-style buttons — MUST
be permitted.

#### Select / Drop-down Recognition

Select-like controls MUST be inferred from: input-like body, text or selected value, arrow or
chevron, right-aligned control indicator, and form context.

```text
Select
    ::= InputLikeRegion
        SelectIndicator
```

The select indicator MAY be:

```text
DownArrow
Chevron
Triangle
Equivalent icon
```

#### Toggle Recognition

Toggle controls are generally represented through: capsule-shaped outer region, inner circular
region, left/right position, state-dependent colors, and adjacent label.

```text
Toggle
    ::= Capsule
        InnerCircle
```

State:

```text
InnerCircleNearLeft  → Off
InnerCircleNearRight → On
```

The implementation MUST permit visual tolerance.

#### Slider Recognition

A slider is generally inferred from: long thin track, thumb or knob, optional filled-progress
region, and optional numeric label.

```text
Slider
    ::= Track
        Thumb
        [ProgressRegion]
```

### Container Recognition

Containers MUST be identified before or concurrently with child controls. Supported container
candidates MUST include:

```text
Page
Section
Card
Panel
Form
Fieldset
Toolbar
Navbar
Sidebar
Modal
List
Grid
Table
Row
Column
Flex Group
Unknown Container
```

A large rectangle MUST NOT automatically be interpreted as a container. Container inference MUST
consider:

```text
Contained child regions
Padding
Shared background
Shared border
Shadow
Title placement
Repeated child arrangement
Alignment
Whitespace enclosure
```

### Repetition and Pattern Detection

Repeated visual structures MUST be treated as strong semantic evidence. The system MUST detect
repeated groups such as:

```text
form fields
table rows
cards
menu items
radio groups
checkbox groups
buttons
list items
tabs
navigation items
```

If one member of a repeated pattern receives a high-confidence classification, the classification
MAY influence sibling candidates when their visual structure is sufficiently similar. The system
MUST NOT blindly propagate classification when visual evidence materially differs.

### Layout Grammar

The system MUST infer layout independently from individual control type. At minimum:

```text
Layout
    ::= HorizontalLayout
      | VerticalLayout
      | GridLayout
      | FlowLayout
      | AbsoluteOverlay
      | NestedLayout
```

A horizontal layout MAY be inferred when:

```text
elements share similar Y coordinates
elements have consistent horizontal gaps
elements have comparable height
```

A vertical layout MAY be inferred when:

```text
elements share similar X coordinates
elements have consistent vertical gaps
```

Grid inference MAY use:

```text
row alignment
column alignment
repeated widths
repeated heights
repeated spacing
```

### Dual Geometry Model

The generated representation MUST preserve both:

**Absolute Geometry**

```text
X
Y
Width
Height
```

and **Relational Geometry**

```text
Above
Below
LeftOf
RightOf
ContainedBy
AlignedWith
SameWidth
SameHeight
CenteredWith
Gap
Padding
Margin
```

Absolute geometry preserves source fidelity; relational geometry drives responsive HTML
generation. Absolute source geometry MUST NOT be discarded after a relational layout has been
inferred.

### Text Recognition

Text regions MUST be processed separately from geometric control detection. Text inference MAY
include:

```text
OCR
glyph detection
text-line detection
font approximation
font-size estimation
font-weight estimation
line-height estimation
letter-spacing estimation
alignment detection
```

Recognized textual content MUST NOT change the original geometry. PXR geometry remains
authoritative for:

```text
text position
available text area
visual bounds
alignment
```

If OCR confidence is insufficient, visual preservation MUST take precedence over guessed text.

### Fonts

The system MUST attempt to infer:

```text
font family
font size
font weight
font style
line height
letter spacing
text color
alignment
```

When the exact font cannot be identified, the system MUST select the nearest configurable fallback
and record that substitution. Font differences MUST be included in visual validation.

### Images and Icons

Image-like regions MUST NOT be forced into HTML controls. The system MUST distinguish:

```text
photographic image
illustration
logo
icon
glyph
decorative element
control indicator
```

Where an icon can be represented by Bootstrap Icons, SVG, CSS, or another configured icon source
without reducing fidelity, that representation MAY be used. Otherwise, the original visual region
MUST be preserved.

### State Recognition

Where a mock-up visibly represents state, the system MUST attempt to infer it, e.g.:

```text
checked checkbox
selected radio
enabled button
disabled button
active tab
selected navigation item
open accordion
focused field
error field
success field
selected dropdown value
toggle on/off
```

State inference MUST be visually grounded.

### Form Structure

Form inference MUST identify relationships such as:

```text
label → field
field → help text
field → validation error
field → validation icon
field → prefix
field → suffix
field → button
```

Generated semantics MUST retain these relationships where reliable.

### Tables and Repeated Data

The system MUST distinguish visually tabular data from arbitrary aligned regions. Evidence MAY
include:

```text
repeated rows
consistent columns
header row
borders
striping
cell alignment
shared baselines
```

When semantic confidence is sufficient, real HTML tables MUST be preferred.

### Confidence Model

Each semantic candidate MUST expose:

```text
CandidateType
ConfidenceScore
Evidence[]
CounterEvidence[]
SourceRegions[]
```

A conceptual control-confidence function MAY be:

```text
ControlConfidence =
      GeometryScore
    + BoundaryScore
    + ContentScore
    + ContextScore
    + AlignmentScore
    + RepetitionScore
    + ParentScore
```

Weights MUST be configurable. The grammar engine MUST NOT embed all recognition thresholds
directly into source code where configuration is practical.

### Data-Driven Grammar Rules

Where practical, control grammar rules MUST be externally configurable, for example:

```yaml
control: TextInput

required:
  - shape: rectangle-like

evidence:
  singleLineHeight:
    weight: 0.15

  visibleBoundary:
    weight: 0.15

  labelAbove:
    weight: 0.15

  innerText:
    weight: 0.10

  repeatedSibling:
    weight: 0.15

  alignedFormStructure:
    weight: 0.20

  expectedPadding:
    weight: 0.10

threshold:
  probable: 0.60
  confirmed: 0.80
```

The implementation MUST allow new UI control grammar rules to be introduced without modifying
unrelated inference logic.

### Unknown-Control Preservation

The grammar MUST contain an explicit `UnknownControl` or `UnknownVisualRegion` classification.

Unknown visual structures MUST be carried through the full transformation pipeline and MUST NOT be
silently deleted. Generated HTML MUST preserve their:

```text
position
size
color
shape
border
radius
internal appearance
relationship with neighboring controls
```

### Source Resolution Independence

Control grammar MUST use proportional and contextual measurements wherever possible. Rules MUST
NOT assume one fixed screenshot resolution; for example, a radio button SHOULD NOT be recognized
only because its diameter equals a hardcoded number of pixels. Recognition SHOULD consider:

```text
font size
neighboring control dimensions
page scale
local density
relative proportions
```

Absolute pixel thresholds MAY be used as secondary evidence.

## Code Generation Standards

### HTML Generation

The HTML generator MUST consume the Semantic UI Model rather than raw PXR. The semantic model MUST
contain sufficient information to produce:

```text
HTML hierarchy
Bootstrap layout
control type
control state
classes
identifiers
responsive structure
custom CSS hooks
```

The HTML generator MUST NOT independently reinterpret pixels.

### Generated HTML Semantics

When control inference confidence is sufficient, semantic HTML MUST be preferred:

```text
Text field        → <input>
Text area         → <textarea>
Button            → <button>
Radio             → <input type="radio">
Checkbox          → <input type="checkbox">
Select            → <select>
Heading           → <h1>–<h6> where appropriate
Navigation        → <nav>
Form              → <form>
Table             → <table> when structurally appropriate
```

Generic `<div>` elements MUST only be used where:

```text
no suitable semantic element exists
```

or:

```text
semantic confidence is insufficient
```

### Accessibility

Generated HTML MUST preserve accessibility wherever semantic information can be reliably inferred.
The implementation MUST support generation of:

```text
labels
for/id relationships
ARIA attributes where necessary
button semantics
form semantics
alt text placeholders
keyboard-accessible controls
focusable interactive elements
```

Accessibility MUST NOT materially change the visual appearance of the reconstructed mock-up.

### Responsive Design

The generated UI MUST use the latest stable Bootstrap version supported by the implementation
unless explicitly configured otherwise. The Bootstrap version in use is an input to the
Determinism principle (X) and MUST therefore be identifiable for every run.

Bootstrap MUST provide:

```text
responsive containers
grid
rows
columns
utilities
form semantics
spacing primitives
responsive visibility
responsive stacking
```

The system MUST infer responsive behavior from layout relationships. For example:

```text
two equal-width controls positioned horizontally
```

may generate:

```html
<div class="row">
    <div class="col-12 col-md-6">...</div>
    <div class="col-12 col-md-6">...</div>
</div>
```

The implementation MUST NOT assume that the single source mock-up completely defines behavior at
every possible viewport. Responsive behavior MUST therefore be synthesized according to
configurable policies.

### Bootstrap Shall Not Override Mock-up Fidelity

Bootstrap defaults MUST NEVER be treated as authoritative visual values. Bootstrap primarily
provides:

```text
responsive behavior
structural layout
component semantics
utility infrastructure
```

PXR-derived CSS MUST override Bootstrap whenever necessary to reproduce:

```text
colors
dimensions
spacing
border
border radius
shadow
font
alignment
position
background
opacity
```

### CSS Generation

CSS generation MUST be based on the final visual model. Generated CSS MUST support exact or
near-exact reconstruction of:

```text
width
height
minimum/maximum dimensions
margin
padding
gap
position
color
background
border
border radius
box shadow
font properties
line height
letter spacing
opacity
alignment
overflow
z-index
```

Where possible, repeated visual styles MUST be consolidated into shared CSS classes. The generator
MUST avoid unnecessary per-pixel CSS when a higher-level CSS representation produces the same
visual result.

### Absolute Positioning Policy

Absolute positioning MUST NOT be the default page-layout mechanism. The system MUST prefer:

```text
Bootstrap grid
CSS flexbox
CSS grid
normal document flow
```

Absolute positioning MAY be used for:

```text
overlays
badges
floating icons
decorative shapes
precise layered elements
cases where source geometry cannot otherwise be preserved
```

Visual fidelity determines when exceptions are justified.

### Coordinate Precision

The system MUST preserve sufficient coordinate precision to accurately reproduce source geometry.
Rounding MUST occur only when required by browser rendering or output format. Any coordinate
normalization MUST preserve relationships with original source coordinates.

### Color Preservation

Colors detected in PXR MUST be preserved without unnecessary normalization. The system MAY
consolidate visually identical colors into reusable CSS variables, e.g.:

```css
:root {
    --pxr-primary: #0d6efd;
    --pxr-border-1: #ced4da;
}
```

The original visual color values MUST remain recoverable.

### Design Token Inference

The system SHOULD identify repeated:

```text
colors
border radii
spacing
font sizes
font weights
shadows
control heights
```

and synthesize design tokens when statistically justified. Design-token inference MUST NOT change
the appearance of controls merely to create consistency that does not exist in the source.

## Validation & Quality Standards

### Closed-Loop Visual Validation

The system MUST support a closed-loop validation pipeline:

```text
Source Mock-up
    ↓
Source PXR

Generated HTML/CSS
    ↓
Browser Render
    ↓
Screenshot
    ↓
Generated PXR

Source PXR ↔ Generated PXR
    ↓
Visual Difference Analysis
```

Visual differences MUST be used to refine the generated HTML and CSS.

### Browser Rendering

- Visual validation MUST use a real browser rendering engine.
- The reference implementation SHOULD use a Chromium-compatible browser unless configured
  otherwise.
- Rendering MUST occur at the exact source viewport dimensions when validating fidelity.
- The system MUST also permit validation at additional Bootstrap breakpoint sizes.

### Visual Error Model

The implementation MUST calculate visual error. At minimum the error model SHOULD account for:

```text
color difference
position difference
dimension difference
border difference
border-radius difference
font difference
text-position difference
spacing difference
missing-region difference
unexpected-region difference
```

A conceptual measure MAY be:

```text
E =
    Wc × ColorError
  + Wp × PositionError
  + Ws × SizeError
  + Wb × BoundaryError
  + Wt × TextError
  + Wm × MissingRegionError
```

Weights MUST be configurable.

### Fidelity Score

The system MUST produce a measurable visual-fidelity score, e.g.:

```text
VisualSimilarity = 1 - NormalizedVisualError
```

A project-configurable acceptance threshold MUST determine whether the output is considered
visually acceptable. The system SHOULD support stringent targets such as:

```text
99%
99.5%
99.9%
```

where the characteristics of the source mock-up permit meaningful calculation at that level. No
arbitrary similarity percentage may be interpreted as absolute perceptual equivalence.

### Correction Engine

The validation subsystem MUST identify differences and map them back to UI properties, e.g.:

```text
region too far right
    → adjust layout or margin

control too tall
    → adjust height/padding

border wrong color
    → update border-color

text baseline incorrect
    → adjust font metrics or line-height
```

Correction logic MUST prefer adjustments to the inferred layout model over arbitrary pixel patches
where possible.

### Determinism

Given:

```text
the same source image
the same PXR converter
the same grammar rules
the same configuration
the same Bootstrap version
the same browser-rendering environment
```

the system MUST produce substantially deterministic output. Any intentionally nondeterministic
subsystem MUST expose a deterministic mode for automated testing.

### Explainability

Every inferred semantic control MUST be explainable. The implementation MUST permit inspection of
reasoning such as:

```text
Classified as TextInput

Evidence:
+ rectangular region
+ form-standard height
+ label immediately above
+ three same-width sibling inputs
+ text positioned using standard left padding

Confidence: 0.94
```

This requirement exists to support debugging of incorrect control inference.

### Testing Requirements

Every grammar rule MUST have automated tests. Tests MUST cover:

```text
positive recognition
negative recognition
ambiguous examples
white-on-white examples
different screen resolutions
different border colors
different radii
different Bootstrap-like styles
custom UI styles
```

Visual regression tests MUST compare generated browser screenshots with expected outputs.

### Golden Mock-ups

The project MUST maintain a collection of reference mock-ups. Each golden mock-up MUST include,
where possible:

```text
source image
source PXR
expected visual primitives
expected inferred controls
expected layout
expected HTML
expected rendered screenshot
expected fidelity metrics
```

Golden samples MUST include difficult cases, not only idealized Bootstrap forms.

**Curated (real) mock-ups.** Synthetic goldens, rendered from authored HTML, give exact ground truth
but share the generator's own visual vocabulary. The suite therefore MUST also contain **curated
mock-ups**: real, non-synthesised UX mock-ups supplied as an image plus its PXR, stored under
`tests/golden/curated/<name>/`.

- Each curated mock-up MUST carry an `expected.json` whose ground truth is **human-confirmed**
  (`review.status = confirmed`). Expectations drafted by a tool or an AI assistant are provisional
  until a human confirms them, and results against them MUST be reported as provisional.
- Ground-truth geometry MUST be measured from the pixel-exact PXR render, not estimated by eye.
- The suite MUST contain at least one curated mock-up before any recognition, layout or generation
  work begins. The first is `tests/golden/curated/projectmock`.
- A curated mock-up exposes real-world gaps. When it contains a UI construct the grammar does not
  cover, that gap MUST be recorded in the specification (as an addition to the control grammar or a
  deferred item) rather than silently ignored.

Curated mock-ups are consumed by automated tests from disk. Loading them into an assistant's
working context is neither required nor sufficient: correctness is asserted by the golden harness
against confirmed ground truth.

### Performance

- The implementation MUST permit processing of full desktop and mobile UX mock-ups without
  requiring per-pixel algorithms where region-based algorithms are sufficient.
- Performance optimizations MUST NOT compromise deterministic recognition or visual fidelity.
- Intermediate artifacts MAY be cached.

### Observability and Diagnostics

The system MUST provide diagnostic output for development. This SHOULD include optional overlays
showing:

```text
detected boundaries
latent boundaries
primitive IDs
containers
control classifications
confidence scores
alignment lines
layout groups
unknown regions
visual-difference regions
```

Diagnostics MUST be separable from production output.

### Human Review

The system MUST permit optional manual correction of ambiguous inference. A user MAY override:

```text
control type
container type
layout type
text
responsive behavior
confidence decision
```

Manual corrections MUST be applied at the semantic model or grammar level rather than requiring
direct modification of generated HTML whenever practical.

## Security & Dependency Constraints

### Security

- UX mock-up processing MUST NOT require execution of arbitrary embedded scripts.
- Generated HTML MUST NOT include executable JavaScript originating from untrusted image content.
- Any generated JavaScript required for Bootstrap or interactive controls MUST come from trusted
  project dependencies or controlled code generation.

### Dependency Policy

External dependencies MUST be introduced only when they materially improve:

```text
image analysis
OCR
browser rendering
HTML generation
CSS processing
Bootstrap support
testing
```

Core visual grammar MUST remain owned by the project rather than being delegated entirely to
opaque third-party image-to-code systems.

## Development Workflow & Quality Gates

### Definition of Done

A mock-up conversion is complete only when:

1. The source image has been represented as valid PXR.
2. All visually meaningful regions have been accounted for.
3. Visual primitives have been extracted.
4. Spatial relationships have been constructed.
5. Containers and controls have been inferred where sufficient evidence exists.
6. Unknown regions have been preserved.
7. A semantic UI model has been created.
8. Responsive Bootstrap-based HTML has been generated.
9. Source-specific CSS has been generated.
10. The output has been rendered in a browser.
11. The rendered output has been compared against the source.
12. Fidelity metrics have been calculated.
13. The configured acceptance threshold has been reached or unresolved differences have been
    explicitly reported.
14. No known visual element has been silently omitted.

### Non-Negotiable Rules (Consolidated)

The following rules are mandatory and are each anchored in a Core Principle:

```text
1. PXR is the visual source of truth.                                          (I)

2. No visual element may be silently omitted.                                  (II)

3. A white control on a white background must remain inferable.               (IV)

4. Control recognition must use contextual evidence, not only color or shape. (III)

5. Layout must be inferred separately from control semantics.                 (V)

6. Absolute source geometry must be preserved even when responsive
   relationships are inferred.                                                 (VI)

7. Bootstrap is the default responsive framework, not the visual source
   of truth.                                                                   (VII)

8. Generated CSS may override Bootstrap to achieve source fidelity.           (VII)

9. Unknown semantics must fall back to visually accurate generic elements.    (II)

10. Generated output must be browser-rendered and visually compared with
    the source.                                                                (IX)

11. The system must expose confidence and evidence for semantic inference.    (III)

12. The intermediate semantic model must remain independent of Bootstrap.     (VIII)

13. The implementation must support extension with new grammar rules and
    control types.                                                             (XI)

14. Visual fidelity and semantic correctness must be independently
    measurable.                                                                (III, IX)

15. The project shall be treated as a UX compiler, not merely an
    image-to-HTML converter.                                                   (X)
```

### Constitution Check Gates

Every `/speckit-plan` Constitution Check MUST evaluate, at minimum:

- **Fidelity gate** (I, VI, VII): Does the design keep PXR authoritative, preserve absolute
  geometry, and let PXR-derived CSS override framework defaults?
- **No-loss gate** (II, IV): Does every stage account for all regions, including white-on-white
  and unknown regions, with explicit background suppression?
- **Evidence gate** (III): Does every new or changed inference rule use multi-signal weighted
  evidence, configurable thresholds, and expose an explanation?
- **IR-neutrality gate** (V, VIII): Are layout and control inference separate, and do the VOM and
  Semantic UI Model remain free of Bootstrap/HTML dependencies?
- **Validation gate** (IX): Is the feature covered by browser-rendered, PXR-compared fidelity
  validation with a configured threshold?
- **Determinism gate** (X): Is output reproducible for fixed inputs, with a deterministic mode for
  any nondeterministic component?
- **Extensibility gate** (XI): Are new rules data-driven and resolution-independent, without
  modifying unrelated inference logic?
- **Testability gate** (XII): Are affected subsystems independently testable, with positive,
  negative, ambiguous and white-on-white tests plus golden mock-up coverage?
- **Security/dependency gate**: Does the change avoid untrusted executable output and justify any
  new dependency against the Dependency Policy?
- **Curated mock-up gate** (XII, § Golden Mock-ups): Does the plan make at least one curated, real
  mock-up with human-confirmed ground truth part of the acceptance tests of the earliest deliverable
  (MVP), and not only of a final polish phase?

Any gate violation MUST be recorded in the plan's Complexity Tracking table with justification and
the simpler alternative that was rejected.

### Task Prerequisite: Curated Mock-ups

Before implementation starts on any task that changes recognition (primitives, boundaries,
grammar, containers, text), layout inference or code generation:

1. At least one curated mock-up MUST be present in `tests/golden/curated/`, with its `mockup.png`,
   `source.pxr` and `expected.json`.
2. The task's tests MUST run against every curated mock-up whose expectations cover the task's
   scope (an `expected.json` item's `assertFrom` names the user story that first asserts it).
3. The task is not done until those tests pass. Before human confirmation of the ground truth, a
   pass counts only as provisional and MUST be reported that way.

If no curated mock-up is present, the task MUST NOT start; the implementer MUST ask for one.

## Governance

- **Supremacy**: This constitution supersedes all other project practices, conventions and
  guidance documents. Specs, plans, tasks and implementations MUST conform to it.
- **Precedence of values**: When requirements conflict, resolve in this order — (1) no silent loss
  of visual information, (2) visual fidelity to PXR, (3) semantic correctness, (4) responsive
  behavior, (5) maintainability of generated code — consistent with the Mission's Final Governing
  Principle.
- **Amendment procedure**: Amendments MUST be proposed via `/speckit-constitution`, documented in
  the Sync Impact Report at the top of this file, reviewed in a pull request, and accompanied by a
  migration note for any affected specs, plans, grammar rules, or golden mock-ups.
- **Versioning policy**: This constitution follows semantic versioning:
  - **MAJOR** — backward-incompatible removal or redefinition of a principle or Non-Negotiable
    Rule.
  - **MINOR** — a new principle or section, or materially expanded guidance.
  - **PATCH** — clarifications, wording, typo fixes, and non-semantic refinements.
- **Compliance review**: Every plan MUST pass the Constitution Check Gates before Phase 0 research
  and again after Phase 1 design. Every pull request review MUST verify compliance with the Core
  Principles; unjustified complexity or unrecorded gate violations MUST block merge.
- **Non-negotiable principles** (marked NON-NEGOTIABLE) MUST NOT be waived through Complexity
  Tracking; they can change only through a MAJOR amendment.

**Version**: 1.1.0 | **Ratified**: 2026-10-05 | **Last Amended**: 2026-10-05
