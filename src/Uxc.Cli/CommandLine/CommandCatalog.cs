using System.Globalization;

namespace Uxc.Cli.CommandLine;

/// <summary>Every <c>uxc</c> command and option of contracts/cli.md §1–§7, with the documented defaults and value checks.</summary>
public static class CommandCatalog
{
    private static string? Number(string v, double min, double max, bool minExclusive = false)
    {
        if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) || !double.IsFinite(d))
        {
            return "a number, for example 0.99";
        }

        bool tooLow = minExclusive ? d <= min : d < min;
        return tooLow || d > max ? string.Create(CultureInfo.InvariantCulture, $"a number in {(minExclusive ? "(" : "[")}{min}, {max}]") : null;
    }

    private static string? Integer(string v, int min) =>
        int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= min
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"a whole number ≥ {min}");

    private static Func<string, string?> OneOf(params string[] choices) => v => choices.Contains(v, StringComparer.Ordinal) ? null : $"one of {string.Join(", ", choices)}";

    private static string? Point(string v)
    {
        string[] parts = v.Split(',');
        return parts.Length == 2 && parts.All(p => int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            ? null
            : "a point x,y in source pixels, for example 120,48";
    }

    // Shared options.
    private static readonly OptionSpec Out = new("out", OptionKind.Value, "Output directory", Required: true);
    private static readonly OptionSpec Scale = new("scale", OptionKind.Value, "Device scale factor of the mock-up", Default: "1", Validate: v => Number(v, 0, 8, minExclusive: true));
    private static readonly OptionSpec Config = new("config", OptionKind.Value, "Processing configuration (run-artifacts.md §6)");
    private static readonly OptionSpec Rules = new("rules", OptionKind.Repeatable, "Additional rule directory; later directories override the same id with a warning");
    private static readonly OptionSpec Overrides = new("overrides", OptionKind.Value, "Manual overrides (overrides.md)");
    private static readonly OptionSpec Threshold = new("threshold", OptionKind.Value, "Fidelity acceptance threshold", Default: "0.99", Validate: v => Number(v, 0, 1));
    private static readonly OptionSpec NoCorrect = new("no-correct", OptionKind.Flag, "Disable the correction loop");
    private static readonly OptionSpec MaxIterations = new("max-iterations", OptionKind.Value, "Correction bound", Default: "5", Validate: v => Integer(v, 0));
    private static readonly OptionSpec Breakpoints = new("breakpoints", OptionKind.List, "Extra breakpoints rendered for regression checks", Validate: v => OneOf("xs", "sm", "md", "lg", "xl", "xxl")(v));
    private static readonly OptionSpec Interactive = new("interactive", OptionKind.Flag, "Include vendored Bootstrap JS when the model needs it");
    private static readonly OptionSpec Diagnostics = new("diagnostics", OptionKind.Flag, "Write diagnostic overlays");
    private static readonly OptionSpec Force = new("force", OptionKind.Flag, "Replace an existing output directory atomically");

    /// <summary>The catalogue.</summary>
    public static IReadOnlyList<CommandSpec> All { get; } =
    [
        new(["generate"], "Generate HTML/CSS, artefacts and a validation report from a mock-up",
            [new("input")],
            [
                Out, Scale, Config, Rules, Overrides, Threshold,
                new("no-validate", OptionKind.Flag, "Skip browser validation; the run can never be accepted and exits 1"),
                NoCorrect, MaxIterations, Breakpoints, Interactive,
                new("ocr", OptionKind.Value, "Text recognizer", Default: "tesseract", Validate: OneOf("tesseract", "none")),
                Diagnostics,
                new("minify", OptionKind.Flag, "Omit source-map comments and HTML whitespace"),
                new("internals", OptionKind.Flag, "Also write the analysis artefacts (needed by validate, regenerate and explain)"),
                new("deterministic", OptionKind.Flag, "Deterministic mode for every component (--no-deterministic permits parallel stages)", Default: "true", Negatable: true),
                Force,
            ]),
        new(["analyze"], "Stop after the Semantic UI Model and write artefacts only",
            [new("input")], [Out, Scale, Config, Rules, Overrides, Diagnostics, Force]),
        new(["regenerate"], "Regenerate HTML/CSS from a run's serialized Semantic UI Model",
            [new("run-dir")], [Overrides, Interactive]),
        new(["validate"], "Render existing output, compare, optionally correct, and rewrite the validation report",
            [new("run-dir")],
            [Threshold, Breakpoints, NoCorrect, MaxIterations, new("accept-drift", OptionKind.Flag, "Proceed despite environment drift and record it")]),
        new(["explain"], "Explain one element's classification",
            [new("run-dir")],
            [
                new("element", OptionKind.Value, "An element id (px:, vom: or sem:)"),
                new("at", OptionKind.Value, "A point x,y in source pixels", Validate: Point),
                new("all-candidates", OptionKind.Flag, "List every competing candidate"),
            ],
            c => c.Has("element") == c.Has("at") ? "needs exactly one of --element and --at" : null),
        new(["rules", "list"], "List the effective rules", [], [Rules]),
        new(["rules", "validate"], "Validate rule files against the schema and the feature registry",
            [new("path", Variadic: true)], []),
        new(["golden", "run"], "Generate every golden and compare with its expectations",
            [new("suite-dir", Required: false)],
            [new("filter", OptionKind.Value, "Only goldens matching this glob"), new("twice", OptionKind.Flag, "Run twice and compare artefact hashes")]),
        new(["golden", "render"], "Render a synthetic golden fixture to PNG with the pinned browser",
            [new("fixture.html")],
            [new("out", OptionKind.Value, "Output PNG", Required: true), new("scale", OptionKind.Value, "Device scale factor", Default: "1", Validate: v => Number(v, 0, 8, minExclusive: true))]),
    ];
}
