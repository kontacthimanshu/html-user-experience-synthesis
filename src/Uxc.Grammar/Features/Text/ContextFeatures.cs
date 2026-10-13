using System.Globalization;
using System.Text.Json;
using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Grammar.Features.Controls;
using Uxc.Grammar.Features.TextRoles;
using Uxc.Primitives.Shapes;
using Uxc.Vom;
using static Uxc.Grammar.Features.Geometric.Measure;

namespace Uxc.Grammar.Features.Text;

// Context features for styled non-interactive text (tasks.md T186; FR-210, FR-211, research R-021). They separate tags, chips,
// status labels, ribbons and decorative text from look-alike controls by where an element sits and what is around it rather
// than by its shape: table cells and data columns, metadata rows, toolbars and form footers, repetition with varied words,
// action wording, size against the page's controls, affordance and dismiss glyphs, oversized faint lettering, rotated
// baselines and numeric content. Lengths are measured in the element's x-height (or its own size), so 1× and 2× agree.
// The OCR-based features (actionWording, numericOnlyContent) score 0 when the context carries no recognised text.

/// <summary>Shared measurements for the context features.</summary>
internal static class TextContext
{
    /// <summary>The element's text lines: itself when it is text, else the text inside it.</summary>
    public static IReadOnlyList<VomElement> OwnText(VomElement e, InferenceContext c) => IsText(e) ? [e] : InnerText(e, c);

