namespace Slg;

/// <summary>Operations on numbers: shaping, random numbers and noise.</summary>
internal static class NumberKit
{
    // Runs after All, whose operations only look up their types later.
    static NumberKit() => Conversions.Register<NumberList>("Number[]", shared: true, from: NumberList.From);

    internal static readonly Op[] All =
    [
        new("abs", "The size of a number without its sign.", "abs(-3)", (double n) => Math.Abs(n)),
        new("sqrt", "Square root.", "sqrt(25)", (double n) => Math.Sqrt(n)),
        new("floor", "Round down to a whole number.", "floor(2.7)", (double n) => Math.Floor(n)),
        new("ceil", "Round up to a whole number.", "ceil(2.2)", (double n) => Math.Ceiling(n)),
        new("round", "Round to a whole number or to a number of digits. Halves round away from zero.", "round(2.345, 2)",
            (double n, int digits = 0) => digits is >= 0 and <= 15 ? Math.Round(n, digits, MidpointRounding.AwayFromZero)
                : throw new ArgumentException("digits must be between 0 and 15.")),
        new("sign", "1 for a positive number, -1 for a negative one and 0 for zero.", "sign(-3)", (double n) => Math.Sign(n)),
        new("trunc", "Drop the digits after the decimal point.", "trunc(-2.7)", (double n) => Math.Truncate(n)),
        new("fract", "How far a number is above the whole number below it.", "fract(2.75)", (double n) => Mod(n, 1)),
        new("mod", "The remainder of a division, with the sign of the divisor. Negative angles wrap around.", "mod(-90deg, 360deg)", Mod),
        new("snap", "Round to the nearest multiple of a step.", "snap(7.3, 2.5)",
            (double n, double step) => step > 0 ? Math.Round(n / step, MidpointRounding.AwayFromZero) * step
                : throw new ArgumentException("step must be positive.")),
        new("exp", "The number e raised to a power.", "exp(1)", (double n) => Math.Exp(n)),
        new("log", "The power that gives n. The base is e unless you name another.", "log(1000, 10)", Log),
        new("pow", "Raise a number to a power.", "pow(2, 10)", (double @base, double exponent) => Math.Pow(@base, exponent)),
        new("clamp", "Keep a number between two limits.", "clamp(12, 0, 10)",
            (double n, double low = 0, double high = 1) => low <= high ? Math.Clamp(n, low, high)
                : throw new ArgumentException("low must not be greater than high.")),
        new("sin", "Sine of an angle in radians.", "sin(30deg)", (double angle) => Math.Sin(angle)),
        new("cos", "Cosine of an angle in radians.", "cos(60deg)", (double angle) => Math.Cos(angle)),
        new("tan", "Tangent of an angle in radians.", "tan(45deg)", (double angle) => Math.Tan(angle)),
        new("asin", "The angle with this sine, in radians.", "degrees(asin(0.5))", (double n) => Math.Asin(n)),
        new("acos", "The angle with this cosine, in radians.", "degrees(acos(0.5))", (double n) => Math.Acos(n)),
        new("atan", "The angle with this tangent, in radians.", "degrees(atan(1))", (double n) => Math.Atan(n)),
        new("atan2", "The angle from the x axis to a position, in radians from -pi to pi.", "degrees(atan2(1, 1))",
            (double y, double x) => Math.Atan2(y, x)),
        new("sinh", "Hyperbolic sine.", "sinh(1)", (double n) => Math.Sinh(n)),
        new("cosh", "Hyperbolic cosine, the shape of a hanging chain.", "cosh(1)", (double n) => Math.Cosh(n)),
        new("tanh", "Hyperbolic tangent, which bends any number into -1 to 1.", "tanh(1)", (double n) => Math.Tanh(n)),
        new("radians", "Convert degrees to radians. Write 45deg for a fixed angle.", "radians(180)", (double n) => n * (Math.PI / 180)),
        new("degrees", "Convert radians to degrees.", "degrees(pi)", (double n) => n * (180 / Math.PI)),
        new("min", "The smaller of two numbers, or the smallest in a list.", "min([4, 2, 8])",
            (double[] items) => items.Length == 0 ? Array.Empty<object>() : (object)items.Min(),
            (double a, double b) => Math.Min(a, b))
            { Shows = ["(items: Number[]) → Number", "(a, b) → Number"] },
        new("max", "The larger of two numbers, or the largest in a list.", "max([4, 2, 8])",
            (double[] items) => items.Length == 0 ? Array.Empty<object>() : (object)items.Max(),
            (double a, double b) => Math.Max(a, b))
            { Shows = ["(items: Number[]) → Number", "(a, b) → Number"] },
        new("remap", "Move a number from one range to another. Values outside the first range land outside the second.",
            "remap(range(5), 0, 4, 10, 20)",
            (double n, double low, double high, double toLow = 0, double toHigh = 1) => low != high
                ? toLow + (toHigh - toLow) * ((n - low) / (high - low))
                : throw new ArgumentException("remap needs a source range with two different ends.")),
        new("rescale", "Stretch a list so that it runs from low to high. Equal items all become low.", "rescale([2, 5, 8])", Rescale),
        new("smoothstep", "Rise from 0 at low to 1 at high, with a soft start and end.", "smoothstep(0.25, 0, 1)",
            (double n, double low, double high) =>
            {
                if (low == high) throw new ArgumentException("low and high must be different.");
                double t = Math.Clamp((n - low) / (high - low), 0, 1);
                return t * t * (3 - 2 * t);
            }),
        new("ping_pong", "Run up to a length and back again, over and over.", "ping_pong(7, 5)",
            (double n, double length) => length > 0 ? length - Math.Abs(Mod(n, 2 * length) - length)
                : throw new ArgumentException("length must be positive.")),
        new("ease", "Shape a movement from 0 to 1. The styles are in, out, in_out, back, elastic and bounce.", "ease(0.25)", Ease),
        new("lerp", "Blend from a to b. 0 gives a, 1 gives b.", "lerp(10, 20, 0.25)",
            (double a, double b, double t) => (1 - t) * a + t * b),
        new("ramp", "Blend through a list as t runs from 0 to 1. Positions place each value, otherwise they are evenly spaced.",
            "ramp(0.25, [0, 10, 0])",
            (double t, NumberList values, NumberList? positions = null) =>
            {
                var (i, between) = NumberList.Locate(t, values.Items.Length, positions);
                var v = values.Items;
                return between == 0 ? v[i] : (1 - between) * v[i] + between * v[i + 1];
            }),
        new("linspace", "Evenly spaced numbers, including both ends.", "linspace(0, 10, 5)", Linspace),

        new("random", "Random numbers from 0 to 1, or between two limits. The same seed gives the same numbers.", "random(5)",
            (int count, int seed = 0) => Random(count, seed, 0, 1),
            (int count, double low, double high, int seed = 0) => Random(count, seed, low, high)),
        new("random_normal", "Random numbers that gather around a mean. Two thirds lie within one deviation of it.",
            "random_normal(5, 10, 2)", RandomNormal),
        new("hash", "A random number from 0 to 1 that depends only on the value, for use inside a function.",
            "hash(7)", (double n, int seed = 0) => Noise.Hash(n, seed)),
        new("noise", "Smooth random waves from -1 to 1, about one unit wide. Divide the position by a size for wider ones.",
            "noise(0.3, 0.7)",
            (double x, double y = 0, double z = 0, int seed = 0) => Noise.Smooth(x, y, z, seed)),

        new("find_root", "Find where a function of one number crosses zero between low and high.", "find_root(x -> x * x - 2, 0, 2)", Search.Root),
        new("find_minimum", "Find where a function of one number is smallest between low and high.",
            "find_minimum(x -> pow(x - 1, 2), -5, 5)", Search.Minimum),
    ];

