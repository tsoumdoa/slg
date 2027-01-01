using System.Drawing;

namespace Slg;

/// <summary>Operations on colors: color spaces, gradients and palettes.</summary>
/// <remarks>Only rgb and the members that read its channels count from 0 to 255. Everything else uses 0 to 1.</remarks>
internal static class ColorKit
{
    // Runs after All, whose operations only look up their types later.
    static ColorKit() => Conversions.Register<ColorList>("Color[]", shared: true, from: ColorList.From);

    internal static readonly Op[] All =
    [
        new("rgb", "A color from red, green, blue and alpha, each from 0 to 255. An alpha of 255 is solid.", "rgb(180, 90, 40)",
            (double red, double green, double blue, double alpha = 255) => Color.FromArgb(
                Channel(alpha, "alpha"), Channel(red, "red"), Channel(green, "green"), Channel(blue, "blue"))),
        new("hsl", "A color from a hue angle, saturation and lightness. Saturation, lightness and alpha run from 0 to 1.",
            "hsl(210deg, 0.6, 0.5)",
            (double hue, double saturation, double lightness, double alpha = 1) =>
            {
                double s = Unit(saturation, "saturation"), l = Unit(lightness, "lightness");
                return Hue(hue, l, s * (1 - Math.Abs(2 * l - 1)), Unit(alpha, "alpha"));
            }),
        new("hsv", "A color from a hue angle, saturation and value. Saturation, value and alpha run from 0 to 1.",
            "hsv(210deg, 0.6, 0.8)",
            (double hue, double saturation, double value, double alpha = 1) =>
            {
                double s = Unit(saturation, "saturation"), v = Unit(value, "value");
                return Hue(hue, v - v * s / 2, v * s, Unit(alpha, "alpha"));
            }),
        new("oklch", "A color from lightness, chroma and a hue angle, where equal lightness looks equally light. Strong colors have a chroma near 0.2. Alpha runs from 0 to 1.",
            "oklch(0.7, 0.1, 210deg)",
            (double lightness, double chroma, double hue, double alpha = 1) =>
                Oklch(Unit(lightness, "lightness"), Unit(chroma, "chroma"), hue, Unit(alpha, "alpha")).Fit().ToColor()),
        new("with_alpha", "The same color with another alpha, from 0 for clear to 1 for solid.", "with_alpha(rgb(180, 90, 40), 0.5)",
            (Color color, double alpha) => Color.FromArgb(Oklab.Byte(Unit(alpha, "alpha")), color)),

        new(".red", "The red channel, from 0 to 255.", "rgb(180, 90, 40).red", (Color color) => (double)color.R),
        new(".green", "The green channel, from 0 to 255.", "rgb(180, 90, 40).green", (Color color) => (double)color.G),
        new(".blue", "The blue channel, from 0 to 255.", "rgb(180, 90, 40).blue", (Color color) => (double)color.B),
        new(".alpha", "The alpha channel, from 0 to 255 as in rgb.", "rgb(180, 90, 40, 128).alpha", (Color color) => (double)color.A),
        new(".hue", "The hue as an angle in radians. Grays have 0.", "degrees(hsl(210deg, 0.6, 0.5).hue)",
            (Color color) => color.GetHue() * (Math.PI / 180)),
        new(".saturation", "The saturation in hsl, from 0 to 1.", "hsl(210deg, 0.6, 0.5).saturation", (Color color) => (double)color.GetSaturation()),
        new(".lightness", "The lightness in hsl, from 0 to 1.", "hsl(210deg, 0.6, 0.5).lightness", (Color color) => (double)color.GetBrightness()),
        new(".hex", "The color as text for the web. Two more digits follow when it is not solid.", "rgb(180, 90, 40).hex",
            (Color color) => $"#{color.R:x2}{color.G:x2}{color.B:x2}{(color.A == 255 ? "" : color.A.ToString("x2"))}"),

        new("lerp", "Blend from one color to another. The middle stays clean.", "lerp(rgb(180, 90, 40), rgb(40, 90, 180), 0.5)",
            (Color a, Color b, double t) => Oklab.Lerp(Oklab.From(a), Oklab.From(b), Math.Clamp(t, 0, 1)).ToColor()),
        new("ramp", "Blend through a list of colors as t runs from 0 to 1.", "ramp(0.25, [rgb(20, 40, 80), rgb(240, 200, 120)])",
            (double t, ColorList colors, NumberList? positions = null) =>
            {
                var (i, between) = NumberList.Locate(t, colors.Items.Length, positions);
                return (between == 0 ? colors.Items[i] : Oklab.Lerp(colors.Items[i], colors.Items[i + 1], between)).ToColor();
            }),
        new("colormap", "A color for a number from 0 to 1. The scales are viridis, magma, inferno, plasma, cividis, turbo, coolwarm and gray.",
            "colormap(0.5)", Colormaps.At),
        new("palette", "Calm colors that are easy to tell apart and equally light.", "palette(5)", Palette),
    ];

    /// <summary>Colors ready to blend, made once per evaluation.</summary>
    private sealed class ColorList(Oklab[] items)
    {
        internal Oklab[] Items { get; } = items;

        internal static object? From(object value) =>
            Arg<Color[]>.Read(value, true, out var items) ? new ColorList(Array.ConvertAll(items, Oklab.From)) : null;
    }

    private static int Channel(double value, string name) => Math.Round(value, MidpointRounding.AwayFromZero) is >= 0 and <= 255 and var whole
        ? (int)whole : throw new ArgumentException($"{name} must be between 0 and 255.");

    // A calculation such as 0.1 * 10 may miss the end by a rounding error.
    private static double Unit(double value, string name) => value is >= -1e-9 and <= 1 + 1e-9
        ? Math.Clamp(value, 0, 1) : throw new ArgumentException($"{name} must be between 0 and 1.");

    // Hsl and hsv describe the same hexagon: its middle gray and how far the channels spread around it.
    private static Color Hue(double hue, double middle, double spread, double alpha)
    {
        double sixth = NumberKit.Mod(hue / (Math.Tau / 6), 6);
        return Color.FromArgb(Oklab.Byte(alpha), At(0), At(2), At(4));

        int At(double shift)
        {
            double away = Math.Abs(NumberKit.Mod(sixth - shift + 3, 6) - 3);
            return Oklab.Byte(middle + spread * (Math.Clamp(2 - away, 0, 1) - 0.5));
        }
    }

    private static Oklab Oklch(double lightness, double chroma, double hue, double alpha = 1)
    {
        var (sin, cos) = Math.SinCos(hue);
        return new(lightness, chroma * cos, chroma * sin, alpha);
    }

    private static Color[] Palette(int count)
    {
        if (count < 0) throw new ArgumentException("count must not be negative.");
        ExpansionBudget.Reserve(count);
        var colors = new Color[count];
        // Every hue exists at this lightness and chroma. The first is a warm clay.
        for (int i = 0; i < count; i++) colors[i] = Oklch(0.7, 0.09, 0.7 + Math.Tau * i / count).ToColor();
        return colors;
    }
}