    /// <summary>The element's recognised text (its lines joined left to right), or null when none was recognised.</summary>
    public static string? Recognized(VomElement e, InferenceContext c)
    {
        string?[] parts = [c.RecognizedText(e.Id), .. OwnText(e, c).Where(t => t.Id != e.Id).OrderBy(t => t.Bounds.Y).ThenBy(t => t.Bounds.X).Select(t => c.RecognizedText(t.Id))];
        string[] found = [.. parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim())];
        return found.Length == 0 ? null : string.Join(' ', found);
    }

    /// <summary>The element's x-height scale (its own, its text's, or the page's).</summary>
    public static double XScale(VomElement e, InferenceContext c) => Math.Max(c.Vom.ScaleFactor, Scale(e, c, FeatureParameters.Empty));

    private static double VerticalOverlap(Box a, Box b) => Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y));

    private static double HorizontalOverlap(Box a, Box b) => Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X));

    /// <summary>The element's container: its nearest box-like ancestor, else the page.</summary>
    public static VomElement Container(VomElement e, InferenceContext c)
    {
        VomElement? p = c.Parent(e);
        while (p is not null && p.Id != c.Vom.Root.Id && !IsBox(p))
        {
            p = c.Parent(p);
        }

        return p ?? c.Vom.Root;
    }

    /// <summary>
    /// The element's peers: the visible units of its container, whatever grouping the detector put between them — every
    /// descendant reached without passing through a box (a box is a unit; what is inside it is not), other than the element,
    /// its ancestors and its own content.
    /// </summary>
    public static IReadOnlyList<VomElement> Peers(VomElement e, InferenceContext c)
    {
        VomElement container = Container(e, c);
        List<VomElement> units = [];
        Stack<VomElement> open = new(c.Children(container).Reverse());
        while (open.Count > 0)
        {
            VomElement x = open.Pop();
            if (x.Id == e.Id || IsEdgeArtefact(container, x))
            {
                continue;
            }

            if (IsBox(x) || IsText(x) || x.ChildIds.Count == 0)
            {
                if (!c.Vom.IsDescendantOf(e.Id, x.Id))
                {
                    units.Add(x);
                }
                else
                {
                    foreach (VomElement child in c.Children(x).Reverse())
                    {
                        open.Push(child);
                    }
                }
            }
            else
            {
                foreach (VomElement child in c.Children(x).Reverse())
                {
                    open.Push(child);
                }
            }
        }

        return [.. units.OrderBy(u => u.Id)];
    }

    /// <summary>
    /// The optional <c>maxHeight</c> parameter (x-heights) of the placement and repetition features: a box taller than it is
    /// out of scope, so a rule can ask about tag-sized pills (about 2.5 x-heights) without also catching real buttons (about
    /// 4.5) in a row, a table or beside a link. Returns the refusal, or null when the element is in scope (text always is).
    /// </summary>
    public static FeatureValue? AboveMaxHeight(VomElement e, InferenceContext c, FeatureParameters p)
    {
        double max = p.GetDouble("maxHeight", double.PositiveInfinity), height = e.Bounds.Height / XScale(e, c);
        return !IsText(e) && height > max ? new(0, $"{F(height)} x-heights tall, above the maxHeight {F(max)}") : null;
    }

    /// <summary>Peers on the element's row: overlapping it vertically by at least half the smaller height.</summary>
    public static IReadOnlyList<VomElement> RowMates(VomElement e, InferenceContext c) =>
        [.. Peers(e, c).Where(p => VerticalOverlap(p.Bounds, e.Bounds) >= 0.5 * Math.Min(p.Bounds.Height, e.Bounds.Height))];

    /// <summary>Peers in the element's column: overlapping it horizontally by at least half the narrower, on other rows.</summary>
    public static IReadOnlyList<VomElement> ColumnMates(VomElement e, InferenceContext c) =>
        [.. Peers(e, c).Where(p => VerticalOverlap(p.Bounds, e.Bounds) == 0 && HorizontalOverlap(p.Bounds, e.Bounds) >= 0.5 * Math.Min(p.Bounds.Width, e.Bounds.Width))];

    /// <summary>
    /// A box-like unit: a rectangle, rounded rectangle or latent box, an icon region (a small pill and its word are often
    /// detected as one), or a filled composite.
    /// </summary>
    public static bool BoxLike(VomElement e) =>
        IsBox(e) || e.PrimitiveType == PrimitiveType.IconRegion || (e.PrimitiveType == PrimitiveType.CompositeRegion && e.Fill is not null);

    /// <summary>Whether two elements are alike in shape: the same kind (text, or box-like), heights within 20 %.</summary>
    public static bool Alike(VomElement a, VomElement b) =>
        IsText(a) == IsText(b) && (IsText(a) || (BoxLike(a) && BoxLike(b))) && Math.Abs(a.Bounds.Height - b.Bounds.Height) <= 0.2 * Math.Max(a.Bounds.Height, b.Bounds.Height);

    /// <summary>
    /// The element's container when it is a footer band (T210): a box split off below its card by a separator rule, directly
    /// under a sibling region of the same width (any shape: a ribbon may cut the card's corner; edges within two device px, the gap
    /// at most three, the rule) and at most half as tall.
    /// Segmentation splits a card along its footer rule, so the rule itself is gone and the band is what remains of it.
    /// </summary>
    public static VomElement? FooterBand(VomElement e, InferenceContext c)
    {
        if (c.Parent(e) is not VomElement band || band.Id == c.Vom.Root.Id || !BoxLike(band))
        {
            return null;
        }

        double px = 2 * c.Vom.ScaleFactor;
        Box b = band.Bounds;
        return c.Siblings(band).Any(s => !IsText(s) && Math.Abs(s.Bounds.X - b.X) <= px && Math.Abs(s.Bounds.Right - b.Right) <= px
            && b.Y >= s.Bounds.Bottom && b.Y - s.Bounds.Bottom <= 1.5 * px && b.Height <= 0.5 * s.Bounds.Height) ? band : null;
    }

    /// <summary>
    /// The page's interactive-control-sized boxes: box-like, not text, wider than tall, at least 2.8 x-heights tall and holding
    /// text or nothing (fields and buttons).
    /// </summary>
    public static IReadOnlyList<VomElement> ControlBoxes(InferenceContext c) =>
        [.. c.Vom.Elements.Where(x => x.Id != c.Vom.Root.Id && IsBox(x) && x.Bounds.Width > x.Bounds.Height
            && x.Bounds.Height >= 2.8 * XScale(x, c) && x.Bounds.Height <= 6 * XScale(x, c) && TextRows(InnerText(x, c)) <= 1)];

    /// <summary>
    /// A field-like box: a control box at least three times wider than tall, holding at most one line of text (a field holds one
    /// value; a band of a table or card holding several texts is not a field).
    /// </summary>
    public static bool FieldLike(VomElement x, InferenceContext c) =>
        IsBox(x) && x.Bounds.Width >= 3 * x.Bounds.Height && x.Bounds.Height >= 2.8 * XScale(x, c) && x.Bounds.Height <= 6 * XScale(x, c)
        && InnerText(x, c).Count <= 1;

    /// <summary>
    /// The interior's glyph marks: its blobs other than specks (anti-aliasing of a border or corner), whose area is under a
    /// tenth of an x-height squared (at least 6 px).
    /// </summary>
    public static IReadOnlyList<Blob> Marks(Interior inside, VomElement e, InferenceContext c)
    {
        double scale = XScale(e, c), speck = Math.Max(6, 0.1 * scale * scale);
        return [.. inside.Blobs.Where(b => b.Area >= speck)];
    }

    /// <summary>
    /// The width of an element's words: its text lines' widths, or for a box with no separate text, the extent of the marks
    /// inside it (specks aside); the box's width without pixels.
    /// </summary>
    public static double WordWidth(VomElement e, InferenceContext c)
    {
        if (OwnText(e, c) is { Count: > 0 } lines)
        {
            return lines.Sum(l => l.Bounds.Width);
        }

        if (ControlPixels.Analysable(e, c) && ControlPixels.Inside(e, c, ControlPixels.EdgeInset(e, c)) is Interior inside
            && Marks(inside, e, c) is { Count: > 0 } marks)
        {
            return marks.Max(b => b.Right) - marks.Min(b => b.X);
        }

        return e.Bounds.Width;
    }

    /// <summary>
    /// The pixels of <paramref name="box"/> that differ from <paramref name="colour"/> by a mark's ΔE (or, with
    /// <paramref name="matching"/>, that are within it), in device px.
    /// </summary>
    public static List<(int X, int Y)> Ink(PixelMatrix m, Box box, Color colour, bool matching = false)
    {
        List<(int, int)> ink = [];
        for (int y = Math.Max(0, box.Y); y < Math.Min(m.Height, box.Bottom); y++)
        {
            for (int x = Math.Max(0, box.X); x < Math.Min(m.Width, box.Right); x++)
            {
                if ((ControlPixels.Distance(ControlPixels.At(m, x, y), colour) >= ControlPixels.MarkDeltaE) != matching)
                {
                    ink.Add((x, y));
                }
            }
        }

        return ink;
    }
}

