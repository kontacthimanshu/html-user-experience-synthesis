using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uxc.Cli;
using Uxc.Generation.Html;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;
using Uxc.Testing;

namespace Uxc.Contract.Tests;

// --interactive through the CLI (tasks.md T137; contracts/generated-output.md §1, contracts/cli.md): the page links
// vendor/bootstrap/bootstrap.bundle.min.js, integrity-pinned and copied, exactly when the flag is on and the compiled model
// holds a modal, accordion or tabs; otherwise there is no <script> and no bundle in the output.
public sealed partial class ScriptPolicyContractTests
{
    private const string BundlePath = "vendor/bootstrap/bootstrap.bundle.min.js";

    private static readonly string Synthetic = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic");

    public static TheoryData<string, bool> Cases => new()
    {
        { "login-basic", true }, { "login-basic", false }, { "navigation-screen", true }, { "navigation-screen", false },
        { "modal-dialog", true }, { "modal-dialog", false },
    };

    [GeneratedRegex("<script\\b[^>]*>")]
    private static partial Regex ScriptTag();

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_bundle_is_linked_only_with_the_flag_and_a_component_that_needs_it(string golden, bool interactive)
    {
        string output = Path.Combine(Path.GetTempPath(), "uxc-script-policy", golden + "-" + Guid.NewGuid().ToString("N"));
        StringWriter stdout = new(), stderr = new();
        string[] args = ["generate", "--internals", Path.Combine(Synthetic, golden, "mockup.png"), "--out", output, "--no-validate", .. interactive ? ["--interactive"] : Array.Empty<string>()];
        int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(args, stdout, stderr);
        Assert.True(exit is 0 or 1, $"{golden}: exit {exit}: {stderr}");

        try
        {
            string html = await File.ReadAllTextAsync(Path.Combine(output, "index.html"));
            SemanticUiModel model = ArtifactSerializer.ReadFile(Artifacts.SemanticModel, Path.Combine(output, "artifacts")).Payload;
            bool expected = interactive && ScriptPolicy.Needs(model);
            string[] scripts = [.. ScriptTag().Matches(html).Select(m => m.Value)];
            string bundle = Path.Combine(output, "vendor", "bootstrap", "bootstrap.bundle.min.js");

            if (!expected)
            {
                Assert.Empty(scripts);
                Assert.False(File.Exists(bundle), $"{golden}: the bundle is copied only when linked");
                return;
            }

            string script = Assert.Single(scripts);
            Assert.Contains($"src=\"{BundlePath}\"", script, StringComparison.Ordinal);
            string integrity = WebUtility.HtmlDecode(Regex.Match(script, "integrity=\"(?<v>[^\"]+)\"").Groups["v"].Value);   // the emitter encodes + as &#x2B;
            Assert.Equal(Sri(BundlePath), integrity);
            Assert.Equal(integrity, "sha384-" + Convert.ToBase64String(SHA384.HashData(await File.ReadAllBytesAsync(bundle))));
            Assert.True(html.IndexOf("<script", StringComparison.Ordinal) > html.IndexOf("</main>", StringComparison.Ordinal), "the bundle is appended last");
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    [Fact]
    public async Task A_golden_with_tabs_or_a_modal_exercises_the_linked_path()
    {
        // At least one of the goldens above is recognised as needing the bundle, so the positive branch is tested.
        bool any = false;
        foreach (string golden in new[] { "navigation-screen", "modal-dialog" })
        {
            string output = Path.Combine(Path.GetTempPath(), "uxc-script-policy", golden + "-needs-" + Guid.NewGuid().ToString("N"));
            int exit = await new CliApp(CliApp.DefaultHandlers).RunAsync(["generate", "--internals", Path.Combine(Synthetic, golden, "mockup.png"), "--out", output, "--no-validate"], new StringWriter(), new StringWriter());
            Assert.True(exit is 0 or 1, $"{golden}: exit {exit}");
            any |= ScriptPolicy.Needs(ArtifactSerializer.ReadFile(Artifacts.SemanticModel, Path.Combine(output, "artifacts")).Payload);
            Directory.Delete(output, recursive: true);
        }

        Assert.True(any, "neither navigation-screen (tabs) nor modal-dialog (modal) was recognised as needing the bundle");
    }

    private static string? Sri(string vendorPath) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "vendor", "manifest.json"))).RootElement
            .GetProperty("packages").EnumerateArray().SelectMany(p => p.GetProperty("files").EnumerateArray())
            .Where(f => "vendor/" + f.GetProperty("path").GetString() == vendorPath).Select(f => f.GetProperty("sha384").GetString()).FirstOrDefault();
}
