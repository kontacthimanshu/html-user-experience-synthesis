using System.Collections.Concurrent;
using System.Text.Json;
using Uxc.Cli;
using Uxc.Core.Inference;
using Uxc.Generation.Css;
using Uxc.Golden.Tests.Harness;
using Uxc.Rendering.Cdp;
using Uxc.Semantic.Model;
using Uxc.Testing;

namespace Uxc.Golden.Tests;

// Keyboard accessibility (tasks.md T133; SC-021, FR-137) on responsive-two-column, controls-gallery and form-card: the
// generated page is rendered in the pinned browser (over loopback, Bootstrap loaded), Tab is pressed repeatedly
// (Input.dispatchKeyEvent) and document.activeElement read after each press (Runtime.evaluate). Every Confirmed interactive
// control (input, textarea, select, button, link, checkbox, radio, range) is reached exactly once, in DOM order, and no
// generic pxr-visual-region ever takes focus. Disabled controls are not tab stops and are left out.
//
// Story=US7; run the rest with --filter "Story!=US1&…&Story!=US7&Story!=US14".
[Trait("Story", "US7")]
[Collection(Uxc.Golden.Tests.Goldens.PinnedBrowserCollection.Name)]
public sealed class US7_KeyboardTests
{
    private static readonly string Synthetic = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic");

    private static readonly ConcurrentDictionary<string, Lazy<Task<(string Output, SemanticUiModel Model)>>> Compiled = new(StringComparer.Ordinal);

    // The interactive control types and the element that takes focus: the field itself (its id), or the button or link.
    private static readonly HashSet<ControlType> ById =
    [
        ControlType.TextInput, ControlType.PasswordInput, ControlType.NumericInput, ControlType.SearchInput, ControlType.TextArea,
        ControlType.Select, ControlType.ListBox, ControlType.Checkbox, ControlType.RadioButton, ControlType.Toggle, ControlType.Slider,
    ];

    private static readonly HashSet<ControlType> ByClass = [ControlType.Button, ControlType.Link];

    public static TheoryData<string> Goldens => ["responsive-two-column", "controls-gallery", "form-card"];

    private static async Task<(string Output, SemanticUiModel Model)> Compile(string golden) => await Compiled.GetOrAdd(golden, g => new(async () =>
    {
        string output = Path.Combine(Path.GetTempPath(), "uxc-us7-keyboard", g + "-" + Guid.NewGuid().ToString("N"));
        StringWriter stdout = new(), stderr = new();
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Path.Combine(Synthetic, g, "mockup.png"), "--out", output, "--no-validate"], stdout, stderr);
        Assert.True(exit is 0 or 1, $"{g}: exit {exit}: {stderr}");
        return (output, CompiledRun.Load(output).Output.Model);
    })).Value;

    // A focusable element's identity as the page reports it: its id, else its per-element class.
    private const string Identity = "(e => e ? (e.id || [...e.classList].find(c => c.startsWith('uxc-')) || e.tagName.toLowerCase()) : null)";

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task Tab_reaches_every_confirmed_interactive_control_once_in_dom_order(string golden)
    {
        (string output, SemanticUiModel model) = await Compile(golden);
        string[] selectors = [.. model.Controls
            .Where(c => c.Confidence.State == ConfidenceState.Confirmed && c.Interactive && (ById.Contains(c.Type) || ByClass.Contains(c.Type)))
            .Select(c => ById.Contains(c.Type) ? "#" + StyleNames.IdOf(c.Id) : "." + StyleNames.ClassOf(c.Type.ToString(), c.Id))];
        Assert.NotEmpty(selectors);

        await using CdpBrowser browser = await CdpBrowser.LaunchAsync();
        await browser.SetViewportAsync(1280, 800);
        await browser.NavigateAsync(Path.Combine(output, "index.html"));

        // The expected stops: every control's element present, in document order, disabled ones left out.
        JsonElement found = await browser.EvaluateAsync(
            $"(() => {{ const id = {Identity}; const sel = {JsonSerializer.Serialize(selectors)};" +
            " const els = sel.map(s => document.querySelector(s)); const missing = sel.filter((s, i) => !els[i]);" +
            " const stops = els.filter(e => e && !e.disabled).sort((a, b) => a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING ? -1 : 1);" +
            " return { missing, stops: stops.map(id) }; })()");
        Assert.Empty(found.GetProperty("missing").EnumerateArray());
        string[] expected = [.. found.GetProperty("stops").EnumerateArray().Select(e => e.GetString()!)];
        Assert.True(expected.Length >= 2, $"{golden}: only {expected.Length} tab stops expected; the test would prove little");

        // Tab through the page until focus leaves it or comes round again.
        List<string> reached = [];
        List<string> generic = [];
        for (int press = 0; press < (expected.Length * 2) + 10; press++)
        {
            await browser.PressKeyAsync("Tab", "Tab", 9);
            JsonElement active = await browser.EvaluateAsync(
                $"(() => {{ const a = document.activeElement; return a && a !== document.body ? {{ who: {Identity}(a), generic: a.classList.contains('pxr-visual-region') }} : null; }})()");
            if (active.ValueKind == JsonValueKind.Null)
            {
                if (reached.Count > 0)
                {
                    break;   // focus left the page (to the browser chrome): one full round
                }

                continue;
            }

            string who = active.GetProperty("who").GetString()!;
            if (active.GetProperty("generic").GetBoolean())
            {
                generic.Add(who);
            }

            if (reached.Count > 0 && who == reached[0])
            {
                break;   // came round again
            }

            reached.Add(who);
        }

        Assert.Empty(generic);
        Assert.Equal(expected, reached);
    }
}
