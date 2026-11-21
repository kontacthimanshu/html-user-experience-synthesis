using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uxc.Cli;
using Uxc.Core.Inference;
using Uxc.Generation.Css;
using Uxc.Golden.Tests.Harness;
using Uxc.Rendering.Cdp;
using Uxc.Semantic.Model;
using Uxc.Testing;

namespace Uxc.Golden.Tests;

// US7 acceptance tests (tasks.md T130; spec User Story 7 "Generate Semantic Bootstrap-Based HTML", scenarios 1–6) on the T129
// goldens responsive-two-column and custom-designed-form, read back from the published output and, for scenarios 4 and 5,
// from the output rendered in the pinned browser (served over loopback, so Bootstrap loads with its integrity checked):
// at 600 px the two equal fields stack with no horizontal overflow; the computed style of each custom-designed control is
// its PXR style, not Bootstrap's default.
//
// Written first, per the tasks.md conventions: what fails names a gap in recognition or generation. They carry the trait
// Story=US7; run the rest with --filter "Story!=US1&Story!=US2&Story!=US3&Story!=US4&Story!=US5&Story!=US6&Story!=US7".
[Trait("Story", "US7")]
[Collection(Goldens.PinnedBrowserCollection.Name)]
public sealed partial class US7_GenerationTests
{
    private const string Responsive = "responsive-two-column";

    private const string Custom = "custom-designed-form";

    private static readonly string Synthetic = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic");

    private sealed record Compilation(int Exit, string Stderr, string OutDirectory, GoldenExpectation Expectation)
    {
        private readonly Lazy<CompiledRun> _run = new(() => CompiledRun.Load(OutDirectory));

        public CompiledRun Run => _run.Value;

        public string Index => Path.Combine(OutDirectory, "index.html");

        public override string ToString() => $"exit {Exit}; stderr: {Stderr.Trim()}";
    }

    private static readonly ConcurrentDictionary<string, Lazy<Task<Compilation>>> Compiled = new(StringComparer.Ordinal);