    internal static double Mod(double n, double divisor)
    {
        if (divisor == 0) throw new ArgumentException("divisor must not be zero.");
        double rest = n % divisor;
        if (rest != 0 && rest < 0 != divisor < 0) rest += divisor;
        // A tiny negative number can round up to the divisor itself.
        return rest == divisor ? 0 : rest;
    }

    private static double Log(double n, double? @base = null)
    {
        if (!(n > 0)) throw new ArgumentException("n must be positive.");
        // The exact functions give log(1000, 10) = 3 without a rounding error.
        return @base switch
        {
            null => Math.Log(n),
            2 => Math.Log2(n),
            10 => Math.Log10(n),
            > 0 and not 1 => Math.Log(n) / Math.Log(@base.Value),
            _ => throw new ArgumentException("base must be positive and not 1.")
        };
    }

    private static double[] Rescale(double[] items, double low = 0, double high = 1)
    {
        double min = double.MaxValue, max = double.MinValue;
        foreach (double n in items) { min = Math.Min(min, n); max = Math.Max(max, n); }
        var scaled = new double[items.Length];
        for (int i = 0; i < scaled.Length; i++)
        {
            double t = max > min ? (items[i] - min) / (max - min) : 0;
            scaled[i] = (1 - t) * low + t * high;
        }
        return scaled;
    }

