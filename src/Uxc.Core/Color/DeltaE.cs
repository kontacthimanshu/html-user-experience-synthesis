namespace Uxc.Core.Colors;

/// <summary>
/// Perceptual colour difference. uxc uses CIEDE2000 (ΔE00) throughout: segmentation tolerance,
/// boundary contrast, anti-aliasing floors and the visual error model (research R-005, R-011).
/// </summary>
public static class DeltaE
{
    private const double Pow25To7 = 6103515625.0; // 25^7, exact
    private const double DegreesToRadians = Math.PI / 180.0;

    /// <summary>CIEDE2000 difference between two sRGB colours (alpha ignored; see <see cref="Color.ToLab"/>).</summary>
    public static double Ciede2000(Color first, Color second) =>
        first == second ? 0.0 : Ciede2000(first.ToLab(), second.ToLab());

    /// <summary>
    /// CIEDE2000 difference with parametric factors kL = kC = kH = 1, implemented as specified in
    /// Sharma, Wu and Dalal (2005), "The CIEDE2000 color-difference formula: Implementation notes,
    /// supplementary test data, and mathematical observations". The result is symmetric in its arguments.
    /// </summary>
    public static double Ciede2000(Lab first, Lab second)
    {
        (double l1, double a1, double b1) = (first.L, first.A, first.B);
        (double l2, double a2, double b2) = (second.L, second.A, second.B);

        // Steps 1-2: chroma, G, adjusted a', C', h'.
        double cBar = (Math.Sqrt((a1 * a1) + (b1 * b1)) + Math.Sqrt((a2 * a2) + (b2 * b2))) / 2.0;
        double cBar7 = Math.Pow(cBar, 7);
        double g = 0.5 * (1.0 - Math.Sqrt(cBar7 / (cBar7 + Pow25To7)));

        double a1p = (1.0 + g) * a1;
        double a2p = (1.0 + g) * a2;
        double c1p = Math.Sqrt((a1p * a1p) + (b1 * b1));
        double c2p = Math.Sqrt((a2p * a2p) + (b2 * b2));
        double h1p = HueDegrees(a1p, b1);
        double h2p = HueDegrees(a2p, b2);

        // Step 3: differences.
        double dLp = l2 - l1;
        double dCp = c2p - c1p;
        double chromaProduct = c1p * c2p;

        double dhp;
        if (chromaProduct == 0)
        {
            dhp = 0;
        }
        else
        {
            dhp = h2p - h1p;
            if (dhp > 180)
            {
                dhp -= 360;
            }
            else if (dhp < -180)
            {
                dhp += 360;
            }
        }

        double dHp = 2.0 * Math.Sqrt(chromaProduct) * Math.Sin(dhp * DegreesToRadians / 2.0);

        // Step 4: means and weighting functions.
        double lBarP = (l1 + l2) / 2.0;
        double cBarP = (c1p + c2p) / 2.0;

        double hBarP;
        if (chromaProduct == 0)
        {
            hBarP = h1p + h2p;
        }
        else if (Math.Abs(h1p - h2p) <= 180)
        {
            hBarP = (h1p + h2p) / 2.0;
        }
        else if (h1p + h2p < 360)
        {
            hBarP = (h1p + h2p + 360) / 2.0;
        }
        else
        {
            hBarP = (h1p + h2p - 360) / 2.0;
        }

        double t = 1.0
            - (0.17 * Math.Cos((hBarP - 30) * DegreesToRadians))
            + (0.24 * Math.Cos(2 * hBarP * DegreesToRadians))
            + (0.32 * Math.Cos(((3 * hBarP) + 6) * DegreesToRadians))
            - (0.20 * Math.Cos(((4 * hBarP) - 63) * DegreesToRadians));

        double dTheta = 30.0 * Math.Exp(-Math.Pow((hBarP - 275) / 25.0, 2));
        double cBarP7 = Math.Pow(cBarP, 7);
        double rC = 2.0 * Math.Sqrt(cBarP7 / (cBarP7 + Pow25To7));
        double lMinus50Sq = (lBarP - 50) * (lBarP - 50);
        double sL = 1.0 + (0.015 * lMinus50Sq / Math.Sqrt(20 + lMinus50Sq));
        double sC = 1.0 + (0.045 * cBarP);
        double sH = 1.0 + (0.015 * cBarP * t);
        double rT = -Math.Sin(2 * dTheta * DegreesToRadians) * rC;

        double termL = dLp / sL;
        double termC = dCp / sC;
        double termH = dHp / sH;

        return Math.Sqrt((termL * termL) + (termC * termC) + (termH * termH) + (rT * termC * termH));
    }

    // Hue angle in degrees, in [0, 360). Defined as 0 when a' and b are both 0 (Sharma 2005, eq. 7).
    private static double HueDegrees(double aPrime, double b)
    {
        if (aPrime == 0 && b == 0)
        {
            return 0;
        }

        double h = Math.Atan2(b, aPrime) / DegreesToRadians;
        return h < 0 ? h + 360 : h;
    }
}
