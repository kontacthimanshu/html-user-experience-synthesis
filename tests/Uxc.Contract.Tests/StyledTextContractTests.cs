using System.Text.Json;
using System.Text.RegularExpressions;
using Uxc.Cli;
using Uxc.Generation.Css;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;
using Uxc.Testing;
using Uxc.Text.Effects;

namespace Uxc.Contract.Tests;

// Styled-text semantics on EVERY golden (tasks.md T184; spec US15, FR-210–FR-217, SC-026, SC-027): every <label> names a form
// control; no element of a non-interactive type carries tabindex, href or a button/link/tab role; every DecorativeText element
// is aria-hidden; and every text effect the model records (FR-214) is written in uxc.css for its element or listed as a raster
// fallback in the run's report. Every synthetic golden and the curated projectmock, compiled through the CLI without validation
// (the effect fallbacks the generator decides are reported either way).
public sealed partial class GeneratedOutputContractTests
{
    public static TheoryData<string> EveryGolden()
    {
        TheoryData<string> data = [];
        foreach (string dir in Directory.EnumerateDirectories(Synthetic).Where(d => File.Exists(Path.Combine(d, "mockup.png"))).Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileName(dir));
        }

        data.Add("projectmock");
        return data;
    }

    // A synthetic golden through the shared cache; the curated projectmock through its own.
    private static async Task<Output> CompileAny(string golden) => golden == "projectmock" ? await Curated.Value : await Compile(golden);

    private static readonly Lazy<Task<Output>> Curated = new(async () =>
    {
        string output = Path.Combine(RunRoot.Value, "projectmock-" + Guid.NewGuid().ToString("N"));
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(
            ["generate", "--internals", Path.Combine(TestPaths.Curated("projectmock"), "mockup.png"), "--out", output, "--no-validate"], stdout, stderr);
        Assert.True(exit is 0 or 1, $"projectmock: exit {exit}: {stderr}");
        return new Output(output, await File.ReadAllTextAsync(Path.Combine(output, "index.html")), await File.ReadAllTextAsync(Path.Combine(output, "styles", "uxc.css")),
            ArtifactSerializer.ReadFile(Artifacts.SemanticModel, Path.Combine(output, "artifacts")).Payload);
    });

    private static readonly HashSet<string> FormControls = new(StringComparer.Ordinal) { "input", "select", "textarea", "button", "output", "meter", "progress" };

    // The generated element of a semantic control: the tag carrying its per-element class, if it was emitted as an element.
    private static Tag? ElementOf(Output o, SemanticControl control)
    {
        string cls = StyleNames.ClassOf(control.Type.ToString(), control.Id);
        return o.Tags.FirstOrDefault(t => t.Classes.Contains(cls));
    }

    // The declarations uxc.css writes for a class (every rule whose selector names it).
    private static string RulesFor(Output o, string cls) => string.Join(";", Regex.Matches(o.Css, @"(?<sel>[^{}]+)\{(?<body>[^{}]*)\}")
        .Where(m => Regex.IsMatch(m.Groups["sel"].Value, $"\\.{Regex.Escape(cls)}(?![a-z0-9-])")).Select(m => m.Groups["body"].Value));

    [Theory]
    [MemberData(nameof(EveryGolden))]
    public async Task Every_label_names_a_form_control(string golden)
    {
        Output o = await CompileAny(golden);
        Dictionary<string, string> ids = o.Tags.Where(t => t["id"] is not null).GroupBy(t => t["id"]!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.Ordinal);

        string[] orphans = [.. o.Tags.Where(t => t.Name == "label")
            .Where(t => t["for"] is not string target || !ids.TryGetValue(target, out string? name) || !FormControls.Contains(name))
            .Select(t => $"<label for=\"{t["for"]}\">")];
        Assert.True(orphans.Length == 0, $"{golden}: labels without a form control (FR-215, SC-026): {string.Join(", ", orphans)}");
    }

    [Theory]
    [MemberData(nameof(EveryGolden))]
    public async Task No_non_interactive_element_has_interactive_semantics(string golden)
    {
        Output o = await CompileAny(golden);
        List<string> violations = [];
        foreach (SemanticControl control in o.Model.Controls.Where(c => !c.Interactive))
        {
            if (ElementOf(o, control) is not Tag tag)
            {
                continue;
            }

            string? role = tag["role"];
            if (tag.Has("tabindex") || tag.Has("href") || role is "button" or "link" or "tab" || tag.Name is "button" or "a")
            {
                violations.Add($"{control.Id} {control.Type}: <{tag.Name}{(tag.Has("tabindex") ? " tabindex" : string.Empty)}{(tag.Has("href") ? " href" : string.Empty)}{(role is null ? string.Empty : $" role=\"{role}\"")}>");
            }
        }

        Assert.True(violations.Count == 0, $"{golden}: non-interactive elements with interactive semantics (FR-210, SC-026): {string.Join("; ", violations)}");
    }

    [Theory]
    [MemberData(nameof(EveryGolden))]
    public async Task Every_decorative_text_is_hidden_from_assistive_technology(string golden)
    {
        Output o = await CompileAny(golden);
        string[] exposed = [.. o.Model.Controls.Where(c => c.Type == ControlType.DecorativeText)
            .Where(c => ElementOf(o, c) is not Tag tag || tag["aria-hidden"] != "true")
            .Select(c => $"{c.Id} ({ElementOf(o, c)?.Name ?? "not emitted"})")];
        Assert.True(exposed.Length == 0, $"{golden}: decorative text not aria-hidden (FR-216, SC-027): {string.Join(", ", exposed)}");
    }

    // Each FR-214 effect recorded on a control, with the CSS that reproduces it (null: reproduced by the recognised characters
    // themselves, FR-217).
    private static IEnumerable<(string Effect, string? Css)> EffectsOf(TextEffectSet e)
    {
        if (e.Uppercase is not null)
        {
            yield return ("uppercase", null);
        }

        if (e.Decoration is { } d)
        {
            foreach ((bool on, string line) in new[] { (d.Underline, "underline"), (d.LineThrough, "line-through"), (d.Overline, "overline") })
            {
                if (on)
                {
                    yield return (line, line);
                }
            }
        }

        if (e.Shadows.Count > 0)
        {
            yield return ("shadow", "text-shadow");
        }

        if (e.Stroke is not null)
        {
            yield return ("stroke", "-webkit-text-stroke");
        }

        if (e.GradientFill is not null)
        {
            yield return ("gradientFill", "background-clip: text");
        }

        if (e.Rotation is not null)
        {
            yield return ("rotation", "rotate(");
        }

        if (e.WritingMode is not null)
        {
            yield return ("writingMode", "writing-mode");
        }
    }

    [Theory]
    [MemberData(nameof(EveryGolden))]
    public async Task Every_text_effect_is_in_the_css_or_reported_as_a_raster_fallback(string golden)
    {
        Output o = await CompileAny(golden);
        using JsonDocument report = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(o.Directory, "artifacts", "validation-report.json")));
        HashSet<(string Id, string Effect)> fallbacks = [.. report.RootElement.GetProperty("payload").GetProperty("textEffectFallbacks").EnumerateArray()
            .Select(f => (f.GetProperty("semanticId").GetString()!, f.GetProperty("effect").GetString()!))];

        List<string> missing = [];
        foreach (SemanticControl control in o.Model.Controls)
        {
            string css = RulesFor(o, StyleNames.ClassOf(control.Type.ToString(), control.Id));
            foreach ((string effect, string? property) in EffectsOf(control.TextEffects))
            {
                bool reproduced = property is null || css.Contains(property, StringComparison.Ordinal);
                bool reported = fallbacks.Contains((control.Id.ToString(), effect)) || fallbacks.Any(f => f.Id == control.Id.ToString());
                if (!reproduced && !reported)
                {
                    missing.Add($"{control.Id} {control.Type}: {effect}");
                }
            }
        }

        Assert.True(missing.Count == 0, $"{golden}: text effects neither in uxc.css nor reported as raster fallbacks (FR-214, SC-027): {string.Join("; ", missing)}");
    }
}
