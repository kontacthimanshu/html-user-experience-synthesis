using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Uxc.Cli.Reports;

/// <summary>
/// The run's report pages (<c>reports/</c> in an output directory): one readable page per JSON artifact under
/// <c>artifacts/</c> (<see cref="ReportPage"/>), and <c>reports/index.html</c> linking them, with the run's verdict. Written by
/// <c>generate</c> and <c>analyze</c> after their output, and refreshed by <c>validate</c> and <c>regenerate</c>, which rewrite
/// artifacts in place. Self-contained HTML (nothing fetched), responsive, light or dark with the system; static except the source
/// map page's "Edit names" tab (<see cref="SourceMapEditor"/>), whose script edits the run's files where the reader picks them.
/// </summary>
public static class ReportPages
{
    /// <summary>The folder of the pages, relative to the output directory.</summary>
    public const string Folder = "reports";

    // The artifacts in reading order: what most readers look at first comes first.
    private static readonly string[] Order =
    [
        "validation-report.json", "source-map.json", "run-manifest.json", "semantic-model.json", "explanations.json", "design-tokens.json",
        "layout.json", "ledger.json", "vom.json", "candidates.json", "spatial-graph.json", "generation-inputs.json",
    ];

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Writes the pages for the artifacts under <paramref name="outDirectory"/><c>/artifacts</c>, replacing earlier ones and
    /// removing pages whose artifact is gone; returns the pages written, relative to <paramref name="outDirectory"/>.
    /// </summary>
    public static IReadOnlyList<string> Write(string outDirectory) => Write(outDirectory, FieldGuide.Default);

