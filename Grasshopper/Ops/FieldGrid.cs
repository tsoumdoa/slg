using System.Globalization;
using Rhino.Geometry;

namespace Slg;

/// <summary>What sampling a field in space and in a plane have in common.</summary>
internal static class FieldGrid
{
    /// <summary>The number of cells along each length. Cells shrink a little so that a whole number fits.</summary>
    internal static int[] Divide(double size, long limit, params double[] lengths)
    {
        if (!(size > 0)) throw new ArgumentException("size must be positive.");
        double count = Count(size);
        if (count <= limit) return Array.ConvertAll(lengths, length => (int)Cells(length, size));

        // Equal cells that fill the bounds are the best case. Borders and rounding need a little more.
        double fits = Math.Max(size, Math.Pow(lengths.Aggregate(1d, (total, length) => total * length) / limit, 1d / lengths.Length));
        while (Count(fits) > limit) fits *= 1.01;
        // Round up to two digits, which is easier to type and still fits.
        double unit = Math.Pow(10, Math.Floor(Math.Log10(fits)) - 1);
        fits = Math.Ceiling(fits / unit) * unit;
        throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
            $"This size needs about {count:#,0} cells and the limit is {limit:#,0}. Use a size of at least {fits:0.##########}."));

        // Include the border, so that memory stays small for long and thin bounds too.
        double Count(double size) => lengths.Aggregate(1d, (total, length) => total * (Cells(length, size) + 3));
        // Ten cells of 0.1 must not become eleven through rounding.
        static double Cells(double length, double size) => Math.Max(1, Math.Ceiling(length / size - 1e-9));
    }

    /// <summary>Where the field crosses the level between two samples, from 0 to 1. Interpolating alone is off
    /// where a distance bends, which would show as ripples next to an edge.</summary>
    /// <param name="v0">The sample at the start minus the level.</param>
    /// <param name="v1">The sample at the end minus the level. Exactly one of both is negative.</param>
    /// <param name="value">What is left of the field at the crossing.</param>
    internal static double Crossing(Func<Point3d, double> field, double level, Point3d start, Vector3d along, double v0, double v1, out double value)
    {
        value = 0;
        if (v0 == 0) return 0;
        if (v1 == 0) return 1;
        double span = Math.Abs(v0) + Math.Abs(v1);
        double enough = 1e-6 * (double.IsFinite(span) ? span : Math.Min(Math.Abs(v0), Math.Abs(v1)));
        bool negative = v0 < 0;
        double low = 0, high = 1, t = 0;
        int side = 0;
        // False position. Halving the value of an end that stays keeps it from creeping.
        for (int i = 0; i < 20; i++)
        {
            t = low + (high - low) * (v0 / (v0 - v1));
            if (!(t > low && t < high)) t = (low + high) / 2;
            value = field(start + along * t) - level;
            if (Math.Abs(value) <= enough) break;
            if (value < 0 == negative)
            {
                low = t;
                v0 = value;
                if (side == 1) v1 /= 2;
                side = 1;
            }
            else
            {
                high = t;
                v1 = value;
                if (side == 2) v0 /= 2;
                side = 2;
            }
        }
        return t;
    }
}
