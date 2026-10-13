using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Uxc.Rendering.Cdp;

namespace Uxc.Tools.IconIndex;

/// <summary>
/// Rasterises every Bootstrap Icons glyph (tasks.md T160): reads the names and code points from the vendored
/// <c>bootstrap-icons.min.css</c>, draws each glyph with the vendored WOFF2 on a canvas in the pinned browser at
/// <see cref="EmPx"/> px, and writes <c>vendor/bootstrap-icons/raster-index.json</c>: per icon its ink box relative to the pen
/// origin on the baseline and its coverage over that box (one hex digit per pixel, 0 to f), plus the font's ascent and descent.
/// The output is deterministic (icons in name order).
/// </summary>
public static partial class Program
{
    /// <summary>The font size the glyphs are drawn at, in CSS px.</summary>
    public const int EmPx = 32;

    private const int Batch = 200;

    /// <summary>Writes the index; the optional argument is the repository root (found from the working directory otherwise).</summary>
    public static async Task<int> Main(string[] args)
    {
        string root = args.Length > 0 ? Path.GetFullPath(args[0]) : FindRoot(Directory.GetCurrentDirectory());
        string icons = Path.Combine(root, "vendor", "bootstrap-icons");
        string css = File.ReadAllText(Path.Combine(icons, "bootstrap-icons.min.css"));
        string font = Path.Combine(icons, "fonts", "bootstrap-icons.woff2");
        (string Name, string Codepoint)[] glyphs = [.. Glyph().Matches(css)
            .Select(m => (m.Groups[1].Value, m.Groups[2].Value.ToLowerInvariant()))
            .DistinctBy(g => g.Item1)
            .OrderBy(g => g.Item1, StringComparer.Ordinal)];
        string version = Version().Match(css).Groups[1].Value;

        string work = Path.Combine(Path.GetTempPath(), "uxc-icon-index-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.Copy(font, Path.Combine(work, "bootstrap-icons.woff2"));
            string sheet = Path.Combine(work, "sheet.html");
            File.WriteAllText(sheet, "<!doctype html><html><head><meta charset=\"utf-8\"><style>@font-face { font-family: 'uxc-bi'; src: url('bootstrap-icons.woff2') format('woff2'); }</style></head><body></body></html>");

            await using CdpBrowser browser = await CdpBrowser.LaunchAsync().ConfigureAwait(false);
            await browser.SetViewportAsync(400, 300).ConfigureAwait(false);
            await browser.NavigateAsync(sheet).ConfigureAwait(false);
            JsonElement metrics = await browser.EvaluateAsync(Metrics).ConfigureAwait(false);
            if (!metrics.GetProperty("loaded").GetBoolean())
            {
                throw new InvalidOperationException($"{font} did not load in the browser");
            }

            JsonArray entries = [];
            for (int start = 0; start < glyphs.Length; start += Batch)
            {
                string list = JsonSerializer.Serialize(glyphs.Skip(start).Take(Batch).Select(g => g.Codepoint).ToArray());
                JsonElement drawn = await browser.EvaluateAsync(Draw(list)).ConfigureAwait(false);
                int i = start;
                foreach (JsonElement d in drawn.EnumerateArray())
                {
                    entries.Add(new JsonObject
                    {
                        ["name"] = glyphs[i].Name,
                        ["codepoint"] = glyphs[i].Codepoint,
                        ["x"] = d.GetProperty("x").GetInt32(),
                        ["y"] = d.GetProperty("y").GetInt32(),
                        ["w"] = d.GetProperty("w").GetInt32(),
                        ["h"] = d.GetProperty("h").GetInt32(),
                        ["mask"] = d.GetProperty("mask").GetString(),
                    });
                    i++;
                }
            }

            JsonObject index = new()
            {
                ["schema"] = "uxc/icon-raster-index@1",
                ["package"] = "bootstrap-icons",
                ["version"] = version,
                ["fontSha256"] = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(font))),
                ["chrome"] = CdpBrowser.PinnedVersion,
                ["emPx"] = EmPx,
                ["ascent"] = Math.Round(metrics.GetProperty("ascent").GetDouble() / EmPx, 4),
                ["descent"] = Math.Round(metrics.GetProperty("descent").GetDouble() / EmPx, 4),
                ["icons"] = entries,
            };
            string output = Path.Combine(icons, "raster-index.json");
            File.WriteAllText(output, index.ToJsonString(new JsonSerializerOptions { WriteIndented = false }) + "\n", new UTF8Encoding(false));
            Console.WriteLine($"{Path.GetRelativePath(root, output)}: {entries.Count} icons, Bootstrap Icons {version}");
            return 0;
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    // The font's ascent and descent at EmPx, once the face has loaded.
    private const string Metrics = """
        (async () => {
          const font = '32px "uxc-bi"';
          await document.fonts.load(font, '\uf417');
          const g = document.createElement('canvas').getContext('2d');
          g.font = font;
          const m = g.measureText('\uf417');
          return { loaded: document.fonts.check(font, '\uf417'), ascent: m.fontBoundingBoxAscent, descent: m.fontBoundingBoxDescent };
        })()
        """;

    // Each code point drawn at the pen origin (16, 48) on a clear canvas: the tight ink box and its coverage.
    private static string Draw(string codepoints) => $$"""
        (() => {
          const size = {{EmPx}}, ox = 16, oy = 48, W = 96, H = 72;
          const canvas = document.createElement('canvas'); canvas.width = W; canvas.height = H;
          const g = canvas.getContext('2d', { willReadFrequently: true });
          g.font = size + 'px "uxc-bi"'; g.textBaseline = 'alphabetic'; g.fillStyle = '#000';
          return {{codepoints}}.map(cp => {
            g.clearRect(0, 0, W, H);
            g.fillText(String.fromCodePoint(parseInt(cp, 16)), ox, oy);
            const a = g.getImageData(0, 0, W, H).data;
            let x0 = W, y0 = H, x1 = -1, y1 = -1;
            for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) if (a[(y * W + x) * 4 + 3] > 0) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
            if (x1 < 0) return { x: 0, y: 0, w: 0, h: 0, mask: '' };
            let mask = '';
            for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) mask += Math.round(a[(y * W + x) * 4 + 3] * 15 / 255).toString(16);
            return { x: x0 - ox, y: y0 - oy, w: x1 - x0 + 1, h: y1 - y0 + 1, mask };
          });
        })()
        """;

    [GeneratedRegex(@"\.bi-([a-z0-9-]+)::before\{content:""\\([0-9a-fA-F]+)""\}")]
    private static partial Regex Glyph();

    [GeneratedRegex(@"Bootstrap Icons v([0-9.]+)")]
    private static partial Regex Version();

    private static string FindRoot(string from)
    {
        for (DirectoryInfo? d = new(from); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "Uxc.slnx")))
            {
                return d.FullName;
            }
        }

        throw new InvalidOperationException($"no Uxc.slnx above {from}: pass the repository root");
    }
}
