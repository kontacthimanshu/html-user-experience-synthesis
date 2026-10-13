using System.Globalization;
using System.Net;
using System.Text;
using Cssimg.Core.Pixels;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using Uxc.Core.Geometry;
using Uxc.Core.Ids;
using Uxc.Core.Inference;
using Uxc.Generation.Html;
using Uxc.Primitives;
using Uxc.Semantic.Model;
using Uxc.Semantic.Serialization;
using Uxc.Spatial;
using Uxc.Validation;

namespace Uxc.Diagnostics.Overlays;

/// <summary>What the overlays are drawn from.</summary>
public sealed record OverlayInputs
{
    /// <summary>The source image.</summary>
    public required PixelMatrix Source { get; init; }

    /// <summary>The final VOM (with latent and structural elements inserted).</summary>
    public required Uxc.Vom.Vom Vom { get; init; }

    /// <summary>Its relational geometry, for the alignment guides.</summary>
    public required RelationalGeometry Geometry { get; init; }

    /// <summary>The Semantic UI Model.</summary>
    public required SemanticUiModel Model { get; init; }

    /// <summary>The validation report; differences are drawn only when the run was validated.</summary>
    public ValidationReport? Report { get; init; }

    /// <summary>The run header, named in <c>index.html</c>.</summary>
    public required ArtifactHeader Header { get; init; }
}

/// <summary>
/// Draws the diagnostic overlays of contracts/run-artifacts.md §7 (tasks.md T173; FR-182/183): one PNG per layer over a
/// lightened copy of the source image, and <c>index.html</c>, which toggles the layers with plain CSS (no script, nothing
/// fetched). The files are returned relative to <c>diagnostics/</c>; the caller writes them there, and only with
/// <c>--diagnostics</c>, so nothing of this reaches <c>index.html</c> or <c>styles/</c> of the production output.
/// </summary>
/// <remarks>
/// Deterministic: shapes are drawn largest first then by id, labels use the built-in <see cref="LabelFont"/>, and the PNG
/// encoder writes no metadata. Labels show the id number (a <c>vom:</c> element and the <c>sem:</c> element built from it
/// share it), the semantic type, or the type with its score.
/// <c>differences-source.png</c> marks the unresolved differences and hard-gate failures of the source-viewport render;
/// breakpoint renders have no source to compare with, so their regressions are listed in <c>index.html</c> instead.
/// </remarks>
public static class OverlayRenderer
{
    /// <summary>The layers, in <c>index.html</c> order, with what each shows.</summary>
    public static IReadOnlyList<(string File, string Title)> Layers { get; } =
    [
        ("boundaries-explicit.png", "Detected (explicit) boundaries"),
        ("boundaries-latent.png", "Latent (inferred) boundaries"),
        ("primitive-ids.png", "Primitive ids"),
        ("containers.png", "Containers"),
        ("classifications.png", "Classifications (type and score)"),
        ("alignment.png", "Alignment guides"),
        ("layout-groups.png", "Layout groups"),
        ("unknown-regions.png", "Unknown regions"),
        ("differences-source.png", "Visual differences (source viewport)"),
    ];

    /// <summary>The files <see cref="Render"/> writes: every layer (differences only for a validated run) and <c>index.html</c>.</summary>
    public static IReadOnlyList<string> Files(bool validated) =>
        [.. Layers.Select(l => l.File).Where(f => validated || !f.StartsWith("differences-", StringComparison.Ordinal)), "index.html"];

    private static readonly PngEncoder Encoder = new()
    {
        CompressionLevel = PngCompressionLevel.Level6,
        FilterMethod = PngFilterMethod.Adaptive,
        ColorType = PngColorType.Rgb,
        BitDepth = PngBitDepth.Bit8,
        InterlaceMethod = PngInterlaceMode.None,
        ChunkFilter = PngChunkFilter.ExcludeAll,
        SkipMetadata = true,
    };

    private static readonly Rgba32 Explicit = new(0, 90, 255), Latent = new(220, 0, 180), Primitive = new(230, 110, 0),
        Container = new(0, 140, 60), Alignment = new(0, 165, 200), Layout = new(120, 60, 200), Unknown = new(210, 0, 0),
        Difference = new(225, 0, 0), HardGate = new(200, 0, 160);

