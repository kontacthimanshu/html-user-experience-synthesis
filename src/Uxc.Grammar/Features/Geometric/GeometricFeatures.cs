namespace Uxc.Grammar.Features.Geometric;

/// <summary>The generic geometric feature extractors (tasks.md T042), for registration in a <see cref="FeatureRegistry"/>.</summary>
public static class GeometricFeatures
{
    /// <summary>One instance of each geometric extractor, in name order.</summary>
    public static IReadOnlyList<IFeatureExtractor> All { get; } =
    [
        new AdjacentTextRightFeature(),
        new AlignedFormStructureFeature(),
        new AspectRatioFeature(),
        new CapsuleLikeFeature(),
        new CenteredContentFeature(),
        new CircleLikeFeature(),
        new ExpectedPaddingFeature(),
        new ExplicitBorderAbsentFeature(),
        new FillContrastToParentFeature(),
        new InnerTextFeature(),
        new InsideFormFeature(),
        new LabelAboveFeature(),
        new LabelLeftFeature(),
        new LeftInnerPaddingFeature(),
        new MultiLineGeometryFeature(),
        new RectangleLikeFeature(),
        new RepeatedSiblingFeature(),
        new RoundedCornersFeature(),
        new SameWidthAsSiblingsFeature(),
        new SingleLineHeightFeature(),
        new SmallRelativeSizeFeature(),
        new VisibleBoundaryFeature(),
    ];

    /// <summary>Registers every geometric extractor in <paramref name="registry"/>.</summary>
    public static FeatureRegistry RegisterGeometric(this FeatureRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        foreach (IFeatureExtractor extractor in All)
        {
            registry.Register(extractor);
        }

        return registry;
    }
}
