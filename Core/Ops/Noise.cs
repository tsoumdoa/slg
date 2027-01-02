using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Slg;

/// <summary>Smooth random fields in space, one unit per feature. They use only basic arithmetic, so every machine
/// computes the same bits, and they allocate nothing.</summary>
/// <remarks>This is simplex noise: space is filled with equal tetrahedra and every corner carries a random slope
/// that fades out before the tetrahedra around it end. The grid is turned against the world axes, so no axis, plane
/// or whole number lines up with it.</remarks>
public static class Noise
{
    // A turn by the quaternion 9 + 2i + 4j + 5k. Whole numbers keep the matrix exact.
    private const double N = 9 * 9 + 2 * 2 + 4 * 4 + 5 * 5;
    private const double
        Xx = (81 + 4 - 16 - 25) / N, Xy = 2 * (2 * 4 - 9 * 5) / N, Xz = 2 * (2 * 5 + 9 * 4) / N,
        Yx = 2 * (2 * 4 + 9 * 5) / N, Yy = (81 - 4 + 16 - 25) / N, Yz = 2 * (4 * 5 - 9 * 2) / N,
        Zx = 2 * (2 * 5 - 9 * 4) / N, Zy = 2 * (4 * 5 + 9 * 2) / N, Zz = (81 - 4 - 16 + 25) / N;

    // Shearing by a third of the coordinate sum turns the tetrahedra into cubes. This undoes it.
    private const double Unshear = 1d / 6;

    // Odd multipliers that spread neighboring cells over all 64 bits.
    private const ulong I = 0x9E3779B97F4A7C15, J = 0xC2B2AE3D27D4EB4F, K = 0x165667B19E3779F9;

    // The largest sums that any choice of slopes can reach, found by search.
    private const double Peak = 0.0243484215357963, CurlPeak = 0.365488427787367;

    // 24 evenly spread directions of equal length, so no direction is preferred.
    private static readonly double[] Slopes = Spread();

    private static double[] Spread()
    {
        double far = 1 + Math.Sqrt(1.5);
        var slopes = new double[24 * 3];
        for (int i = 0; i < 24; i++)
            for (int axis = 0; axis < 3; axis++)
                slopes[3 * i + axis] = ((i >> axis & 1) == 0 ? 1 : -1) * (i / 8 == axis ? far : 1);
        return slopes;
    }

    private static ulong Salt(long seed) => Rng.Mix((ulong)seed + I);

    /// <summary>A random number from 0 up to, but never, 1 that depends only on this value.</summary>
    public static double Hash(double n, long seed = 0) => Fraction(Mix(n, Salt(seed)));

    public static double Hash(double x, double y, double z, long seed = 0) => Fraction(Mix(z, Mix(y, Mix(x, Salt(seed)))));

    // Adding zero turns negative zero into the same bits as zero.
    private static ulong Mix(double n, ulong salt) => Rng.Mix((BitConverter.DoubleToUInt64Bits(n + 0.0) ^ salt) + I);
    private static double Fraction(ulong bits) => (bits >> 11) * (1d / (1ul << 53));

    /// <summary>From -1 to 1, with an average of 0.</summary>
    public static double Smooth(double x, double y, double z, long seed = 0) => Smooth(x, y, z, Salt(seed));

    private static double Smooth(double x, double y, double z, ulong salt)
    {
        var at = new Corners(x, y, z, salt);
        var (sx, sy, sz) = Pick(at, 0);
        var fade = at.Near * at.Near;
        return Sum(fade * fade * (sx * at.X + sy * at.Y + sz * at.Z)) * (1 / Peak);
    }

    /// <summary>Layers of noise. Each is finer than the last by lacunarity and weaker by gain. From -1 to 1.</summary>
    public static double Fractal(double x, double y, double z, int octaves, double gain, double lacunarity, long seed = 0)
    {
        double sum = 0, total = 0, weight = 1, scale = 1;
        ulong salt = Salt(seed);
        for (int i = 0; i < octaves; i++)
        {
            sum += weight * Smooth(x * scale, y * scale, z * scale, salt);
            total += weight;
            weight *= gain;
            scale *= lacunarity;
            salt += K;
        }
        return sum / total;
    }