    /// <summary>The overlay files, relative to <c>diagnostics/</c>, in path order.</summary>
    public static IReadOnlyList<OutputFile> Render(OverlayInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        Uxc.Vom.Vom vom = inputs.Vom;
        SemanticUiModel model = inputs.Model;
        bool validated = inputs.Report?.VisualSimilarity is not null;
        HashSet<ElementId> present = [.. vom.Elements.Select(e => e.Id)];
        List<OutputFile> files = [];

        Uxc.Vom.VomElement[] elements = [.. vom.Elements.Where(e => e.ParentId is not null).OrderByDescending(e => Area(e.Bounds)).ThenBy(e => e.Id)];
        files.Add(Layer(inputs, "boundaries-explicit.png", c =>
        {
            foreach (Uxc.Vom.VomElement e in elements.Where(e => e.BoundaryKind == BoundaryKind.Explicit))
            {
                c.Outline(e.Bounds, Explicit);
            }
        }));
        files.Add(Layer(inputs, "boundaries-latent.png", c =>
        {
            foreach (Uxc.Vom.VomElement e in elements.Where(e => e.BoundaryKind == BoundaryKind.Latent))
            {
                c.Outline(e.Bounds, Latent, dashed: true, thickness: 2);
            }
        }));
        files.Add(Layer(inputs, "primitive-ids.png", c =>
        {
            foreach (Uxc.Vom.VomElement e in elements)
            {
                c.Outline(e.Bounds, Primitive);
            }

            foreach (Uxc.Vom.VomElement e in elements)
            {
                c.Label(e.Bounds, Number(e.Id), Primitive);
            }
        }));

        (Box Box, SemanticContainer C)[] containers = [.. model.Containers
            .Select(c => (Box: c.SourceGeometry ?? (c.VomId is ElementId v && present.Contains(v) ? vom[v].Bounds : (Box?)null), C: c))
            .Where(c => c.Box is not null).Select(c => (c.Box!.Value, c.C)).OrderByDescending(c => Area(c.Value)).ThenBy(c => c.C.Id)];
        files.Add(Layer(inputs, "containers.png", c =>
        {
            foreach ((Box box, SemanticContainer container) in containers)
            {
                c.Outline(box, Container, thickness: 2);
                c.Label(box, $"{Number(container.Id)} {container.Type}", Container);
            }
        }));

        (Box Box, SemanticControl C)[] controls = [.. model.Controls
            .Select(c => (Box: c.SourceGeometry ?? (present.Contains(c.VomId) ? vom[c.VomId].Bounds : (Box?)null), C: c))
            .Where(c => c.Box is not null).Select(c => (c.Box!.Value, c.C)).OrderByDescending(c => Area(c.Value)).ThenBy(c => c.C.Id)];
        files.Add(Layer(inputs, "classifications.png", c =>
        {
            foreach ((Box box, SemanticControl control) in controls)
            {
                Rgba32 colour = StateColour(control.Confidence.State);
                c.Outline(box, colour, thickness: 2);
                c.Label(box, string.Create(CultureInfo.InvariantCulture, $"{control.Type} {control.Confidence.Score:0.00}"), colour);
            }
        }));

        files.Add(Layer(inputs, "alignment.png", c =>
        {
            foreach ((AlignmentEdge edge, Box[] members) in AlignmentGroups(inputs.Geometry, vom, present))
            {
                c.Guide(edge, members, Alignment);
            }
        }));

        Dictionary<ElementId, Box> containerBoxes = containers.ToDictionary(c => c.C.Id, c => c.Box);
        containerBoxes.TryAdd(model.Page.Id, model.Page.SourceGeometry ?? new Box(0, 0, vom.Width, vom.Height));
        files.Add(Layer(inputs, "layout-groups.png", c =>
        {
            foreach ((Box box, LayoutNode node) in model.Layout.Where(n => containerBoxes.ContainsKey(n.ContainerId))
                .Select(n => (containerBoxes[n.ContainerId], n)).OrderByDescending(n => Area(n.Item1)).ThenBy(n => n.n.Id))
            {
                c.Outline(box, Layout, dashed: true, thickness: 2);
                c.Label(box, $"{Number(node.Id)} {node.Kind}", Layout);
            }
        }));

        files.Add(Layer(inputs, "unknown-regions.png", c =>
        {
            foreach (UnknownRegion u in model.UnknownRegions.OrderByDescending(u => Area(u.Bounds)).ThenBy(u => u.VomId))
            {
                c.Fill(u.Bounds, Unknown, 0.2);
                c.Outline(u.Bounds, Unknown, thickness: 2);
                c.Label(u.Bounds, $"{Number(u.VomId)} {u.Kind}", Unknown);
            }
        }));

        if (validated)
        {
            ValidationReport report = inputs.Report!;
            files.Add(Layer(inputs, "differences-source.png", c =>
            {
                foreach (VisualDifference d in report.UnresolvedDifferences.OrderByDescending(d => Area(d.Region)).ThenBy(d => d.Id))
                {
                    c.Fill(d.Region, Difference, 0.25);
                    c.Outline(d.Region, Difference);
                    c.Label(d.Region, d.Category.ToString(), Difference);
                }

                foreach (HardGateFailure f in report.HardGateFailures.OrderBy(f => f.VomId))
                {
                    c.Outline(f.Region, HardGate, thickness: 3);
                    c.Label(f.Region, "MISSING " + Number(f.VomId), HardGate);
                }
            }));
        }

        files.Add(new OutputFile("index.html", Encoding.UTF8.GetBytes(Index(inputs, [.. files.Select(f => f.Path)]))));
        return [.. files.OrderBy(f => f.Path, StringComparer.Ordinal)];
    }

