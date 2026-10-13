namespace Uxc.Grammar.Features.Controls;

/// <summary>
/// The control-specific feature extractors (tasks.md T083; <c>containsChildControls</c> from T085, <c>sameSizeSiblings</c>
/// from T088, <c>captionInside</c> from T092, the button features from T093, the media features from T094), for
/// registration in a <see cref="FeatureRegistry"/>. Most read a control's interior pixels
/// (<see cref="InferenceContext.Pixels"/>) and score 0 without them; the structural ones (<c>containsChildControls</c>,
/// <c>sameSizeSiblings</c>, <c>amongControls</c>) do not, and <c>captionInside</c> counts a text child before reading pixels.
/// </summary>
public static class ControlFeatures
{
    /// <summary>One instance of each control extractor, in name order.</summary>
    public static IReadOnlyList<IFeatureExtractor> All { get; } =
    [
        new AmongControlsFeature(),
        new ButtonEmphasisFeature(),
        new ButtonVariantFeature(),
        new CaptionInsideFeature(),
        new CenterDotPresentFeature(),
        new CheckGlyphInsideFeature(),
        new ContainsChildControlsFeature(),
        new FilledInteriorFeature(),
        new FilledProgressPortionFeature(),
        new IndeterminateBarFeature(),
        new InnerCircleInCapsuleFeature(),
        new InnerCirclePositionFeature(),
        new LongThinTrackFeature(),
        new MagnifierIconLeftFeature(),
        new MaskedDotsFeature(),
        new MediaKindFeature(),
        new NumericSpinnerFeature(),
        new OptionRowsStackedFeature(),
        new PlaceholderLikeTextFeature(),
        new ResizeAffordanceFeature(),
        new RowSelectionHighlightFeature(),
        new EnclosingOutlineFeature(),
        new PhotographicTextureFeature(),
        new SameSizeSiblingsFeature(),
        new ScrollbarAffordanceFeature(),
        new SelectIndicatorRightFeature(),
        new ThumbOnTrackFeature(),
        new UnderlinedTextFeature(),
    ];

    /// <summary>Registers every control extractor in <paramref name="registry"/>.</summary>
    public static FeatureRegistry RegisterControls(this FeatureRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        foreach (IFeatureExtractor extractor in All)
        {
            registry.Register(extractor);
        }

        return registry;
    }
}
