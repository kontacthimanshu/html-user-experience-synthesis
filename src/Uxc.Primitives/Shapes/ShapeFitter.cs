using Cssimg.Core.Pixels;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Primitives.Boundaries;
using Uxc.Primitives.Segmentation;
using Uxc.Core.Serialization;

namespace Uxc.Primitives.Shapes;

/// <summary>The primitive types of data-model §4 (FR-009).</summary>
public enum PrimitiveType
{
    /// <summary>A rectangle with square corners.</summary>
    Rectangle,

    /// <summary>A rectangle with per-corner radii.</summary>
    RoundedRectangle,

    /// <summary>A circle.</summary>
    Circle,

    /// <summary>An axis-aligned ellipse.</summary>
    Ellipse,

    /// <summary>A thin straight line.</summary>
    Line,

    /// <summary>A convex polygon.</summary>
    Polygon,

    /// <summary>Text (set by content classification).</summary>
    TextRegion,

    /// <summary>An icon (set by content classification).</summary>
    IconRegion,

    /// <summary>A photo or illustration (set by content classification).</summary>
    ImageRegion,

    /// <summary>A gradient fill (set from boundary evidence).</summary>
    GradientRegion,

    /// <summary>An unfitted shape that encloses other content.</summary>
    CompositeRegion,

    /// <summary>An unfitted shape.</summary>
    UnknownRegion,
}

/// <summary>Per-corner radii in pixels: top-left, top-right, bottom-right, bottom-left (CSS order).</summary>
public readonly record struct Corners([property: System.Text.Json.Serialization.JsonConverter(typeof(GeometryDoubleConverter))] double TopLeft, [property: System.Text.Json.Serialization.JsonConverter(typeof(GeometryDoubleConverter))] double TopRight, [property: System.Text.Json.Serialization.JsonConverter(typeof(GeometryDoubleConverter))] double BottomRight, [property: System.Text.Json.Serialization.JsonConverter(typeof(GeometryDoubleConverter))] double BottomLeft)
{
    /// <summary>The four radii in CSS order.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<double> All => [TopLeft, TopRight, BottomRight, BottomLeft];
}

/// <summary>A line's direction.</summary>
public enum LineOrientation
{
    /// <summary>Wider than tall.</summary>
    Horizontal,

    /// <summary>Taller than wide.</summary>
    Vertical,
}

/// <summary>A fitted line: orientation and thickness (covered area ÷ length, in pixels).</summary>
public sealed record LineInfo(LineOrientation Orientation, double Thickness);

/// <summary>The fitted shape of one region.</summary>
public sealed record ShapeFit
{
    /// <summary>The region.</summary>
    public required ElementId RegionId { get; init; }

    /// <summary>The fitted primitive type.</summary>
    public required PrimitiveType Type { get; init; }

    /// <summary>Corner radii, for rectangles and rounded rectangles.</summary>
    public Corners? Radii { get; init; }

    /// <summary>True when the region is an outline: its pixels cover well under its silhouette (a ring, a border).</summary>
    public required bool Hollow { get; init; }

    /// <summary>Polygon vertices in pixel coordinates (clockwise from the top-most), for polygons.</summary>
    public IReadOnlyList<(double X, double Y)>? Vertices { get; init; }

    /// <summary>Line details, for lines.</summary>
    public LineInfo? Line { get; init; }

    /// <summary>The share of rows whose covered width matched the chosen model (1 = all).</summary>
    public required double RowAgreement { get; init; }
}

