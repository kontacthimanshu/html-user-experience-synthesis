using Uxc.Primitives.Shapes;
using Uxc.Spatial;
using Uxc.Vom;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.TextRoles;

// Text-role features (tasks.md T065): what distinguishes a heading, a label and a paragraph among the text lines of a
// page. They measure a text line against the page's own body text: the median x-height and stroke width of the text
// lines that are not drawn inside controls (values, options and captions are a separate typographic population). So
// they are scale-free (identical at 1× and 2×) and independent of the rule's resolution. Every feature is 0 for elements
// that are not text.

/// <summary>Shared text measurements.</summary>
internal static class TextMeasure
{
    /// <summary>The line's x-height: its measured x-height, else half its height.</summary>
    public static double XHeight(VomElement e) => e.Text is { XHeight: > 0 } t ? t.XHeight : e.Bounds.Height / 2.0;

    /// <summary>
    /// Whether a text line runs top to bottom (vertical writing, T212): at least three times taller than wide and at least four
    /// of its x-heights long (a vertical line's x band runs across it, so its x-height is measured in the widths).
    /// </summary>
    public static bool Vertical(VomElement e) =>
        e.PrimitiveType == PrimitiveType.TextRegion && e.Bounds.Height >= 3 * e.Bounds.Width && e.Bounds.Height >= 4 * XHeight(e);

    /// <summary>The line's stroke width, else a tenth of its height.</summary>
    public static double Stroke(VomElement e) => e.Text is { StrokeWidth: > 0 } t ? t.StrokeWidth : e.Bounds.Height / 10.0;

    /// <summary>The page's body text: text lines not drawn inside a control; all text lines when every line is inside one.</summary>
    public static IReadOnlyList<VomElement> BodyLines(InferenceContext context)
    {
        VomElement[] outside = [.. context.TextLines.Where(t => !InsideControlFeature.IsInside(t, context))];
        return outside.Length > 0 ? outside : context.TextLines;
    }

    /// <summary>
    /// The page's running text: its body lines that are part of a block of stacked lines or long (at least
    /// <see cref="RunningLength"/> x-heights), when there are two or more; else every body line. Headings, labels and
    /// specimens are short single lines; measured against all of them, a subsection title among larger specimens reads as
    /// body-sized.
    /// </summary>
    public static IReadOnlyList<VomElement> RunningLines(InferenceContext context)
    {
        IReadOnlyList<VomElement> body = BodyLines(context);
        VomElement[] running = [.. body.Where(t => Length(t) >= RunningLength || StackedTextLinesFeature.Stacked(t, context).Count > 0)];
        return running.Length >= 2 ? running : body;
    }

    /// <summary>The length, in x-heights, from which a single line counts as running text.</summary>
    public const double RunningLength = 25;

    /// <summary>The median of <paramref name="select"/> over the page's running text (<see cref="RunningLines"/>; 1 without text).</summary>
    public static double PageMedian(InferenceContext context, Func<VomElement, double> select)
    {
        double[] values = [.. RunningLines(context).Select(select).Where(v => v > 0).Order()];
        return values.Length == 0 ? 1 : values.Length % 2 == 1 ? values[values.Length / 2] : (values[(values.Length / 2) - 1] + values[values.Length / 2]) / 2;
    }

    /// <summary>The line's x-height as a multiple of the page's median.</summary>
    public static double SizeRatio(VomElement e, InferenceContext context) => XHeight(e) / PageMedian(context, XHeight);

    /// <summary>The line's stroke as a multiple of the page's median.</summary>
    public static double WeightRatio(VomElement e, InferenceContext context) => Stroke(e) / PageMedian(context, Stroke);

    /// <summary>The line's length in x-heights (about two glyphs per x-height unit of width).</summary>
    public static double Length(VomElement e) => e.Bounds.Width / XHeight(e);

    /// <summary>True for a box-like control candidate: a rectangle, rounded rectangle, convex polygon or latent element, not the page.</summary>
    public static bool IsControlBox(VomElement e, InferenceContext context) =>
        e.Id != context.Vom.Root.Id && (IsBox(e) || e.PrimitiveType == PrimitiveType.Polygon);

    /// <summary>A gap score: 1 up to <paramref name="full"/> x-heights, 0 from <paramref name="none"/>.</summary>
    public static double GapScore(double gap, double xHeight, double full, double none) => Ramp(gap / xHeight, none, full);
}