/// <summary><c>inTableCell</c>: on a row of at least three peers, with another such row above or below it in its column (a grid).</summary>
public sealed class InTableCellFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "inTableCell";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        // A grid: its row holds at least two other cells, and a peer in its column sits on a row of cells too.
        int row = TextContext.RowMates(element, context).Count;
        int column = TextContext.ColumnMates(element, context).Count(m => TextContext.RowMates(m, context).Count >= 2);
        double value = Math.Min(Ramp(row, 0, 2), Ramp(column, 0, 1));
        return new(value, $"{row} other cells on its row, {column} rows of cells in its column");
    }
}

/// <summary><c>inDataColumn</c>: in a column of at least two alike peers (the same kind, similar height), on rows with other cells.</summary>
public sealed class InDataColumnFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "inDataColumn";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (TextContext.AboveMaxHeight(element, context, parameters) is FeatureValue tall)
        {
            return tall;
        }

        VomElement[] alike = [.. TextContext.ColumnMates(element, context).Where(m => TextContext.Alike(m, element))];
        int rowsWithCells = alike.Count(m => TextContext.RowMates(m, context).Count > 0) + (TextContext.RowMates(element, context).Count > 0 ? 1 : 0);
        double value = Ramp(alike.Length, 1, 2) * Ramp(rowsWithCells, 1, 2);
        return new(value, $"{alike.Length} alike elements in its column, {rowsWithCells} of the rows hold other cells");
    }
}

/// <summary>
/// <c>metadataRowPlacement</c>: beside small text on its row (within three x-heights), inside a container rather than on the
/// page, and not under a field: a card's line of date, author or status.
/// </summary>
public sealed class MetadataRowPlacementFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "metadataRowPlacement";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (TextContext.AboveMaxHeight(element, context, parameters) is FeatureValue tall)
        {
            return tall;
        }

        double scale = TextContext.XScale(element, context), body = TextMeasure.PageMedian(context, TextMeasure.XHeight);
        VomElement? beside = TextContext.RowMates(element, context)
            .Where(m => IsText(m) && TextMeasure.XHeight(m) <= 1.15 * body)
            .Where(m => Math.Max(m.Bounds.X - element.Bounds.Right, element.Bounds.X - m.Bounds.Right) <= 3 * scale)
            .OrderBy(m => Math.Abs(m.Bounds.X - element.Bounds.X)).ThenBy(m => m.Id).FirstOrDefault();
        if (beside is null)
        {
            return new(0, "no small text beside it on its row");
        }

        bool contained = element.ParentId is ElementId p && p != context.Vom.Root.Id;
        double value = contained ? 1 : 0.6;
        return new(value, $"small text {beside.Id} beside it{(contained ? ", inside a container" : ", on the page")}");
    }
}

