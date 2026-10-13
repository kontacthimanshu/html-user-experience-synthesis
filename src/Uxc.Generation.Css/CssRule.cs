using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Uxc.Core.Colors;
using Uxc.Core.Geometry;

namespace Uxc.Generation.Css;

/// <summary>
/// One declaration. Values are built by <see cref="Css"/>'s typed formatters, never from free text; the only
/// <c>url()</c> allowed is a raster region crop under <c>assets/regions/</c> (<see cref="Css.AssetUrl"/>), referenced from
/// <c>styles/uxc.css</c> as <c>../assets/regions/…</c>.
/// </summary>
public sealed partial record CssDeclaration
{
    /// <summary>Creates a declaration, checking the property name and that the value cannot break out of the rule.</summary>
    public CssDeclaration(string property, string value)
    {
        if (!PropertyName().IsMatch(property))
        {
            throw new ArgumentException($"'{property}' is not a CSS property name.", nameof(property));
        }

        string rest = AssetUrl().Replace(value ?? string.Empty, "asset");
        if (string.IsNullOrWhiteSpace(value) || rest.IndexOfAny([';', '{', '}', '<', '>', '\\', '\n', '\r', '"', '\'']) >= 0
            || rest.Contains("/*", StringComparison.Ordinal) || rest.Contains("url(", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"'{value}' is not a safe value for {property}.", nameof(value));
        }

        Property = property;
        Value = value;
    }

    /// <summary>The property.</summary>
    public string Property { get; }

    /// <summary>The value.</summary>
    public string Value { get; }

    [GeneratedRegex("^(--|-webkit-)?[a-z][a-z0-9-]*$")]   // custom properties, and the -webkit- text effects (T189)
    private static partial Regex PropertyName();

    [GeneratedRegex("url\\(\"\\.\\./assets/regions/[a-z0-9-]+\\.png\"\\)")]
    internal static partial Regex AssetUrl();
}

/// <summary>
/// A rule: a selector, its declarations in order, and its source-map comment (<c>sem:… vom:…</c>; SC-025).
/// </summary>
/// <param name="Selector">The selector: class selectors, child combinators and <c>*</c> only, optionally ending in <c>::before</c> or <c>::placeholder</c>; or <c>:root</c>.</param>
/// <param name="Declarations">The declarations, in output order.</param>
/// <param name="SourceMap">The ids written in the trailing comment, for example <c>sem:00042 vom:00042</c>.</param>
public sealed partial record CssRule(string Selector, IReadOnlyList<CssDeclaration> Declarations, string SourceMap)
{
    /// <summary>Checks the selector and the source-map text.</summary>
    public void Validate()
    {
        if (!SafeSelector().IsMatch(Selector))
        {
            throw new ArgumentException($"'{Selector}' is not a selector the generator writes.", nameof(Selector));
        }

        if (!SourceMapText().IsMatch(SourceMap))
        {
            throw new ArgumentException($"'{SourceMap}' is not a source-map comment.", nameof(SourceMap));
        }
    }

    // A trailing ::before places a substituted icon's glyph (IconGlyphs, T160), ::placeholder colours a field's hint; :root
    // holds the custom properties (T168).
    [GeneratedRegex(@"^(:root|(body\.)?[a-z0-9.*>\- ]+(::before|::placeholder)?)$")]
    private static partial Regex SafeSelector();

    // The ids, and for a positioning exception its recorded reason (PositioningPolicy, T128): safe characters only.
    [GeneratedRegex(@"^[a-z]+:\d+( [a-z]+:\d+)*( absolute: [a-z0-9 ,.()-]+)?$")]
    private static partial Regex SourceMapText();
}