    private static readonly Lazy<string> RunRoot = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "uxc-us7-e2e");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        return root;
    });

    private static async Task<Compilation> Compile(string golden)
    {
        Compilation c = await Compiled.GetOrAdd(golden, g => new(async () =>
        {
            string output = Path.Combine(RunRoot.Value, g + "-" + Guid.NewGuid().ToString("N"));
            StringWriter stdout = new(), stderr = new();
            int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Path.Combine(Synthetic, g, "mockup.png"), "--out", output, "--json"], stdout, stderr);
            return new Compilation(exit, stderr.ToString(), output, GoldenExpectation.Load(Path.Combine(Synthetic, g)));
        })).Value;
        Assert.True(c.Exit is 0 or 1, c.ToString());
        return c;
    }

    // The semantic control matched to expected item `id` (IoU ≥ 0.7), required to have the expected type.
    private static SemanticControl Control(Compilation c, string id)
    {
        ItemMatch m = ExpectationMatcher.MatchControls(c.Expectation, c.Run.Output.Controls, UserStory.All).Matches.Single(x => x.ExpectedId == id);
        Assert.True(m.Actual is not null, $"{id} ({m.ExpectedType} at {m.ExpectedBox}) was not produced as any control");
        Assert.True(m.TypeCorrect, $"{id}: expected {m.ExpectedType}, got {m.Actual!.Type}");
        return c.Run.ControlOf[m.Actual!];
    }

    // The generated element's per-element class.
    private static string ClassOf(SemanticControl control) => StyleNames.ClassOf(control.Type.ToString(), control.Id);

    // ---- scenarios 1–3: native elements ---------------------------------------------------------------------------------

    public static TheoryData<string, string, string> NativeElements => new()
    {
        { Responsive, "first", "input" },
        { Responsive, "last", "input" },
        { Custom, "name", "input" },
        { Custom, "craft", "input" },
        { Responsive, "message", "textarea" },
        { Responsive, "send", "button" },
        { Custom, "join", "button" },
    };

    [Theory]
    [MemberData(nameof(NativeElements))]
    public async Task A_confirmed_control_is_its_native_element_not_a_generic_div(string golden, string id, string tag)
    {
        Compilation c = await Compile(golden);
        SemanticControl control = Control(c, id);
        string html = await File.ReadAllTextAsync(c.Index);

        Assert.Equal(ConfidenceState.Confirmed, control.Confidence.State);
        Assert.Matches($"<{tag}\\b[^>]*\\b{Regex.Escape(ClassOf(control))}\\b", html);
        Assert.DoesNotMatch($"<div\\b[^>]*pxr-visual-region[^>]*\\b{Regex.Escape(ClassOf(control))}\\b", html);
    }

    // ---- scenario 4: responsive columns ---------------------------------------------------------------------------------

    [Fact]
    public async Task Two_equal_side_by_side_fields_are_twelve_column_halves()
    {
        Compilation c = await Compile(Responsive);
        string html = await File.ReadAllTextAsync(c.Index);

        foreach (string id in new[] { "first", "last" })
        {
            string cls = ClassOf(Control(c, id));
            Assert.True(ColumnOf(html, cls) == "col-12 col-md-6", $"{id} ({cls}) is not inside a col-12 col-md-6 column");
        }
    }

    // The column classes of the nearest col-* wrapper opening before the element's class.
    private static string? ColumnOf(string html, string cls)
    {
        int at = html.IndexOf(cls, StringComparison.Ordinal);
        return at < 0 ? null : Column().Matches(html[..at]).LastOrDefault()?.Groups["cls"].Value;
    }

    [GeneratedRegex("class=\"(?<cls>col-12 col-[a-z]+-\\d+)\"")]
    private static partial Regex Column();

    [Theory]
    [InlineData(1280, false)]
    [InlineData(600, true)]
    public async Task At_600_px_the_two_fields_stack_without_horizontal_overflow(int width, bool stacked)
    {
        Compilation c = await Compile(Responsive);
        string first = StyleNames.IdOf(Control(c, "first").Id), last = StyleNames.IdOf(Control(c, "last").Id);
        await using CdpBrowser browser = await CdpBrowser.LaunchAsync();
        await browser.SetViewportAsync(width, 800);
        await browser.NavigateAsync(c.Index);

        JsonElement r = await browser.EvaluateAsync(
            $"(() => {{ const a = document.getElementById('{first}').getBoundingClientRect(), b = document.getElementById('{last}').getBoundingClientRect();" +
            " return { aTop: a.top, aBottom: a.bottom, bTop: b.top, aRight: a.right, bRight: b.right, scroll: document.documentElement.scrollWidth, client: document.documentElement.clientWidth }; })()");
        double aTop = r.GetProperty("aTop").GetDouble(), aBottom = r.GetProperty("aBottom").GetDouble(), bTop = r.GetProperty("bTop").GetDouble();

        if (stacked)
        {
            Assert.True(bTop >= aBottom, $"at {width} px Last name (top {bTop}) is not below First name (bottom {aBottom})");
            Assert.True(r.GetProperty("scroll").GetDouble() <= r.GetProperty("client").GetDouble(), $"horizontal overflow at {width} px: {r}");
            Assert.True(r.GetProperty("aRight").GetDouble() <= width && r.GetProperty("bRight").GetDouble() <= width, $"a field overflows the {width} px viewport: {r}");
        }
        else
        {
            Assert.True(Math.Abs(bTop - aTop) <= 1, $"at {width} px the fields are not side by side: {r}");
        }
    }

    // ---- scenario 5: PXR CSS over Bootstrap's defaults ------------------------------------------------------------------

    public static TheoryData<string> StyledControls => ["name", "craft", "join"];

    [Theory]
    [MemberData(nameof(StyledControls))]
    public async Task The_rendered_style_is_the_pxr_style_not_bootstraps_default(string id)
    {
        Compilation c = await Compile(Custom);
        SemanticControl control = Control(c, id);
        JsonElement style = c.Expectation.Controls.Single(x => x.Id == id).Extra["style"];
        await using CdpBrowser browser = await CdpBrowser.LaunchAsync();
        await browser.SetViewportAsync(1280, 800);
        await browser.NavigateAsync(c.Index);

        JsonElement s = await browser.EvaluateAsync(
            $"(() => {{ const s = getComputedStyle(document.querySelector('.{ClassOf(control)}'));" +
            " return { fill: s.backgroundColor, border: s.borderTopColor, width: s.borderTopWidth, radius: s.borderTopLeftRadius }; })()");

        Assert.Equal(Rgb(style.GetProperty("fill").GetString()!), s.GetProperty("fill").GetString());
        int borderWidth = style.GetProperty("borderWidth").GetInt32();
        Assert.Equal(borderWidth, Px(s.GetProperty("width").GetString()!), 0.5);
        if (borderWidth > 0)
        {
            Assert.Equal(Rgb(style.GetProperty("border").GetString()!), s.GetProperty("border").GetString());
        }

        Assert.Equal(style.GetProperty("radius").GetInt32(), Px(s.GetProperty("radius").GetString()!), 1.0);
    }

    // "#c97b3a" → "rgb(201, 123, 58)", as getComputedStyle writes an opaque colour.
    private static string Rgb(string hex) => string.Create(CultureInfo.InvariantCulture,
        $"rgb({Convert.ToInt32(hex[1..3], 16)}, {Convert.ToInt32(hex[3..5], 16)}, {Convert.ToInt32(hex[5..7], 16)})");

    private static double Px(string css) => double.Parse(css.Replace("px", string.Empty, StringComparison.Ordinal), CultureInfo.InvariantCulture);

    // ---- scenario 6: generic elements with accessibility metadata ---------------------------------------------------------

    [Theory]
    [InlineData(Responsive)]
    [InlineData(Custom)]
    public async Task What_has_no_native_element_is_generic_with_its_metadata_and_nothing_runs(string golden)
    {
        Compilation c = await Compile(golden);
        string html = await File.ReadAllTextAsync(c.Index);

        // The page is the main landmark; generic regions take no role or tab stop (no false affordances, §5).
        Assert.Matches("<main\\b", html);
        Assert.DoesNotMatch("<div\\b[^>]*pxr-visual-region[^>]*\\b(role|tabindex)=", html);

        // Every label linked to a field is a <label for> naming a generated field (FR-104), and no script runs by default.
        foreach (Match label in LabelFor().Matches(html))
        {
            Assert.Contains($"id=\"{label.Groups["id"].Value}\"", html, StringComparison.Ordinal);
        }

        Assert.NotEmpty(LabelFor().Matches(html));
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(Responsive, "label-first")]
    [InlineData(Responsive, "label-last")]
    [InlineData(Responsive, "label-message")]
    [InlineData(Custom, "label-name")]
    [InlineData(Custom, "label-craft")]
    public async Task Each_label_names_its_field(string golden, string labelId)
    {
        Compilation c = await Compile(golden);
        string target = c.Expectation.Controls.Single(x => x.Id == labelId).Extra["labelFor"].GetString()!;
        string field = StyleNames.IdOf(Control(c, target).Id);
        string html = await File.ReadAllTextAsync(c.Index);

        Assert.Contains($"<label for=\"{field}\"", html, StringComparison.Ordinal);
    }

    [GeneratedRegex("<label for=\"(?<id>[^\"]+)\"")]
    private static partial Regex LabelFor();
}
