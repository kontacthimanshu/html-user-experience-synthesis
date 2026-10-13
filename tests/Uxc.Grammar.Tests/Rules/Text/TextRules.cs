using Uxc.Grammar.Rules;
using Uxc.Testing.Builders;

namespace Uxc.Grammar.Tests.Rules.Text;

/// <summary>
/// The US15 styled-text rules under test (tasks.md T183, added by T187), scored with the whole built-in rule set as production
/// loads it (<see cref="Baseline.BaselineRules"/>), and the style sets of the rule test matrix (tasks.md Conventions) that apply
/// to them.
/// </summary>
internal static class TextRules
{
    /// <summary>The rule files under test and the tasks that add or extend them.</summary>
    public static IReadOnlyDictionary<string, string> Files { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["text/tag-chip.rule.json"] = "T187",
        ["text/status-label.rule.json"] = "T187",
        ["text/ribbon.rule.json"] = "T187",
        ["text/eyebrow-text.rule.json"] = "T187",
        ["text/decorative-text.rule.json"] = "T187",
    };

    /// <summary>Requires <paramref name="file"/> to exist, naming the task that adds it otherwise.</summary>
    public static void Require(string file) =>
        Assert.True(File.Exists(Path.Combine(Baseline.BaselineRules.Directory, file)), $"rules/{file} does not exist yet (tasks.md {Files[file]})");

    /// <summary>The loaded rule from <paramref name="file"/>.</summary>
    public static GrammarRule Rule(string file)
    {
        Require(file);
        string full = Path.GetFullPath(Path.Combine(Baseline.BaselineRules.Directory, file));
        return Baseline.BaselineRules.RuleSet.Rules.Single(r => string.Equals(Path.GetFullPath(r.Path), full, StringComparison.OrdinalIgnoreCase)).Rule;
    }

    /// <summary>
    /// Styles for pills (tags, chips, status labels): scale × palette × every radius (0, 4, 12, pill) × bordered or not. A pill
    /// carries its own tinted fill, so white-on-white does not apply.
    /// </summary>
    public static TheoryData<MatrixStyle> PillStyles()
    {
        TheoryData<MatrixStyle> data = [];
        foreach (int scale in new[] { 1, 2 })
        {
            foreach (Palette palette in Enum.GetValues<Palette>())
            {
                foreach (RadiusStyle radius in Enum.GetValues<RadiusStyle>())
                {
                    foreach (bool bordered in new[] { true, false })
                    {
                        data.Add(new MatrixStyle(scale, bordered, radius, palette, FillEqualsParent: false));
                    }
                }
            }
        }

        return data;
    }

    /// <summary>Styles for the ribbon's card: scale × palette × bordered or not (radius 4); the band itself is never rounded.</summary>
    public static TheoryData<MatrixStyle> CardStyles()
    {
        TheoryData<MatrixStyle> data = [];
        foreach (int scale in new[] { 1, 2 })
        {
            foreach (Palette palette in Enum.GetValues<Palette>())
            {
                foreach (bool bordered in new[] { true, false })
                {
                    data.Add(new MatrixStyle(scale, bordered, RadiusStyle.Small, palette, FillEqualsParent: false));
                }
            }
        }

        return data;
    }

    /// <summary>
    /// Styles for bare text (eyebrow, decorative text): scale × palette. Text has no box of its own, so the border, radius and
    /// white-on-white axes do not apply.
    /// </summary>
    public static TheoryData<MatrixStyle> TextStyles()
    {
        TheoryData<MatrixStyle> data = [];
        foreach (int scale in new[] { 1, 2 })
        {
            foreach (Palette palette in Enum.GetValues<Palette>())
            {
                data.Add(new MatrixStyle(scale, Bordered: true, RadiusStyle.Small, palette, FillEqualsParent: false));
            }
        }

        return data;
    }
}
