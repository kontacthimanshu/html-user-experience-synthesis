using System.Text.RegularExpressions;
using Uxc.Core.Configuration;

namespace Uxc.Core.Tests.Configuration;

// Configuration portion of tasks.md T024 (written first, for T019).
public sealed partial class UxcConfigTests
{
    [Fact]
    public void Defaults_equal_the_json_in_the_run_artifacts_contract()
    {
        // The contract text is the source of truth: parse the JSON block in contracts/run-artifacts.md §6
        // and require it to equal the built-in defaults, so the two can never drift apart.
        string contract = File.ReadAllText(Path.Combine(RepositoryRoot(), "specs", "001-pxr-ux-to-html", "contracts", "run-artifacts.md"));
        string section = contract[contract.IndexOf("## 6. Processing configuration", StringComparison.Ordinal)..];
        string json = JsonBlock().Match(section).Groups[1].Value;

        UxcConfig fromContract = UxcConfigLoader.Parse(json, "run-artifacts.md §6");

        Assert.Equal(UxcConfig.Default, fromContract);
    }

    [Fact]
    public void Defaults_have_the_contract_values()
    {
        UxcConfig c = UxcConfig.Default;

        Assert.Equal("uxc/config@1", c.Schema);
        Assert.Equal(2.0, c.Segmentation.DeltaE00Tolerance);
        Assert.Equal(4, c.Segmentation.MinRegionArea);
        Assert.Equal(3.0, c.Segmentation.MeaningfulContrastDeltaE);
        Assert.False(c.Grammar.EmitProbable);
        Assert.Equal(0.05, c.Grammar.AmbiguityMargin);
        Assert.True(c.LatentBoundaries.Enabled);
        Assert.Equal("md", c.Responsive.StackBelow);
        Assert.Equal(new Breakpoints(576, 768, 992, 1200, 1400), c.Responsive.Breakpoints);
        Assert.Equal(0.99, c.Validation.Threshold);
        Assert.Equal(1.0, c.Validation.AaFloorDeltaE);
        Assert.Equal(new ErrorWeights(0.30, 0.15, 0.15, 0.10, 0.10, 0.15, 0.05), c.Validation.Weights);
        Assert.Equal(5, c.Correction.MaxIterations);
        Assert.Equal(0.001, c.Correction.MinImprovement);
        Assert.Equal(["Inter", "Roboto", "Source Serif 4", "JetBrains Mono", "Arimo"], c.Fonts.Fallbacks);
        Assert.Equal(["Arial", "Helvetica", "Helvetica Neue", "Segoe UI", "Verdana", "Tahoma", "Trebuchet MS", "Calibri", "Georgia", "Times New Roman", "Cambria", "Courier New", "Consolas"], c.Fonts.SystemFaces);
        Assert.Equal("tesseract", c.Ocr.Engine);
        Assert.Equal(0.80, c.Ocr.LineAcceptance);
        Assert.Equal("tools/tessdata/eng.traineddata", c.Ocr.Traineddata);
        Assert.Equal(0.25, c.Output.RasterFallbackWarnRatio);
        Assert.False(c.Output.Interactive);
        Assert.Equal(4096, c.Limits.MaxDimension);
    }

    [Fact]
    public void An_empty_object_yields_the_defaults()
    {
        Assert.Equal(UxcConfig.Default, UxcConfigLoader.Parse("{}", "empty"));
    }

    [Fact]
    public void Partial_sections_override_only_the_given_keys()
    {
        UxcConfig c = UxcConfigLoader.Parse("""{ "segmentation": { "minRegionArea": 8 }, "ocr": { "engine": "none" } }""", "partial");

        Assert.Equal(8, c.Segmentation.MinRegionArea);
        Assert.Equal(2.0, c.Segmentation.DeltaE00Tolerance);   // untouched sibling keeps its default
        Assert.Equal("none", c.Ocr.Engine);
        Assert.Equal(0.80, c.Ocr.LineAcceptance);
        Assert.Equal(UxcConfig.Default.Validation, c.Validation);
    }

    [Fact]
    public void Comments_and_trailing_commas_are_allowed()
    {
        UxcConfig c = UxcConfigLoader.Parse(
            """
            {
              // tighter segmentation for this golden
              "segmentation": { "deltaE00Tolerance": 1.5, },
              /* block comments work too */
            }
            """,
            "commented");

        Assert.Equal(1.5, c.Segmentation.DeltaE00Tolerance);
    }

    [Theory]
    [InlineData("""{ "segmentaton": {} }""", "segmentaton")]                              // misspelt section
    [InlineData("""{ "segmentation": { "minArea": 4 } }""", "minArea")]                  // unknown nested key
    [InlineData("""{ "segmentation": { "DeltaE00Tolerance": 1 } }""", "DeltaE00Tolerance")] // keys are case-sensitive
    [InlineData("""{ "validation": { "weights": { "colour": 0.3 } } }""", "colour")]    // deep unknown key
    public void Unknown_keys_are_refused_and_named(string json, string offendingKey)
    {
        ConfigurationRefusedException e = Assert.Throws<ConfigurationRefusedException>(() => UxcConfigLoader.Parse(json, "my.json"));

        Assert.Contains(offendingKey, e.Found, StringComparison.Ordinal);
        Assert.Contains("my.json", e.Message, StringComparison.Ordinal);
        Assert.Equal(Uxc.Core.Errors.ExitCode.InvalidRequest, e.ExitCode);
        Assert.False(string.IsNullOrWhiteSpace(e.Required));
        Assert.False(string.IsNullOrWhiteSpace(e.Instead));
    }

