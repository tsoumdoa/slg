using System.Drawing;

namespace Slg;

/// <summary>A color by how it looks: lightness from 0 to 1, and two axes from green to red and from blue to yellow.
/// Equal steps look equally large, so blends stay clean in the middle. By Björn Ottosson.</summary>
public readonly record struct Oklab(double L, double A, double B, double Alpha = 1)
{
    private static readonly double[] Linear = Enumerable.Range(0, 256).Select(i => i / 255d)
        .Select(c => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4)).ToArray();

    public static Oklab From(Color color)
    {
        double r = Linear[color.R], g = Linear[color.G], b = Linear[color.B];
        double l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        double m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        double s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        return new(0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
            1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
            0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s, color.A / 255d);
    }

    public static Oklab Lerp(Oklab a, Oklab b, double t) => new(
        a.L + (b.L - a.L) * t, a.A + (b.A - a.A) * t, a.B + (b.B - a.B) * t, a.Alpha + (b.Alpha - a.Alpha) * t);

    /// <summary>A color beyond what a screen can show is cut off at the closest channels. That suits blends, which
    /// leave the range only slightly, because it never jumps.</summary>
    public Color ToColor()
    {
        var (r, g, b) = Rgb(L, A, B);
        return Color.FromArgb(Byte(Alpha), Encode(r), Encode(g), Encode(b));
    }

    /// <summary>The strongest color of this lightness and hue that a screen can show, up to this chroma.</summary>
    public Oklab Fit()
    {
        if (Fits(1)) return this;
        // Gray always fits.
        double low = 0, high = 1;
        for (int i = 0; i < 16; i++)
        {
            double middle = (low + high) / 2;
            if (Fits(middle)) low = middle;
            else high = middle;
        }
        return this with { A = A * low, B = B * low };
    }

    // The allowance is less than half a step of a channel.
    private bool Fits(double share)
    {
        var (r, g, b) = Rgb(L, A * share, B * share);
        return Math.Min(r, Math.Min(g, b)) >= -1e-4 && Math.Max(r, Math.Max(g, b)) <= 1 + 1e-4;
    }

    private static (double R, double G, double B) Rgb(double light, double a, double b)
    {
        double l = light + 0.3963377774 * a + 0.2158037573 * b;
        double m = light - 0.1055613458 * a - 0.0638541728 * b;
        double s = light - 0.0894841775 * a - 1.2914855480 * b;
        l *= l * l;
        m *= m * m;
        s *= s * s;
        return (4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
            -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
            -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s);
    }

    private static int Encode(double n) => Byte(n <= 0.0031308 ? n * 12.92 : 1.055 * Math.Pow(n, 1 / 2.4) - 0.055);

    /// <summary>The channel from 0 to 255 for a number from 0 to 1.</summary>
    internal static int Byte(double n) => (int)Math.Round(Math.Clamp(n, 0, 1) * 255, MidpointRounding.AwayFromZero);
}
