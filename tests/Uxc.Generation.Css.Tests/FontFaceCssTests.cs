using Uxc.Core.Inference;
using Uxc.Core.Ids;
using Uxc.Semantic.Model;

namespace Uxc.Generation.Css.Tests;

/// <summary>
/// Bundled fonts in the stylesheet (tasks.md T161; research R-009): <see cref="CssFontFace"/> blocks, written first and safe by
/// construction, and <see cref="BundledFonts"/>, which declares exactly the faces the text styles use.
/// </summary>
public sealed class FontFaceCssTests
{
    private static readonly Confidence Sure = new(0.9, ConfidenceState.Confirmed);

    private static SemanticUiModel Model(params (string? Family, int? Weight)[] styles)
    {
        SemanticContainer page = new() { Id = new ElementId(IdStage.Sem, 0), VomId = new ElementId(IdStage.Vom, 0), Type = ContainerType.Page, Confidence = Sure };
        return new SemanticUiModel
        {
            Id = "model", MockupId = "sha256:" + new string('0', 64), Page = page, Containers = [page],
            TextContent = [.. styles.Select((s, i) => new TextContent
            {
                SemanticId = new ElementId(IdStage.Sem, i + 1),
                VomId = new ElementId(IdStage.Vom, i + 1),
                Style = new TextStyle { FontFamily = s.Family, FontWeight = s.Weight },
            })],
        };
    }

    [Fact]
    public void A_font_face_names_its_own_family_and_the_copied_file()
    {
        CssFontFace face = new("uxc-inter", 700, "fonts/inter/inter-latin-700-normal.woff2");

        Assert.Equal(
            "@font-face {\n  font-family: uxc-inter;\n  font-style: normal;\n  font-weight: 700;\n  font-display: block;\n  src: url(\"../fonts/inter/inter-latin-700-normal.woff2\") format(\"woff2\");\n}\n",
            face.Emit(minify: false));
        Assert.Throws<ArgumentException>(() => new CssFontFace("Inter", 700, face.Path).Validate());                        // a host family name
        Assert.Throws<ArgumentException>(() => new CssFontFace("uxc-inter", 700, "fonts/inter/x\").woff2").Validate());   // breaks out of url()
        Assert.Throws<ArgumentException>(() => new CssFontFace("uxc-inter", 700, "../secret.woff2").Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new CssFontFace("uxc-inter", 950, face.Path).Validate());
    }

    [Fact]
    public void Font_faces_are_written_before_the_rules()
    {
        CssStylesheet sheet = new([new CssRule(".uxc-heading-1", [new("font-family", "uxc-inter, sans-serif")], "sem:00001 vom:00001")])
        {
            FontFaces = [new CssFontFace("uxc-inter", 400, "fonts/inter/inter-latin-400-normal.woff2")],
        };

        string css = sheet.Emit(), minified = sheet.Emit(minify: true);

        Assert.StartsWith("@font-face {", css, StringComparison.Ordinal);
        Assert.True(css.IndexOf("@font-face", StringComparison.Ordinal) < css.IndexOf(".uxc-heading-1", StringComparison.Ordinal));
        Assert.StartsWith("@font-face{font-family:uxc-inter;", minified, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_bundled_faces_the_text_uses_are_declared_once_each()
    {
        SemanticUiModel model = Model(("Inter", 700), ("Inter", 700), ("JetBrains Mono", 400), ("Inter", 400), (null, null), ("Comic Sans MS", 400));

        IReadOnlyList<CssFontFace> faces = BundledFonts.Faces(model);

        Assert.Equal(
            [("uxc-inter", 400, "fonts/inter/inter-latin-400-normal.woff2"), ("uxc-inter", 700, "fonts/inter/inter-latin-700-normal.woff2"),
                ("uxc-jetbrains-mono", 400, "fonts/jetbrains-mono/jetbrains-mono-latin-400-normal.woff2")],
            faces.Select(f => (f.Family, f.Weight, f.Path)));
        Assert.All(faces, f => f.Validate());
    }

    [Fact]
    public void An_installed_face_is_named_first_and_its_bundled_fallback_ships()
    {
        TextStyle courier = new() { FontFamily = "Courier New", FallbackFamily = "Inter", FontWeight = 400 };

        Assert.Equal("Courier New, uxc-inter, sans-serif", BundledFonts.FamilyValue(courier));
        _ = new CssDeclaration("font-family", BundledFonts.FamilyValue(courier)!);   // unquoted, a safe value
        CssFontFace face = Assert.Single(BundledFonts.Faces([courier]));
        Assert.Equal(("uxc-inter", 400), (face.Family, face.Weight));
    }

    [Theory]
    [InlineData("Inter", "uxc-inter, sans-serif")]
    [InlineData("Roboto", "uxc-roboto, sans-serif")]
    [InlineData("Source Serif 4", "uxc-source-serif-4, serif")]
    [InlineData("JetBrains Mono", "uxc-jetbrains-mono, monospace")]
    [InlineData("Arimo", "Arial, uxc-arimo, sans-serif")]   // the system face Arimo is a metric twin of comes first
    [InlineData("Courier New", null)]
    public void A_bundled_family_is_written_as_its_own_identifier_and_its_generic_family(string family, string? value)
    {
        Assert.Equal(value, BundledFonts.FamilyValue(family));
        if (value is not null)
        {
            _ = new CssDeclaration("font-family", value);   // a safe declaration value: no quotes needed
        }
    }
}
