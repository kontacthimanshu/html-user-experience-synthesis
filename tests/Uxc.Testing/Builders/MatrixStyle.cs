using Cssimg.Core.Pixels;

namespace Uxc.Testing.Builders;

/// <summary>The colour palettes of the rule test matrix (tasks.md Conventions).</summary>
public enum Palette
{
    /// <summary>Bootstrap 5 defaults: grey borders (#DEE2E6), primary-subtle fills (#CFE2FF), near-black text, blue primary.</summary>
    BootstrapLike,

    /// <summary>A non-Bootstrap visual language, taken from the curated projectmock: orange borders and fills, navy text.</summary>
    Custom,
}

/// <summary>Corner radius styles of the rule test matrix.</summary>
public enum RadiusStyle
{
    /// <summary>Square corners.</summary>
    None,

    /// <summary>4 CSS px.</summary>
    Small,

    /// <summary>12 CSS px.</summary>
    Large,

    /// <summary>Half the box height (a pill).</summary>
    Pill,
}

/// <summary>
/// One point on the rule test matrix (tasks.md Conventions; constitution § Testing Requirements): export scale,
/// border or none, corner radius, palette, and whether the fill equals its parent (white-on-white).
/// </summary>
/// <param name="Scale">Device scale: 1 or 2. Every length is in CSS px and multiplied by it.</param>
/// <param name="Bordered">Whether boxes get a 1 CSS px border in the palette's border colour.</param>
/// <param name="Radius">The corner radius style.</param>
/// <param name="Palette">The colour palette.</param>
/// <param name="FillEqualsParent">Whether a box's fill is the page colour (the white-on-white case).</param>
public sealed record MatrixStyle(int Scale, bool Bordered, RadiusStyle Radius, Palette Palette, bool FillEqualsParent)
{
    /// <summary>The default style: 1×, bordered, 4 px radius, Bootstrap-like, distinct fill.</summary>
    public static MatrixStyle Default { get; } = new(1, true, RadiusStyle.Small, Palette.BootstrapLike, false);

    /// <summary>The page colour.</summary>
    public Rgba Page => MatrixBuilder.White;

    /// <summary>The border colour.</summary>
    public Rgba BorderColor => Palette == Palette.BootstrapLike ? MatrixBuilder.Hex("#DEE2E6") : MatrixBuilder.Hex("#FF6500");

    /// <summary>
    /// A box fill: the page colour when <see cref="FillEqualsParent"/>, otherwise a distinct tint (Bootstrap's
    /// <c>primary-subtle</c> #CFE2FF, or the custom palette's #FFE0CC). Not Bootstrap's #E9ECEF: it is only 2.3 ΔE00
    /// from the #DEE2E6 border, inside the band where every anti-aliased pixel is within tolerance of both, which
    /// is the matrix's "ambiguous" axis (per-rule tests), not a geometry case.
    /// </summary>
    public Rgba Fill => FillEqualsParent ? Page : Palette == Palette.BootstrapLike ? MatrixBuilder.Hex("#CFE2FF") : MatrixBuilder.Hex("#FFE0CC");

    /// <summary>The text colour.</summary>
    public Rgba Ink => Palette == Palette.BootstrapLike ? MatrixBuilder.Hex("#212529") : MatrixBuilder.Hex("#1B1B34");

    /// <summary>The primary/accent colour (buttons).</summary>
    public Rgba Accent => Palette == Palette.BootstrapLike ? MatrixBuilder.Hex("#0D6EFD") : MatrixBuilder.Hex("#FF8400");

    /// <summary>The corner radius in device pixels for a box <paramref name="cssHeight"/> CSS px tall.</summary>
    public double RadiusPx(int cssHeight) => Scale * Radius switch
    {
        RadiusStyle.None => 0,
        RadiusStyle.Small => 4,
        RadiusStyle.Large => 12,
        _ => cssHeight / 2.0,
    };

    /// <summary>Every combination: 2 scales × border or none × 4 radii × 2 palettes × fill-equals-parent or not (64).</summary>
    public static IEnumerable<MatrixStyle> All()
    {
        foreach (int scale in new[] { 1, 2 })
        {
            foreach (bool bordered in new[] { true, false })
            {
                foreach (RadiusStyle radius in Enum.GetValues<RadiusStyle>())
                {
                    foreach (Palette palette in Enum.GetValues<Palette>())
                    {
                        foreach (bool fillEqualsParent in new[] { false, true })
                        {
                            yield return new MatrixStyle(scale, bordered, radius, palette, fillEqualsParent);
                        }
                    }
                }
            }
        }
    }

    /// <inheritdoc />
    public override string ToString() =>
        $"{Scale}x {(Bordered ? "bordered" : "borderless")} radius={Radius} {Palette} {(FillEqualsParent ? "fill=parent" : "fill≠parent")}";
}