/// <summary>
/// <c>toolbarOrFormFooterPlacement</c>: under a field it lines up with and is unlike (a form footer, or a separator rule above it), or on a
/// row of at least two other alike boxes at the top of its container (a toolbar).
/// </summary>
public sealed class ToolbarOrFormFooterPlacementFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "toolbarOrFormFooterPlacement";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double scale = TextContext.XScale(element, context);
        Box b = element.Bounds;

        // A form footer: a field above, within eight x-heights, whose column the element falls in. A box alike to the element
        // (a column of status pills, T210) is its sibling, not a field it closes.
        VomElement? field = context.Vom.Elements
            .Where(x => x.Id != element.Id && TextContext.FieldLike(x, context) && !TextContext.Alike(x, element) && x.Bounds.Bottom <= b.Y && b.Y - x.Bounds.Bottom <= 8 * scale
                && b.X >= x.Bounds.X - scale && b.Right <= x.Bounds.Right + scale)
            .OrderBy(x => b.Y - x.Bounds.Bottom).ThenBy(x => x.Id).FirstOrDefault();
        if (field is not null)
        {
            return new(1, $"under field {field.Id} {field.Bounds}, within its column: a form footer");
        }

        // A footer rule: a thin full-width line above it, in the lower half of its container (not a table's header rule).
        VomElement? parent = context.Parent(element);
        VomElement? rule = parent is null ? null : context.Children(parent)
            .Where(x => x.Id != element.Id && x.Bounds.Height <= Math.Max(2, context.Vom.ScaleFactor * 2) && x.Bounds.Width >= 0.8 * parent.Bounds.Width
                && x.Bounds.Bottom <= b.Y && b.Y - x.Bounds.Bottom <= 4 * scale && x.Bounds.Y >= parent.Bounds.Y + (0.5 * parent.Bounds.Height))
            .OrderBy(x => x.Id).FirstOrDefault();
        if (rule is not null)
        {
            return new(1, $"under the separator rule {rule.Id} of its container: a footer");
        }

        // A footer band: its card split along the footer rule (the rule itself is gone).
        if (TextContext.FooterBand(element, context) is VomElement band)
        {
            return new(1, $"in the footer band {band.Id} below its card's separator: a footer");
        }

        // A toolbar: two or more alike boxes on its row, in the top fifth of its container.
        VomElement[] row = [.. TextContext.RowMates(element, context).Where(m => !IsText(m) && TextContext.Alike(m, element))];
        bool top = parent is not null && parent.Id != context.Vom.Root.Id && b.Y - parent.Bounds.Y <= 0.2 * parent.Bounds.Height;
        double value = top ? Ramp(row.Length, 1, 2) : 0;
        return new(value, $"{row.Length} alike boxes on its row{(top ? ", at the top of its container" : string.Empty)}; no field or rule above");
    }
}

/// <summary>
/// <c>repeatedVariedShortText</c>: at least two alike peers along its row or its column (whichever holds more), each with short
/// text, whose texts are not all the same (by recognised words, else by the words' width).
/// </summary>
public sealed class RepeatedVariedShortTextFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "repeatedVariedShortText";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double scale = TextContext.XScale(element, context);

        // Short text: its own single line at most 12 x-heights wide; or, for a box with no separate text (a pill detected
        // whole), a box of single-line height at most 12 x-heights wide.
        bool Short(VomElement x) => TextContext.OwnText(x, context) is { Count: > 0 } t
            ? t.Max(l => l.Bounds.Width) <= 12 * scale && TextRows(t) == 1
            : TextContext.BoxLike(x) && x.Bounds.Width <= 12 * scale && x.Bounds.Height <= 4 * scale;
        if (!Short(element))
        {
            return new(0, "no short single-line text of its own");
        }

        if (TextContext.AboveMaxHeight(element, context, parameters) is FeatureValue tall)
        {
            return tall;
        }

        // The repetition is along its row or its column, whichever holds more alike peers.
        VomElement[] row = [.. TextContext.RowMates(element, context).Where(m => TextContext.Alike(m, element) && Short(m))];
        VomElement[] column = [.. TextContext.ColumnMates(element, context).Where(m => TextContext.Alike(m, element) && Short(m))];
        VomElement[] alike = row.Length >= column.Length ? row : column;
        // Different words, by recognised text; without it, by the width of the words (a pill's inner marks when detected whole).
        string Signature(VomElement x) => TextContext.Recognized(x, context)?.ToLowerInvariant()
            ?? string.Create(CultureInfo.InvariantCulture, $"w{Math.Round(TextContext.WordWidth(x, context) / (0.5 * scale))}");
        string[] texts = [.. alike.Select(Signature).Append(Signature(element))];
        int varied = texts.Distinct(StringComparer.Ordinal).Count();
        double value = Ramp(alike.Length, 0, 2) * Ramp(varied, 1, 2);
        return new(value, $"{alike.Length} alike peers with short text on its {(ReferenceEquals(alike, row) ? "row" : "column")}; {varied} different texts among them ({string.Join(", ", texts)})");
    }
}