/// <summary><c>largerThanBodyText</c>: x-height above the page's body-text median (1.1× → 0 to 1.4× → 1).</summary>
public sealed class LargerThanBodyTextFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "largerThanBodyText";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!IsText(element))
        {
            return new(0, "not text");
        }

        double ratio = TextMeasure.SizeRatio(element, context);
        return new(Ramp(ratio, 1.1, 1.4), $"x-height {F(TextMeasure.XHeight(element))}px = {F(ratio)}× the page's body text");
    }
}

/// <summary><c>bodySizedText</c>: x-height near the page median (0.75–1.15× → 1, falling to 0 a quarter beyond).</summary>
public sealed class BodySizedTextFeature : IFeatureExtractor
{
    private static readonly Geometric.Band Body = new(0.75, 1.15, 0.25, 0.25);

    /// <inheritdoc />
    public string Name => "bodySizedText";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!IsText(element))
        {
            return new(0, "not text");
        }

        double ratio = TextMeasure.SizeRatio(element, context);
        return new(Body.Score(ratio), $"x-height {F(ratio)}× the page's body text");
    }
}

/// <summary>
/// <c>textSizeRank</c>: the relative size rank among the page's body text lines (outside controls): the share of other
/// lines with a smaller x-height (lines within 5 % count as ties, half each). The largest text on the page scores 1.
/// </summary>
public sealed class TextSizeRankFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "textSizeRank";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!IsText(element))
        {
            return new(0, "not text");
        }

        double own = TextMeasure.XHeight(element);
        double[] others = [.. TextMeasure.BodyLines(context).Where(t => t.Id != element.Id).Select(TextMeasure.XHeight)];
        if (others.Length == 0)
        {
            return new(1, "the only text on the page");
        }

        double rank = others.Sum(o => Math.Abs(o - own) <= 0.05 * own ? 0.5 : o < own ? 1 : 0) / others.Length;
        return new(rank, $"larger than {F(rank * 100)} % of the page's other text lines");
    }
}

/// <summary><c>heavierThanBodyText</c>: stroke width above the page median (1.15× → 0 to 1.5× → 1): bold or display text.</summary>
public sealed class HeavierThanBodyTextFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "heavierThanBodyText";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!IsText(element))
        {
            return new(0, "not text");
        }

        double ratio = TextMeasure.WeightRatio(element, context);
        return new(Ramp(ratio, 1.15, 1.5), $"stroke {F(TextMeasure.Stroke(element))}px = {F(ratio)}× the page's body text");
    }
}

/// <summary><c>regularWeightText</c>: stroke width no heavier than the page median (the complement of <c>heavierThanBodyText</c>).</summary>
public sealed class RegularWeightTextFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "regularWeightText";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!IsText(element))
        {
            return new(0, "not text");
        }

        double ratio = TextMeasure.WeightRatio(element, context);
        return new(Ramp(ratio, 1.5, 1.15), $"stroke {F(ratio)}× the page's body text");
    }
}

/// <summary><c>shortText</c>: a short line, a few words (length 6 x-heights → 1 to 14 → 0).</summary>
public sealed class ShortTextFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "shortText";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!IsText(element))
        {
            return new(0, "not text");
        }

        double length = TextMeasure.Length(element);
        return new(Ramp(length, 14, 6), $"line {F(element.Bounds.Width)}px = {F(length)} x-heights long");
    }
}

/// <summary><c>longText</c>: a long line, a sentence (length 8 x-heights → 0 to 16 → 1).</summary>
public sealed class LongTextFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "longText";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!IsText(element))
        {
            return new(0, "not text");
        }

        double length = TextMeasure.Length(element);
        return new(Ramp(length, 8, 16), $"line {F(element.Bounds.Width)}px = {F(length)} x-heights long");
    }
}

/// <summary>
/// <c>verticalText</c>: the line runs top to bottom (vertical writing-mode, a sidebar caption; T212): at least three times taller than
/// wide and four x-heights long. 1, else 0.
/// </summary>
public sealed class VerticalTextFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "verticalText";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters) =>
        TextMeasure.Vertical(element)
            ? new(1, $"a vertical line {element.Bounds.Width}×{element.Bounds.Height}px, {F(element.Bounds.Height / TextMeasure.XHeight(element))} x-heights long")
            : new(0, "not a vertical text line");
}