    /// <summary>Layers of noise folded at zero, which leaves sharp ridges of 1 above valleys that reach 0.</summary>
    public static double Ridged(double x, double y, double z, int octaves, double gain, double lacunarity, long seed = 0)
    {
        double sum = 0, total = 0, weight = 1, scale = 1;
        ulong salt = Salt(seed);
        for (int i = 0; i < octaves; i++)
        {
            double ridge = 1 - Math.Abs(Smooth(x * scale, y * scale, z * scale, salt));
            sum += weight * ridge * ridge;
            total += weight;
            weight *= gain;
            scale *= lacunarity;
            salt += K;
        }
        return sum / total;
    }

    /// <summary>A flow without sources or sinks: the curl of three noises. Its length is at most 1.</summary>
    public static (double X, double Y, double Z) Curl(double x, double y, double z, long seed = 0)
    {
        var at = new Corners(x, y, z, Salt(seed));
        var (ax, ay, az) = Pick(at, 0);
        var (bx, by, bz) = Pick(at, 21);
        var (cx, cy, cz) = Pick(at, 42);
        // Each noise is fade * height, so its slope has one part from each factor.
        var a = ax * at.X + ay * at.Y + az * at.Z;
        var b = bx * at.X + by * at.Y + bz * at.Z;
        var c = cx * at.X + cy * at.Y + cz * at.Z;
        var cube = at.Near * at.Near * at.Near;
        var fade = cube * at.Near;
        cube *= -8;
        double u = Sum(fade * (cy - bz) + cube * (at.Y * c - at.Z * b)) * (1 / CurlPeak);
        double v = Sum(fade * (az - cx) + cube * (at.Z * a - at.X * c)) * (1 / CurlPeak);
        double w = Sum(fade * (bx - ay) + cube * (at.X * b - at.Y * a)) * (1 / CurlPeak);
        // Turn the flow back to the world axes.
        return (Xx * u + Yx * v + Zx * w, Xy * u + Yy * v + Zy * w, Xz * u + Yz * v + Zz * w);
    }

    /// <summary>The distance to the nearest of the points that are scattered one per unit cube.</summary>
    public static double Cell(double x, double y, double z, long seed = 0)
    {
        double i = Math.Floor(x), j = Math.Floor(y), k = Math.Floor(z);
        x -= i;
        y -= j;
        z -= k;
        ulong hash = At(i, j, k, Salt(seed));
        double best = double.MaxValue;
        // Visit the cubes of each axis from near to far and stop where no point could be closer. The own cube
        // has a point within 1.74 units, so two cubes on either side are enough.
        for (int a = 0; a < 5; a++)
        {
            var (di, farX) = Nearby(x, a);
            if (farX >= best) break;
            for (int b = 0; b < 5; b++)
            {
                var (dj, farY) = Nearby(y, b);
                if (farX + farY >= best) break;
                for (int c = 0; c < 5; c++)
                {
                    var (dk, farZ) = Nearby(z, c);
                    if (farX + farY + farZ >= best) break;
                    var (dx, dy, dz) = Scatter(hash + (ulong)di * I + (ulong)dj * J + (ulong)dk * K);
                    dx += di - x;
                    dy += dj - y;
                    dz += dk - z;
                    best = Math.Min(best, dx * dx + dy * dy + dz * dz);
                }
            }
        }
        return Math.Sqrt(best);
    }

    // A random place in a cube, from 21 bits for each axis.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (double X, double Y, double Z) Scatter(ulong hash)
    {
        const double part = 1d / (1 << 21);
        ulong bits = Scramble(hash);
        return ((bits & 0x1FFFFF) * part, (bits >> 21 & 0x1FFFFF) * part, (bits >> 42 & 0x1FFFFF) * part);
    }

    /// <summary>The scattered point in the cube that starts at these whole coordinates.</summary>
    internal static (double X, double Y, double Z) CellPoint(double i, double j, double k, long seed = 0)
    {
        var (x, y, z) = Scatter(At(i, j, k, Salt(seed)));
        return (i + x, j + y, k + z);
    }