/// <summary>
/// Fits a geometric primitive to each region (research R-005 step 3; tasks.md T031).
/// </summary>
/// <remarks>
/// <para>
/// <b>Silhouette.</b> A region's silhouette is, per row, the span from its left-most to its right-most pixel,
/// so holes (glyphs in an input, the inside of a ring) are filled and an outline is fitted by its outer edge.
/// Coverage inside the span is 1, except for the region's own anti-aliased edge pixels at the span's ends. Outside the span,
/// only edge pixels count, partially. Partial coverage is the pixel's position on the sRGB line from the
/// colour next to the region (its border, else its parent) to the region's colour.
/// </para>
/// <para>
/// <b>Models</b>, tried in order:
/// <list type="number">
/// <item>Line: aspect ≥ 8 and thickness ≤ 3 px × scale.</item>
/// <item>Circle or ellipse: every row's covered width matches the inscribed ellipse.</item>
/// <item>Rectangle or rounded rectangle: each corner's radius comes from the area missing in that corner,
/// <c>r = √(missing ÷ (1 − π/4))</c>. Partial coverage keeps 1–2 px radii. Rows must match the model with
/// those radii.</item>
/// <item>Polygon: the silhouette fills ≥ 95 % of its convex hull, which simplifies to 3–8 vertices.</item>
/// </list>
/// Anything else is a <see cref="PrimitiveType.CompositeRegion"/> when its silhouette encloses other content,
/// otherwise a <see cref="PrimitiveType.UnknownRegion"/>. A model is accepted when at least
/// <see cref="RowAgreementThreshold"/> of rows are within <see cref="RowTolerance"/> px of it.
/// </para>
/// </remarks>
public sealed class ShapeFitter
{
    /// <summary>The share of rows that must match a model.</summary>
    public const double RowAgreementThreshold = 0.9;

    /// <summary>How far, in pixels, a row's covered width may differ from the model.</summary>
    public const double RowTolerance = 1.0;

    /// <summary>The smallest length-to-thickness ratio of a line.</summary>
    public const double LineAspect = 8;

    /// <summary>The thickest line, in CSS pixels (multiplied by the scale factor).</summary>
    public const double MaxLineThickness = 3;

    /// <summary>The radius, as a share of the shorter side, from which a square rounded box counts as a circle.</summary>
    public const double FullRoundShare = 0.45;

    private const double CornerFactor = 1 - (Math.PI / 4);

    private readonly double _scale;

    /// <summary>Creates a fitter for a mock-up exported at <paramref name="scaleFactor"/>.</summary>
    public ShapeFitter(double scaleFactor = 1)
    {
        if (!(scaleFactor > 0) || !double.IsFinite(scaleFactor))
        {
            throw new ArgumentOutOfRangeException(nameof(scaleFactor), scaleFactor, "The scale factor must be a finite number > 0.");
        }

        _scale = scaleFactor;
    }

    /// <summary>Fits every region, in region order.</summary>
    public IReadOnlyList<ShapeFit> Fit(PixelMatrix matrix, RegionMap map, IReadOnlyList<BoundaryAnalysis> boundaries)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(boundaries);

        Dictionary<ElementId, Region> byId = map.Regions.ToDictionary(r => r.Id);
        Dictionary<ElementId, BoundaryAnalysis> analyses = boundaries.ToDictionary(a => a.RegionId);
        List<ShapeFit> fits = new(map.Regions.Count);
        for (int i = 0; i < map.Regions.Count; i++)
        {
            Region region = map.Regions[i];
            analyses.TryGetValue(region.Id, out BoundaryAnalysis? analysis);
            Color? next = analysis?.Border?.Color ?? (analysis?.ParentId is ElementId p ? byId[p].MeanColor : null);
            fits.Add(FitOne(matrix, map, i, region, next));
        }

