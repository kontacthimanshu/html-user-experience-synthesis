namespace Uxc.Core.Configuration;

/// <summary>
/// Processing configuration (<c>uxc --config</c>). Every property defaults to the value in
/// contracts/run-artifacts.md §6, so a config file only needs the keys it changes.
/// </summary>
/// <remarks>
/// Each section is a record with <c>init</c> properties. A partial section in a file overrides only the
/// keys it names; omitted keys keep their defaults. Values are range-checked by
/// <see cref="UxcConfigLoader"/>, which also refuses unknown keys.
/// </remarks>
public sealed record UxcConfig
{
    /// <summary>The only schema id this version accepts.</summary>
    public const string SchemaId = "uxc/config@1";

    /// <summary>The built-in defaults (contracts/run-artifacts.md §6).</summary>
    public static UxcConfig Default { get; } = new();

    /// <summary>Schema id; must be <see cref="SchemaId"/>.</summary>
    public string Schema { get; init; } = SchemaId;

    /// <summary>Tolerant segmentation (research R-005, R-015).</summary>
    public SegmentationConfig Segmentation { get; init; } = new();

    /// <summary>Grammar engine behaviour (research R-007).</summary>
    public GrammarConfig Grammar { get; init; } = new();

    /// <summary>Latent-boundary inference (research R-006).</summary>
    public LatentBoundariesConfig LatentBoundaries { get; init; } = new();

    /// <summary>Responsive policy (research R-013).</summary>
    public ResponsiveConfig Responsive { get; init; } = new();

    /// <summary>Visual validation and the error model (research R-011).</summary>
    public ValidationConfig Validation { get; init; } = new();

    /// <summary>Bounded correction loop (research R-012).</summary>
    public CorrectionConfig Correction { get; init; } = new();

    /// <summary>Bundled fallback fonts (research R-009).</summary>
    public FontsConfig Fonts { get; init; } = new();

    /// <summary>Text recognition (research R-009).</summary>
    public OcrConfig Ocr { get; init; } = new();

    /// <summary>Generated output (research R-010, R-016).</summary>
    public OutputConfig Output { get; init; } = new();

    /// <summary>Input limits.</summary>
    public LimitsConfig Limits { get; init; } = new();
}

/// <summary>Segmentation settings.</summary>
public sealed record SegmentationConfig
{
    /// <summary>Pixels within this CIEDE2000 distance join one region. Must be ≥ 0.</summary>
    public double DeltaE00Tolerance { get; init; } = 2.0;

    /// <summary>Regions smaller than this (pixels at scale 1) are merged into a neighbour. Must be ≥ 1.</summary>
    public int MinRegionArea { get; init; } = 4;

    /// <summary>Contrast to the parent at or above which a small region still counts as meaningful. Must be ≥ 0.</summary>
    public double MeaningfulContrastDeltaE { get; init; } = 3.0;
}

/// <summary>Grammar engine settings.</summary>
public sealed record GrammarConfig
{
    /// <summary>Emit specialised HTML for Probable (not only Confirmed) classifications.</summary>
    public bool EmitProbable { get; init; }

    /// <summary>Score gap within which the top two candidates are Ambiguous. Must be in [0, 0.5].</summary>
    public double AmbiguityMargin { get; init; } = 0.05;
}

/// <summary>Latent-boundary settings.</summary>
public sealed record LatentBoundariesConfig
{
    /// <summary>Whether the latent-boundary pass runs.</summary>
    public bool Enabled { get; init; } = true;
}

/// <summary>Responsive policy settings.</summary>
public sealed record ResponsiveConfig
{
    /// <summary>Breakpoint below which horizontal groups stack: one of sm, md, lg, xl, xxl.</summary>
    public string StackBelow { get; init; } = "md";

    /// <summary>Breakpoint widths in CSS pixels; must be positive and strictly increasing.</summary>
    public Breakpoints Breakpoints { get; init; } = new();
}

/// <summary>Bootstrap-style breakpoint widths in CSS pixels.</summary>
public sealed record Breakpoints
{
    /// <summary>Creates the default breakpoints (Bootstrap 5.3).</summary>
    public Breakpoints()
    {
    }

    /// <summary>Creates explicit breakpoints.</summary>
    public Breakpoints(int sm, int md, int lg, int xl, int xxl) => (Sm, Md, Lg, Xl, Xxl) = (sm, md, lg, xl, xxl);

    /// <summary>Small.</summary>
    public int Sm { get; init; } = 576;

    /// <summary>Medium.</summary>
    public int Md { get; init; } = 768;

    /// <summary>Large.</summary>
    public int Lg { get; init; } = 992;

    /// <summary>Extra large.</summary>
    public int Xl { get; init; } = 1200;

    /// <summary>Extra extra large.</summary>
    public int Xxl { get; init; } = 1400;
}

/// <summary>Validation settings.</summary>
public sealed record ValidationConfig
{
    /// <summary>Visual-similarity acceptance threshold. Must be in (0, 1].</summary>
    public double Threshold { get; init; } = 0.99;

    /// <summary>Per-pixel CIEDE2000 differences below this are treated as anti-aliasing. Must be ≥ 0.</summary>
    public double AaFloorDeltaE { get; init; } = 1.0;