/// <summary>
/// <c>labelsControl</c>: proximity to a control it can label: the nearest element below is a control box, close
/// (≤ 2.5 x-heights → 1, 6 → 0) and left-aligned with it; or the nearest element to the right is a control box, close
/// (≤ 3 → 1, 8 → 0) and vertically aligned. The better of the two.
/// </summary>
public sealed class LabelsControlFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "labelsControl";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!IsText(element) || InsideControlFeature.IsInside(element, context))
        {
            return new(0, IsText(element) ? "inside a control" : "not text");
        }

        if (TextMeasure.Vertical(element))
        {
            return new(0, "vertical text labels no control (T212)");
        }

        double xh = TextMeasure.XHeight(element);
        double tolerance = Math.Max(context.Vom.ScaleFactor, 0.2 * xh);
        (double below, string belowDetail) = (0, "no control below");
        if (Nearest(element, context, RelationKind.Above) is (VomElement under, SpatialRelationship edge) && TextMeasure.IsControlBox(under, context))
        {
            double dx = Math.Abs(under.Bounds.X - element.Bounds.X);
            double aligned = dx <= tolerance ? 1 : Ramp(dx, 2 * xh, tolerance);
            below = TextMeasure.GapScore(edge.Measure, xh, 2.5, 6) * aligned;
            belowDetail = $"control {under.Id} {F(edge.Measure)}px below (Δx {F(dx)}px)";
            if (below > 0 && SectionHeadingAboveControlFeature.Rank(element, under, context) >= 0.5)
            {
                (below, belowDetail) = (0, $"ranks as a section heading above control {under.Id}, not its label (T214)");
            }
        }

        (double right, string rightDetail) = (0, "no control to the right");
        if (Nearest(element, context, RelationKind.LeftOf) is (VomElement beside, SpatialRelationship side) && TextMeasure.IsControlBox(beside, context))
        {
            double dy = Math.Abs(beside.Bounds.Y + (beside.Bounds.Height / 2.0) - (element.Bounds.Y + (element.Bounds.Height / 2.0)));
            double aligned = dy <= Math.Max(tolerance, beside.Bounds.Height / 4.0) ? 1 : Ramp(dy, beside.Bounds.Height / 2.0, tolerance);
            right = TextMeasure.GapScore(side.Measure, xh, 3, 8) * aligned;
            rightDetail = $"control {beside.Id} {F(side.Measure)}px to the right";
        }

        return below >= right ? new(below, belowDetail) : new(right, rightDetail);
    }
}

/// <summary>
/// <c>sectionHeadingAboveControl</c>: the text over a single-line control ranks as a section heading rather than the control's
/// label (T214; FR-215, research R-021). It must be clearly larger and clearly heavier than the control's own text, and set
/// further above it than a label is: x-height 1.2 → 0 to 1.35 → 1 times it, stroke 1.2 → 0 to 1.45 → 1 times it, and a gap of
/// 0.9 → 0 to 1.15 → 1 of its own x-heights (the product; labels sit within one x-height of their field). A multi-line control
/// (a text area) is no measure. Measured against the field's own text, it holds however
/// the page's body text measures. Labels are the field text's size or smaller: on the goldens the largest is 1.25×, and only
/// panel titles and section headings reach 1.35×. 0 without a control directly below, or without text in it.
/// </summary>
public sealed class SectionHeadingAboveControlFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "sectionHeadingAboveControl";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!IsText(element) || InsideControlFeature.IsInside(element, context))
        {
            return new(0, IsText(element) ? "inside a control" : "not text");
        }

        if (Nearest(element, context, RelationKind.Above) is not (VomElement under, _) || !TextMeasure.IsControlBox(under, context))
        {
            return new(0, "no control directly below");
        }

        VomElement? inner = context.Children(under).FirstOrDefault(c => IsText(c) && c.Text is { XHeight: > 0 });
        if (inner is null || element.Text is not { XHeight: > 0 } own)
        {
            return new(0, $"control {under.Id} holds no text to rank against");
        }

        double size = own.XHeight / inner.Text!.XHeight, weight = own.StrokeWidth / Math.Max(1, inner.Text.StrokeWidth);
        double gap = (under.Bounds.Y - element.Bounds.Bottom) / own.XHeight;
        return new(Rank(element, under, context), $"x-height {F(size)}×, stroke {F(weight)}× the text of control {under.Id} below, {F(gap)} x-heights above it");
    }

    /// <summary>The section-heading rank of <paramref name="text"/> over <paramref name="control"/>: 0 to 1 (see the class remarks).</summary>
    public static double Rank(VomElement text, VomElement control, InferenceContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(control);
        VomElement[] texts = context is null ? [] : [.. context.Children(control).Where(c => IsText(c) && c.Text is { XHeight: > 0 })];
        if (texts.Length != 1 || text.Text is not { XHeight: > 0 } own)
        {
            return 0;   // no text to rank against, or several lines (a text area's content is no measure of a heading)
        }

        var inner = texts[0].Text!;
        double gap = (control.Bounds.Y - text.Bounds.Bottom) / own.XHeight;
        return control.Bounds.Height > 6 * inner.XHeight
            ? 0   // a multi-line control (a text area): its smaller text says nothing about a heading above it
            : Ramp(own.XHeight / inner.XHeight, 1.2, 1.35) * Ramp(own.StrokeWidth / Math.Max(1, inner.StrokeWidth), 1.2, 1.45) * Ramp(gap, 0.9, 1.15);
    }
}