/// <summary>
/// <c>actionWording</c>: the recognised caption is a command: its first word (or the whole caption) is in the action-verb list
/// (<c>rules/vocabulary/action-verbs.en.json</c>, or the rule's <c>verbs</c> parameter). 0 without recognised text.
/// </summary>
public sealed class ActionWordingFeature : IFeatureExtractor
{
    private static readonly Lazy<IReadOnlySet<string>> Default = new(() =>
    {
        using Stream stream = typeof(ActionWordingFeature).Assembly.GetManifestResourceStream("Uxc.Grammar.Vocabulary.action-verbs.en.json")
            ?? throw new InvalidOperationException("The embedded action-verb vocabulary is missing.");
        using JsonDocument doc = JsonDocument.Parse(stream, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        return new HashSet<string>(doc.RootElement.GetProperty("verbs").EnumerateArray().Select(v => v.GetString()!.ToLowerInvariant()), StringComparer.Ordinal);
    });

    /// <summary>The default (embedded) action verbs, lower case.</summary>
    public static IReadOnlySet<string> DefaultVerbs => Default.Value;

    /// <inheritdoc />
    public string Name => "actionWording";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        if (TextContext.Recognized(element, context) is not string text)
        {
            return new(0, "no recognised text");
        }

        IReadOnlySet<string> verbs = parameters.Params.TryGetValue("verbs", out JsonElement custom) && custom.ValueKind == JsonValueKind.Array
            ? new HashSet<string>(custom.EnumerateArray().Select(v => v.GetString()!.ToLowerInvariant()), StringComparer.Ordinal)
            : DefaultVerbs;
        string[] words = [.. text.ToLowerInvariant().Split([' ', '\t', '-', '/'], StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim('.', ',', '!', '?', ':', '…'))];
        bool command = words.Length > 0 && (verbs.Contains(words[0]) || verbs.Contains(string.Join(' ', words)));
        return new(command ? 1 : 0, command ? $"\"{text}\" starts with an action verb" : $"\"{text}\" is not action wording");
    }
}

/// <summary>
/// <c>relativeSizeToControls</c>: smaller than the page's interactive controls: its height at most three quarters of their median
/// height (1), at least 95 % of it (0). 0 when the page has no other controls to compare with.
/// </summary>
public sealed class RelativeSizeToControlsFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "relativeSizeToControls";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        double[] heights = [.. TextContext.ControlBoxes(context).Where(x => x.Id != element.Id && !TextContext.Alike(x, element)).Select(x => (double)x.Bounds.Height).Order()];
        if (heights.Length == 0)
        {
            return new(0, "no other controls on the page to compare with");
        }

        double median = heights[heights.Length / 2], ratio = element.Bounds.Height / median;
        return new(Ramp(ratio, 0.95, 0.75), $"height {F(element.Bounds.Height)}px = {F(ratio)}× the controls' median {F(median)}px");
    }
}

/// <summary>Glyph marks at the right end of an element: its interior's rightmost mark, set apart from the rest.</summary>
internal static class EndGlyph
{
    /// <summary>The rightmost mark blob in the right 35 % of the interior, separated from the others by at least its width.</summary>
    public static (Blob Blob, Interior Interior)? Of(VomElement e, InferenceContext c)
    {
        if (!ControlPixels.Analysable(e, c) || ControlPixels.Inside(e, c, ControlPixels.EdgeInset(e, c)) is not Interior inside || inside.Blobs.Count == 0)
        {
            return null;
        }

        IReadOnlyList<Blob> marks = TextContext.Marks(inside, e, c);   // specks are not glyphs
        if (marks.Count == 0)
        {
            return null;
        }

        Blob last = marks.OrderByDescending(b => b.Right).ThenBy(b => b.Y).First();
        double gap = marks.Where(b => !b.Equals(last) && b.Right <= last.X).Select(b => (double)(last.X - b.Right)).DefaultIfEmpty(double.PositiveInfinity).Min();
        bool atEnd = last.CenterX >= inside.Region.X + (0.65 * inside.Region.Width);
        return atEnd && gap >= 0.5 * last.Width ? (last, inside) : null;
    }
}