    /// <summary>Error-component weights. Each must be ≥ 0 and at least one must be positive.</summary>
    public ErrorWeights Weights { get; init; } = new();

    /// <summary>
    /// The largest glyph-mask error (1 − the error model's glyph agreement with a pixel of slack; ink-aligned) a text-effect verification cell may show against its source
    /// crop for its effects to count as reproducible in CSS (FR-214, tasks.md T189); above it the region is raster-preserved.
    /// Must be in (0, 1].
    /// </summary>
    public double TextEffectMaxError { get; init; } = 0.25;
}

/// <summary>Weights of the visual error components (research R-011).</summary>
public sealed record ErrorWeights
{
    /// <summary>Creates the default weights.</summary>
    public ErrorWeights()
    {
    }

    /// <summary>Creates explicit weights.</summary>
    public ErrorWeights(double color, double position, double size, double boundary, double text, double missingRegion, double unexpectedRegion) =>
        (Color, Position, Size, Boundary, Text, MissingRegion, UnexpectedRegion) = (color, position, size, boundary, text, missingRegion, unexpectedRegion);

    /// <summary>Colour error weight.</summary>
    public double Color { get; init; } = 0.30;

    /// <summary>Position error weight.</summary>
    public double Position { get; init; } = 0.15;

    /// <summary>Size error weight.</summary>
    public double Size { get; init; } = 0.15;

    /// <summary>Boundary error weight.</summary>
    public double Boundary { get; init; } = 0.10;

    /// <summary>Text error weight.</summary>
    public double Text { get; init; } = 0.10;

    /// <summary>Missing-region error weight.</summary>
    public double MissingRegion { get; init; } = 0.15;

    /// <summary>Unexpected-region error weight.</summary>
    public double UnexpectedRegion { get; init; } = 0.05;

    /// <summary>All weights in a fixed order, for validation and normalisation.</summary>
    public IEnumerable<(string Name, double Value)> All =>
    [
        ("color", Color), ("position", Position), ("size", Size), ("boundary", Boundary),
        ("text", Text), ("missingRegion", MissingRegion), ("unexpectedRegion", UnexpectedRegion),
    ];
}

/// <summary>Correction loop settings.</summary>
public sealed record CorrectionConfig
{
    /// <summary>Maximum correction iterations. Must be ≥ 0 (0 disables correction).</summary>
    public int MaxIterations { get; init; } = 5;

    /// <summary>Stop when an iteration improves similarity by less than this. Must be ≥ 0.</summary>
    public double MinImprovement { get; init; } = 0.001;
}

/// <summary>Font settings.</summary>
public sealed record FontsConfig
{
    /// <summary>
    /// Bundled fallback families, in preference order. Must not be empty. Arimo (Arial's metrics) comes last: at UI sizes the
    /// measured evidence barely tells it from Inter, so it is chosen where a page's lines together favour it.
    /// </summary>
    public IReadOnlyList<string> Fallbacks { get; init; } = ["Inter", "Roboto", "Source Serif 4", "JetBrains Mono", "Arimo"];

    /// <summary>
    /// Installed (system) font families tried, by name, on text no bundled face identifies: the font verification renders
    /// them in the pinned browser where they are installed, and names one first in the CSS when it matches (the bundled best
    /// as its fallback). Families not installed on the machine are reported, never required. May be empty. Names: letters,
    /// digits, spaces and hyphens.
    /// </summary>
    public IReadOnlyList<string> SystemFaces { get; init; } =
        ["Arial", "Helvetica", "Helvetica Neue", "Segoe UI", "Verdana", "Tahoma", "Trebuchet MS", "Calibri", "Georgia", "Times New Roman",
         "Cambria", "Courier New", "Consolas"];

    /// <inheritdoc />
    public bool Equals(FontsConfig? other) =>
        other is not null && Fallbacks.SequenceEqual(other.Fallbacks, StringComparer.Ordinal) && SystemFaces.SequenceEqual(other.SystemFaces, StringComparer.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        HashCode hash = default;
        foreach (string family in Fallbacks.Concat(SystemFaces))
        {
            hash.Add(family, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }
}

/// <summary>Text recognition settings.</summary>
public sealed record OcrConfig
{
    /// <summary><c>tesseract</c> (default) or <c>none</c>.</summary>
    public string Engine { get; init; } = "tesseract";

    /// <summary>Minimum line confidence for recognised text to be emitted as text. Must be in (0, 1].</summary>
    public double LineAcceptance { get; init; } = 0.80;

    /// <summary>Path of the pinned traineddata file. Must not be empty.</summary>
    public string Traineddata { get; init; } = "tools/tessdata/eng.traineddata";
}

/// <summary>Output settings.</summary>
public sealed record OutputConfig
{
    /// <summary>Warn when raster-preserved area exceeds this share of the page. Must be in [0, 1].</summary>
    public double RasterFallbackWarnRatio { get; init; } = 0.25;

    /// <summary>Include vendored Bootstrap JavaScript when the model needs it.</summary>
    public bool Interactive { get; init; }
}

/// <summary>Input limits.</summary>
public sealed record LimitsConfig
{
    /// <summary>Maximum image width or height in pixels, checked before allocation. Must be ≥ 1.</summary>
    public int MaxDimension { get; init; } = 4096;
}
