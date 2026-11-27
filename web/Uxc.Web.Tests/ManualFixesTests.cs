using Uxc.Web.Services;

namespace Uxc.Web.Tests;

/// <summary>The hand fixes listed for a conversion bought below the guarantee, from uxc's lean output.</summary>
public sealed class ManualFixesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "uxc-web-fixes", Guid.NewGuid().ToString("N"));

    public ManualFixesTests() => Directory.CreateDirectory(Path.Combine(_dir, "artifacts"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    // The shape of a real lean uxc output: a page with a heading and a paragraph, differences inside both, a part of the
    // mock-up missing from the page, extra content, and a font that could not be identified.
    private string WriteOutput()
    {
        File.WriteAllText(Path.Combine(_dir, "index.html"),
            """<main class="uxc-page-0"><h1 class="uxc-heading-15 fw-bold">Step 2 of 4: Upload &amp; convert</h1><p class="uxc-paragraph-17">For <strong>Himanshu Kumar</strong> results</p></main>""");
        File.WriteAllText(Path.Combine(_dir, "artifacts", "source-map.json"), """
            {"payload":{"entries":[
              {"id":"uxc-body","selector":"#uxc-body","tag":"body"},
              {"id":"sem-00000","selector":".uxc-page-0","tag":"main","region":{"x":0,"y":0,"width":1200,"height":800}},
              {"id":"sem-00015","selector":".uxc-heading-15","tag":"h1","region":{"x":89,"y":172,"width":480,"height":35}},
              {"id":"sem-00017","selector":".uxc-paragraph-17","tag":"p","region":{"x":89,"y":221,"width":627,"height":18}}]}}
            """);
        File.WriteAllText(Path.Combine(_dir, "artifacts", "validation-report.json"), """
            {"payload":{"visualSimilarity":0.9166,"unresolvedDifferences":[
              {"category":"Text","region":{"x":100,"y":180,"width":100,"height":16}},
              {"category":"Size","region":{"x":100,"y":180,"width":100,"height":16}},
              {"category":"Color","region":{"x":95,"y":225,"width":50,"height":10}},
              {"category":"UnexpectedRegion","region":{"x":638,"y":220,"width":73,"height":17}}],
             "hardGateFailures":[{"region":{"x":89,"y":317,"width":157,"height":54}}]}}
            """);
        string stdout = Path.Combine(_dir, "uxc-stdout.json");
        File.WriteAllText(stdout, """
            {"command":"generate","data":{},"warnings":[
              "font substitution: \"For Himanshu Kumar - results\" (sem:00017) is set in Roboto 700: the font could not be identified: ...",
              "something else entirely"]}
            """);
        return stdout;
    }

    [Fact]
    public void Missing_parts_come_first_then_fonts_then_each_element_with_its_selector()
    {
        IReadOnlyList<ManualFix> fixes = ManualFixes.Build(_dir, WriteOutput());

        Assert.Equal("Add the part of the mock-up that is missing from the page", fixes[0].Title);
        Assert.Contains("157 × 54 px at x 89, y 317", fixes[0].Detail, StringComparison.Ordinal);

        Assert.Equal("Set the font of Text “For Himanshu Kumar results” (.uxc-paragraph-17)", fixes[1].Title);
        Assert.Contains("Roboto 700", fixes[1].Detail, StringComparison.Ordinal);

        ManualFix heading = Assert.Single(fixes, f => f.Title.StartsWith("Heading", StringComparison.Ordinal));
        Assert.Equal("Heading “Step 2 of 4: Upload & convert” (.uxc-heading-15): size, text", heading.Title);
        Assert.Contains("In styles/uxc.css", heading.Detail, StringComparison.Ordinal);
        Assert.Contains("for .uxc-heading-15", heading.Detail, StringComparison.Ordinal);
        Assert.Contains("480 × 35 px at x 89, y 172", heading.Detail, StringComparison.Ordinal);

        ManualFix colour = Assert.Single(fixes, f => f.Title.EndsWith(": colour", StringComparison.Ordinal));
        Assert.Contains("(after fixing its font, above)", colour.Detail, StringComparison.Ordinal);
        Assert.Contains(fixes, f => f.Title == "Remove or hide extra content in Text “For Himanshu Kumar results” (.uxc-paragraph-17)");
        Assert.Equal(5, fixes.Count);
    }

    [Fact]
    public void Text_and_html_forms_carry_every_fix()
    {
        IReadOnlyList<ManualFix> fixes = ManualFixes.Build(_dir, WriteOutput());
        string text = ManualFixes.ToText(fixes, "Intro.");
        Assert.StartsWith("Intro.", text, StringComparison.Ordinal);
        Assert.Contains("1. Add the part of the mock-up that is missing from the page", text, StringComparison.Ordinal);
        Assert.Contains("5. ", text, StringComparison.Ordinal);
        Assert.Contains(ManualFixes.Footer, text, StringComparison.Ordinal);

        string html = ManualFixes.ToHtml(fixes);
        Assert.Equal(5, html.Split("<li>").Length - 1);
        Assert.Contains("Step 2 of 4: Upload &amp; convert", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Long_lists_are_capped_and_point_to_the_report()
    {
        WriteOutput();
        string many = string.Join(",", Enumerable.Range(0, 40).Select(i => $$$"""{"category":"UnexpectedRegion","region":{"x":{{{900 + i}}},"y":{{{600 + i}}},"width":5,"height":5}}"""));
        File.WriteAllText(Path.Combine(_dir, "artifacts", "validation-report.json"), $$$"""{"payload":{"unresolvedDifferences":[{{{many}}}]}}""");

        IReadOnlyList<ManualFix> fixes = ManualFixes.Build(_dir, null);
        Assert.Equal(ManualFixes.MaxFixes, fixes.Count);
        Assert.Equal("21 smaller differences", fixes[^1].Title);
        Assert.Contains("validation-report.html", fixes[^1].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_or_broken_files_give_an_empty_list_instead_of_an_error()
    {
        Assert.Empty(ManualFixes.Build(Path.Combine(_dir, "nowhere"), Path.Combine(_dir, "nowhere.json")));
        File.WriteAllText(Path.Combine(_dir, "artifacts", "validation-report.json"), "not json");
        Assert.Empty(ManualFixes.Build(_dir, null));
    }
}
