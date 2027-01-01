namespace Slg;

/// <summary>Random numbers that depend only on the seed, so every machine and .NET version draws the same ones.</summary>
public struct Rng(long seed)
{
    // SplitMix64. Mixing the seed first keeps the sequences of neighboring seeds apart.
    private ulong state = Mix((ulong)seed + 0x9E3779B97F4A7C15);

    public static ulong Mix(ulong bits)
    {
        bits = (bits ^ (bits >> 30)) * 0xBF58476D1CE4E5B9;
        bits = (bits ^ (bits >> 27)) * 0x94D049BB133111EB;
        return bits ^ (bits >> 31);
    }

    public ulong NextBits() => Mix(state += 0x9E3779B97F4A7C15);

    /// <summary>From 0 up to, but never, 1.</summary>
    public double Next() => (NextBits() >> 11) * (1d / (1ul << 53));

    public double Next(double low, double high) => low + (high - low) * Next();

    /// <summary>A whole number from 0 up to, but never, count.</summary>
    public int Next(int count) => (int)Math.BigMul(NextBits(), (ulong)count, out _);
}