/// <summary><c>belowControl</c>: the nearest element above is a control box, close (≤ 2.5 x-heights → 1, 6 → 0): help or validation text.</summary>
public sealed class BelowControlFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "belowControl";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!IsText(element) || InsideControlFeature.IsInside(element, context))
        {
            return new(0, IsText(element) ? "inside a control" : "not text");
        }

        if (Nearest(element, context, RelationKind.Below) is not (VomElement over, SpatialRelationship edge) || !TextMeasure.IsControlBox(over, context))
        {
            return new(0, "no control directly above");
        }

        return new(TextMeasure.GapScore(edge.Measure, TextMeasure.XHeight(element), 2.5, 6), $"control {over.Id} {F(edge.Measure)}px above");
    }
}

/// <summary>
/// <c>insideControl</c>: the text is drawn inside a control box (a value, placeholder or caption), not beside it. The box
/// must be of control height around the line (<see cref="MaxControlHeight"/>): a card or panel holding text is not a control.
/// </summary>
public sealed class InsideControlFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "insideControl";

    /// <summary>
    /// The tallest parent, as a multiple of the line's height, that is still a control around it rather than a card, panel
    /// or form holding it: single-line inputs and buttons are 2–4 line heights tall.
    /// </summary>
    public const double MaxControlHeight = 4.5;

    /// <summary>Whether <paramref name="element"/>'s parent is a control box: a box of control height around the line.</summary>
    internal static bool IsInside(VomElement element, InferenceContext context) =>
        context.Parent(element) is VomElement parent && TextMeasure.IsControlBox(parent, context)
        && parent.Bounds.Height <= MaxControlHeight * element.Bounds.Height;

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters) =>
        IsText(element) && IsInside(element, context)
            ? new(1, $"inside {element.ParentId}")
            : new(0, IsText(element) ? "not inside a control" : "not text");
}

/// <summary>
/// <c>stackedTextLines</c>: the line count of a block: 1 when another text line of the same size sits directly above or
/// below (gap ≤ 1 x-height), left-aligned and overlapping, so the line is part of a multi-line paragraph; else 0.
/// </summary>
public sealed class StackedTextLinesFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "stackedTextLines";

    /// <summary>The text lines stacked with <paramref name="element"/> in one block.</summary>
    internal static IReadOnlyList<VomElement> Stacked(VomElement element, InferenceContext context)
    {
        double xh = TextMeasure.XHeight(element), tolerance = Math.Max(context.Vom.ScaleFactor, 0.4 * xh);
        return [.. context.TextLines.Where(t => t.Id != element.Id
            && Math.Abs(TextMeasure.XHeight(t) - xh) <= 0.15 * xh
            && Math.Abs(t.Bounds.X - element.Bounds.X) <= tolerance
            && Math.Min(t.Bounds.Right, element.Bounds.Right) > Math.Max(t.Bounds.X, element.Bounds.X)
            && Math.Max(t.Bounds.Y - element.Bounds.Bottom, element.Bounds.Y - t.Bounds.Bottom) is int gap && gap >= 0 && gap <= xh)];
    }

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!IsText(element))
        {
            return new(0, "not text");
        }

        IReadOnlyList<VomElement> stacked = Stacked(element, context);
        return stacked.Count > 0
            ? new(1, $"one of {stacked.Count + 1}+ stacked lines ({string.Join(", ", stacked.Select(s => s.Id))})")
            : new(0, "a single line");
    }
}

