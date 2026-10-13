using System.Globalization;
using System.Text;
using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Configuration;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Core.Ledger;
using Uxc.Core.Run;
using Uxc.Primitives.Background;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Content;
using Uxc.Primitives.Segmentation;
using Uxc.Primitives.Shapes;
using Uxc.Core.Serialization;

namespace Uxc.Primitives;

/// <summary>How a primitive's boundary was established (data-model §4).</summary>
public enum BoundaryKind
{
    /// <summary>Seen in the pixels: a border, a contrast edge, or the region's own extent.</summary>
    Explicit,

    /// <summary>Inferred from context where the pixels show none (research R-006; produced later, never by the detector).</summary>
    Latent,
}

/// <summary>Text measurements carried by a <see cref="PrimitiveType.TextRegion"/> primitive (no OCR).</summary>
public sealed record TextMetrics(int Baseline, [property: System.Text.Json.Serialization.JsonConverter(typeof(GeometryDoubleConverter))] double XHeight, [property: System.Text.Json.Serialization.JsonConverter(typeof(GeometryDoubleConverter))] double StrokeWidth, int GlyphCount);

/// <summary>
/// A detected visual primitive (data-model §4, <c>VisualPrimitive</c>). The tree fields (<c>parentId</c>,
/// <c>childIds</c>, <c>siblingIds</c>), <c>zOrder</c> and <c>foregroundRegions</c> belong to the VOM and are
/// filled when the VOM is built (tasks.md T035+).
/// </summary>
public sealed record VisualPrimitive
{
    /// <summary>The <c>vom:</c> id, assigned in (top, left, area) order.</summary>
    public required ElementId Id { get; init; }

    /// <summary>The primitive type (FR-009).</summary>
    public required PrimitiveType PrimitiveType { get; init; }

    /// <summary>Absolute geometry, never discarded (FR-087, FR-089).</summary>
    public required Box Bounds { get; init; }

    /// <summary>The fill (or ink, for text and icons), if the primitive has one.</summary>
    public required Color? Fill { get; init; }

    /// <summary>A smooth fill, if present.</summary>
    public GradientInfo? Gradient { get; init; }

    /// <summary>The border, if present.</summary>
    public BorderInfo? Border { get; init; }

    /// <summary>Corner radii (zero for non-rectangles); 1–2 px radii are preserved.</summary>
    public required Corners Radius { get; init; }

    /// <summary>The fill's opacity, in [0, 1].</summary>
    public required double Opacity { get; init; }

    /// <summary>Drop shadows.</summary>
    public required IReadOnlyList<ShadowInfo> Shadow { get; init; }

    /// <summary>Edge evidence.</summary>
    public required EdgeInfo Edges { get; init; }

    /// <summary>Always <see cref="BoundaryKind.Explicit"/> for detected primitives.</summary>
    public required BoundaryKind BoundaryKind { get; init; }

    /// <summary>For inferred properties; <see langword="null"/> for everything measured directly.</summary>
    public Confidence? Confidence { get; init; }

    /// <summary>The <c>px:</c> regions the primitive covers, in id order (FR-020, SC-025).</summary>
    public required IReadOnlyList<ElementId> SourceRegions { get; init; }

    /// <summary>SHA-256 of the covered pixel set, for matching against the render.</summary>
    public required string PixelSetDigest { get; init; }

    /// <summary>True when the primitive is an outline (a ring with no interior of its own).</summary>
    public required bool Hollow { get; init; }

    /// <summary>Text measurements, for text primitives.</summary>
    public TextMetrics? Text { get; init; }

    /// <summary>What an <see cref="PrimitiveType.IconRegion"/> or <see cref="PrimitiveType.ImageRegion"/> depicts (FR-099); null otherwise.</summary>
    public MediaClassification? Media { get; init; }
}