/// <summary>A stylesheet: rules in output order.</summary>
/// <summary>
/// A media query block of synthesised responsive overrides (contracts/generated-output.md §4; tasks.md T134): only a
/// <c>max-width</c> query, so the source-breakpoint rules before it are never altered.
/// </summary>
/// <param name="Query">The query, for example <c>(max-width: 1199.98px)</c>.</param>
/// <param name="Rules">Its rules, in order.</param>
public sealed partial record CssMediaBlock(string Query, IReadOnlyList<CssRule> Rules)
{
    /// <summary>Throws unless the query is a <c>max-width</c> query in px and every rule is valid.</summary>
    public void Validate()
    {
        if (!MaxWidth().IsMatch(Query))
        {
            throw new ArgumentException($"'{Query}' is not a (max-width: <px>) query.", nameof(Query));
        }

        foreach (CssRule rule in Rules)
        {
            rule.Validate();
        }
    }

    [GeneratedRegex(@"^\(max-width: \d+(\.\d+)?px\)$")]
    private static partial Regex MaxWidth();
}

/// <summary>
/// An <c>@font-face</c> for one bundled face the page uses (tasks.md T161): its own family name (<c>uxc-</c> + the vendor
/// key, so a host font of the same name is never used), weight, and the copied WOFF2 under <c>fonts/</c>.
/// </summary>
/// <param name="Family">The family identifier, <c>uxc-&lt;key&gt;</c>.</param>
/// <param name="Weight">The CSS weight.</param>
/// <param name="Path">The font file, relative to the output root (<c>fonts/&lt;key&gt;/&lt;file&gt;.woff2</c>).</param>
public sealed partial record CssFontFace(string Family, int Weight, string Path)
{
    /// <summary>Checks the family identifier and the path (no quotes, no escapes: nothing can break out of the block).</summary>
    public void Validate()
    {
        if (!FamilyName().IsMatch(Family))
        {
            throw new ArgumentException($"'{Family}' is not a bundled font family identifier.", nameof(Family));
        }

        if (!FontPath().IsMatch(Path))
        {
            throw new ArgumentException($"'{Path}' is not a bundled font path (fonts/<key>/<file>.woff2).", nameof(Path));
        }

        if (Weight is < 100 or > 900)
        {
            throw new ArgumentOutOfRangeException(nameof(Weight), Weight, "a CSS font weight is 100 to 900");
        }
    }

    /// <summary>The block (the url resolves against <c>styles/</c>, hence <c>../</c>).</summary>
    public string Emit(bool minify) => minify
        ? string.Create(CultureInfo.InvariantCulture, $"@font-face{{font-family:{Family};font-style:normal;font-weight:{Weight};font-display:block;src:url(\"../{Path}\") format(\"woff2\")}}\n")
        : string.Create(CultureInfo.InvariantCulture,
            $"@font-face {{\n  font-family: {Family};\n  font-style: normal;\n  font-weight: {Weight};\n  font-display: block;\n  src: url(\"../{Path}\") format(\"woff2\");\n}}\n");

    [GeneratedRegex("^uxc-[a-z0-9-]+$")]
    private static partial Regex FamilyName();

    [GeneratedRegex(@"^fonts/[a-z0-9-]+/[a-z0-9-]+\.woff2$")]
    private static partial Regex FontPath();
}

/// <summary>A whole stylesheet: font faces, rules at the source breakpoint, then any media blocks of responsive overrides.</summary>
/// <param name="Rules">The rules, in document order.</param>
/// <param name="Media">The media blocks, written after the rules (none by default).</param>
public sealed record CssStylesheet(IReadOnlyList<CssRule> Rules, IReadOnlyList<CssMediaBlock>? Media = null)
{
    /// <summary>The <c>@font-face</c> blocks, written first (T161); none by default.</summary>
    public IReadOnlyList<CssFontFace> FontFaces { get; init; } = [];