    // Per edge, each distinct aligned group of more than one element, with its members' boxes.
    private static IEnumerable<(AlignmentEdge Edge, Box[] Members)> AlignmentGroups(RelationalGeometry geometry, Uxc.Vom.Vom vom, HashSet<ElementId> present)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (ElementGeometry g in geometry.Elements.OrderBy(g => g.Id))
        {
            foreach ((AlignmentEdge edge, IReadOnlyList<ElementId> ids) in g.AlignedWith.OrderBy(a => a.Key))
            {
                Box[] members = [.. ids.Where(present.Contains).Select(id => vom[id].Bounds)];
                if (members.Length > 1 && seen.Add($"{edge}|{string.Join(',', ids)}"))
                {
                    yield return (edge, members);
                }
            }
        }
    }

    private static string Index(OverlayInputs inputs, IReadOnlyList<string> written)
    {
        string H(string s) => WebUtility.HtmlEncode(s);
        (string File, string Title)[] layers = [.. Layers.Where(l => written.Contains(l.File))];
        StringBuilder html = new();
        html.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n")
            .Append(CultureInfo.InvariantCulture, $"<title>uxc diagnostics {H(inputs.Header.RunId)}</title>\n")
            .Append("<style>\nbody{font:14px system-ui,sans-serif;margin:16px;color:#111;background:#fff}\nlabel{display:inline-block;margin:0 12px 6px 0}\n")
            .Append("figure{margin:12px 0}\nfigcaption{font-weight:600;margin-bottom:4px}\nimg{max-width:100%;height:auto;border:1px solid #ccc}\n");
        for (int i = 0; i < layers.Length; i++)
        {
            html.Append(CultureInfo.InvariantCulture, $"#l{i}:not(:checked)~main #f{i}{{display:none}}\n");
        }

        html.Append("</style>\n</head>\n<body>\n")
            .Append(CultureInfo.InvariantCulture, $"<h1>Diagnostics for run {H(inputs.Header.RunId)}</h1>\n")
            .Append("<p>Each layer is drawn over a lightened copy of the source image. Labels show id numbers (vom: and sem: share them), types and scores. Diagnostics are not part of the generated page.</p>\n");
        for (int i = 0; i < layers.Length; i++)
        {
            html.Append(CultureInfo.InvariantCulture, $"<input type=\"checkbox\" id=\"l{i}\" checked><label for=\"l{i}\">{H(layers[i].Title)}</label>\n");
        }

        html.Append("<main>\n");
        for (int i = 0; i < layers.Length; i++)
        {
            html.Append(CultureInfo.InvariantCulture, $"<figure id=\"f{i}\"><figcaption>{H(layers[i].Title)}</figcaption><img src=\"{layers[i].File}\" alt=\"{H(layers[i].Title)}\"></figure>\n");
        }

        IReadOnlyList<BreakpointCheck> breakpoints = inputs.Report?.Breakpoints ?? [];
        if (breakpoints.Count > 0)
        {
            html.Append("<h2>Breakpoints</h2>\n<ul>\n");
            foreach (BreakpointCheck b in breakpoints)
            {
                string regressions = b.Regressions.Count == 0 ? "no regressions" : string.Join("; ", b.Regressions);
                html.Append(CultureInfo.InvariantCulture, $"<li>{H(b.Name)} ({b.Width}px): {H(regressions)}</li>\n");
            }

            html.Append("</ul>\n");
        }

        return html.Append("</main>\n</body>\n</html>\n").ToString();
    }

    private static OutputFile Layer(OverlayInputs inputs, string file, Action<Canvas> draw)
    {
        using Image<Rgb24> image = new(inputs.Source.Width, inputs.Source.Height);
        for (int y = 0; y < image.Height; y++)
        {
            ReadOnlySpan<Rgba> row = inputs.Source.GetRow(y);
            for (int x = 0; x < image.Width; x++)
            {
                Rgba p = row[x];
                // Lightened (and flattened onto white) so the marks stand out against any mock-up.
                image[x, y] = new Rgb24(Lighten(p.R, p.A), Lighten(p.G, p.A), Lighten(p.B, p.A));
            }
        }

        draw(new Canvas(image));
        using MemoryStream png = new();
        image.Save(png, Encoder);
        return new OutputFile(file, png.ToArray());
    }

    private static byte Lighten(byte channel, byte alpha)
    {
        double flat = (channel * alpha / 255.0) + (255 - alpha);
        return (byte)Math.Round((flat * 0.55) + (255 * 0.45));
    }

    private static Rgba32 StateColour(ConfidenceState state) => state switch
    {
        ConfidenceState.Confirmed => new Rgba32(0, 140, 60),
        ConfidenceState.Probable => new Rgba32(0, 100, 220),
        ConfidenceState.Ambiguous => new Rgba32(220, 130, 0),
        _ => new Rgba32(200, 0, 0),
    };

    private static long Area(Box b) => (long)b.Width * b.Height;

    // "vom:00042" → "42": the number shared by an element's vom: and sem: ids.
    private static string Number(ElementId id)
    {
        string s = id.ToString();
        string digits = s[(s.IndexOf(':', StringComparison.Ordinal) + 1)..].TrimStart('0');
        return digits.Length == 0 ? "0" : digits;
    }

    // Drawing on the image, clipped to it.
    private sealed class Canvas(Image<Rgb24> image)
    {
        public void Outline(Box b, Rgba32 colour, bool dashed = false, int thickness = 1)
        {
            for (int t = 0; t < thickness && t * 2 < Math.Min(b.Width, b.Height); t++)
            {
                for (int x = b.X + t; x < b.Right - t; x++)
                {
                    if (!dashed || ((x - b.X) / 4) % 2 == 0)
                    {
                        Set(x, b.Y + t, colour);
                        Set(x, b.Bottom - 1 - t, colour);
                    }
                }

                for (int y = b.Y + t; y < b.Bottom - t; y++)
                {
                    if (!dashed || ((y - b.Y) / 4) % 2 == 0)
                    {
                        Set(b.X + t, y, colour);
                        Set(b.Right - 1 - t, y, colour);
                    }
                }
            }
        }

        public void Fill(Box b, Rgba32 colour, double alpha)
        {
            for (int y = Math.Max(0, b.Y); y < Math.Min(image.Height, b.Bottom); y++)
            {
                for (int x = Math.Max(0, b.X); x < Math.Min(image.Width, b.Right); x++)
                {
                    Rgb24 p = image[x, y];
                    image[x, y] = new Rgb24(Mix(p.R, colour.R, alpha), Mix(p.G, colour.G, alpha), Mix(p.B, colour.B, alpha));
                }
            }
        }

        // A line along the group's shared edge, spanning the group.
        public void Guide(AlignmentEdge edge, Box[] members, Rgba32 colour)
        {
            int top = members.Min(m => m.Y), bottom = members.Max(m => m.Bottom), left = members.Min(m => m.X), right = members.Max(m => m.Right);
            (int x0, int y0, int x1, int y1) = edge switch
            {
                AlignmentEdge.Left => (left, top, left, bottom - 1),
                AlignmentEdge.Right => (right - 1, top, right - 1, bottom - 1),
                AlignmentEdge.Top => (left, top, right - 1, top),
                _ => (left, bottom - 1, right - 1, bottom - 1),
            };
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    Set(x, y, colour);
                }
            }
        }

        // A label on a solid chip at the box's top-left corner, kept inside the image.
        public void Label(Box b, string text, Rgba32 colour)
        {
            int width = LabelFont.Measure(text) + 4, height = LabelFont.Height + 4;
            int x0 = Math.Clamp(b.X, 0, Math.Max(0, image.Width - width)), y0 = Math.Clamp(b.Y, 0, Math.Max(0, image.Height - height));
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    Set(x0 + x, y0 + y, colour);
                }
            }

            Rgba32 white = new(255, 255, 255);
            for (int i = 0; i < text.Length; i++)
            {
                for (int gy = 0; gy < LabelFont.Height; gy++)
                {
                    for (int gx = 0; gx < LabelFont.Width; gx++)
                    {
                        if (LabelFont.IsSet(text[i], gx, gy))
                        {
                            Set(x0 + 2 + (i * LabelFont.Advance) + gx, y0 + 2 + gy, white);
                        }
                    }
                }
            }
        }

        private static byte Mix(byte from, byte to, double alpha) => (byte)Math.Round((from * (1 - alpha)) + (to * alpha));

        private void Set(int x, int y, Rgba32 colour)
        {
            if (x >= 0 && y >= 0 && x < image.Width && y < image.Height)
            {
                image[x, y] = new Rgb24(colour.R, colour.G, colour.B);
            }
        }
    }
}
