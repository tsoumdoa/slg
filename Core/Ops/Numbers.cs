namespace Slg;

/// <summary>Operations on numbers: shaping, random numbers and noise.</summary>
internal static class NumberKit
{
    internal static readonly Op[] All =
    [
        new("abs", "The size of a number without its sign.", "abs(-3)", (double n) => Math.Abs(n)),
        new("sqrt", "Square root.", "sqrt(16)", (double n) => Math.Sqrt(n)),
        new("floor", "Round down to a whole number.", "floor(2.7)", (double n) => Math.Floor(n)),
        new("ceil", "Round up to a whole number.", "ceil(2.2)", (double n) => Math.Ceiling(n)),
        new("round", "Round to a whole number or to a number of digits. Halves round away from zero.", "round(2.345, 2)",
            (double n, int digits = 0) => digits is >= 0 and <= 15 ? Math.Round(n, digits, MidpointRounding.AwayFromZero)
                : throw new ArgumentException("digits must be between 0 and 15.")),
        new("pow", "Raise a number to a power.", "pow(2, 10)", (double @base, double exponent) => Math.Pow(@base, exponent)),
        new("clamp", "Keep a number between two limits.", "clamp(12, 0, 10)",
            (double n, double low, double high) => low <= high ? Math.Clamp(n, low, high)
                : throw new ArgumentException("low must not be greater than high.")),
        new("sin", "Sine of an angle in radians.", "sin(30deg)", (double angle) => Math.Sin(angle)),
        new("cos", "Cosine of an angle in radians.", "cos(60deg)", (double angle) => Math.Cos(angle)),
        new("tan", "Tangent of an angle in radians.", "tan(45deg)", (double angle) => Math.Tan(angle)),
        new("asin", "The angle with this sine, in radians.", "degrees(asin(0.5))", (double n) => Math.Asin(n)),
        new("acos", "The angle with this cosine, in radians.", "degrees(acos(0.5))", (double n) => Math.Acos(n)),
        new("atan", "The angle with this tangent, in radians.", "degrees(atan(1))", (double n) => Math.Atan(n)),
        new("atan2", "The angle from the x axis to a position, in radians from -pi to pi.", "degrees(atan2(1, 1))",
            (double y, double x) => Math.Atan2(y, x)),
        new("radians", "Convert degrees to radians. Write 45deg for a fixed angle.", "radians(180)", (double n) => n * (Math.PI / 180)),
        new("degrees", "Convert radians to degrees.", "degrees(pi)", (double n) => n * (180 / Math.PI)),
        new("min", "The smaller of two numbers, or the smallest in a list.", "min([4, 2, 8])",
            (double a, double b) => Math.Min(a, b),
            (double[] items) => items.Length == 0 ? Array.Empty<object>() : (object)items.Min())
            { Shows = ["(items: Number[]) → Number", "(a, b) → Number"] },
        new("max", "The larger of two numbers, or the largest in a list.", "max([4, 2, 8])",
            (double a, double b) => Math.Max(a, b),
            (double[] items) => items.Length == 0 ? Array.Empty<object>() : (object)items.Max())
            { Shows = ["(items: Number[]) → Number", "(a, b) → Number"] },
        new("remap", "Move a number from one range to another. Values outside the first range land outside the second.",
            "remap(range(5), 0, 4, 10, 20)",
            (double n, double low, double high, double toLow = 0, double toHigh = 1) => low != high
                ? toLow + (toHigh - toLow) * ((n - low) / (high - low))
                : throw new ArgumentException("remap needs a source range with two different ends.")),
    ];
}
