using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Uxc.Rendering.Cdp;

namespace Uxc.Tools.FontMetrics;

/// <summary>
/// Measures each vendored font (tasks.md T157): for every <c>vendor/fonts/&lt;family&gt;/&lt;family&gt;-latin-&lt;weight&gt;-normal.woff2</c>
/// it loads the face in the pinned browser and measures, on a canvas at <see cref="Size"/> px, its x-height, cap height, ascent,
/// descent, stroke weight (the ink across the stem of an <c>l</c> at mid-height) and the advance of every printable ASCII
/// character and of the bullet (U+2022, a password field's mask) and the bullet's ink box, each as a share of the em. It writes <c>src/Uxc.Text/Fonts/metrics/&lt;family&gt;-&lt;weight&gt;.json</c> with the
/// font file's SHA-256, deterministically (sorted keys, four decimals). The <c>latin-ext</c> subsets hold no basic Latin glyphs
/// and are not measured.
/// </summary>
public static class Program
{
    /// <summary>The size the faces are measured at, in CSS px.</summary>
    public const int Size = 200;

    // The display names of the vendored families (vendor/manifest.json packages font-<folder>).
    private static readonly Dictionary<string, string> Families = new(StringComparer.Ordinal)
    {
        ["arimo"] = "Arimo",
        ["inter"] = "Inter",
        ["jetbrains-mono"] = "JetBrains Mono",
        ["roboto"] = "Roboto",
        ["source-serif-4"] = "Source Serif 4",
    };