/// <summary><c>affordanceGlyph</c>: a chevron or arrow at the element's right end: a sparse mark 0.6–2.5 x-heights tall, set apart.</summary>
public sealed class AffordanceGlyphFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "affordanceGlyph";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (EndGlyph.Of(element, context) is not (Blob blob, Interior _))
        {
            return new(0, "no mark set apart at the right end");
        }

        double height = blob.Height / TextContext.XScale(element, context);
        bool glyphSized = height is >= 0.6 and <= 2.5 && blob.Height <= 0.7 * element.Bounds.Height;
        double value = Math.Min(glyphSized ? 1 : 0, Ramp(blob.Fill, 0.75, 0.55)) * (Dismiss.Score(blob, context) >= 0.5 ? 0 : 1);
        return new(value, $"right-end mark {blob}: {F(height)} x-heights tall, fill {F(blob.Fill)}");
    }
}

/// <summary>How much a mark looks like ×: both diagonals of its box inked and crossing at its centre, its centre column and row not filled across.</summary>
internal static class Dismiss
{
    public static double Score(Blob blob, InferenceContext c) => c.Pixels is PixelMatrix m ? Score(m, blob.X, blob.Y, blob.Width, blob.Height, null) : 0;

    /// <summary>The ×-ness of the ink in a box: the lower of the two diagonals' inked shares, unless the centre row or column is inked across.</summary>
    public static double Score(PixelMatrix m, int x, int y, int w, int h, Color? background)
    {
        if (w < 3 || h < 3 || Math.Min(w, h) < 0.6 * Math.Max(w, h))
        {
            return 0;
        }

        Color bg = background ?? ControlPixels.At(m, Math.Max(0, x - 1), Math.Max(0, y - 1));
        bool Inked(int px, int py) => px >= 0 && py >= 0 && px < m.Width && py < m.Height && ControlPixels.Distance(ControlPixels.At(m, px, py), bg) >= ControlPixels.MarkDeltaE;
        bool Near(int px, int py) => Inked(px, py) || Inked(px - 1, py) || Inked(px + 1, py);
        int n = Math.Max(w, h), down = 0, up = 0;
        for (int i = 0; i < n; i++)
        {
            int px = x + (int)Math.Round(i * (w - 1) / (double)(n - 1)), py = y + (int)Math.Round(i * (h - 1) / (double)(n - 1)), qy = y + h - 1 - (py - y);
            down += Near(px, py) ? 1 : 0;
            up += Near(px, qy) ? 1 : 0;
        }

        int row = Enumerable.Range(x, w).Count(px => Inked(px, y + (h / 2))), column = Enumerable.Range(y, h).Count(py => Inked(x + (w / 2), py));
        bool plusOrBox = row >= 0.9 * w || column >= 0.9 * h;

        // The strokes of × cross at its centre; a ring (the letter o) is hollow there, though its corners lie on both diagonals.
        int cx = x + (w / 2), cy = y + (h / 2);
        bool crossed = Enumerable.Range(-1, 3).Any(dy => Near(cx, cy + dy));
        return plusOrBox || !crossed ? 0 : Ramp(Math.Min(down, up) / (double)n, 0.45, 0.75);
    }
}

/// <summary>
/// <c>dismissGlyph</c>: a × — either the element itself (a small, square-ish mark) or a mark set apart at its right end (a chip's
/// dismiss glyph).
/// </summary>
public sealed class DismissGlyphFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "dismissGlyph";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (context.Pixels is not PixelMatrix m)
        {
            return new(0, "no pixels");
        }

        double scale = TextContext.XScale(element, context);
        Box b = element.Bounds;
        if (b.Width <= 3 * scale && b.Height <= 3 * scale)
        {
            double own = Dismiss.Score(m, b.X, b.Y, b.Width, b.Height, ControlPixels.Around(element, context));
            return new(own, $"the element itself, {b.Width}×{b.Height}px: ×-likeness {F(own)}");
        }

        if (EndGlyph.Of(element, context) is not (Blob blob, Interior _))
        {
            return new(0, "no mark set apart at the right end");
        }

        double value = Dismiss.Score(blob, context);
        return new(value, $"right-end mark {blob}: ×-likeness {F(value)}");
    }
}

