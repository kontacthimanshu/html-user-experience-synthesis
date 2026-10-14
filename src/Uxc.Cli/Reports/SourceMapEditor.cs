namespace Uxc.Cli.Reports;

/// <summary>
/// The source map page's "Edit names" tab: rename element ids and their own CSS classes, and edit role and aria-*
/// attributes, in the run's <c>index.html</c>, <c>styles/uxc.css</c> and <c>artifacts/source-map.json</c>, recording every
/// edit in <c>edits/names.json</c>. Its script (<c>source-map-editor.js</c>, embedded) reads and writes the folder the reader
/// picks, through the File System Access API (Chrome, Edge); elsewhere it reads the picked folder and downloads the changed
/// files. It fetches and sends nothing.
/// </summary>
internal static class SourceMapEditor
{
    /// <summary>The artifact whose page has the tab.</summary>
    public const string Artifact = "source-map.json";

    /// <summary>The editor's script.</summary>
    public static string Script { get; } = Load();

    /// <summary>The tab's panel: the controls, the table the script fills, and the script.</summary>
    public static string Panel { get; } = $"""
        <main class="panel panel-edit">
        <section class="block">
        <h2>Edit names</h2>
        <p class="hint">Rename an element's id or its own CSS class (the <code>.uxc-…</code> rule in <code>styles/uxc.css</code>), or edit its
        role and ARIA attributes, for example to follow your organisation's naming. Every reference follows a rename: <code>label for</code>,
        <code>aria-labelledby</code>, <code>aria-describedby</code>, <code>aria-controls</code> and the stylesheet's selectors. Only the attributes
        and selectors you change are rewritten. Each edit is also recorded in <code>edits/names.json</code>.</p>
        <p class="hint">Open the <strong>output folder</strong> (the one holding <code>index.html</code>). <span id="ed-mode">Chrome and Edge save
        straight into it, after asking once for permission.</span> This tab reads the files themselves; the Report tab shows the names as
        they were when this page was written. Running <code>uxc generate</code> into the folder again replaces the files, edits included.</p>
        <noscript><p class="hint">Editing needs JavaScript.</p></noscript>
        <div class="ed-bar"><button type="button" class="btn" id="ed-open">Open the output folder…</button>
        <input type="file" id="ed-pick" webkitdirectory hidden><span id="ed-status" class="ed-status" role="status"></span></div>
        <div id="ed-body" hidden>
        <div class="ed-bar"><input type="search" id="ed-filter" class="ed-input" placeholder="Filter by id, tag, class, text or ARIA value" aria-label="Filter elements">
        <span id="ed-shown" class="ed-status"></span>
        <button type="button" class="btn ghost" id="ed-reset" disabled>Undo all</button><button type="button" class="btn" id="ed-save" disabled>Save changes</button></div>
        <ul id="ed-problems" class="ed-problems" role="alert" hidden></ul>
        <div class="table-wrap"><table class="edit"><thead><tr><th>Element</th><th>Id</th><th>Own class</th><th>Role and ARIA</th></tr></thead>
        <tbody id="ed-rows"></tbody></table></div>
        <datalist id="ed-common"></datalist>
        </div>
        </section>
        </main>
        <script>
        {Script}
        </script>
        """.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Load()
    {
        using Stream stream = typeof(SourceMapEditor).Assembly.GetManifestResourceStream("Uxc.Cli.Reports.source-map-editor.js")
            ?? throw new InvalidOperationException("The source map editor script is not embedded in uxc.");
        using StreamReader reader = new(stream);
        string script = reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal);
        if (script.Contains("</script", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The source map editor script cannot contain '</script'.");
        }

        return script;
    }
}