    private static double Ease(double t, string style = "in_out")
    {
        t = Math.Clamp(t, 0, 1);
        double left = 1 - t;
        switch (style)
        {
            case "in": return t * t * t;
            case "out": return 1 - left * left * left;
            case "in_out": return t < 0.5 ? 4 * t * t * t : 1 - 4 * left * left * left;
            // The usual constant, which overshoots by a tenth.
            case "back": return 1 + left * left * (1.70158 - 2.70158 * left);
            case "elastic": return t == 1 ? 1 : 1 + Math.Pow(2, -10 * t) * Math.Sin((10 * t - 0.75) * (Math.Tau / 3));
            case "bounce":
                // Four parabolas, each a quarter as high as the one before.
                double n = t * 2.75;
                return n < 1 ? n * n : n < 2 ? (n - 1.5) * (n - 1.5) + 0.75
                    : n < 2.5 ? (n - 2.25) * (n - 2.25) + 0.9375 : (n - 2.625) * (n - 2.625) + 0.984375;
            default: throw new ArgumentException("style must be in, out, in_out, back, elastic or bounce.");
        }
    }

    // The budget refuses an impossible count before the array exists.
    private static double[] Numbers(int count)
    {
        if (count < 0) throw new ArgumentException("count must not be negative.");
        ExpansionBudget.Check(count);
        return new double[count];
    }

    private static double[] Linspace(double start, double stop, int count)
    {
        var items = Numbers(count);
        // Multiplying first gives 0.3 instead of 0.30000000000000004.
        for (int i = 0; i < count; i++) items[i] = i == 0 ? start : i == count - 1 ? stop : start + (stop - start) * i / (count - 1);
        return items;
    }

    private static double[] Random(int count, int seed, double low, double high)
    {
        var items = Numbers(count);
        var rng = new Rng(seed);
        for (int i = 0; i < count; i++) items[i] = rng.Next(low, high);
        return items;
    }

    // Marsaglia's polar method: a random place in the unit disc gives two independent numbers.
    private static double[] RandomNormal(int count, double mean = 0, double deviation = 1, int seed = 0)
    {
        if (deviation < 0) throw new ArgumentException("deviation must not be negative.");
        var items = Numbers(count);
        var rng = new Rng(seed);
        for (int i = 0; i < count;)
        {
            double x = rng.Next(-1, 1), y = rng.Next(-1, 1), square = x * x + y * y;
            if (square is >= 1 or 0) continue;
            double scale = deviation * Math.Sqrt(-2 * Math.Log(square) / square);
            items[i++] = mean + x * scale;
            if (i < count) items[i++] = mean + y * scale;
        }
        return items;
    }
}