/// <summary>The primitive stage's output, with its intermediate results for later stages and diagnostics.</summary>
public sealed record PrimitiveDetection(
    IReadOnlyList<VisualPrimitive> Primitives,
    RegionMap Regions,
    IReadOnlyList<BoundaryAnalysis> Boundaries,
    IReadOnlyList<ShapeFit> Shapes,
    ContentClassification Content,
    IReadOnlyList<BackgroundClassification> Backgrounds);

/// <summary>
/// The primitive stage (research R-005; tasks.md T033): segmentation → anti-alias resolution → boundaries →
/// shapes → content → backgrounds (T105) → split along latent separators and analysed again (T106), composed into <see cref="VisualPrimitive"/>s in deterministic order.
/// </summary>
/// <remarks>
/// <para>
/// <b>Composition.</b> Each resolved region ends up in exactly one primitive:
/// <list type="bullet">
/// <item>A photographic area (<see cref="MediaClassifier.PhotographicAreas"/>) becomes one
/// <see cref="PrimitiveType.ImageRegion"/> with every region in it, text over the photograph included (FR-098): segmentation
/// shatters a photograph into hundreds of regions, none of which is a control.</item>
/// <item>A text line becomes one <see cref="PrimitiveType.TextRegion"/>, with all its glyphs, fringes and
/// counters as sources.</item>
/// <item>An icon or image blob becomes one <see cref="PrimitiveType.IconRegion"/> or
/// <see cref="PrimitiveType.ImageRegion"/>. A single region that cleanly fits a geometric shape (rectangle,
/// rounded rectangle, circle, ellipse, line) keeps that shape instead: a radio ring is a circle, not an icon.</item>
/// <item>Every icon and image region carries its <see cref="MediaClassification"/> (FR-099): the media kind, from its
/// pixels, its size against the page's median text-line height, whether it sits in a text row, and the box it sits in.</item>
/// <item>A border ring is folded into the region it encloses. The pair is one box with that border: bounds
/// from the ring, radii from the ring's fit, and fill, shadow and gradient from the interior.</item>
/// <item>Every other region is one primitive of its fitted shape.</item>
/// </list>
/// </para>
/// <para>
/// <b>Ids and the ledger.</b> Primitives are ordered by (top, left, area, first source region) and receive dense
/// <c>vom:</c> ids. Every resolved region is recorded <see cref="Disposition.Recognized"/> against its
/// primitive; components absorbed by anti-aliasing were already recorded <see cref="Disposition.Merged"/>. Regions the
/// <see cref="BackgroundClassifier"/> finds to be page or container backgrounds are then recorded
/// <see cref="Disposition.SuppressedBackground"/>, with the classification's reason (FR-042); their primitives remain.
/// When the classification finds equal-fill structures nested in a background (a white panel on the white page told apart
/// by its shadow, a field by a ΔE00 1.6 border), the components are split along them
/// (<see cref="ToleranceSegmenter.Split"/>, recorded as <see cref="Disposition.Split"/> entries) and anti-aliasing,
/// boundaries, shapes, content and backgrounds are computed again on the split result; the first pass's anti-alias merges
/// are kept only when nothing is split.
/// <see cref="RegionLedger.AssertComplete"/> then proves that no region was dropped.
/// </para>
/// </remarks>
public sealed class PrimitiveDetector
{
    /// <summary>The ledger stage name.</summary>
    public const string Stage = "primitives";

    private readonly SegmentationConfig _config;
    private readonly double _scale;

    /// <summary>Creates the stage from the segmentation settings and the mock-up's scale factor.</summary>
    public PrimitiveDetector(SegmentationConfig config, double scaleFactor = 1)
    {
        ArgumentNullException.ThrowIfNull(config);
        _config = config;
        _scale = scaleFactor;
    }