    /// <summary>Writes the tables; the optional argument is the repository root (found from the working directory otherwise).</summary>
    public static async Task<int> Main(string[] args)
    {
        string root = args.Length > 0 ? Path.GetFullPath(args[0]) : FindRoot(Directory.GetCurrentDirectory());
        string fonts = Path.Combine(root, "vendor", "fonts"), output = Path.Combine(root, "src", "Uxc.Text", "Fonts", "metrics");
        (string Key, int Weight, string File)[] faces = [.. Directory.EnumerateFiles(fonts, "*-latin-*-normal.woff2", SearchOption.AllDirectories)
            .Select(f => (File: f, Name: Path.GetFileNameWithoutExtension(f)))
            .Where(f => !f.Name.Contains("-latin-ext-", StringComparison.Ordinal))
            .Select(f =>
            {
                string key = Path.GetFileName(Path.GetDirectoryName(f.File)!);
                int weight = int.Parse(f.Name[(key.Length + "-latin-".Length)..^"-normal".Length], CultureInfo.InvariantCulture);
                return (key, weight, f.File);
            })
            .OrderBy(f => f.key, StringComparer.Ordinal).ThenBy(f => f.weight)];

        string work = Path.Combine(Path.GetTempPath(), "uxc-font-metrics-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            StringBuilder css = new();
            foreach ((string key, int weight, string file) in faces)
            {
                File.Copy(file, Path.Combine(work, Path.GetFileName(file)));
                css.Append(CultureInfo.InvariantCulture, $"@font-face {{ font-family: 'uxc-{key}'; font-weight: {weight}; font-style: normal; src: url('{Path.GetFileName(file)}') format('woff2'); }}\n");
            }

            string sheet = Path.Combine(work, "sheet.html");
            File.WriteAllText(sheet, $"<!doctype html><html><head><meta charset=\"utf-8\"><style>{css}</style></head><body></body></html>");

            Directory.CreateDirectory(output);
            await using CdpBrowser browser = await CdpBrowser.LaunchAsync().ConfigureAwait(false);
            await browser.SetViewportAsync(800, 600).ConfigureAwait(false);
            await browser.NavigateAsync(sheet).ConfigureAwait(false);
            foreach ((string key, int weight, string file) in faces)
            {
                JsonElement m = await browser.EvaluateAsync(Measure($"uxc-{key}", weight)).ConfigureAwait(false);
                if (!m.GetProperty("loaded").GetBoolean())
                {
                    throw new InvalidOperationException($"{file} did not load: the browser measured a fallback face");
                }

                string path = Path.Combine(output, $"{key}-{weight.ToString(CultureInfo.InvariantCulture)}.json");
                File.WriteAllText(path, Table(root, key, weight, file, m), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                Console.WriteLine($"{Path.GetRelativePath(root, path)}  x {R(m, "xHeight")}  cap {R(m, "capHeight")}  stroke {R(m, "stroke")}");
            }

            return 0;
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    private static string R(JsonElement m, string name) => Math.Round(m.GetProperty(name).GetDouble(), 4).ToString("0.0000", CultureInfo.InvariantCulture);

    // The browser-side measurement of one face, as a share of the em.
    private static string Measure(string family, int weight) => $$"""
        (async () => {
          const font = `{{weight}} {{Size}}px "{{family}}"`;
          await document.fonts.load(font);
          const canvas = document.createElement('canvas');
          canvas.width = 800; canvas.height = 400;
          const g = canvas.getContext('2d', { willReadFrequently: true });
          g.font = font; g.textBaseline = 'alphabetic';
          const m = t => g.measureText(t);
          const advances = {};
          for (let c = 32; c < 127; c++) { const ch = String.fromCharCode(c); advances[ch] = m(ch).width / {{Size}}; }
          advances['•'] = m('•').width / {{Size}};   // the bullet a browser masks a password with
          const dot = m('•');
          g.clearRect(0, 0, 800, 400); g.fillStyle = '#000'; g.fillText('l', 200, 320);
          const row = Math.round(320 - m('l').actualBoundingBoxAscent / 2);
          const data = g.getImageData(0, row, 800, 1).data;
          let ink = 0; for (let i = 3; i < data.length; i += 4) ink += data[i] / 255;
          const all = m('Hxgjp');
          return {
            loaded: document.fonts.check(font),
            xHeight: m('x').actualBoundingBoxAscent / {{Size}},
            capHeight: m('H').actualBoundingBoxAscent / {{Size}},
            ascent: all.fontBoundingBoxAscent / {{Size}},
            descent: all.fontBoundingBoxDescent / {{Size}},
            stroke: ink / {{Size}},
            bullet: { left: -dot.actualBoundingBoxLeft / {{Size}}, top: dot.actualBoundingBoxAscent / {{Size}}, bottom: -dot.actualBoundingBoxDescent / {{Size}} },
            advances
          };
        })()
        """;

    // The committed table: sorted keys, ratios to four decimals.
    private static string Table(string root, string key, int weight, string file, JsonElement m)
    {
        static double Round(double v) => Math.Round(v, 4, MidpointRounding.ToEven);
        SortedDictionary<string, double> advances = new(StringComparer.Ordinal);
        foreach (JsonProperty a in m.GetProperty("advances").EnumerateObject())
        {
            advances[a.Name] = Round(a.Value.GetDouble());
        }

        double[] letters = [.. advances.Where(a => a.Key.Length == 1 && char.IsAsciiLetter(a.Key[0])).Select(a => a.Value)];
        JsonObject table = new()
        {
            ["advances"] = new JsonObject([.. advances.Select(a => KeyValuePair.Create(a.Key, (JsonNode?)JsonValue.Create(a.Value)))]),
            ["ascent"] = Round(m.GetProperty("ascent").GetDouble()),
            ["bullet"] = new JsonObject   // the bullet's ink box: its left from the pen, its top and bottom above the baseline
            {
                ["bottom"] = Round(m.GetProperty("bullet").GetProperty("bottom").GetDouble()),
                ["left"] = Round(m.GetProperty("bullet").GetProperty("left").GetDouble()),
                ["top"] = Round(m.GetProperty("bullet").GetProperty("top").GetDouble()),
            },
            ["capHeight"] = Round(m.GetProperty("capHeight").GetDouble()),
            ["chrome"] = CdpBrowser.PinnedVersion,
            ["descent"] = Round(m.GetProperty("descent").GetDouble()),
            ["family"] = Families.GetValueOrDefault(key, key),
            ["file"] = Path.GetRelativePath(root, file).Replace('\\', '/'),
            ["key"] = key,
            ["meanLetterAdvance"] = Round(letters.Average()),
            ["measuredAtPx"] = Size,
            ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file))),
            ["strokeWeight"] = Round(m.GetProperty("stroke").GetDouble()),
            ["style"] = "normal",
            ["weight"] = weight,
            ["xHeight"] = Round(m.GetProperty("xHeight").GetDouble()),
        };
        return table.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";
    }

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