    // The cube that is n-th closest along one axis, and the square of the distance to it.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (long Step, double Square) Nearby(double at, int n)
    {
        if (n == 0) return (0, 0);
        bool up = at > 0.5 == (n & 1) > 0;
        int step = (n + 1) / 2;
        double gap = step - (up ? at : 1 - at);
        return (up ? step : -step, gap * gap);
    }

    /// <summary>The offsets from the four corners of the tetrahedron around a point, and a hash for each.</summary>
    private readonly struct Corners
    {
        internal readonly Vector256<double> X, Y, Z;
        /// <summary>From 0.5 at the corner to 0 where its influence ends.</summary>
        internal readonly Vector256<double> Near;
        internal readonly ulong Hash0, Hash1, Hash2, Hash3;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Corners(double x, double y, double z, ulong salt)
        {
            // Noise is 0 at every corner. The offsets keep the world origin away from one.
            double a = Xx * x + Xy * y + Xz * z + 0.31, b = Yx * x + Yy * y + Yz * z + 0.57, c = Zx * x + Zy * y + Zz * z + 0.83;
            double shear = (a + b + c) * (1d / 3);
            a += shear;
            b += shear;
            c += shear;
            double i = Math.Floor(a), j = Math.Floor(b), k = Math.Floor(c);
            a -= i;
            b -= j;
            c -= k;
            double back = (a + b + c) * Unshear;

            // Walk from the first corner to the last, along the largest coordinate first. Without branches,
            // since the processor could not predict them.
            long ab = a >= b ? 1 : 0, bc = b >= c ? 1 : 0, ac = a >= c ? 1 : 0;
            long i1 = ab & ac, j1 = (ab ^ 1) & bc, k1 = (ac | bc) ^ 1;
            long i2 = ab | ac, j2 = (ab ^ 1) | bc, k2 = (ac & bc) ^ 1;
            var shift = Vector256.Create(0, Unshear, 2 * Unshear, 3 * Unshear);
            X = Vector256.Create(a - back) + shift - Vector256.Create(0d, i1, i2, 1);
            Y = Vector256.Create(b - back) + shift - Vector256.Create(0d, j1, j2, 1);
            Z = Vector256.Create(c - back) + shift - Vector256.Create(0d, k1, k2, 1);
            Near = Vector256.Max(Vector256<double>.Zero, Vector256.Create(0.5) - X * X - Y * Y - Z * Z);

            ulong hash = At(i, j, k, salt);
            Hash0 = Scramble(hash);
            Hash1 = Scramble(hash + ((ulong)-i1 & I) + ((ulong)-j1 & J) + ((ulong)-k1 & K));
            Hash2 = Scramble(hash + ((ulong)-i2 & I) + ((ulong)-j2 & J) + ((ulong)-k2 & K));
            Hash3 = Scramble(hash + unchecked(I + J + K));
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong At(double i, double j, double k, ulong salt) =>
        (ulong)(long)i * I + (ulong)(long)j * J + (ulong)(long)k * K + salt;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Scramble(ulong hash)
    {
        hash = (hash ^ (hash >> 32)) * 0xBF58476D1CE4E5B9;
        return hash ^ (hash >> 32);
    }

    // Where one of the 24 slopes starts in the table, from the lowest 21 bits.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Slope(ulong bits) => (int)((bits & 0x1FFFFF) * 24 >> 21) * 3;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (Vector256<double> X, Vector256<double> Y, Vector256<double> Z) Pick(in Corners at, int shift)
    {
        var s = Slopes;
        int a = Slope(at.Hash0 >> shift), b = Slope(at.Hash1 >> shift), c = Slope(at.Hash2 >> shift), d = Slope(at.Hash3 >> shift);
        return (Vector256.Create(s[a], s[b], s[c], s[d]), Vector256.Create(s[a + 1], s[b + 1], s[c + 1], s[d + 1]),
            Vector256.Create(s[a + 2], s[b + 2], s[c + 2], s[d + 2]));
    }

    // In a fixed order, because the order changes the last bit.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double Sum(Vector256<double> v) => v[0] + v[1] + (v[2] + v[3]);
}
