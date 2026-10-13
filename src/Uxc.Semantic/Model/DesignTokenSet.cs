using Uxc.Core.Colors;

namespace Uxc.Semantic.Model;

/// <summary>
/// A design token: a named value used at least <see cref="MinimumUses"/> times with exact equality after tolerance
/// clustering (data-model §10). A token never replaces a differing source value (FR-159).
/// </summary>
/// <typeparam name="T">The value type.</typeparam>
public sealed record DesignToken<T>
{
    /// <summary>The fewest uses that make a value a token.</summary>
    public const int MinimumUses = 3;

    /// <summary>Creates a token.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="usageCount"/> is below <see cref="MinimumUses"/>.</exception>
    public DesignToken(string name, T value, int usageCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfLessThan(usageCount, MinimumUses);
        Name = name;
        Value = value;
        UsageCount = usageCount;
    }

    /// <summary>The token name.</summary>
    public string Name { get; }

    /// <summary>The value.</summary>
    public T Value { get; }

    /// <summary>How many times the value is used.</summary>
    public int UsageCount { get; }
}

/// <summary>A shadow token value, in px.</summary>
public sealed record ShadowValue(double Dx, double Dy, double Blur, double Spread, Color Color);

/// <summary>The design tokens of a mock-up (data-model §10); empty sets are normal.</summary>
public sealed record DesignTokenSet
{
    /// <summary>No tokens.</summary>
    public static DesignTokenSet Empty { get; } = new();

    /// <summary>Colours.</summary>
    public IReadOnlyList<DesignToken<Color>> Colors { get; init; } = [];

    /// <summary>Spacing lengths in px.</summary>
    public IReadOnlyList<DesignToken<double>> Spacing { get; init; } = [];

    /// <summary>Corner radii in px.</summary>
    public IReadOnlyList<DesignToken<double>> Radii { get; init; } = [];

    /// <summary>Shadows.</summary>
    public IReadOnlyList<DesignToken<ShadowValue>> Shadows { get; init; } = [];

    /// <summary>Font sizes in px.</summary>
    public IReadOnlyList<DesignToken<double>> FontSizes { get; init; } = [];

    /// <summary>Font weights.</summary>
    public IReadOnlyList<DesignToken<int>> FontWeights { get; init; } = [];

    /// <summary>Control heights in px.</summary>
    public IReadOnlyList<DesignToken<double>> ControlHeights { get; init; } = [];
}
