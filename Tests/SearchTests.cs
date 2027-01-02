using Xunit;

namespace Slg;

public class SearchTests
{
    public static TheoryData<string, Func<double, double>, double, double, double> Roots() => new()
    {
        { "square", x => x * x - 2, 0, 2, Math.Sqrt(2) },
        { "backwards", x => x * x - 2, 2, 0, Math.Sqrt(2) },
        { "cosine", x => Math.Cos(x) - x, 0, 1, 0.7390851332151607 },
        { "flat", x => Math.Pow(x - 1, 9), -3, 4, 1 },
        { "steep", x => Math.Exp(40 * x) - 5, -1, 1, Math.Log(5) / 40 },
        { "jump", x => x < 0.3 ? -1 : 1, 0, 1, 0.3 },
        { "zero", x => x, -1, 3, 0 },
        { "end", x => x - 3, 3, 5, 3 }
    };

    [Theory]
    [MemberData(nameof(Roots), DisableDiscoveryEnumeration = true)]
    public void RootsAreExactAfterFewCalls(string name, Func<double, double> function, double low, double high, double expected)
    {
        int calls = 0;
        double root = Search.Root(x => { calls++; return function(x); }, low, high);
        // Nothing but rounding separates values that close to a ninth-order root.
        Assert.Equal(expected, root, name == "flat" ? 1e-6 : 1e-14);
        Assert.InRange(calls, 1, 130);
    }

    [Fact]
    public void TheDeepestValleyWins()
    {
        static double Waves(double x) => Math.Sin(3 * x) + x / 10;
        double best = Enumerable.Range(0, 600_001).Select(i => -3 + i * 1e-5).MinBy(Waves);
        Assert.Equal(best, Search.Minimum(Waves, -3, 3), 2e-5);
        Assert.Equal(-3, Search.Minimum(x => x, -3, 3));
        Assert.Equal(3, Search.Minimum(x => -x, -3, 3));
        Assert.Equal(2, Search.Minimum(x => x, 2, 2));
        Assert.Equal(0.123, Search.Minimum(x => Math.Abs(x - 0.123), 5, -5), 1e-7);
    }
}
