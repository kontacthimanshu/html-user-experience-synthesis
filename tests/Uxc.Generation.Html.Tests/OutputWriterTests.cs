using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Uxc.Core.Errors;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;
using Uxc.Testing;

namespace Uxc.Generation.Html.Tests;

/// <summary><see cref="OutputWriter"/>, <see cref="VendorManifest"/> and <see cref="SourceMapBuilder"/> (tasks.md T074; contracts/cli.md §9).</summary>
public sealed class OutputWriterTests : IDisposable
{
    private static readonly string VendorRoot = Path.Combine(TestPaths.RepositoryRoot, "vendor");
    private static readonly ArtifactHeader Header = new("r-1", "uxc 0.1.0", "sha256:" + new string('a', 64));
    private static readonly Confidence Sure = new(0.9, ConfidenceState.Confirmed);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-output-" + Guid.NewGuid().ToString("N"));

    public OutputWriterTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Out => Path.Combine(_root, "out");

    private static ElementId Sem(int n) => new(IdStage.Sem, n);

    private static ElementId Vom(int n) => new(IdStage.Vom, n);

    private static ElementId Px(int n) => new(IdStage.Px, n);

    private static HtmlElement Document(VendorManifest vendor, bool interactive = false, bool icons = false) => HtmlDocumentBuilder.Build(new HtmlDocumentOptions
    {
        UxcVersion = "0.1.0",
        BootstrapVersion = vendor.BootstrapVersion,
        BootstrapCss = vendor.Asset(VendorManifest.BootstrapCss),
        BootstrapBundle = vendor.Asset(VendorManifest.BootstrapBundle),
        BootstrapIconsCss = icons ? vendor.Asset(VendorManifest.BootstrapIconsCss) : null,
        Interactive = interactive,
        Title = "Sign in",
    },
    [
        new HtmlElement("main", [new("class", "uxc-page-0")],
        [
            LabelElementPolicy.Label("sem-00002", [new("class", "form-label uxc-label-1")], [new HtmlText("Email")]),
            new HtmlElement("input", [new("type", "text"), new("class", "form-control uxc-textinput-2"), new("id", "sem-00002")]),
            new HtmlElement("div", [new("class", "row uxc-row-9")], [new HtmlElement("div", [new("class", "col-12 col-md-6")], [new HtmlElement("div", [new("class", "pxr-visual-region uxc-unknown-3")])])]),
        ]),
    ]);

    private static (SemanticUiModel Model, RegionLedger Ledger, (ElementId, string)[] Classes) Model()
    {
        RegionLedger ledger = new();
        (int px, int vom, int sem)[] owned = [(1, 0, 0), (2, 1, 1), (3, 2, 2), (4, 2, 2), (5, 3, 3)];
        foreach ((int px, int vom, int sem) in owned)
        {
            ledger.Register(Px(px));
            ledger.Recognize(Px(px), Vom(vom), "primitives");
            ledger.Classify(Px(px), Sem(sem), "semantic");
        }

        SemanticContainer page = new() { Id = Sem(0), VomId = Vom(0), Type = ContainerType.Page, ChildIds = [Sem(1), Sem(2), Sem(9)], Confidence = Sure };
        SemanticContainer row = new() { Id = Sem(9), Type = ContainerType.Row, LayoutNodeId = new ElementId(IdStage.Lay, 1), ChildIds = [Sem(3)], SourceGeometry = new Uxc.Core.Geometry.Box(0, 0, 10, 10), Confidence = Sure };
        SemanticUiModel model = new()
        {
            Id = "model", MockupId = Header.InputDigest, Page = page, Containers = [page, row],
            Controls =
            [
                new SemanticControl { Id = Sem(1), VomId = Vom(1), Type = ControlType.Label, Text = "Email", TextRecognized = true, LabelFor = Sem(2), Confidence = Sure },
                new SemanticControl { Id = Sem(2), VomId = Vom(2), Type = ControlType.TextInput, Confidence = Sure },
                new SemanticControl { Id = Sem(3), VomId = Vom(3), Type = ControlType.Unknown, Confidence = Sure },
            ],
        };
        return (model, ledger, [(Sem(0), "uxc-page-0"), (Sem(1), "uxc-label-1"), (Sem(2), "uxc-textinput-2"), (Sem(9), "uxc-row-9"), (Sem(3), "uxc-unknown-3")]);
    }

