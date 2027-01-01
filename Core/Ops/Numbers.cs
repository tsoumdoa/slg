namespace Slg;

/// <summary>Operations on numbers: shaping, random numbers and noise.</summary>
internal static class NumberKit
{
    internal static readonly Op[] All =
    [
        new("remap", "Move a number from one range to another. Values outside the first range land outside the second.",
            "remap(range(5), 0, 4, 10, 20)",
            (double n, double low, double high, double toLow = 0, double toHigh = 1) => low != high
                ? toLow + (toHigh - toLow) * ((n - low) / (high - low))
                : throw new ArgumentException("remap needs a source range with two different ends.")),
    ];
}