    /// <summary>Runs the stage, registering and accounting for every source region in <paramref name="ledger"/>.</summary>
    /// <exception cref="LedgerViolationException">A source region was not accounted for (an internal defect; exit 3).</exception>
    public PrimitiveDetection Detect(PixelMatrix matrix, RegionLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(ledger);

        SegmentationResult segments = new ToleranceSegmenter(_config.DeltaE00Tolerance).Segment(matrix, ledger);

        // First pass: anti-aliasing is resolved against a scratch ledger, because a split (T106) changes the components.
        RegionLedger scratch = new();
        foreach (Component c in segments.Components)
        {
            scratch.Register(c.Id);
        }

        (RegionMap map, IReadOnlyList<BoundaryAnalysis> boundaries, IReadOnlyList<ShapeFit> shapes, ContentClassification content,
            IReadOnlyList<BackgroundClassification> backgrounds) = Analyse(matrix, segments, scratch);

        LatentCut[] cuts = [.. backgrounds.SelectMany(b => b.Nested.Select(n => new LatentCut(b.RegionId, n.Bounds,
            n.Separator == SeparatorKind.FaintBorder ? n.Thickness : 0,
            $"nested equal-fill structure {n.Bounds} told apart by a {(n.Separator == SeparatorKind.Shadow ? "shadow" : "faint border")} inside {b.Role} {b.RegionId}")))];
        if (cuts.Length == 0)
        {
            foreach (LedgerEntry e in scratch.Entries)
            {
                ledger.Merge(e.RegionId, e.TargetId!.Value, e.Reason!, e.Stage);   // the resolver records merges only
            }
        }
        else
        {
            // Second pass on the split components; the merges are those of the split result.
            segments = ToleranceSegmenter.Split(matrix, segments, cuts, ledger, Stage);
            (map, boundaries, shapes, content, backgrounds) = Analyse(matrix, segments, ledger);
        }

        List<Draft> drafts = Compose(matrix, map, boundaries, shapes, content);
        Draft[] ordered = [.. drafts
            .OrderBy(d => d.Bounds.Y).ThenBy(d => d.Bounds.X).ThenBy(d => d.Bounds.Area).ThenBy(d => d.Sources.Min())];

        Dictionary<ElementId, Region> regionById = map.Regions.ToDictionary(r => r.Id);
        List<VisualPrimitive> primitives = new(ordered.Length);
        for (int i = 0; i < ordered.Length; i++)
        {
            Draft d = ordered[i];
            ElementId id = new(IdStage.Vom, i);
            ElementId[] sources = [.. d.Sources.Order()];
            foreach (ElementId px in sources)
            {
                ledger.Recognize(px, id, Stage);
            }

            primitives.Add(new VisualPrimitive
            {
                Id = id,
                PrimitiveType = d.Type,
                Bounds = d.Bounds,
                Fill = d.Fill,
                Gradient = d.Gradient,
                Border = d.Border,
                Radius = d.Radius,
                Opacity = d.Fill is Color c ? Math.Round(c.A / 255.0, 4) : 1,
                Shadow = d.Shadows,
                Edges = d.Edges,
                BoundaryKind = BoundaryKind.Explicit,
                SourceRegions = sources,
                PixelSetDigest = PixelDigest(sources.Select(s => regionById[s])),
                Hollow = d.Hollow,
                Text = d.Text,
                Media = d.Media,
            });
        }

        foreach (BackgroundClassification background in backgrounds.Where(b => b.Suppressed))
        {
            ledger.SuppressBackground(background.RegionId, background.Reason, Stage);
        }

        ledger.AssertComplete(Stage);
        return new PrimitiveDetection(primitives, map, boundaries, shapes, content, backgrounds);
    }