/// <summary><c>singleTextLine</c>: no same-size line stacked directly above or below (the complement of <c>stackedTextLines</c>).</summary>
public sealed class SingleTextLineFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "singleTextLine";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters) =>
        !IsText(element) ? new(0, "not text")
        : StackedTextLinesFeature.Stacked(element, context).Count == 0 ? new(1, "a single line") : new(0, "part of a multi-line block");
}

/// <summary>
/// <c>leadsContainer</c>: the line is the first thing in its container: no sibling lies above it (wholly above its top),
/// graphics apart; or it leads a section: right above it is text at least 1.2× its x-height, left-aligned with it, and right
/// below it smaller text (a heading ladder: page title, section heading, subsection title, then what they head). Titles of pages, panels and cards lead their container; a label leads only a field group, and is told
/// apart by <c>labelsControl</c>. A graphic — a media element (icon, logo, illustration, photograph) holding nothing — may
/// stand above a title without displacing it: a sign-in card's logo over "Sign in", a card's image over its title.
/// </summary>
public sealed class LeadsContainerFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "leadsContainer";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!IsText(element))
        {
            return new(0, "not text");
        }

        VomElement[] over = [.. context.Siblings(element).Where(s => s.Bounds.Bottom <= element.Bounds.Y).OrderByDescending(s => s.Bounds.Bottom).ThenBy(s => s.Id)];
        VomElement? above = over.FirstOrDefault(s => !Graphic(s));
        string past = over.Length > 0 && above is null ? $" (below graphic {string.Join(", ", over.Select(s => s.Id))})" : string.Empty;
        if (above is null)
        {
            return new(1, $"the first element of {element.ParentId?.ToString() ?? "the page"}{past}");
        }

        // The next rung of a heading ladder leads its own section: the text right above is clearly larger and left-aligned
        // with it, and the text right below, what it heads, is smaller (a page title over a section heading over a subsection
        // title over a label). A label above its field, or body text, heads no smaller text.
        double x = TextMeasure.XHeight(element);
        VomElement? below = context.Siblings(element).Where(s => s.Bounds.Y >= element.Bounds.Bottom && !Graphic(s))
            .OrderBy(s => s.Bounds.Y).ThenBy(s => s.Id).FirstOrDefault();
        return IsText(above) && TextMeasure.XHeight(above) >= 1.2 * x && Math.Abs(above.Bounds.X - element.Bounds.X) <= Math.Max(2 * context.Vom.ScaleFactor, 0.5 * x)
            && below is not null && IsText(below) && TextMeasure.XHeight(below) < x
            ? new(1, $"leads a section below larger text {above.Id}, left-aligned with it, over smaller text {below.Id}")
            : new(0, $"{above.Id} lies above it in its container");
    }

    // A media element (an icon, a logo, an illustration, a photograph) with nothing inside it.
    private static bool Graphic(VomElement e) =>
        e.ChildIds.Count == 0 && (e.Media is not null || e.PrimitiveType is PrimitiveType.IconRegion or PrimitiveType.ImageRegion);
}

/// <summary>The text-role feature extractors (tasks.md T065), for registration in a <see cref="FeatureRegistry"/>.</summary>
public static class TextRoleFeatures
{
    /// <summary>One instance of each text-role extractor, in name order.</summary>
    public static IReadOnlyList<IFeatureExtractor> All { get; } =
    [
        new BelowControlFeature(),
        new BodySizedTextFeature(),
        new HeavierThanBodyTextFeature(),
        new InsideControlFeature(),
        new LabelsControlFeature(),
        new LargerThanBodyTextFeature(),
        new LeadsContainerFeature(),
        new LongTextFeature(),
        new RegularWeightTextFeature(),
        new ShortTextFeature(),
        new SingleTextLineFeature(),
        new StackedTextLinesFeature(),
        new TextSizeRankFeature(),
        new VerticalTextFeature(),
        new SectionHeadingAboveControlFeature(),
    ];

    /// <summary>Registers every text-role extractor in <paramref name="registry"/>.</summary>
    public static FeatureRegistry RegisterTextRoles(this FeatureRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        foreach (IFeatureExtractor extractor in All)
        {
            registry.Register(extractor);
        }

        return registry;
    }
}
