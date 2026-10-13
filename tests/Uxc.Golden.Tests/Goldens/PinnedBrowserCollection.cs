namespace Uxc.Golden.Tests.Goldens;

/// <summary>
/// The golden self-checks that launch the pinned browser to re-render their fixture. They run one at a time and not beside
/// the assembly's other tests: five browsers rendering at once, while the rest of the solution's tests run, starved Chrome
/// past the 30 s DevTools command timeout (T103).
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PinnedBrowserCollection
{
    /// <summary>The collection's name.</summary>
    public const string Name = "Pinned browser";
}
