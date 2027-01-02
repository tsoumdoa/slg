using System.Globalization;

namespace Slg;

/// <summary>Searches along a function of one number.</summary>
internal static class Search
{
    /// <summary>Chandrupatla's method: fit a curve through the last three points while that is safe, otherwise halve.</summary>
    internal static double Root(Func<double, double> function, double low, double high)
    {
        double a = low, b = high, atA = function(a), atB = function(b);
        if (atA == 0) return a;
        if (atB == 0) return b;
        if (atA > 0 == atB > 0)
            throw new ArgumentException($"The function is {Show(atA)} at low and {Show(atB)} at high. It must be negative at one end and positive at the other.");
        double t = 0.5;
        while (true)
        {
            // The root stays between a, the newest point, and b.
            double x = a + t * (b - a), atX = function(x), c, atC;
            if (atX > 0 == atA > 0) (c, atC) = (a, atA);
            else (c, atC, b, atB) = (b, atB, a, atA);
            (a, atA) = (x, atX);
            var (best, atBest) = Math.Abs(atA) < Math.Abs(atB) ? (a, atA) : (b, atB);
            double near = (4e-16 * Math.Abs(best) + 1e-300) / Math.Abs(b - a);
            if (atBest == 0 || !(near <= 0.5)) return best;
            double along = (a - b) / (c - b), up = (atA - atB) / (atC - atB);
            t = up * up < along && (1 - up) * (1 - up) < 1 - along
                ? atA / (atB - atA) * atC / (atB - atC) + (c - a) / (b - a) * atA / (atC - atA) * atB / (atC - atB)
                : 0.5;
            t = Math.Clamp(t, near, 1 - near);
        }
    }

    /// <summary>Look at evenly spaced places first, so a function with several valleys gives the deepest, then
    /// close in around the best one by the golden ratio.</summary>
    internal static double Minimum(Func<double, double> function, double low, double high)
    {
        const int steps = 32;
        double best = low, atBest = function(low);
        for (int i = 1; i <= steps; i++) Try(i == steps ? high : low + (high - low) * i / steps);

        double size = (high - low) / steps, from = best == low ? low : best - size, to = best == high ? high : best + size;
        double ratio = (Math.Sqrt(5) - 1) / 2;
        double a = to - ratio * (to - from), b = from + ratio * (to - from), atA = Try(a), atB = Try(b);
        // Closer than this, the values of a smooth function no longer differ.
        double limit = Math.Abs(high - low) * 1e-9;
        while (Math.Abs(to - from) > limit && a != b)
        {
            if (atA <= atB)
            {
                (to, b, atB) = (b, a, atA);
                atA = Try(a = to - ratio * (to - from));
            }
            else
            {
                (from, a, atA) = (a, b, atB);
                atB = Try(b = from + ratio * (to - from));
            }
        }
        return best;

        double Try(double x)
        {
            double value = function(x);
            if (value < atBest) (best, atBest) = (x, value);
            return value;
        }
    }

    private static string Show(double n) => n.ToString("0.######", CultureInfo.InvariantCulture);
}
