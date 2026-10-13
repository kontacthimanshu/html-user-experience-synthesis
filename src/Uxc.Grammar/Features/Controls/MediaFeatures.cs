using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Primitives.Content;
using Uxc.Vom;
using static Uxc.Grammar.Features.Controls.ControlPixels;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Controls;

/// <summary>
/// <c>photographicTexture</c>: the element holds photographic content: many distinct colours (each channel quantised to 16
/// levels) among its pixels inside its shape (within a round shape's circle), 16 → 0 to 48 → 1. A glyph, a flat fill or
/// a gradient band has a handful; a photograph's grain gives hundreds (tasks.md T094). An element the
/// <see cref="MediaClassifier"/> classified (tasks.md T159) takes its verdict instead, which weighs grain and tone rather than
/// colour count: 1 for a <see cref="MediaKind.PhotographicImage"/>, 0 for any other kind. A smooth photograph has few
/// quantised colours, a sub-pixel-rendered icon many.
/// </summary>
public sealed class PhotographicTextureFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "photographicTexture";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.Media is MediaKind media)
        {
            return media == MediaKind.PhotographicImage ? new(1, "media classifier: photographic image") : new(0, $"media classifier: {media}");
        }

        if (context.Pixels is not PixelMatrix m || !Analysable(element, context) || IsText(element))
        {
            return new(0, context.Pixels is null ? "no pixels" : IsText(element) ? "text" : "too large to read");
        }

        Box b = element.Bounds;
        double radius = Math.Min(ShapeRadius(element, context), Math.Min(b.Width, b.Height) / 2.0);
        HashSet<int> colours = [];
        for (int y = b.Y; y < b.Bottom; y++)
        {
            for (int x = b.X; x < b.Right; x++)
            {
                // Inside the rounded shape: within the corner radius of the nearest point of the inner rectangle.
                double px = x + 0.5, py = y + 0.5;
                double nx = Math.Clamp(px, b.X + radius, b.Right - radius), ny = Math.Clamp(py, b.Y + radius, b.Bottom - radius);
                if (radius > 0 && Math.Pow(px - nx, 2) + Math.Pow(py - ny, 2) > radius * radius)
                {
                    continue;
                }

                Color k = At(m, x, y);
                colours.Add(((k.R >> 4) << 8) | ((k.G >> 4) << 4) | (k.B >> 4));
            }
        }

        return new(Ramp(colours.Count, 16, 48), $"{colours.Count} distinct colours (16 levels per channel)");
    }
}

/// <summary>
/// <c>enclosingOutline</c>: an outline encloses the element close to every side, as a checkbox's square or a radio's circle
/// does: of the twelve inward edge rays (<see cref="ControlPixels.EdgeRays"/>), the share stopping within 15 % of the
/// element's size, 0.75 → 0 to 1 → 1. A free-standing glyph (an icon) leaves rays running past its strokes (tasks.md T094).
/// </summary>
public sealed class EnclosingOutlineFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "enclosingOutline";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        IReadOnlyList<(Color Colour, int Depth)> rays = IsText(element) ? [] : EdgeRays(element, context);
        if (rays.Count == 0)
        {
            return new(0, IsText(element) ? "text" : "no pixels");
        }

        double near = Math.Max(1, 0.15 * Math.Min(element.Bounds.Width, element.Bounds.Height));
        int close = rays.Count(r => r.Depth >= 0 && r.Depth <= near);
        double share = close / (double)rays.Count;
        return new(Ramp(share, 0.75, 1), $"{close} of {rays.Count} edge rays stop within {F(near)}px");
    }
}

/// <summary>
/// <c>mediaKind</c>: the <see cref="MediaClassifier"/> put the element in the kind named by the <c>kind</c> parameter (a
/// <see cref="MediaKind"/> name): 1 when it did, else 0 (tasks.md T159; FR-099). Only icon and image regions have a media kind;
/// a <c>kind</c> that names no media kind (or none) scores 0 and says so.
/// </summary>
public sealed class MediaKindFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "mediaKind";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(parameters);
        string wanted = parameters.GetString("kind", string.Empty);
        if (!Enum.GetNames<MediaKind>().Contains(wanted, StringComparer.Ordinal))
        {
            return new(0, $"the kind parameter '{wanted}' names no media kind");
        }

        MediaKind kind = Enum.Parse<MediaKind>(wanted);

        return element.Media is MediaKind media
            ? new(media == kind ? 1 : 0, $"media classifier: {media}")
            : new(0, "no media kind");
    }
}