/// <summary>
/// <c>lowContrastOversizedText</c>: a watermark — text at least 1.6× (full at 2.5×) the page's body x-height, whose ink contrasts
/// with its background by at most 1.8:1 (full at 1.25:1).
/// </summary>
public sealed class LowContrastOversizedTextFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "lowContrastOversizedText";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!IsText(element))
        {
            return new(0, "not text");
        }

        double size = TextMeasure.SizeRatio(element, context);
        Color ink = element.Fill ?? new Color(0, 0, 0), background = ControlPixels.Around(element, context);
        double contrast = ControlPixels.ContrastRatio(ink, background);
        double value = Ramp(size, 1.6, 2.5) * Ramp(contrast, 1.8, 1.25);
        return new(value, $"x-height {F(size)}× the body text, ink {ink} on {background}: contrast {F(contrast)}:1");
    }
}

/// <summary>
/// <c>rotatedBaseline</c>: the element's ink runs along a slanted axis: the principal axis of its mark pixels is 20–70° from
/// horizontal (full 30–60°) and clearly elongated. Its detail names the angle; vertical text (≈90°) is not a rotated baseline.
/// </summary>
public sealed class RotatedBaselineFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "rotatedBaseline";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (context.Pixels is not PixelMatrix m || !ControlPixels.Analysable(element, context))
        {
            return new(0, "no pixels");
        }

        // Its own colour where it has one (a band's fill, a text line's ink), else whatever differs from its surroundings: so a
        // container's border passing through its box is not counted.
        List<(int X, int Y)> ink = element.Fill is Color own
            ? TextContext.Ink(m, element.Bounds, own, matching: true)
            : TextContext.Ink(m, element.Bounds, ControlPixels.Around(element, context));
        if (ink.Count < 8)
        {
            return new(0, "too little ink to have an axis");
        }

        double mx = ink.Average(p => p.X), my = ink.Average(p => p.Y);
        double sxx = ink.Average(p => (p.X - mx) * (p.X - mx)), syy = ink.Average(p => (p.Y - my) * (p.Y - my)), sxy = ink.Average(p => (p.X - mx) * (p.Y - my));
        double angle = 0.5 * Math.Atan2(2 * sxy, sxx - syy) * 180 / Math.PI;   // image y grows downwards: positive = clockwise
        double spread = Math.Sqrt(((sxx - syy) * (sxx - syy)) + (4 * sxy * sxy));
        double major = (sxx + syy + spread) / 2, minor = Math.Max(1e-9, (sxx + syy - spread) / 2);
        double elongation = Math.Sqrt(major / minor), tilt = Math.Abs(angle);
        double value = Ramp(elongation, 1.5, 2.5) * Math.Min(Ramp(tilt, 20, 30), Ramp(tilt, 70, 60));
        return new(value, string.Create(CultureInfo.InvariantCulture, $"ink axis at {angle:0.#}° (elongation {elongation:0.##})"));
    }
}

/// <summary><c>numericOnlyContent</c>: the recognised text is a number or count (digits with separators, a sign, % or +). 0 without text.</summary>
public sealed class NumericOnlyContentFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "numericOnlyContent";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (TextContext.Recognized(element, context) is not string text)
        {
            return new(0, "no recognised text");
        }

        string t = text.Replace(" ", string.Empty, StringComparison.Ordinal);
        bool numeric = t.Length > 0 && t.Any(char.IsAsciiDigit) && t.All(ch => char.IsAsciiDigit(ch) || ch is ',' or '.' or '+' or '-' or '%' or 'k' or 'K');
        return new(numeric ? 1 : 0, numeric ? $"\"{text}\" is a number" : $"\"{text}\" is not only a number");
    }
}

