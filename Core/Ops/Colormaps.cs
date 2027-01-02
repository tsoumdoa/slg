using System.Drawing;
using System.Globalization;

namespace Slg;

/// <summary>The color scales of matplotlib as 17 colors each, fitted so that a smooth curve through them stays
/// within 1 to 3 steps of 255 from the published tables, or 6 at the bend in the blue of cividis.</summary>
internal static class Colormaps
{
    private static readonly (string Name, double[][] Stops)[] All =
    [
        Map("viridis", "440154 48186a 472d7b 424086 3b528b 33638d 2c728e 26818e 21908c 1f9f88 28ae80 3ebc74 5dc963 82d34c abdc33 d5e219 fee723"),
        Map("magma", "000003 0a0821 1d1146 36106a 51127c 691c81 822681 9c2e7f b63779 cf4170 e65163 f5695c fb8761 fea571 fec387 fde0a2 fcfdbf"),
        Map("inferno", "000002 0a0723 210c4a 3c0965 57106d 70196e 89226a a32b61 bb3755 d14645 e35932 f1711f f98d09 fcab0e faca33 f1e965 faffa6"),
        Map("plasma", "0f0787 320597 4c03a1 6600a7 7e03a8 9511a2 a92396 bb3587 cb4778 d9596a e66c5c f07f4f f89441 fdab34 fdc327 f9dd26 f0f924"),
        Map("cividis", "03234c 002e6b 153871 36436b 3f4e6e 55596c 5f6570 6f7073 7c7b78 8b8778 9b9377 aba072 bbad6e ccba61 dcc95b f0d744 ffe835"),
        Map("turbo", "31123d 4040a2 466be3 4293ff 29bbec 17dcc3 30f299 6cfd64 a3fd3c cbed34 edd03a fdae35 fb8022 ec520f d23105 ac1701 7b0402"),
        Map("coolwarm", "3b4cc0 4e68d7 6282ea 779af7 8db0fe a3c2fe b8cff9 ccd9ed dddcdc ecd3c5 f4c4ad f7b194 f4997b ec8063 de5f4d cb4038 b40726"),
        Map("gray", "000000 ffffff"),
    ];

    private static (string, double[][]) Map(string name, string colors)
    {
        var rows = colors.Split(' ').Select(hex => int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
        return (name, [Array.ConvertAll(rows, c => (double)(c >> 16)), Array.ConvertAll(rows, c => (double)(c >> 8 & 255)),
            Array.ConvertAll(rows, c => (double)(c & 255))]);
    }

    internal static Color At(double t, string name = "viridis")
    {
        foreach (var (known, stops) in All)
        {
            if (known != name) continue;
            double at = Math.Clamp(t, 0, 1) * (stops[0].Length - 1);
            int i = Math.Min((int)at, stops[0].Length - 2);
            return Color.FromArgb(Channel(stops[0], i, at - i), Channel(stops[1], i, at - i), Channel(stops[2], i, at - i));
        }
        throw new ArgumentException($"name must be {string.Join(", ", All[..^1].Select(m => m.Name))} or {All[^1].Name}.");
    }

    // A Catmull-Rom curve through the stops. It continues straight past both ends.
    private static int Channel(double[] stops, int i, double t)
    {
        double b = stops[i], c = stops[i + 1];
        double a = i > 0 ? stops[i - 1] : 2 * b - c, d = i + 2 < stops.Length ? stops[i + 2] : 2 * c - b;
        double n = b + t / 2 * (c - a + t * (2 * a - 5 * b + 4 * c - d + t * (3 * (b - c) + d - a)));
        return (int)Math.Round(Math.Clamp(n, 0, 255), MidpointRounding.AwayFromZero);
    }
}