    [Theory]
    [InlineData("""{ "schema": "uxc/config@2" }""", "schema")]
    [InlineData("""{ "segmentation": { "deltaE00Tolerance": -1 } }""", "segmentation.deltaE00Tolerance")]
    [InlineData("""{ "segmentation": { "minRegionArea": 0 } }""", "segmentation.minRegionArea")]
    [InlineData("""{ "segmentation": { "meaningfulContrastDeltaE": -0.5 } }""", "segmentation.meaningfulContrastDeltaE")]
    [InlineData("""{ "grammar": { "ambiguityMargin": 0.6 } }""", "grammar.ambiguityMargin")]
    [InlineData("""{ "responsive": { "stackBelow": "huge" } }""", "responsive.stackBelow")]
    [InlineData("""{ "responsive": { "breakpoints": { "md": 500 } } }""", "responsive.breakpoints")]
    [InlineData("""{ "validation": { "threshold": 0 } }""", "validation.threshold")]
    [InlineData("""{ "validation": { "threshold": 1.5 } }""", "validation.threshold")]
    [InlineData("""{ "validation": { "aaFloorDeltaE": -1 } }""", "validation.aaFloorDeltaE")]
    [InlineData("""{ "validation": { "textEffectMaxError": 0 } }""", "validation.textEffectMaxError")]
    [InlineData("""{ "validation": { "textEffectMaxError": 1.5 } }""", "validation.textEffectMaxError")]
    [InlineData("""{ "validation": { "weights": { "color": -0.1 } } }""", "validation.weights")]
    [InlineData("""{ "validation": { "weights": { "color": 0, "position": 0, "size": 0, "boundary": 0, "text": 0, "missingRegion": 0, "unexpectedRegion": 0 } } }""", "validation.weights")]
    [InlineData("""{ "correction": { "maxIterations": -1 } }""", "correction.maxIterations")]
    [InlineData("""{ "correction": { "minImprovement": -0.001 } }""", "correction.minImprovement")]
    [InlineData("""{ "fonts": { "fallbacks": [] } }""", "fonts.fallbacks")]
    [InlineData("""{ "ocr": { "engine": "paddle" } }""", "ocr.engine")]
    [InlineData("""{ "ocr": { "lineAcceptance": 0 } }""", "ocr.lineAcceptance")]
    [InlineData("""{ "ocr": { "traineddata": " " } }""", "ocr.traineddata")]
    [InlineData("""{ "fonts": { "fallbacks": ["Inter", ""] } }""", "fonts.fallbacks")]
    [InlineData("""{ "fonts": { "systemFaces": ["Arial", "Evil\"; } body {"] } }""", "fonts.systemFaces")]
    [InlineData("""{ "fonts": { "systemFaces": [""] } }""", "fonts.systemFaces")]
    [InlineData("""{ "grammar": null }""", "grammar")]
    [InlineData("""{ "output": { "rasterFallbackWarnRatio": 2 } }""", "output.rasterFallbackWarnRatio")]
    [InlineData("""{ "limits": { "maxDimension": 0 } }""", "limits.maxDimension")]
    public void Out_of_range_values_are_refused_and_named(string json, string offendingPath)
    {
        ConfigurationRefusedException e = Assert.Throws<ConfigurationRefusedException>(() => UxcConfigLoader.Parse(json, "my.json"));

        Assert.Contains(offendingPath, e.Found, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "segmentation": { "minRegionArea": "four" } }""")]   // wrong type
    [InlineData("""{ "segmentation": """)]                                // truncated
    [InlineData("""[]""")]                                                // not an object
    [InlineData("""null""")]                                              // a null document
    [InlineData("")]
    public void Malformed_json_is_refused(string json)
    {
        Assert.Throws<ConfigurationRefusedException>(() => UxcConfigLoader.Parse(json, "my.json"));
    }

    [Fact]
    public void Load_reads_a_file_and_names_it_in_errors()
    {
        string path = Path.Combine(Path.GetTempPath(), $"uxc-config-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{ "limits": { "maxDimension": 2048 } }""");
            Assert.Equal(2048, UxcConfigLoader.Load(path).Limits.MaxDimension);

            File.WriteAllText(path, """{ "limit": {} }""");
            ConfigurationRefusedException e = Assert.Throws<ConfigurationRefusedException>(() => UxcConfigLoader.Load(path));
            Assert.Contains(path, e.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_missing_file_is_refused()
    {
        Assert.Throws<ConfigurationRefusedException>(() => UxcConfigLoader.Load(Path.Combine(Path.GetTempPath(), $"absent-{Guid.NewGuid():N}.json")));
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Uxc.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root (Uxc.slnx) not found above the test output directory.");
    }

    [GeneratedRegex("```json\\s*(\\{.*?\\})\\s*```", RegexOptions.Singleline)]
    private static partial Regex JsonBlock();
}