        return fits;
    }

    private ShapeFit FitOne(PixelMatrix matrix, RegionMap map, int index, Region region, Color? next)
    {
        Silhouette s = Silhouette.Measure(matrix, map, index, region, next);
        Box b = region.Bounds;
        bool hollow = region.PixelCount < 0.6 * s.Area;
        bool holes = s.EnclosedForeign > 0;

        // 1. Line.
        double thickness = Math.Min(b.Width, b.Height);
        double length = Math.Max(b.Width, b.Height);
        if (length >= LineAspect * thickness && thickness <= MaxLineThickness * _scale && s.Area >= 0.85 * b.Width * b.Height)
        {
            LineOrientation orientation = b.Width >= b.Height ? LineOrientation.Horizontal : LineOrientation.Vertical;
            return new ShapeFit
            {
                RegionId = region.Id,
                Type = PrimitiveType.Line,
                Hollow = false,
                Line = new LineInfo(orientation, Math.Round(s.Area / length, 2)),
                RowAgreement = 1,
            };
        }

        // 2. Circle / ellipse (needs a few rows to mean anything).
        if (b.Width >= 4 && b.Height >= 4)
        {
            double ellipse = Agreement(s, y =>
            {
                double v = ((y + 0.5) - (b.Y + (b.Height / 2.0))) / (b.Height / 2.0);
                return v >= 1 ? 0 : b.Width * Math.Sqrt(1 - (v * v));
            });
            Corners radii0 = CornerRadii(s, b);
            bool roundish = radii0.All.All(r => r >= 0.35 * Math.Min(b.Width, b.Height));
            if (ellipse >= RowAgreementThreshold && roundish)
            {
                return new ShapeFit
                {
                    RegionId = region.Id,
                    Type = Math.Abs(b.Width - b.Height) <= 1 ? PrimitiveType.Circle : PrimitiveType.Ellipse,
                    Hollow = hollow,
                    RowAgreement = Math.Round(ellipse, 4),
                };
            }
        }

        // 3. Rectangle / rounded rectangle.
        Corners radii = CornerRadii(s, b);
        double rect = Agreement(s, y => RoundedRowWidth(b, radii, y + 0.5));
        if (rect >= RowAgreementThreshold)
        {
            bool square = radii.All.All(r => r == 0);

            // A square box rounded to (nearly) half its side is a circle, whatever nudged the ellipse test below its
            // threshold (a shadow's tinted edge pixels, for one). A non-square box with full radii stays a pill.
            bool fullRound = Math.Abs(b.Width - b.Height) <= 1 && radii.All.All(r => r >= FullRoundShare * Math.Min(b.Width, b.Height));
            return new ShapeFit
            {
                RegionId = region.Id,
                Type = square ? PrimitiveType.Rectangle : fullRound ? PrimitiveType.Circle : PrimitiveType.RoundedRectangle,
                Radii = fullRound ? null : radii,
                Hollow = hollow,
                RowAgreement = Math.Round(rect, 4),
            };
        }

        // 4. Polygon.
        if (b.Width >= 4 && b.Height >= 4)
        {
            // Row-centre outline points: the hull spans half a row less than the coverage at the top and bottom.
            List<(double X, double Y)> hull = ConvexHull(s.Outline);
            double hullArea = Area(hull);
            double comparable = s.Area - ((s.RowCoverage(b.Y) + s.RowCoverage(b.Bottom - 1)) / 2);
            if (hullArea > 0 && comparable >= 0.95 * hullArea)
            {
                List<(double X, double Y)> simplified = Simplify(hull, 1.0);
                if (simplified.Count is >= 3 and <= 8)
                {
                    return new ShapeFit
                    {
                        RegionId = region.Id,
                        Type = PrimitiveType.Polygon,
                        Hollow = hollow,
                        Vertices = simplified,
                        RowAgreement = Math.Round(Math.Min(1, comparable / hullArea), 4),
                    };
                }
            }
        }

        // 5. Fallback.
        return new ShapeFit
        {
            RegionId = region.Id,
            Type = holes || hollow ? PrimitiveType.CompositeRegion : PrimitiveType.UnknownRegion,
            Hollow = hollow,
            RowAgreement = Math.Round(rect, 4),
        };
    }

    // r = √(missing area in the corner square ÷ (1 − π/4)), rounded to 0.25 px; below 0.5 px a corner is square. Coverage is
    // missing only below what the straight side itself holds: a column (or row) partly covered all along the side, such as a
    // neighbour's 1 px border taken in as anti-aliasing, is the side's edge, not a corner. Counted as missing, a square
    // content panel beside a bordered sidebar read 14.5 px corners.
    // How many outermost columns and rows of a side may be a straight inset rather than the shape's own (CornerRadii).
    private const int InsetDepth = 2;

    private static Corners CornerRadii(Silhouette s, Box b)
    {
        int size = Math.Max(1, Math.Min(b.Width, b.Height) / 2);

        // The side's own coverage at each depth: the same all along it, from end to end (a straight column that is not the
        // shape's, taken in along the whole side, runs into the corners), else full. A rounded box's own edge curves away at
        // its corners: measured only along the middle, a bordered card's ring read as such a column and its 12 px corners as 12.5.
        double Side(Func<int, double> at, int length)
        {
            double[] samples = [at(0), at(length / 4), at(length / 2), at(3 * length / 4), at(length - 1)];
            return samples.Max() - samples.Min() <= 0.05 ? samples.Average() : 1;
        }

        double Corner(bool left, bool top)
        {
            double[] column = new double[size], row = new double[size];
            for (int k = 0; k < size; k++)
            {
                int x = left ? b.X + k : b.Right - 1 - k, y = top ? b.Y + k : b.Bottom - 1 - k;
                // Only the outermost columns and rows: a neighbour's line lies along the edge, while inside a box a column
                // through its content (text holes) is no edge of it.
                column[k] = k < InsetDepth ? Side(i => s.Coverage(x, b.Y + i), b.Height) : 1;
                row[k] = k < InsetDepth ? Side(i => s.Coverage(b.X + i, y), b.Width) : 1;
            }

            double missing = 0;
            for (int dy = 0; dy < size; dy++)
            {
                int y = top ? b.Y + dy : b.Bottom - 1 - dy;
                for (int dx = 0; dx < size; dx++)
                {
                    int x = left ? b.X + dx : b.Right - 1 - dx;
                    missing += Math.Max(0, Math.Min(column[dx], row[dy]) - s.Coverage(x, y));
                }
            }

            double r = Math.Sqrt(missing / CornerFactor);
            r = Math.Round(r * 4) / 4;
            return r < 0.5 ? 0 : Math.Min(r, size);
        }

        return new Corners(Corner(true, true), Corner(false, true), Corner(false, false), Corner(true, false));
    }

    // The covered width of a row of a rounded rectangle, at row centre y.
    private static double RoundedRowWidth(Box b, Corners r, double y)
    {
        static double Inset(double radius, double distanceIntoCorner) =>
            radius <= 0 || distanceIntoCorner >= radius ? 0 : radius - Math.Sqrt(Math.Max(0, (radius * radius) - Math.Pow(radius - distanceIntoCorner, 2)));

        double fromTop = y - b.Y, fromBottom = b.Bottom - y;
        double left = Math.Max(Inset(r.TopLeft, fromTop), Inset(r.BottomLeft, fromBottom));
        double right = Math.Max(Inset(r.TopRight, fromTop), Inset(r.BottomRight, fromBottom));
        return b.Width - left - right;
    }

    private static double Agreement(Silhouette s, Func<int, double> modelWidth)
    {
        int agree = 0;
        for (int y = s.Bounds.Y; y < s.Bounds.Bottom; y++)
        {
            if (Math.Abs(s.RowCoverage(y) - modelWidth(y)) <= RowTolerance)
            {
                agree++;
            }
        }

        return agree / (double)s.Bounds.Height;
    }

    // Andrew's monotone chain; points in pixel-corner coordinates.
    private static List<(double X, double Y)> ConvexHull(List<(double X, double Y)> points)
    {
        List<(double X, double Y)> sorted = [.. points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y)];
        if (sorted.Count < 3)
        {
            return sorted;
        }

        static double Cross((double X, double Y) o, (double X, double Y) a, (double X, double Y) b) =>
            ((a.X - o.X) * (b.Y - o.Y)) - ((a.Y - o.Y) * (b.X - o.X));

        List<(double X, double Y)> hull = [];
        foreach (var p in sorted)
        {
            while (hull.Count >= 2 && Cross(hull[^2], hull[^1], p) <= 0)
            {
                hull.RemoveAt(hull.Count - 1);
            }

            hull.Add(p);
        }

        int lower = hull.Count + 1;
        for (int i = sorted.Count - 2; i >= 0; i--)
        {
            var p = sorted[i];
            while (hull.Count >= lower && Cross(hull[^2], hull[^1], p) <= 0)
            {
                hull.RemoveAt(hull.Count - 1);
            }

            hull.Add(p);
        }

        hull.RemoveAt(hull.Count - 1);
        return hull;
    }

    private static double Area(List<(double X, double Y)> polygon)
    {
        double sum = 0;
        for (int i = 0; i < polygon.Count; i++)
        {
            (double ax, double ay) = polygon[i];
            (double bx, double by) = polygon[(i + 1) % polygon.Count];
            sum += (ax * by) - (bx * ay);
        }

        return Math.Abs(sum) / 2;
    }

    // Drops hull vertices whose removal moves the outline by at most epsilon px, until none qualifies.
    private static List<(double X, double Y)> Simplify(List<(double X, double Y)> polygon, double epsilon)
    {
        // A blunt anti-aliased apex leaves two hull points about a pixel apart: merge vertices closer than 2 px.
        List<(double X, double Y)> v = [.. polygon];
        for (int i = 0; v.Count > 3 && i < v.Count; i++)
        {
            (double X, double Y) a = v[i], c = v[(i + 1) % v.Count];
            if (Math.Sqrt(Math.Pow(c.X - a.X, 2) + Math.Pow(c.Y - a.Y, 2)) < 2)
            {
                v[i] = ((a.X + c.X) / 2, (a.Y + c.Y) / 2);
                v.RemoveAt((i + 1) % v.Count);
                i--;
            }
        }

        bool changed = true;
        while (changed && v.Count > 3)
        {
            changed = false;
            int best = -1;
            double bestDistance = double.MaxValue;
            for (int i = 0; i < v.Count; i++)
            {
                (double X, double Y) a = v[(i - 1 + v.Count) % v.Count], p = v[i], c = v[(i + 1) % v.Count];
                double len = Math.Sqrt(Math.Pow(c.X - a.X, 2) + Math.Pow(c.Y - a.Y, 2));
                double d = len == 0 ? 0 : Math.Abs(((c.X - a.X) * (a.Y - p.Y)) - ((a.X - p.X) * (c.Y - a.Y))) / len;
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = i;
                }
            }

            if (bestDistance <= epsilon)
            {
                v.RemoveAt(best);
                changed = true;
            }
        }

        // Clockwise from the top-most (then left-most) vertex, rounded to 0.5 px.
        int start = v.Select((p, i) => (p, i)).OrderBy(t => t.p.Y).ThenBy(t => t.p.X).First().i;
        List<(double X, double Y)> ordered = [.. v.Skip(start).Concat(v.Take(start)).Select(p => (Math.Round(p.X * 2) / 2, Math.Round(p.Y * 2) / 2))];
        return ordered;
    }

    // Per-pixel coverage of a region's silhouette within its bounding box.
    private sealed class Silhouette
    {
        private readonly double[] _coverage;
        private readonly double[] _rows;

        private Silhouette(Box bounds, double[] coverage, double[] rows, double area, int enclosedForeign, List<(double X, double Y)> outline)
        {
            Bounds = bounds;
            _coverage = coverage;
            _rows = rows;
            Area = area;
            EnclosedForeign = enclosedForeign;
            Outline = outline;
        }

        public Box Bounds { get; }

        public double Area { get; }

        // Pixels inside the spans that belong to other regions (holes: glyphs, inner content), edge pixels excluded.
        public int EnclosedForeign { get; }

        // Sub-pixel left and right edges at each row centre, for the convex hull.
        public List<(double X, double Y)> Outline { get; }

        public double Coverage(int x, int y) => _coverage[((y - Bounds.Y) * Bounds.Width) + (x - Bounds.X)];

        public double RowCoverage(int y) => _rows[y - Bounds.Y];

        public static Silhouette Measure(PixelMatrix matrix, RegionMap map, int index, Region region, Color? next)
        {
            Box b = region.Bounds;
            int[] minX = new int[b.Height], maxX = new int[b.Height];
            Array.Fill(minX, int.MaxValue);
            Array.Fill(maxX, int.MinValue);
            foreach (PixelRun run in region.Runs)
            {
                int r = run.Y - b.Y;
                minX[r] = Math.Min(minX[r], run.X);
                maxX[r] = Math.Max(maxX[r], run.X + run.Length - 1);
            }

            Color fg = region.MeanColor;
            bool blend = next is Color bg && DeltaE.Ciede2000(fg, bg) > 2.0;
            double Partial(Rgba p)
            {
                if (!blend)
                {
                    return 0.5;
                }

                Color bg = next!.Value;
                double dr = fg.R - bg.R, dg = fg.G - bg.G, db = fg.B - bg.B;
                double t = (((p.R - bg.R) * dr) + ((p.G - bg.G) * dg) + ((p.B - bg.B) * db)) / ((dr * dr) + (dg * dg) + (db * db));
                return Math.Clamp(t, 0, 1);
            }

            double[] coverage = new double[b.Width * b.Height];
            double[] rows = new double[b.Height];
            double area = 0;
            int foreign = 0;
            List<(double X, double Y)> outline = [];
            for (int r = 0; r < b.Height; r++)
            {
                int y = b.Y + r;
                ReadOnlySpan<Rgba> row = matrix.GetRow(y);
                double sum = 0;
                bool hasSpan = minX[r] <= maxX[r];

                for (int x = b.X; x < b.Right; x++)
                {
                    bool own = map.RegionIndexAt(x, y) == index;
                    bool edge = map.IsEdgePixel(x, y);
                    double c;
                    if (hasSpan && x >= minX[r] && x <= maxX[r])
                    {
                        // Only the span's end pixels lie on the silhouette's boundary; anti-aliasing around holes
                        // (glyphs, inner content) is inside the silhouette and fully covered.
                        c = own && edge && (x == minX[r] || x == maxX[r]) ? Partial(row[x]) : 1;
                        if (!own && !edge)
                        {
                            foreign++;
                        }
                    }
                    else
                    {
                        // Outside the span, coverage is read from the colour whatever region the pixel joined: very light
                        // anti-aliasing is within tolerance of the background and joins it as solid material.
                        c = blend ? Partial(row[x]) : edge ? 0.5 : 0;
                    }

                    coverage[(r * b.Width) + (x - b.X)] = c;
                    sum += c;
                }

                rows[r] = sum;
                area += sum;

                // Edges at sub-pixel precision: the first covered pixel contributes from its right part, the last from its left.
                int first = -1, last = -1;
                for (int x = 0; x < b.Width; x++)
                {
                    if (coverage[(r * b.Width) + x] > 0)
                    {
                        first = first < 0 ? x : first;
                        last = x;
                    }
                }

                if (first >= 0)
                {
                    outline.Add((b.X + first + 1 - coverage[(r * b.Width) + first], y + 0.5));
                    outline.Add((b.X + last + coverage[(r * b.Width) + last], y + 0.5));
                }
            }

            return new Silhouette(b, coverage, rows, area, foreign, outline);
        }
    }
}
