using Xunit;

namespace Slg;

public class NoiseTests
{
    private static IEnumerable<(double X, double Y, double Z)> Places(int count, double size = 100)
    {
        var rng = new Rng(3);
        for (int i = 0; i < count; i++) yield return (rng.Next(-size, size), rng.Next(-size, size), rng.Next(-size, size));
    }

    [Fact]
    public void SmoothNoiseFillsItsRangeAroundZero()
    {
        double low = 0, high = 0, sum = 0, squares = 0;
        const int count = 500_000;
        foreach (var (x, y, z) in Places(count))
        {
            double n = Noise.Smooth(x, y, z);
            low = Math.Min(low, n);
            high = Math.Max(high, n);
            sum += n;
            squares += n * n;
        }
        Assert.InRange(low, -1, -0.95);
        Assert.InRange(high, 0.95, 1);
        Assert.InRange(sum / count, -0.003, 0.003);
        Assert.InRange(Math.Sqrt(squares / count), 0.35, 0.43);
    }

    [Fact]
    public void LayeredNoiseStaysInItsRange()
    {
        double fractal = 0, ridgeLow = 1, ridgeHigh = 0;
        foreach (var (x, y, z) in Places(100_000))
        {
            fractal = Math.Max(fractal, Math.Abs(Noise.Fractal(x, y, z, 4, 0.5, 2)));
            double ridge = Noise.Ridged(x, y, z, 4, 0.5, 2);
            ridgeLow = Math.Min(ridgeLow, ridge);
            ridgeHigh = Math.Max(ridgeHigh, ridge);
        }
        Assert.InRange(fractal, 0.6, 1);
        Assert.InRange(ridgeLow, 0, 0.2);
        Assert.InRange(ridgeHigh, 0.98, 1);
        Assert.Equal(Noise.Smooth(1.5, 2, 3, 9), Noise.Fractal(1.5, 2, 3, 1, 0.5, 2, 9));
    }

    // A border that does not match up shows as a jump, however short the step across it.
    [Fact]
    public void NoiseHasNoJumpsAndNoKinks()
    {
        const double step = 1e-5;
        for (int line = 0; line < 3; line++)
        {
            double last = 0, slope = 0;
            for (int i = 0; i < 300_000; i++)
            {
                double t = i * step;
                double n = line == 0 ? Noise.Smooth(t, 0, 0) : line == 1 ? Noise.Smooth(0, 2 + t, t) : Noise.Smooth(t, -t, 5);
                if (i > 0) Assert.InRange(Math.Abs(n - last), 0, 10 * step);
                if (i > 1) Assert.InRange(Math.Abs(n - last - slope), 0, 100 * step * step);
                slope = n - last;
                last = n;
            }
        }
    }

    // Results must never change by accident, or finished designs would.
    [Fact]
    public void ResultsAreTheSameOnEveryMachine()
    {
        Assert.Equal(0.1722456920877617, Noise.Smooth(0, 0, 0));
        Assert.Equal(-0.7690316540514491, Noise.Smooth(0.3, 0.7, -12.9, 5));
        Assert.Equal(-0.7406745383058191, Noise.Smooth(1e6, -2e6, 0.25));
        Assert.Equal(-0.0324449859179356, Noise.Fractal(1.1, 2.2, 3.3, 5, 0.5, 2));
        Assert.Equal(0.564695434172143, Noise.Ridged(1.1, 2.2, 3.3, 5, 0.5, 2));
        Assert.Equal(0.5878282047357397, Noise.Cell(1.1, 2.2, 3.3));
        Assert.Equal((-0.0508267225428292, 0.03565561149353279, -0.04347073837116963), Noise.Curl(1.1, 2.2, 3.3));
        Assert.Equal(0.09572391418766635, Noise.Hash(7));
        Assert.Equal(0.0946511595795253, Noise.Hash(1, 2, 3, 4));
        Assert.Equal(0.6524484863740322, new Rng(0).Next());
    }