    private static OutputBundle Bundle(VendorManifest vendor, bool interactive = false, IReadOnlyList<OutputFile>? assets = null, IReadOnlyList<string>? fonts = null, bool icons = false)
    {
        (SemanticUiModel model, RegionLedger ledger, (ElementId, string)[] classes) = Model();
        HtmlElement document = ElementIds.Assign(Document(vendor, interactive, icons), classes.ToDictionary(c => c.Item2, c => c.Item1, StringComparer.Ordinal), id => id.ToString().Replace(':', '-'));
        return new OutputBundle
        {
            Document = document,
            Css = ".uxc-label-1 {\n  width: 37px;\n} /* sem:00001 vom:00001 */\n",
            Assets = assets ?? [new OutputFile("assets/regions/sem-00003.png", [1, 2, 3])],
            Interactive = interactive,
            Fonts = fonts ?? [],
            Icons = icons,
            SourceMap = SourceMapBuilder.Build(document, classes, model, ledger),
            Header = Header,
            Artifacts = [new OutputFile("note.json", Encoding.UTF8.GetBytes("{}\n"))],
        };
    }

    private static string[] Listing(string directory) =>
        [.. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(directory, f).Replace('\\', '/')).Order(StringComparer.Ordinal)];

    [Fact]
    public void A_compile_writes_the_contract_layout_and_reports_each_files_digest()
    {
        VendorManifest vendor = VendorManifest.Load(VendorRoot);

        IReadOnlyList<WrittenFile> written = new OutputWriter(vendor).Write(Bundle(vendor), Out, force: false);

        Assert.Equal(
            ["artifacts/note.json", "artifacts/source-map.json", "assets/regions/sem-00003.png", "index.html", "styles/uxc.css", "vendor/bootstrap/LICENSE", "vendor/bootstrap/bootstrap.min.css"],
            Listing(Out));
        Assert.Equal(Listing(Out), written.Select(f => f.Path));
        Assert.All(written, f => Assert.Equal("sha256:" + Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(Out, f.Path)))), f.Sha256));
        Assert.Equal(["out"], Directory.EnumerateFileSystemEntries(_root).Select(Path.GetFileName));
    }

    [Fact]
    public void Text_files_are_utf8_without_bom_with_lf_and_the_page_links_bootstrap_with_its_manifest_integrity()
    {
        VendorManifest vendor = VendorManifest.Load(VendorRoot);
        new OutputWriter(vendor).Write(Bundle(vendor), Out, force: false);

        byte[] html = File.ReadAllBytes(Path.Combine(Out, "index.html"));
        string text = Encoding.UTF8.GetString(html);

        Assert.NotEqual(0xEF, html[0]);
        Assert.DoesNotContain(((char)13).ToString(), text, StringComparison.Ordinal);
        Assert.Contains($"href=\"vendor/bootstrap/bootstrap.min.css\" integrity=\"{vendor[VendorManifest.BootstrapCss].Sha384.Replace("+", "&#x2B;", StringComparison.Ordinal)}\"", text, StringComparison.Ordinal);
        Assert.Equal(File.ReadAllBytes(Path.Combine(VendorRoot, VendorManifest.BootstrapCss)), File.ReadAllBytes(Path.Combine(Out, "vendor", "bootstrap", "bootstrap.min.css")));
    }

    [Fact]
    public void Only_interactive_pages_get_the_bundle_and_only_used_fonts_are_copied_with_their_licence()
    {
        VendorManifest vendor = VendorManifest.Load(VendorRoot);
        string font = vendor.Files.Keys.First(k => k.StartsWith("fonts/inter/", StringComparison.Ordinal) && k.EndsWith(".woff2", StringComparison.Ordinal));

        new OutputWriter(vendor).Write(Bundle(vendor, interactive: true, fonts: [font]), Out, force: false);

        string[] files = Listing(Out);
        Assert.Contains("vendor/bootstrap/bootstrap.bundle.min.js", files);
        Assert.Contains(font, files);
        Assert.Contains("fonts/inter/LICENSE", files);
        Assert.Single(files, f => f.StartsWith("fonts/", StringComparison.Ordinal) && f.EndsWith(".woff2", StringComparison.Ordinal));
    }

    [Fact]
    public void Bootstrap_icons_are_linked_and_copied_only_when_a_glyph_draws_an_icon()
    {
        // T160: an icon drawn by its Bootstrap Icons glyph brings the icon stylesheet, its font and its licence; otherwise none.
        VendorManifest vendor = VendorManifest.Load(VendorRoot);
        new OutputWriter(vendor).Write(Bundle(vendor), Out, force: false);
        Assert.DoesNotContain(Listing(Out), f => f.StartsWith("vendor/bootstrap-icons/", StringComparison.Ordinal));

        new OutputWriter(vendor).Write(Bundle(vendor, icons: true), Out, force: true);
        string[] files = Listing(Out);
        Assert.Contains("vendor/bootstrap-icons/bootstrap-icons.min.css", files);
        Assert.Contains("vendor/bootstrap-icons/fonts/bootstrap-icons.woff2", files);
        Assert.Contains("vendor/bootstrap-icons/LICENSE", files);
        Assert.DoesNotContain("vendor/bootstrap-icons/raster-index.json", files);   // a build input, never shipped

        string html = File.ReadAllText(Path.Combine(Out, "index.html"));
        int bootstrap = html.IndexOf("vendor/bootstrap/bootstrap.min.css", StringComparison.Ordinal), icons = html.IndexOf("vendor/bootstrap-icons/bootstrap-icons.min.css", StringComparison.Ordinal);
        Assert.True(bootstrap >= 0 && icons > bootstrap && html.IndexOf("styles/uxc.css", StringComparison.Ordinal) > icons, "Bootstrap, then Bootstrap Icons, then uxc.css");
    }

    [Fact]
    public void An_existing_output_is_refused_without_force_and_left_untouched()
    {
        VendorManifest vendor = VendorManifest.Load(VendorRoot);
        Directory.CreateDirectory(Out);
        File.WriteAllText(Path.Combine(Out, "keep.txt"), "mine");

        UxcRefusal refusal = Assert.Throws<UxcRefusal>(() => new OutputWriter(vendor).Write(Bundle(vendor), Out, force: false));

        Assert.Equal(ExitCode.InvalidRequest, refusal.ExitCode);
        Assert.Contains("--force", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(["keep.txt"], Listing(Out));
    }

    [Fact]
    public void An_earlier_output_or_an_empty_directory_is_replaced_without_force()
    {
        VendorManifest vendor = VendorManifest.Load(VendorRoot);
        Directory.CreateDirectory(Out);
        new OutputWriter(vendor).Write(Bundle(vendor), Out, force: false);   // into an empty directory
        Directory.CreateDirectory(Path.Combine(Out, "artifacts"));
        File.WriteAllText(Path.Combine(Out, "artifacts", "run-manifest.json"), "{}");
        File.WriteAllText(Path.Combine(Out, "stale.txt"), "old");

        new OutputWriter(vendor).Write(Bundle(vendor), Out, force: false);

        Assert.DoesNotContain("stale.txt", Listing(Out));
        Assert.Contains("index.html", Listing(Out));
    }

    [Fact]
    public void Force_replaces_the_existing_output_entirely()
    {
        VendorManifest vendor = VendorManifest.Load(VendorRoot);
        Directory.CreateDirectory(Out);
        File.WriteAllText(Path.Combine(Out, "stale.txt"), "old");

        new OutputWriter(vendor).Write(Bundle(vendor), Out, force: true);

        Assert.DoesNotContain("stale.txt", Listing(Out));
        Assert.Contains("index.html", Listing(Out));
        Assert.Equal(["out"], Directory.EnumerateFileSystemEntries(_root).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("../escape.png")]
    [InlineData("assets/../../escape.png")]
    [InlineData("/abs.png")]
    [InlineData("assets\\regions\\x.png")]
    [InlineData("index.html")]
    public void A_failure_while_staging_leaves_no_trace_and_the_output_as_it_was(string assetPath)
    {
        VendorManifest vendor = VendorManifest.Load(VendorRoot);
        Directory.CreateDirectory(Out);
        File.WriteAllText(Path.Combine(Out, "keep.txt"), "mine");

        Assert.Throws<ArgumentException>(() => new OutputWriter(vendor).Write(Bundle(vendor, assets: [new OutputFile(assetPath, [0])]), Out, force: true));

        Assert.Equal(["keep.txt"], Listing(Out));
        Assert.Equal(["out"], Directory.EnumerateFileSystemEntries(_root).Select(Path.GetFileName));
    }

    [Fact]
    public void A_tampered_vendored_file_is_refused_with_exit_5()
    {
        string vendorCopy = Path.Combine(_root, "vendor");
        Directory.CreateDirectory(Path.Combine(vendorCopy, "bootstrap"));
        File.Copy(Path.Combine(VendorRoot, "manifest.json"), Path.Combine(vendorCopy, "manifest.json"));
        File.Copy(Path.Combine(VendorRoot, VendorManifest.BootstrapLicense), Path.Combine(vendorCopy, VendorManifest.BootstrapLicense));
        File.WriteAllText(Path.Combine(vendorCopy, VendorManifest.BootstrapCss), "body{color:red}");
        VendorManifest vendor = VendorManifest.Load(vendorCopy);

        UxcRefusal refusal = Assert.Throws<UxcRefusal>(() => new OutputWriter(vendor).Write(Bundle(vendor), Out, force: false));

        Assert.Equal(ExitCode.EnvironmentUnavailable, refusal.ExitCode);
        Assert.False(Directory.Exists(Out));
    }

    [Fact]
    public void A_page_whose_integrity_differs_from_the_manifest_is_refused()
    {
        VendorManifest vendor = VendorManifest.Load(VendorRoot);
        OutputBundle bundle = Bundle(vendor) with
        {
            Document = HtmlDocumentBuilder.Build(new HtmlDocumentOptions
            {
                UxcVersion = "0.1.0", BootstrapVersion = "5.3.8",
                BootstrapCss = new VendoredAsset("vendor/bootstrap/bootstrap.min.css", "sha384-stale"),
            }, []),
        };

        Assert.Throws<ArgumentException>(() => new OutputWriter(vendor).Write(bundle, Out, force: false));
        Assert.False(Directory.Exists(Out));
    }

    [Fact]
    public void The_source_map_lists_every_body_element_with_its_id_and_selector_and_traces_rendered_ones_to_their_regions()
    {
        VendorManifest vendor = VendorManifest.Load(VendorRoot);
        new OutputWriter(vendor).Write(Bundle(vendor), Out, force: false);

        SourceMapPayload map = ArtifactSerializer.ReadFile(Artifacts.SourceMap, Path.Combine(Out, "artifacts")).Payload;

        Assert.Equal(
            [
                ("/html/body[1]", "uxc-body", "body", "#uxc-body", "uxc-page", (ElementId?)null, (ElementId?)null, ""),
                ("/html/body[1]/main[1]", "sem-00000", "main", ".uxc-page-0", "uxc-page-0", Sem(0), Vom(0), "px:00001"),
                ("/html/body[1]/main[1]/label[1]", "sem-00001", "label", ".uxc-label-1", "form-label uxc-label-1", Sem(1), Vom(1), "px:00002"),
                ("/html/body[1]/main[1]/input[1]", "sem-00002", "input", ".uxc-textinput-2", "form-control uxc-textinput-2", Sem(2), Vom(2), "px:00003 px:00004"),
                ("/html/body[1]/main[1]/div[1]", "sem-00009", "div", ".uxc-row-9", "row uxc-row-9", Sem(9), null, ""),               // a row from layout alone
                ("/html/body[1]/main[1]/div[1]/div[1]", "sem-00009-div-1", "div", "#sem-00009-div-1", "col-12 col-md-6", null, null, ""),   // its column wrapper
                ("/html/body[1]/main[1]/div[1]/div[1]/div[1]", "sem-00003", "div", ".uxc-unknown-3", "pxr-visual-region uxc-unknown-3", Sem(3), Vom(3), "px:00005"),
            ],
            map.Entries.Select(e => (e.Node, e.Id, e.Tag, e.Selector, string.Join(" ", e.Classes), e.SemanticId, e.VomId, string.Join(" ", e.RegionIds))));
    }

    [Fact]
    public void Every_body_element_gets_an_id_and_ids_already_set_are_kept()
    {
        VendorManifest vendor = VendorManifest.Load(VendorRoot);
        string html = HtmlEmitter.Document(Bundle(vendor).Document);

        Assert.Contains("<body class=\"uxc-page\" id=\"uxc-body\">", html, StringComparison.Ordinal);
        Assert.Contains("<input type=\"text\" class=\"form-control uxc-textinput-2\" id=\"sem-00002\">", html, StringComparison.Ordinal);   // labelled: kept
        Assert.Contains("<div class=\"col-12 col-md-6\" id=\"sem-00009-div-1\">", html, StringComparison.Ordinal);
        string body = html[html.IndexOf("<body", StringComparison.Ordinal)..];
        Assert.Equal(Regex.Count(body, "<[a-z]+[ >]"), Regex.Count(body, "<[a-z]+ [^>]* id=\""));   // every element
    }

    [Fact]
    public void Writing_the_same_bundle_twice_gives_identical_files()
    {
        VendorManifest vendor = VendorManifest.Load(VendorRoot);

        IReadOnlyList<WrittenFile> first = new OutputWriter(vendor).Write(Bundle(vendor), Out, force: false);
        IReadOnlyList<WrittenFile> second = new OutputWriter(vendor).Write(Bundle(vendor), Out, force: true);

        Assert.Equal(first, second);
    }

    [Fact]
    public void Vendored_fonts_go_under_fonts_and_everything_else_under_vendor()
    {
        VendorManifest vendor = VendorManifest.Load(VendorRoot);

        Assert.Equal("vendor/bootstrap/bootstrap.min.css", vendor[VendorManifest.BootstrapCss].OutputPath);
        Assert.All(vendor.Files.Values.Where(f => f.Path.StartsWith("fonts/", StringComparison.Ordinal)), f => Assert.Equal(f.Path, f.OutputPath));
        Assert.Equal("5.3.8", vendor.BootstrapVersion);
    }
}