    // Anti-aliasing, boundaries, shapes, content and backgrounds over one segmentation.
    private (RegionMap, IReadOnlyList<BoundaryAnalysis>, IReadOnlyList<ShapeFit>, ContentClassification, IReadOnlyList<BackgroundClassification>) Analyse(
        PixelMatrix matrix, SegmentationResult segments, RegionLedger ledger)
    {
        RegionMap map = new AntiAliasResolver(_config).Resolve(matrix, segments, ledger);
        IReadOnlyList<BoundaryAnalysis> boundaries = new BoundaryAnalyzer(_config).Analyze(matrix, map);
        IReadOnlyList<ShapeFit> shapes = new ShapeFitter(_scale).Fit(matrix, map, boundaries);
        ContentClassification content = new ContentClassifier(_config, _scale).Classify(matrix, map, boundaries);
        IReadOnlyList<BackgroundClassification> backgrounds = new BackgroundClassifier(_config, _scale).Classify(matrix, map, boundaries, content);
        return (map, boundaries, shapes, content, backgrounds);
    }

    private sealed record Draft(
        PrimitiveType Type, Box Bounds, Color? Fill, GradientInfo? Gradient, BorderInfo? Border, Corners Radius,
        IReadOnlyList<ShadowInfo> Shadows, EdgeInfo Edges, bool Hollow, TextMetrics? Text, List<ElementId> Sources)
    {
        public MediaClassification? Media { get; init; }
    }