    /// <summary>As <see cref="Write(string)"/>, in the words of <paramref name="guide"/>.</summary>
    public static IReadOnlyList<string> Write(string outDirectory, FieldGuide guide)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outDirectory);
        ArgumentNullException.ThrowIfNull(guide);
        string artifacts = Path.Combine(outDirectory, "artifacts"), folder = Path.Combine(outDirectory, Folder);
        string[] present = [.. Order.Where(f => File.Exists(Path.Combine(artifacts, f)))];
        (string Slug, string Title)[] pages = [.. present.Select(f => (Slug(f), guide.File(f).Title))];
        Directory.CreateDirectory(folder);
        List<string> written = [];
        List<(string File, string Title, string Summary, string Figure)> cards = [];
        foreach (string file in present)
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(artifacts, file)), new JsonDocumentOptions { MaxDepth = 256 });
            string html = new ReportPage(guide, file, outDirectory, pages).Render(doc.RootElement);
            File.WriteAllText(Path.Combine(folder, Slug(file) + ".html"), html, Utf8);
            written.Add($"{Folder}/{Slug(file)}.html");
            FileEntry entry = guide.File(file);
            cards.Add((file, entry.Title, entry.Summary, Figure(file, doc.RootElement)));
        }

        // A page whose artifact is gone (an analysis has no fidelity report) goes too.
        foreach (string stale in Directory.EnumerateFiles(folder, "*.html").Where(p => Path.GetFileName(p) != "index.html"
            && !present.Any(f => Slug(f) + ".html" == Path.GetFileName(p)) && Order.Any(f => Slug(f) + ".html" == Path.GetFileName(p))))
        {
            File.Delete(stale);
        }

        File.WriteAllText(Path.Combine(folder, "index.html"), Index(cards, pages, outDirectory), Utf8);
        written.Insert(0, $"{Folder}/index.html");
        return written;
    }

    /// <summary>The page file name (without extension) for an artifact.</summary>
    public static string Slug(string artifact) => Path.GetFileNameWithoutExtension(artifact);

    // The headline figure of an artifact for its card on the index page.
    private static string Figure(string file, JsonElement root)
    {
        JsonElement p = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("payload", out JsonElement payload) ? payload : root;
        static int Count(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out JsonElement a)
            ? a.ValueKind switch { JsonValueKind.Array => a.GetArrayLength(), JsonValueKind.Object => a.EnumerateObject().Count(), _ => 0 } : 0;
        string N(int n, string what) => string.Create(CultureInfo.InvariantCulture, $"{n:N0} {what}");
        return file switch
        {
            "validation-report.json" when p.TryGetProperty("visualSimilarity", out JsonElement s) && s.ValueKind == JsonValueKind.Number =>
                ReportPage.Invariant(Math.Round(s.GetDouble() * 100, 2)) + " % visual match",
            "semantic-model.json" => N(Count(p, "controls"), "controls") + ", " + N(Count(p, "containers"), "containers"),
            "explanations.json" => N(p.ValueKind == JsonValueKind.Object ? p.EnumerateObject().Count() : 0, "elements explained"),
            "candidates.json" => N(Count(p, "byElement"), "elements scored"),
            "vom.json" => N(Count(p, "elements"), "visual elements"),
            "ledger.json" => N(Count(p, "regions"), "regions"),
            "spatial-graph.json" => N(Count(p, "edges"), "relationships"),
            "source-map.json" => N(Count(p, "entries"), "elements"),
            "layout.json" => N(p.ValueKind == JsonValueKind.Array ? p.GetArrayLength() : 0, "layout groups"),
            "design-tokens.json" => N(p.ValueKind == JsonValueKind.Object ? p.EnumerateObject().Sum(t => t.Value.ValueKind == JsonValueKind.Array ? t.Value.GetArrayLength() : 0) : 0, "tokens"),
            "generation-inputs.json" => N(Count(p, "textLines"), "text lines") + ", " + N(Count(p, "crops"), "crops"),
            // Not the step count: uxc regenerate adds a step, and the index must then stay as it was (only the run summary moves).
            "run-manifest.json" when p.TryGetProperty("versions", out JsonElement v) && v.TryGetProperty("uxc", out JsonElement tool) => "uxc " + tool.GetString(),
            _ => string.Empty,
        };
    }

    private static string Index(IReadOnlyList<(string File, string Title, string Summary, string Figure)> cards, IReadOnlyList<(string Slug, string Title)> pages, string outDirectory)
    {
        StringBuilder body = new("<main class=\"panel-index\"><section class=\"block\"><h2>Open a report</h2><div class=\"cards\">");
        foreach ((string file, string title, string summary, string figure) in cards)
        {
            body.Append("<a class=\"card\" href=\"").Append(ReportPage.Esc(Slug(file))).Append(".html\"><strong>").Append(ReportPage.Esc(title)).Append("</strong>");
            if (figure.Length > 0)
            {
                body.Append("<span class=\"figure\">").Append(ReportPage.Esc(figure)).Append("</span>");
            }

            body.Append("<span>").Append(ReportPage.Esc(summary)).Append("</span><code>").Append(ReportPage.Esc(file)).Append("</code></a>");
        }

        body.Append("</div></section><section class=\"block\"><h2>The page itself</h2><div class=\"cards\">");
        if (File.Exists(Path.Combine(outDirectory, "index.html")))
        {
            body.Append("<a class=\"card\" href=\"../index.html\"><strong>Generated page</strong><span>The HTML page made from the mock-up.</span><code>index.html</code></a>");
        }

        foreach (string mockup in Directory.EnumerateFiles(outDirectory, "input-mock-up.*").Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal))
        {
            body.Append("<a class=\"card\" href=\"../").Append(ReportPage.Esc(mockup)).Append("\"><strong>Your mock-up</strong><span>The picture the page was made from.</span><code>")
                .Append(ReportPage.Esc(mockup)).Append("</code></a>");
        }

        body.Append("</div></section></main>");
        return Document("Run reports", "Everything this run measured and decided, one page per report file. Each page has a Field guide tab explaining every field.", null, body.ToString(), pages);
    }

    /// <summary>A whole page: head, the shared style, the header with the report menu, and <paramref name="body"/>.</summary>
    internal static string Document(string title, string summary, string? file, string body, IReadOnlyList<(string Slug, string Title)> pages)
    {
        StringBuilder menu = new("<a href=\"index.html\"");
        menu.Append(file is null ? " aria-current=\"page\"" : string.Empty).Append(">All reports</a>");
        foreach ((string slug, string pageTitle) in pages)
        {
            menu.Append("<a href=\"").Append(ReportPage.Esc(slug)).Append(".html\"").Append(file is not null && Slug(file) == slug ? " aria-current=\"page\"" : string.Empty)
                .Append('>').Append(ReportPage.Esc(pageTitle)).Append("</a>");
        }

        string source = file is null ? string.Empty : $"<p class=\"source\">From <a href=\"../artifacts/{ReportPage.Esc(file)}\"><code>artifacts/{ReportPage.Esc(file)}</code></a></p>";
        return $"""
            <!doctype html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="generator" content="uxc">
            <title>{ReportPage.Esc(title)}</title>
            <style>{Style}</style>
            </head>
            <body>
            <header class="top"><div class="wrap"><p class="kicker">uxc run report</p><h1>{ReportPage.Esc(title)}</h1><p class="summary">{ReportPage.Esc(summary)}</p>{source}<nav class="menu" aria-label="Reports">{menu}</nav></div></header>
            <div class="wrap">
            {body}
            </div>
            </body>
            </html>

            """.Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    // The shared style: tokens for light and dark, a fluid layout down to phone width, CSS-only tabs, tables that stack
    // into cards below 720 px.
    private const string Style = """

        :root{--bg:#f6f7fb;--surface:#ffffff;--ink:#1d2433;--muted:#5d6678;--line:#e3e6ee;--accent:#3b5bdb;--accent-soft:#e7ecff;--ok:#2b8a3e;--ok-soft:#e6f4ea;--bad:#c92a2a;--bad-soft:#fde8e8;--warn:#b35c00;--warn-soft:#fff1de;--code:#eef1f7;--track:#e3e6ee;color-scheme:light}
        @media (prefers-color-scheme:dark){:root{--bg:#10131a;--surface:#181c25;--ink:#e6e9f0;--muted:#9aa3b5;--line:#2a303d;--accent:#7c95ff;--accent-soft:#232c4d;--ok:#69db7c;--ok-soft:#173222;--bad:#ff8787;--bad-soft:#3b1a1d;--warn:#ffc078;--warn-soft:#3a2a14;--code:#222836;--track:#2a303d;color-scheme:dark}}
        *{box-sizing:border-box}
        html{-webkit-text-size-adjust:100%}
        body{margin:0;background:var(--bg);color:var(--ink);font:15px/1.5 system-ui,-apple-system,"Segoe UI",Roboto,"Helvetica Neue",Arial,sans-serif}
        .wrap{max-width:1200px;margin:0 auto;padding:0 16px}
        a{color:var(--accent)}
        code{font:12.5px/1.4 ui-monospace,SFMono-Regular,Consolas,"Liberation Mono",monospace;background:var(--code);padding:1px 5px;border-radius:5px;word-break:break-all}
        code.id{white-space:nowrap;word-break:normal}
        .top{background:var(--surface);border-bottom:1px solid var(--line);padding:22px 0 0}
        .kicker{margin:0;color:var(--accent);font-weight:600;font-size:12px;letter-spacing:.08em;text-transform:uppercase}
        h1{margin:4px 0 6px;font-size:clamp(22px,4vw,30px);line-height:1.2}
        h2{font-size:18px;margin:0 0 12px}
        h3{font-size:15px;margin:18px 0 6px}
        .summary{margin:0 0 6px;color:var(--muted);max-width:75ch}
        .source{margin:0 0 12px;color:var(--muted);font-size:13px}
        .menu{display:flex;gap:4px;overflow-x:auto;padding:8px 0 0;scrollbar-width:thin}
        .menu a{white-space:nowrap;text-decoration:none;color:var(--muted);padding:8px 12px;border-radius:8px 8px 0 0;font-size:13.5px}
        .menu a[aria-current]{color:var(--accent);background:var(--bg);font-weight:600}
        .tab{position:absolute;opacity:0;pointer-events:none}
        .tabs{display:flex;gap:6px;margin:18px 0 0}
        .tabs label{cursor:pointer;padding:8px 16px;border-radius:999px;border:1px solid var(--line);background:var(--surface);color:var(--muted);font-weight:600;font-size:14px}
        #tab-report:checked~.tabs label[for=tab-report],#tab-guide:checked~.tabs label[for=tab-guide],#tab-edit:checked~.tabs label[for=tab-edit]{background:var(--accent);border-color:var(--accent);color:#fff}
        #tab-report:focus-visible~.tabs label[for=tab-report],#tab-guide:focus-visible~.tabs label[for=tab-guide],#tab-edit:focus-visible~.tabs label[for=tab-edit]{outline:2px solid var(--accent);outline-offset:2px}
        .panel{display:none;padding:18px 0 40px}
        #tab-report:checked~.panel-report,#tab-guide:checked~.panel-guide,#tab-edit:checked~.panel-edit{display:block}
        .btn{font:inherit;font-weight:600;padding:8px 16px;border-radius:999px;border:1px solid var(--accent);background:var(--accent);color:#fff;cursor:pointer}
        .btn.ghost{background:var(--surface);color:var(--accent)}
        .btn:disabled{opacity:.45;cursor:default}
        .btn:focus-visible,.ed-input:focus-visible{outline:2px solid var(--accent);outline-offset:2px}
        .ed-bar{display:flex;flex-wrap:wrap;gap:10px;align-items:center;margin:0 0 12px}
        .ed-bar input[type=search]{flex:1 1 240px;min-width:0}
        .ed-status{font-size:13.5px;color:var(--muted)}
        .ed-status.ok{color:var(--ok)}
        .ed-status.bad{color:var(--bad);white-space:pre-line}
        .ed-problems{margin:0 0 12px;padding:10px 14px 10px 30px;border-radius:10px;background:var(--bad-soft);color:var(--bad);font-size:13.5px}
        .ed-input{font:12.5px/1.4 ui-monospace,SFMono-Regular,Consolas,monospace;width:100%;min-width:0;padding:5px 8px;border:1px solid var(--line);border-radius:7px;background:var(--surface);color:var(--ink)}
        .ed-bar .ed-input{font:inherit;padding:8px 12px;border-radius:999px}
        .ed-input.changed{border-color:var(--warn);background:var(--warn-soft)}
        .ed-attr{display:grid;grid-template-columns:minmax(90px,auto) 1fr;gap:6px;align-items:center;margin:0 0 4px;font-size:12.5px;color:var(--muted)}
        .ed-add{display:grid;grid-template-columns:minmax(90px,40%) 1fr;gap:6px;margin-top:4px}
        .ed-text{color:var(--muted);font-size:13px}
        .ed-sem{display:block;color:var(--muted);font-size:12px}
        .pill.warn{background:var(--warn-soft);color:var(--warn);margin:0 0 4px}
        table.edit td{min-width:150px}
        table.edit td.ed-aria{min-width:280px}
        .panel-index{display:block;padding:18px 0 40px}
        .block,.hero{background:var(--surface);border:1px solid var(--line);border-radius:14px;padding:18px;margin:0 0 16px}
        .hero{display:grid;grid-template-columns:auto 1fr;gap:20px;align-items:center}
        .hero .bars,.hero .stats{grid-column:1/-1;width:100%;justify-self:stretch}
        .ring{--p:0;width:148px;height:148px;border-radius:50%;background:conic-gradient(var(--accent) calc(var(--p)*1%),var(--track) 0);display:grid;place-items:center}
        .ring>div{width:118px;height:118px;border-radius:50%;background:var(--surface);display:grid;place-content:center;text-align:center}
        .ring strong{font-size:24px}
        .ring span{font-size:12px;color:var(--muted)}
        .hero-text p{margin:8px 0 0;color:var(--muted)}
        .verdict{display:inline-block;font-weight:700;padding:6px 14px;border-radius:999px;font-size:15px}
        .verdict.ok{background:var(--ok-soft);color:var(--ok)}
        .verdict.bad{background:var(--bad-soft);color:var(--bad)}
        .verdict.warn{background:var(--warn-soft);color:var(--warn)}
        .bars h3{margin-top:0}
        .bar{display:grid;grid-template-columns:minmax(120px,190px) 1fr 70px;gap:10px;align-items:center;margin:6px 0;font-size:13.5px}
        .bar-track{height:10px;background:var(--track);border-radius:999px;overflow:hidden}
        .bar-fill{display:block;height:100%;min-width:2px;background:var(--accent);border-radius:999px}
        .bar-value{text-align:right;font-variant-numeric:tabular-nums}
        .stats{display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));gap:10px}
        .stat{background:var(--bg);border:1px solid var(--line);border-radius:12px;padding:12px}
        .stat strong{display:block;font-size:20px;word-break:break-word}
        .stat span{color:var(--muted);font-size:13px}
        .compare{display:grid;grid-template-columns:repeat(auto-fit,minmax(280px,1fr));gap:14px}
        figure{margin:0}
        figure img{display:block;width:100%;height:auto;border:1px solid var(--line);border-radius:10px;background:#fff}
        figcaption{color:var(--muted);font-size:13px;margin-top:6px}
        .facts{display:grid;grid-template-columns:repeat(auto-fill,minmax(220px,1fr));gap:8px;margin:0 0 8px}
        .fact{background:var(--bg);border:1px solid var(--line);border-radius:10px;padding:9px 11px;min-width:0}
        .fact-label{display:block;color:var(--muted);font-size:12.5px}
        .fact-value{display:block;font-weight:600;word-break:break-word}
        .sub{margin:14px 0 0}
        details.sub>summary,details>summary{cursor:pointer;font-weight:600;padding:4px 0}
        .hint{color:var(--muted);font-size:13px;margin:4px 0 10px}
        .count{display:inline-block;min-width:22px;padding:0 7px;margin-left:6px;border-radius:999px;background:var(--accent-soft);color:var(--accent);font-size:12px;text-align:center}
        .none{color:var(--muted)}
        .chips{display:flex;flex-wrap:wrap;gap:6px}
        .chip{background:var(--bg);border:1px solid var(--line);border-radius:999px;padding:2px 10px;font-size:13px}
        .chip.more{color:var(--muted)}
        .pill{display:inline-block;padding:1px 9px;border-radius:999px;font-size:12.5px;font-weight:600}
        .pill.yes{background:var(--ok-soft);color:var(--ok)}
        .pill.no{background:var(--code);color:var(--muted)}
        .swatch{display:inline-block;width:14px;height:14px;border-radius:4px;border:1px solid var(--line);vertical-align:-2px;margin-right:6px}
        .kv{display:flex;flex-direction:column;gap:2px}
        .kv em{font-style:normal;color:var(--muted);font-size:12.5px}
        .table-wrap{overflow-x:auto;border:1px solid var(--line);border-radius:10px}
        table{width:100%;border-collapse:collapse;font-size:13.5px}
        th,td{text-align:left;padding:8px 10px;border-bottom:1px solid var(--line);vertical-align:top}
        th{background:var(--bg);color:var(--muted);font-weight:600;position:sticky;top:0;white-space:nowrap}
        tbody tr:last-child td{border-bottom:0}
        tbody tr:hover{background:var(--accent-soft)}
        table.guide td:nth-child(4){min-width:280px}
        .cards{display:grid;grid-template-columns:repeat(auto-fill,minmax(260px,1fr));gap:12px}
        .card{display:flex;flex-direction:column;gap:6px;text-decoration:none;color:var(--ink);background:var(--bg);border:1px solid var(--line);border-radius:12px;padding:14px;transition:border-color .15s}
        .card:hover,.card:focus-visible{border-color:var(--accent)}
        .card strong{font-size:16px}
        .card .figure{color:var(--accent);font-weight:600}
        .card span{color:var(--muted);font-size:13.5px}
        .card code{align-self:flex-start}
        @media (max-width:720px){
        .hero{grid-template-columns:1fr;justify-items:start}
        .bar{grid-template-columns:1fr 60px}
        .bar-label{grid-column:1/-1}
        .table-wrap{border:0;overflow:visible}
        table,thead,tbody,tr,th,td{display:block}
        thead{display:none}
        tbody tr{border:1px solid var(--line);border-radius:10px;margin:0 0 10px;background:var(--surface);padding:4px 0}
        td{border:0;padding:5px 12px;display:grid;grid-template-columns:minmax(96px,38%) 1fr;gap:10px}
        td::before{content:attr(data-label);color:var(--muted);font-size:12.5px}
        table.guide td:nth-child(4){min-width:0}
        table.edit td,table.edit td.ed-aria{min-width:0}
        }

        """;
}
