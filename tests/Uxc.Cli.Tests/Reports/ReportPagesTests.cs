using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Uxc.Cli.Pipeline;
using Uxc.Cli.Reports;
using Uxc.Rendering.Cdp;
using Uxc.Testing;


namespace Uxc.Cli.Tests.Reports;

/// <summary>One compile of the login golden, shared by the report page tests (it renders in the pinned browser).</summary>
public sealed class CompiledLogin : IAsyncLifetime
{
    public string Out { get; } = Path.Combine(Path.GetTempPath(), "uxc-reports-" + Guid.NewGuid().ToString("N"));

    public async Task InitializeAsync() => await new CompilePipeline().RunAsync(new CompileOptions
    {
        Internals = true,
        Input = Path.Combine(TestPaths.RepositoryRoot, "tests", "golden", "synthetic", "login-basic", "mockup.png"),
        Out = Out,
        Ocr = OcrMode.None,
    });

    public Task DisposeAsync()
    {
        Directory.Delete(Out, recursive: true);
        return Task.CompletedTask;
    }
}

// ReportPages: every compile writes reports/, one readable page per JSON artifact and an index linking them; static,
// self-contained and repeatable, with a field guide describing every field the run writes.
public sealed class ReportPagesTests(CompiledLogin run) : IClassFixture<CompiledLogin>
{
    private string Reports => Path.Combine(run.Out, ReportPages.Folder);

    private string Page(string slug) => File.ReadAllText(Path.Combine(Reports, slug + ".html"));