/// <summary>
/// <c>precedesHeading</c>: an eyebrow's placement (tasks.md T187; FR-210): the nearest text line or control below the element,
/// aligned with it (overlapping horizontally, or left edges within one x-height), is text clearly larger than it (1.3× its
/// x-height, full at 1.6×; a line in capitals counts its cap height as 1 / 0.72 x-heights) and close (a gap within 2.5 of its
/// x-heights, full within 1.5). A line followed by smaller text,
/// by a control (a form label) or by nothing is not.
/// </summary>
public sealed class PrecedesHeadingFeature : IFeatureExtractor
{
    /// <summary>The x-height of a typical sans-serif face as a share of its cap height.</summary>
    public const double CapToXHeight = 0.72;

    /// <inheritdoc />
    public string Name => "precedesHeading";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (!IsText(element))
        {
            return new(0, "not text");
        }

        Box b = element.Bounds;
        double xh = TextMeasure.XHeight(element);
        bool Aligned(Box o) => Math.Min(o.Right, b.Right) > Math.Max(o.X, b.X) || Math.Abs(o.X - b.X) <= xh;
        VomElement? next = context.Vom.Elements
            .Where(x => x.Id != element.Id && x.Bounds.Y >= b.Bottom && Aligned(x.Bounds)
                && ((IsText(x) && !IsInsideBox(x, context)) || TextContext.FieldLike(x, context) || TextContext.ControlBoxes(context).Contains(x)))
            .OrderBy(x => x.Bounds.Y).ThenBy(x => x.Id).FirstOrDefault();
        if (next is null)
        {
            return new(0, "nothing aligned below");
        }

        if (!IsText(next))
        {
            return new(0, $"a control below ({next.Id})");
        }

        // An all-capitals line (an eyebrow is usually set in capitals) has no x band: its measured x-height is its cap height,
        // about 1 / 0.72 of the x-height of the same font (T211), so the size comparison uses the x-height that implies.
        bool capitals = TextContext.Recognized(element, context) is string words && words.Count(char.IsLetter) >= 2 && !words.Any(char.IsLower);
        double size = capitals ? CapToXHeight * xh : xh;
        double gap = (next.Bounds.Y - b.Bottom) / xh, ratio = TextMeasure.XHeight(next) / size;
        double value = Ramp(gap, 2.5, 1.5) * Ramp(ratio, 1.3, 1.6);
        return new(value, $"{next.Id} below: {F(ratio)}× its x-height{(capitals ? " (in capitals: its cap height × 0.72)" : string.Empty)}, {F(gap)} x-heights away");
    }

    // Text drawn inside a box (a control's caption or value) is not a heading line below.
    private static bool IsInsideBox(VomElement x, InferenceContext c) => TextContext.Container(x, c) is VomElement p && p.Id != c.Vom.Root.Id && TextContext.FieldLike(p, c);
}

/// <summary>
/// <c>marksInsideFill</c>: ink set inside the element's own fill (a ribbon's lettering, tasks.md T187): on each row of its box,
/// pixels other than its fill colour lying between that row's first and last fill pixels. Full at 12 device px per scale²
/// (from 4), so 1× and 2× agree; a plain band or stripe, convex and uniformly filled, has none.
/// </summary>
public sealed class MarksInsideFillFeature : IFeatureExtractor
{
    /// <inheritdoc />
    public string Name => "marksInsideFill";

    /// <inheritdoc />
    public FeatureValue Evaluate(VomElement element, InferenceContext context, FeatureParameters parameters)
    {
        if (context.Pixels is not PixelMatrix m || element.Fill is not Color fill || !ControlPixels.Analysable(element, context))
        {
            return new(0, "no fill or pixels");
        }

        Box b = element.Bounds;
        int enclosed = 0;
        for (int y = Math.Max(0, b.Y); y < Math.Min(m.Height, b.Bottom); y++)
        {
            int first = -1, last = -1;
            for (int x = Math.Max(0, b.X); x < Math.Min(m.Width, b.Right); x++)
            {
                if (ControlPixels.Distance(ControlPixels.At(m, x, y), fill) < ControlPixels.MarkDeltaE)
                {
                    first = first < 0 ? x : first;
                    last = x;
                }
            }

            for (int x = first + 1; first >= 0 && x < last; x++)
            {
                enclosed += ControlPixels.Distance(ControlPixels.At(m, x, y), fill) >= ControlPixels.MarkDeltaE ? 1 : 0;
            }
        }

        double scale = Math.Max(1, context.Vom.ScaleFactor), per = enclosed / (scale * scale);
        return new(Ramp(per, 4, 12), $"{enclosed} px of other ink inside its fill {fill} ({F(per)} per scale²)");
    }
}
