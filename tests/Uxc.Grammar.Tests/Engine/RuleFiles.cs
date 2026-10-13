namespace Uxc.Grammar.Tests.Engine;

/// <summary>Writes rule files into a temporary directory tree, removed on dispose.</summary>
internal sealed class RuleFiles : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "uxc-engine-" + Guid.NewGuid().ToString("N"));

    public RuleFiles() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>A (created) directory under the root.</summary>
    public string Dir(string name)
    {
        string path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Writes <paramref name="json"/> to <paramref name="relative"/> under <paramref name="dir"/>; returns the full path.</summary>
    public static string Write(string dir, string relative, string json)
    {
        string path = Path.GetFullPath(Path.Combine(dir, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
        return path;
    }

    /// <summary>
    /// A valid rule. <paramref name="evidence"/> and <paramref name="thresholds"/> replace whole sections;
    /// <paramref name="extra"/> appends properties. Defaults: geometric features, weights summing to 1, 0.6 / 0.8.
    /// </summary>
    public static string Rule(
        string id, string target = "TextInput", string? evidence = null, string? thresholds = null, string? extra = null,
        string version = "1.0.0", string appliesTo = "[\"Rectangle\", \"RoundedRectangle\", \"Latent\"]") => $$"""
        {
          // written by the engine tests
          "id": "{{id}}", "version": "{{version}}", "target": "{{target}}", "appliesTo": {{appliesTo}},
          "evidence": {{evidence ?? "[{ \"feature\": \"singleLineHeight\", \"weight\": 0.5 }, { \"feature\": \"labelAbove\", \"weight\": 0.5 }]"}},
          "thresholds": {{thresholds ?? "{ \"probable\": 0.6, \"confirmed\": 0.8 }"}}{{(extra is null ? "" : ", " + extra)}},
        }
        """;
}
