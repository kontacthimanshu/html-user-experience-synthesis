using System.Text.Json;
using Microsoft.Extensions.FileProviders;

namespace Uxc.Web.Services;

/// <summary>
/// One worked example on the Examples page: a mock-up, the screenshot of the page uxc generated from it, and the
/// measured fidelity. The files live in <c>wwwroot/examples/&lt;slug&gt;/</c> (<c>mockup.png</c>, <c>render.png</c> and,
/// for a <see cref="Live"/> example, the generated page under <c>live/</c>).
/// </summary>
public sealed record Example(string Slug, string Title, string Summary, int Width, int Height, double Similarity, bool Passed, bool Live, string? Reason)
{
    /// <summary>The examples folder's address.</summary>
    public string Folder => $"/examples/{Slug}";
}

/// <summary>
/// The worked examples, read once from <c>wwwroot/examples/examples.json</c>. That file and the images next to it are
/// produced by <c>tools/web/build_examples.py</c>, which converts golden mock-ups with the real uxc, so every number
/// on the page is a measured one. Never edit them by hand.
/// </summary>
public sealed class ExampleCatalog
{
    /// <summary>The manifest's path under wwwroot.</summary>
    public const string ManifestPath = "examples/examples.json";

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private readonly Lazy<IReadOnlyList<Example>> _examples;

    /// <summary>Reads the catalog from the site's web root.</summary>
    public ExampleCatalog(IWebHostEnvironment environment, ILogger<ExampleCatalog> log)
    {
        ArgumentNullException.ThrowIfNull(environment);
        _examples = new Lazy<IReadOnlyList<Example>>(() => Load(environment.WebRootFileProvider, log));
    }

    /// <summary>Every example, conversions that met the guarantee first, otherwise in the manifest's order.</summary>
    public IReadOnlyList<Example> All => _examples.Value;

    private static IReadOnlyList<Example> Load(IFileProvider files, ILogger log)
    {
        IFileInfo manifest = files.GetFileInfo(ManifestPath);
        if (!manifest.Exists)
        {
            log.LogWarning("No {Manifest}: the Examples page is empty", ManifestPath);
            return [];
        }

        try
        {
            using Stream stream = manifest.CreateReadStream();
            Example[] examples = JsonSerializer.Deserialize<Example[]>(stream, Json) ?? [];
            return [.. examples
                .Where(e => IsSlug(e.Slug) && files.GetFileInfo($"examples/{e.Slug}/mockup.png").Exists && files.GetFileInfo($"examples/{e.Slug}/render.png").Exists)
                .OrderByDescending(e => e.Passed)];   // stable: otherwise the curated order of build_examples.py
        }
        catch (JsonException e)
        {
            log.LogError(e, "{Manifest} is not valid: the Examples page is empty", ManifestPath);
            return [];
        }
    }

    private static bool IsSlug(string? slug) =>
        !string.IsNullOrEmpty(slug) && slug.Length <= 64 && slug.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');
}