    /// <summary>
    /// Writes the stylesheet: each rule as <c>selector {</c>, one indented declaration per line, and
    /// <c>} /* sem:… vom:… */</c>; rules separated by a blank line; LF line endings and a final newline. With
    /// <paramref name="minify"/>, rules are written on one line each without source-map comments.
    /// </summary>
    public string Emit(bool minify = false)
    {
        StringBuilder css = new();
        foreach (CssFontFace face in FontFaces)
        {
            face.Validate();
            css.Append(minify || css.Length == 0 ? string.Empty : "\n").Append(face.Emit(minify));
        }

        foreach (CssRule rule in Rules)
        {
            rule.Validate();
            if (minify)
            {
                css.Append(rule.Selector).Append('{').AppendJoin(';', rule.Declarations.Select(d => $"{d.Property}:{d.Value}")).Append("}\n");
                continue;
            }

            if (css.Length > 0)
            {
                css.Append('\n');
            }

            css.Append(rule.Selector).Append(" {\n");
            foreach (CssDeclaration d in rule.Declarations)
            {
                css.Append("  ").Append(d.Property).Append(": ").Append(d.Value).Append(";\n");
            }

            css.Append("} /* ").Append(rule.SourceMap).Append(" */\n");
        }

        foreach (CssMediaBlock block in Media ?? [])
        {
            block.Validate();
            if (minify)
            {
                css.Append("@media ").Append(block.Query).Append('{');
                foreach (CssRule rule in block.Rules)
                {
                    css.Append(rule.Selector).Append('{').AppendJoin(';', rule.Declarations.Select(d => $"{d.Property}:{d.Value}")).Append('}');
                }

                css.Append("}\n");
                continue;
            }

            css.Append(css.Length > 0 ? "\n" : string.Empty).Append("@media ").Append(block.Query).Append(" {\n");
            for (int i = 0; i < block.Rules.Count; i++)
            {
                CssRule rule = block.Rules[i];
                css.Append(i > 0 ? "\n" : string.Empty).Append("  ").Append(rule.Selector).Append(" {\n");
                foreach (CssDeclaration d in rule.Declarations)
                {
                    css.Append("    ").Append(d.Property).Append(": ").Append(d.Value).Append(";\n");
                }

                css.Append("  } /* ").Append(rule.SourceMap).Append(" */\n");
            }

            css.Append("}\n");
        }

        return css.ToString();
    }
}

/// <summary>Typed CSS value formatters: exact source values, in px, quantised to 1/64 px (FR-152).</summary>
public static class Css
{
    /// <summary>A length in px (<c>0</c> without a unit), quantised to 1/64 px.</summary>
    public static string Px(double value)
    {
        double q = SubPixel.Quantise(value);
        return q == 0 ? "0" : q.ToString("0.######", CultureInfo.InvariantCulture) + "px";
    }

    /// <summary>A unitless number, quantised to 1/64.</summary>
    public static string Number(double value) => SubPixel.Quantise(value).ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>Four lengths: top, right, bottom, left (shortened when equal).</summary>
    public static string Box(double top, double right, double bottom, double left) =>
        top == right && right == bottom && bottom == left ? Px(top) : $"{Px(top)} {Px(right)} {Px(bottom)} {Px(left)}";

    /// <summary>
    /// A raster region crop's <c>url()</c> from the stylesheet. The path must be <c>assets/regions/&lt;name&gt;.png</c>
    /// (relative to the output root); a <c>url()</c> resolves against the stylesheet, which lives in <c>styles/</c>, so it
    /// is written <c>../assets/regions/&lt;name&gt;.png</c> (T142: without the <c>../</c> no background crop ever loaded).
    /// </summary>
    public static string AssetUrl(string path)
    {
        string url = $"url(\"../{path}\")";
        if (!CssDeclaration.AssetUrl().IsMatch(url) || CssDeclaration.AssetUrl().Match(url).Length != url.Length)
        {
            throw new ArgumentException($"'{path}' is not a raster region asset path (assets/regions/<name>.png).", nameof(path));
        }

        return url;
    }

    /// <summary>A colour, exact: <c>#RRGGBB</c>, or <c>#RRGGBBAA</c> when not opaque.</summary>
    public static string Colour(Color color) => color.ToHex();
}