    private List<Draft> Compose(PixelMatrix matrix, RegionMap map, IReadOnlyList<BoundaryAnalysis> boundaries, IReadOnlyList<ShapeFit> shapes, ContentClassification content)
    {
        IReadOnlyList<Region> regions = map.Regions;
        Dictionary<ElementId, Region> regionById = regions.ToDictionary(r => r.Id);
        Dictionary<ElementId, BoundaryAnalysis> analysisById = boundaries.ToDictionary(a => a.RegionId);
        Dictionary<ElementId, ShapeFit> shapeById = shapes.ToDictionary(s => s.RegionId);
        HashSet<ElementId> used = [];
        List<Draft> drafts = [];
        EdgeInfo contrast = new(true, [EdgeKind.Contrast]);
        MediaClassifier media = new(_scale);
        double[] lineHeights = [.. content.Lines.Select(l => (double)l.Bounds.Height).Order()];
        double textHeight = lineHeights.Length > 0 ? lineHeights[lineHeights.Length / 2] : 12 * _scale;

        // The media kind of a region made of these members: the box behind it (not the page, not part of the mark) and
        // whether it sits in a text row, beside or among the glyphs of a line. A region's parent is its majority neighbour,
        // which is not a tree (two touching specks can name each other), so the climb stops at a region seen before.
        MediaClassification Classify(IReadOnlyList<Region> members)
        {
            Box bounds = members.Select(r => r.Bounds).Aggregate((a, b) => a.Union(b));
            Region dominant = members.OrderByDescending(r => r.PixelCount).ThenBy(r => r.Id).First();
            Region? behind = analysisById[dominant.Id].ParentId is ElementId p ? regionById[p] : null;
            HashSet<ElementId> seen = [dominant.Id];
            while (behind is not null && bounds.Contains(behind.Bounds) && seen.Add(behind.Id))
            {
                behind = analysisById[behind.Id].ParentId is ElementId up ? regionById[up] : null;
            }

            Box? enclosure = behind is not null && behind.Bounds.Contains(bounds) && analysisById[behind.Id].ParentId is not null ? behind.Bounds : null;
            int centre = bounds.Y + (bounds.Height / 2);
            bool inTextRow = content.Lines.Any(l => l.Bounds.Y <= centre && centre < l.Bounds.Bottom
                && Math.Max(l.Bounds.X - bounds.Right, bounds.X - l.Bounds.Right) <= 0.6 * textHeight);
            return MediaClassifier.Classify(MediaClassifier.Measure(matrix, members, textHeight, inTextRow, enclosure));
        }

        // 0. Photographs: every region of a photographic area is one image, text over it included.
        foreach (PhotographicArea area in media.PhotographicAreas(matrix))
        {
            Region[] members = [.. media.PhotographRegions(map, area).Where(r => !used.Contains(r.Id))];
            if (members.Length == 0)
            {
                continue;
            }

            MediaClassification kind = Classify(members);
            Region dominant = members.OrderByDescending(r => r.PixelCount).ThenBy(r => r.Id).First();
            drafts.Add(new Draft(PrimitiveType.ImageRegion, kind.Features.Bounds, dominant.MeanColor, null, null, default, [], contrast, false, null,
                [.. members.Select(r => r.Id)]) { Media = kind });
            used.UnionWith(members.Select(r => r.Id));
        }

        // 1. Text lines, unless part of a photograph.
        foreach (TextLine line in content.Lines)
        {
            if (line.Members.Any(used.Contains))
            {
                continue;
            }

            drafts.Add(new Draft(PrimitiveType.TextRegion, line.Bounds, line.Color, null, null, default, [], contrast, false,
                new TextMetrics(line.Baseline, line.XHeight, line.StrokeWidth, line.Blobs.Count), [.. line.Members]));
            used.UnionWith(line.Members);
        }

        // 2. Icon and image blobs, unless a single region with a clean geometric fit.
        foreach (ContentBlob blob in content.Blobs.Where(b => b.Kind is ContentKind.Icon or ContentKind.Image))
        {
            if (blob.Members.Any(used.Contains))
            {
                continue;
            }

            if (blob.Members.Count == 1 && shapeById[blob.Members[0]].Type is PrimitiveType.Rectangle or PrimitiveType.RoundedRectangle
                or PrimitiveType.Circle or PrimitiveType.Ellipse or PrimitiveType.Line)
            {
                continue;   // stays a geometric primitive (step 4)
            }

            Region dominant = blob.Members.Select(m => regionById[m]).OrderByDescending(r => r.PixelCount).ThenBy(r => r.Id).First();
            drafts.Add(new Draft(blob.Kind == ContentKind.Icon ? PrimitiveType.IconRegion : PrimitiveType.ImageRegion,
                blob.Features.Bounds, dominant.MeanColor, null, null, default, [], contrast, false, null, [.. blob.Members])
            {
                Media = Classify([.. blob.Members.Select(m => regionById[m])]),
            });
            used.UnionWith(blob.Members);
        }

        // 3. Bordered boxes: the interior with its ring.
        foreach (Region region in regions)
        {
            BoundaryAnalysis analysis = analysisById[region.Id];
            if (used.Contains(region.Id) || analysis.Border is not BorderInfo border || used.Contains(border.RingId)
                || analysisById[border.RingId].BorderOf != region.Id)
            {
                continue;
            }

            Region ring = regionById[border.RingId];
            ShapeFit ringFit = shapeById[ring.Id];
            PrimitiveType type = ringFit.Type is PrimitiveType.Rectangle or PrimitiveType.RoundedRectangle or PrimitiveType.Circle or PrimitiveType.Ellipse
                ? ringFit.Type
                : shapeById[region.Id].Type;
            // The radii: the ring's, else measured on ring and interior together. A one-pixel ring around a large box often fits
            // no shape of its own, and the interior alone under-reads its corners (their anti-aliased pixels are the ring's),
            // though the box is plainly rounded (T167).
            Corners radii = ringFit.Radii is Corners fitted && fitted.All.Any(r => r > 0) ? fitted : BoxCorners(map, ring.Bounds.Union(region.Bounds), ring.Id, region.Id);
            if (radii.All.Any(r => r > 0) && type is not (PrimitiveType.Circle or PrimitiveType.Ellipse or PrimitiveType.RoundedRectangle))
            {
                type = PrimitiveType.RoundedRectangle;   // a bordered box with round corners, whatever its interior's own fit said
            }

            drafts.Add(new Draft(type, ring.Bounds.Union(region.Bounds), region.MeanColor, analysis.Gradient, border,
                radii, analysis.Shadows, analysis.Edges, false, null, [region.Id, ring.Id]));
            used.Add(region.Id);
            used.Add(ring.Id);
        }

        // 4. Everything else, by its fitted shape.
        foreach (Region region in regions)
        {
            if (used.Contains(region.Id))
            {
                continue;
            }

            BoundaryAnalysis analysis = analysisById[region.Id];
            ShapeFit fit = shapeById[region.Id];
            Box bounds = region.Bounds;
            Corners radii = fit.Radii ?? default;
            if (analysis.Border is { Shared: true } shared)
            {
                // A border read from pixels lies outside the region (its ring is the page's): the box spans it, and its outer
                // corners are measured on the pixels, the interior's own fit missing the ring's anti-aliased arc.
                Sides w = shared.Widths;
                bounds = new Box(bounds.X - (int)w.Left, bounds.Y - (int)w.Top, bounds.Width + (int)(w.Left + w.Right), bounds.Height + (int)(w.Top + w.Bottom));
                radii = SharedCorners(matrix, bounds, shared);
            }

            drafts.Add(new Draft(fit.Type, bounds, region.MeanColor, analysis.Gradient, analysis.Border,
                radii, analysis.Shadows, analysis.Edges, fit.Hollow, null, [region.Id]));
            used.Add(region.Id);
        }

        return drafts;
    }