    [Fact]
    public void Every_artifact_gets_a_page_and_the_index_links_them_all()
    {
        string[] artifacts = [.. Directory.EnumerateFiles(Path.Combine(run.Out, "artifacts"), "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!).Order(StringComparer.Ordinal)];
        string index = Page("index");

        Assert.Equal(12, artifacts.Length);
        Assert.All(artifacts, a =>
        {
            Assert.True(File.Exists(Path.Combine(Reports, a + ".html")), $"no page for {a}.json");
            Assert.Contains($"href=\"{a}.html\"", index, StringComparison.Ordinal);
        });
        Assert.Contains("href=\"../index.html\"", index, StringComparison.Ordinal);       // the generated page
        Assert.Contains("href=\"../input-mock-up.png\"", index, StringComparison.Ordinal); // and the mock-up
    }

    [Fact]
    public void Pages_are_static_self_contained_and_responsive_with_a_report_and_a_field_guide_tab()
    {
        foreach (string file in Directory.EnumerateFiles(Reports, "*.html"))
        {
            string html = File.ReadAllText(file);
            string name = Path.GetFileName(file);
            if (name != "source-map.html")
            {
                Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);                    // opens from file://, no script
            }

            Assert.DoesNotMatch("(src|href)=\"https?:", html);                                                   // nothing fetched
            Assert.Contains("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">", html, StringComparison.Ordinal);
            Assert.Contains("@media (max-width:720px)", html, StringComparison.Ordinal);                          // tables become cards
            Assert.Contains("@media (prefers-color-scheme:dark)", html, StringComparison.Ordinal);
            if (name != "index.html")
            {
                Assert.Contains("<label for=\"tab-report\">Report</label><label for=\"tab-guide\">Field guide</label>", html, StringComparison.Ordinal);
                Assert.Contains("Every field in this file", html, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void The_fidelity_page_leads_with_the_score_the_verdict_and_the_mock_up_beside_the_render()
    {
        string html = Page("validation-report");
        using JsonDocument report = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(run.Out, "artifacts", "validation-report.json")));
        double score = report.RootElement.GetProperty("payload").GetProperty("visualSimilarity").GetDouble();
        bool passed = report.RootElement.GetProperty("payload").GetProperty("passed").GetBoolean();

        Assert.Contains($"<strong>{ReportPage.Invariant(Math.Round(score * 100, 2))} %</strong><span>visual match</span>", html, StringComparison.Ordinal);
        Assert.Contains(passed ? "verdict ok\">Passed" : "verdict bad\">Not passed", html, StringComparison.Ordinal);
        Assert.Contains("Where the differences are", html, StringComparison.Ordinal);
        Assert.Contains("src=\"../input-mock-up.png\"", html, StringComparison.Ordinal);
        Assert.Contains("src=\"../artifacts/render/page-at-source-width.png\"", html, StringComparison.Ordinal);
    }

    // Every field of every artifact has a friendly name and a description, read where the page reads it: under the
    // property holding it (lists and id-keyed maps are transparent).
    [Fact]
    public void Every_field_the_run_writes_is_described_in_the_field_guide()
    {
        List<string> missing = [];
        foreach (string path in Directory.EnumerateFiles(Path.Combine(run.Out, "artifacts"), "*.json").Order(StringComparer.Ordinal))
        {
            string file = Path.GetFileName(path);
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions { MaxDepth = 256 });
            void Walk(JsonElement e, string? parent)
            {
                if (e.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement item in e.EnumerateArray())
                    {
                        Walk(item, parent);
                    }
                }
                else if (e.ValueKind == JsonValueKind.Object)
                {
                    bool map = e.EnumerateObject().Any() && e.EnumerateObject().All(p => Regex.IsMatch(p.Name, "^[a-z]+:[0-9]+$"));
                    foreach (JsonProperty p in e.EnumerateObject())
                    {
                        if (map)
                        {
                            Walk(p.Value, parent);
                            continue;
                        }

                        if (!FieldGuide.Default.Describes(file, parent, p.Name))
                        {
                            missing.Add($"{file}: {parent}.{p.Name}");
                        }

                        Walk(p.Value, p.Name == "payload" ? null : p.Name);
                    }
                }
            }

            Walk(doc.RootElement, null);
        }

        Assert.True(missing.Count == 0, "not in the field guide: " + string.Join(", ", missing.Distinct()));
    }

    [Fact]
    public void Stage_times_are_left_out_so_identical_runs_write_identical_pages()
    {
        string html = Page("run-manifest");

        Assert.Contains(">Steps", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Time taken", html, StringComparison.Ordinal);   // durationMs, the one field that differs between runs
        Assert.Equal(html, Rewritten("run-manifest"));                         // and writing them again gives the same bytes
    }

    [Fact]
    public void A_long_list_shows_its_first_rows_and_points_to_the_full_file()
    {
        string dir = Path.Combine(Path.GetTempPath(), "uxc-reports-cap-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "artifacts"));
        try
        {
            string regions = string.Join(",", Enumerable.Range(0, 400).Select(i => $"{{\"disposition\":\"Merged\",\"reason\":\"r\",\"regionId\":\"px:{i:00000}\",\"stage\":\"primitives\",\"targetId\":null}}"));
            File.WriteAllText(Path.Combine(dir, "artifacts", "ledger.json"), $"{{\"payload\":{{\"complete\":true,\"counts\":{{\"merged\":400}},\"regions\":[{regions}]}},\"schema\":\"uxc/ledger@1\"}}");

            IReadOnlyList<string> written = ReportPages.Write(dir);
            string html = File.ReadAllText(Path.Combine(dir, ReportPages.Folder, "ledger.html"));

            Assert.Equal(["reports/index.html", "reports/ledger.html"], written);
            Assert.Equal(ReportPage.MaxRows, Regex.Count(html, "<td data-label=\"Region\">"));
            Assert.Contains("Showing the first 300 of 400 rows. The full list is in <a href=\"../artifacts/ledger.json\">", html, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void A_page_whose_artifact_is_gone_is_removed()
    {
        string dir = Path.Combine(Path.GetTempPath(), "uxc-reports-stale-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "artifacts"));
        try
        {
            File.WriteAllText(Path.Combine(dir, "artifacts", "design-tokens.json"), "{\"payload\":{\"colors\":[]}}");
            File.WriteAllText(Path.Combine(dir, "artifacts", "validation-report.json"), "{\"payload\":{\"visualSimilarity\":0.5}}");
            ReportPages.Write(dir);
            File.Delete(Path.Combine(dir, "artifacts", "validation-report.json"));

            ReportPages.Write(dir);

            Assert.Equal(["design-tokens.html", "index.html"], Directory.EnumerateFiles(Path.Combine(dir, ReportPages.Folder)).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void The_index_lists_the_source_map_right_after_the_fidelity_report()
    {
        string[] cards = [.. Regex.Matches(Page("index"), "<a class=\"card\" href=\"([a-z-]+)\\.html\"").Select(m => m.Groups[1].Value)];

        Assert.Equal(["validation-report", "source-map", "run-manifest"], cards[..3]);
    }

    // The source map page's Edit names tab: the only page with a script, which reads and writes only the files the reader
    // picks (it fetches and sends nothing).
    [Fact]
    public void Only_the_source_map_page_has_the_edit_names_tab_and_its_script_sends_nothing()
    {
        string html = Page("source-map");

        Assert.Contains("<label for=\"tab-edit\">Edit names</label>", html, StringComparison.Ordinal);
        Assert.Contains("<button type=\"button\" class=\"btn\" id=\"ed-open\">", html, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(html, "<script>"));
        foreach (string call in new[] { "fetch(", "XMLHttpRequest", "WebSocket", "sendBeacon", "EventSource", "import(", "http:", "https:" })
        {
            Assert.DoesNotContain(call, SourceMapEditor.Script, StringComparison.Ordinal);
        }

        Assert.All(Directory.EnumerateFiles(Reports, "*.html").Where(f => Path.GetFileName(f) != "source-map.html"),
            f => Assert.DoesNotContain("id=\"tab-edit\"", File.ReadAllText(f), StringComparison.Ordinal));
    }

    // Through the tab itself in the pinned browser: a labelled field's id and its label's class renamed and an ARIA attribute
    // added. The label's for and the stylesheet follow, the source map and edits/names.json record it, and nothing else in
    // the files changes.
    [Fact]
    public async Task The_edit_names_tab_renames_an_id_and_a_class_and_adds_aria_and_every_reference_follows()
    {
        string html = File.ReadAllText(Path.Combine(run.Out, "index.html")), css = File.ReadAllText(Path.Combine(run.Out, "styles", "uxc.css"));
        string map = File.ReadAllText(Path.Combine(run.Out, "artifacts", "source-map.json"));
        Match label = Regex.Match(html, "<label for=\"(?<field>[^\"]+)\" class=\"form-label (?<cls>uxc-label-[0-9]+)\" id=\"(?<id>[^\"]+)\">");
        Assert.True(label.Success, "login-basic has a label for a field");
        string field = label.Groups["field"].Value, cls = label.Groups["cls"].Value, labelId = label.Groups["id"].Value;
        string files = new JsonObject { ["html"] = html, ["css"] = css, ["map"] = map }.ToJsonString();

        await using CdpBrowser browser = await CdpBrowser.LaunchAsync();
        await browser.NavigateAsync(Path.Combine(Reports, "source-map.html"));
        JsonElement r = await browser.EvaluateAsync($$"""
            (async () => {
              const files = {{files}};
              const written = {};
              uxcNames.open(files, { inPlace: true, write: async (path, text) => { written[path] = text; } });
              const set = (label, value) => { const i = document.querySelector(`input[aria-label="${label}"]`); i.value = value; i.dispatchEvent(new Event("input")); };
              const clash = uxcNames.check(files, [{ id: "{{field}}", newId: "{{labelId}}" }]);
              set("Id of {{field}}", "work-email");
              set("Class of {{labelId}}", "acme-field-label");
              set("New attribute of {{field}}", "aria-description");
              set("New attribute value of {{field}}", "Your work address");
              const button = document.getElementById("ed-save").textContent;
              await uxcNames.save();
              return { clash, button, written, status: document.getElementById("ed-status").textContent };
            })()
            """);

        Assert.Single(r.GetProperty("clash").EnumerateArray());                                  // an id already taken is refused
        Assert.Equal("Save 2 changes", r.GetProperty("button").GetString());                     // the field (id + ARIA) and the label (class)
        JsonElement written = r.GetProperty("written");
        Assert.Equal(["artifacts/source-map.json", "edits/names.json", "index.html", "styles/uxc.css"], written.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        string newHtml = written.GetProperty("index.html").GetString()!, newCss = written.GetProperty("styles/uxc.css").GetString()!;
        Assert.Contains($"<label for=\"work-email\" class=\"form-label acme-field-label\" id=\"{labelId}\">", newHtml, StringComparison.Ordinal);
        Assert.Contains("id=\"work-email\"", newHtml, StringComparison.Ordinal);
        Assert.Contains("aria-description=\"Your work address\"", newHtml, StringComparison.Ordinal);
        Assert.DoesNotContain($"\"{field}\"", newHtml, StringComparison.Ordinal);
        Assert.Equal(2, html.Split('\n').Zip(newHtml.Split('\n')).Count(p => p.First != p.Second));   // only the two tags' lines
        Assert.Contains(".acme-field-label {", newCss, StringComparison.Ordinal);
        Assert.DoesNotMatch($"\\.{cls}(?![0-9])", newCss);
        Assert.Equal(css.Replace("." + cls + " ", ".acme-field-label ", StringComparison.Ordinal), newCss);
        Assert.Contains("\"id\": \"work-email\"", written.GetProperty("artifacts/source-map.json").GetString(), StringComparison.Ordinal);
        using JsonDocument names = JsonDocument.Parse(written.GetProperty("edits/names.json").GetString()!);
        Assert.Equal("work-email", names.RootElement.GetProperty("ids").GetProperty(field).GetString());
        Assert.Equal("acme-field-label", names.RootElement.GetProperty("classes").GetProperty(cls).GetString());
        Assert.StartsWith("Saved ", r.GetProperty("status").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("visualSimilarity", "Visual similarity")]
    [InlineData("missingRegion", "Missing region")]
    [InlineData("SuppressedBackground", "Suppressed background")]
    [InlineData("TextInput", "Text input")]
    [InlineData("HTMLNode", "HTML node")]
    [InlineData("page-at-source-width", "Page at source width")]
    public void Names_are_said_in_words(string name, string words) => Assert.Equal(words, FieldGuide.Humanize(name));

    [Fact]
    public void A_name_that_means_different_things_in_different_places_has_its_own_wording()
    {
        FieldGuide guide = FieldGuide.Default;

        Assert.Equal("Text difference", guide.Field("validation-report.json", "components", "text").Label);
        Assert.Equal("Weight of text", guide.Field("validation-report.json", "weights", "text").Label);
        Assert.Equal("Text", guide.Field("semantic-model.json", "controls", "text").Label);
        Assert.Equal("Certainty", guide.Field("semantic-model.json", "confidence", "score").Label);
        Assert.Equal("Colour", guide.Field("design-tokens.json", "colors", "value").Label);
        Assert.Equal(new FieldEntry("Some new field", null), guide.Field("vom.json", null, "someNewField"));   // unknown: its name in words
    }

    // The pages written again from the same artifacts.
    private string Rewritten(string slug)
    {
        string copy = Path.Combine(Path.GetTempPath(), "uxc-reports-again-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (string file in Directory.EnumerateFiles(run.Out, "*", SearchOption.AllDirectories).Where(f => !f.StartsWith(Reports, StringComparison.Ordinal)))
            {
                string to = Path.Combine(copy, Path.GetRelativePath(run.Out, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }

            ReportPages.Write(copy);
            return File.ReadAllText(Path.Combine(copy, ReportPages.Folder, slug + ".html"));
        }
        finally
        {
            Directory.Delete(copy, recursive: true);
        }
    }
}