    [Fact]
    public void SeedsGiveUnrelatedNoise()
    {
        double product = 0;
        foreach (var (x, y, z) in Places(100_000)) product += Noise.Smooth(x, y, z, 1) * Noise.Smooth(x, y, z, 2);
        // Independent noise with a deviation of 0.39 averages to 0 within 0.0005.
        Assert.InRange(product / 100_000, -0.002, 0.002);
    }

    [Fact]
    public void CellNoiseFindsTheNearestOfAllPoints()
    {
        foreach (var (x, y, z) in Places(3_000, 20))
        {
            double best = double.MaxValue;
            for (int i = -3; i <= 3; i++)
                for (int j = -3; j <= 3; j++)
                    for (int k = -3; k <= 3; k++)
                    {
                        var (px, py, pz) = Noise.CellPoint(Math.Floor(x) + i, Math.Floor(y) + j, Math.Floor(z) + k, 8);
                        best = Math.Min(best, Math.Sqrt((px - x) * (px - x) + (py - y) * (py - y) + (pz - z) * (pz - z)));
                    }
            Assert.Equal(best, Noise.Cell(x, y, z, 8), 9);
        }
    }

    [Fact]
    public void CurlNoiseHasNoSourcesOrSinks()
    {
        const double h = 1e-4;
        double longest = 0, steepest = 0;
        foreach (var (x, y, z) in Places(50_000))
        {
            double dx = (Noise.Curl(x + h, y, z).X - Noise.Curl(x - h, y, z).X) / (2 * h);
            double dy = (Noise.Curl(x, y + h, z).Y - Noise.Curl(x, y - h, z).Y) / (2 * h);
            double dz = (Noise.Curl(x, y, z + h).Z - Noise.Curl(x, y, z - h).Z) / (2 * h);
            Assert.InRange(dx + dy + dz, -1e-5, 1e-5);
            steepest = Math.Max(steepest, Math.Abs(dx));
            var (u, v, w) = Noise.Curl(x, y, z);
            longest = Math.Max(longest, Math.Sqrt(u * u + v * v + w * w));
        }
        Assert.InRange(longest, 0.9, 1);
        Assert.True(steepest > 1);
    }

    [Fact]
    public void HashSpreadsNeighborsEvenly()
    {
        var buckets = new int[100];
        for (int i = 0; i < 50_000; i++)
        {
            buckets[(int)(Noise.Hash(i) * 100)]++;
            buckets[(int)(Noise.Hash(i, 0, i / 7) * 100)]++;
        }
        // Chi-squared for 99 degrees of freedom stays below 150 in 999 of 1000 random draws.
        Assert.InRange(buckets.Sum(n => (n - 1000d) * (n - 1000d) / 1000), 50, 150);
        Assert.Equal(Noise.Hash(0), Noise.Hash(-0d));
        Assert.NotEqual(Noise.Hash(1, 2, 3), Noise.Hash(3, 2, 1));
    }

    [Fact]
    public void RandomNumbersHaveTheRequestedDistribution()
    {
        var items = ((object[])Script.Compile("random_normal(100001, 10, 2, 4)").Run()).Cast<double>().ToArray();
        double mean = items.Average(), deviation = Math.Sqrt(items.Average(n => (n - mean) * (n - mean)));
        Assert.InRange(mean, 9.97, 10.03);
        Assert.InRange(deviation, 1.98, 2.02);
        Assert.InRange(items.Count(n => Math.Abs(n - 10) < 2) / 100001d, 0.675, 0.69);
        var even = ((object[])Script.Compile("random(100000, -3, 5)").Run()).Cast<double>().ToArray();
        Assert.InRange(even.Min(), -3, -2.99);
        Assert.InRange(even.Max(), 4.99, 5);
        Assert.InRange(even.Average(), 0.97, 1.03);
    }

    [Fact]
    public void RandomListsRespectTheLimitOfAnEvaluation() => Assert.Contains("list items",
        Assert.ThrowsAny<Exception>(() => Script.Compile("random(2000000000)").Run()).Message);
}