    // The outer corner radii of a box whose border ring belongs to the page (BorderInfo.Shared), from the ring's own pixels.
    // In each corner, rows (where the arc is steep) and columns (where it is shallow) give the ring's middle: the centroid of
    // its coverage around its innermost pixel of the ring's colour, each pixel's share of ring against what lies on its own side (outwards the page,
    // shadowed or not, inwards the fill). A darkest pixel alone leans towards the darker outside, the more so in a shadow
    // (a shadowed corner read a pixel small); a coverage of the whole corner took the shadow's darkening for the box's. The radius is the one whose
    // CSS corner puts the ring's middle (radius − width / 2 from the arc's centre, width / 2 in from the straight edge) nearest
    // the measured points, on a 0.25 px grid; 0 is a square corner.
    private static Corners SharedCorners(PixelMatrix matrix, Box box, BorderInfo border)
    {
        int size = Math.Min(MaxSharedCorner, Math.Max(1, Math.Min(box.Width, box.Height) / 2));
        double ringV = (border.Color.R + border.Color.G + border.Color.B) / 3.0;
        double Corner(bool left, bool top, double width)
        {
            double V(int u, int v)
            {
                Rgba p = matrix[left ? box.X + u : box.Right - 1 - u, top ? box.Y + v : box.Bottom - 1 - v];
                return (p.R + p.G + p.B) / 3.0;
            }

            // The ring's middle along a scan (index 0 outermost): the coverage centroid around its innermost pixel of the ring's
            // colour within `reach` (inwards of the page or shadow, before the fill: a dark shadow can be darker than the ring),
            // in pixel centres; null without a ring.
            static double? Middle(Func<int, double> at, int reach, int limit, double ring)
            {
                int m = Enumerable.Range(0, reach).Where(i => Math.Abs(at(i) - ring) <= 6).DefaultIfEmpty(-1).Max();
                if (m < 0)
                {
                    return null;
                }

                double outside = at(Math.Max(0, m - 2)), inside = at(Math.Min(limit - 1, m + 2));
                static double Share(double v, double from, double ring) => Math.Abs(from - ring) < 1 ? 0 : Math.Clamp((from - v) / (from - ring), 0, 1);
                double sum = 0, weighted = 0;
                for (int j = Math.Max(0, m - 1); j <= Math.Min(limit - 1, m + 1); j++)
                {
                    double share = j < m ? Share(at(j), outside, ring) : j > m ? Share(at(j), inside, ring) : Math.Max(Share(at(j), outside, ring), Share(at(j), inside, ring));
                    sum += share;
                    weighted += share * (j + 0.5);
                }

                return sum > 0 ? weighted / sum : m + 0.5;
            }

            // Points (along, across): a row v gives u, a column u gives v; each scan only up to the diagonal (its steep half).
            List<(double Scan, double At)> points = [];
            for (int i = 0; i < size; i++)
            {
                int reach = Math.Min(size, i + 3);
                if (Middle(u => V(u, i), reach, size, ringV) is double u && u <= i + 1)
                {
                    points.Add((i + 0.5, u));
                }

                if (Middle(v => V(i, v), reach, size, ringV) is double v && v <= i + 1)
                {
                    points.Add((i + 0.5, v));
                }
            }

            if (points.Count == 0)
            {
                return 0;
            }

            // The ring's middle at `scan` px along the side for radius r: on the arc, else half the width in.
            double Model(double r, double scan)
            {
                double rho = r - (width / 2), d = r - scan;
                return scan >= r || rho <= 0 ? width / 2 : r - Math.Sqrt(Math.Max(0, (rho * rho) - (d * d)));
            }

            double best = 0, bestError = double.MaxValue;
            for (double r = 0; r <= size; r += 0.25)
            {
                double error = points.Sum(pt => Math.Pow(pt.At - Model(r, pt.Scan), 2));
                if (error < bestError - 1e-9)
                {
                    (best, bestError) = (r, error);
                }
            }

            return best < 0.5 ? 0 : best;
        }

        Sides w = border.Widths;
        return new Corners(Corner(true, true, Math.Max(w.Top, w.Left)), Corner(false, true, Math.Max(w.Top, w.Right)),
            Corner(false, false, Math.Max(w.Bottom, w.Right)), Corner(true, false, Math.Max(w.Bottom, w.Left)));
    }

