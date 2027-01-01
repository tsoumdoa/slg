namespace Slg;

/// <summary>Colors, until they are declared as operations.</summary>
internal static class TransformOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        lib["rgb"] = (Native)(a => a switch
        {
            [double r, double g, double b] => Color.FromArgb(Channel(r), Channel(g), Channel(b)),
            [double r, double g, double b, double alpha] => Color.FromArgb(Channel(alpha), Channel(r), Channel(g), Channel(b)),
            _ => throw new ArgumentException("Expected rgb(red, green, blue [, alpha]).")
        });
        lib[".red"] = Component(c => c.R);
        lib[".green"] = Component(c => c.G);
        lib[".blue"] = Component(c => c.B);
        lib[".alpha"] = Component(c => c.A);
    }

    private static int Channel(double value) => value is >= 0 and <= 255 && value == Math.Truncate(value)
        ? (int)value : throw new ArgumentException("RGB and alpha channels must be integers from 0 to 255.");

    private static Native Component(Func<Color, byte> read) => a => a is [Color color]
        ? (double)read(color) : throw new ArgumentException("Expected a color for this channel.");
}