    // The largest corner square a shared border's radii are measured in (px): larger radii are rare, and a wider square reaches
    // into the box's content.
    private const int MaxSharedCorner = 48;

    // A bordered box's corner radii from region membership: in each corner square (half the shorter side), each row's pixels
    // from the outer edge up to the first pixel of ring or interior (the last, anti-aliased one counting half) are the corner's
    // missing area, r = √(missing ÷ (1 − π/4)),
    // to 0.25 px; below 0.5 px a corner is square.
    private static Corners BoxCorners(RegionMap map, Box box, ElementId ring, ElementId interior)
    {
        int size = Math.Max(1, Math.Min(box.Width, box.Height) / 2);
        double Corner(bool left, bool top)
        {
            double missing = 0;
            for (int dy = 0; dy < size; dy++)
            {
                // From the outer edge inwards, up to the first pixel of the box: what lies inside it (text, children) is not
                // missing. The last pixel before the box is the arc's anti-aliased edge, half covered: it counts half.
                int run = 0;
                for (int dx = 0; dx < size; dx++)
                {
                    int x = left ? box.X + dx : box.Right - 1 - dx, y = top ? box.Y + dy : box.Bottom - 1 - dy;
                    ElementId at = map.RegionAt(x, y).Id;
                    if (at == ring || at == interior)
                    {
                        break;
                    }

                    run++;
                }

                missing += run == 0 ? 0 : run - 0.5;
            }

            double r = Math.Round(Math.Sqrt(missing / (1 - (Math.PI / 4))) * 4) / 4;
            return r < 0.5 ? 0 : Math.Min(r, size);
        }

        return new Corners(Corner(true, true), Corner(false, true), Corner(false, false), Corner(true, false));
    }

    // "y x length" per run, row-major, over every source region's pixels.
    private static string PixelDigest(IEnumerable<Region> regions)
    {
        StringBuilder text = new();
        foreach (PixelRun run in regions.SelectMany(r => r.Runs).OrderBy(r => r.Y).ThenBy(r => r.X))
        {
            text.Append(run.Y.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(run.X.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(run.Length.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        return Digest.Of(Encoding.UTF8.GetBytes(text.ToString()));
    }
}
