namespace Slg;

/// <summary>Signs of two determinants without rounding errors, after Shewchuk's "Adaptive Precision
/// Floating-Point Arithmetic". Triangulations of grids and of points on lines or circles depend on them.
/// Plain arithmetic settles most calls. The rest is summed exactly, as lists of doubles that do not overlap.
/// An instance holds the space for that and serves one thread.</summary>
internal sealed class Exact
{
    private const double Epsilon = 1.1102230246251565e-16;
    private const double OrientBound = (3 + 16 * Epsilon) * Epsilon;
    private const double CircleBound = (10 + 96 * Epsilon) * Epsilon;

    private readonly double[] adx = new double[2], ady = new double[2], bdx = new double[2],
        bdy = new double[2], cdx = new double[2], cdy = new double[2];
    private readonly double[] left = new double[8], right = new double[8], minor = new double[16], lift = new double[16];
    private readonly double[] scaled = new double[32], partial = new double[512], term = new double[512];
    private readonly double[] sum = new double[1536], total = new double[1536];

    /// <summary>Positive when a, b and c turn left, zero when they lie on one line.</summary>
    internal double Orient(double ax, double ay, double bx, double by, double cx, double cy)
    {
        double l = (ax - cx) * (by - cy), r = (ay - cy) * (bx - cx), det = l - r;
        if (Math.Abs(det) > OrientBound * (Math.Abs(l) + Math.Abs(r))) return det;
        return Sign(Minor(Diff(ax, cx, adx), Diff(ay, cy, ady), Diff(bx, cx, bdx), Diff(by, cy, bdy), minor), minor);
    }

    /// <summary>Positive when d lies inside the circle through a, b and c, which turn left.</summary>
    internal double InCircle(double ax, double ay, double bx, double by, double cx, double cy, double dx, double dy)
    {
        double ax1 = ax - dx, ay1 = ay - dy, bx1 = bx - dx, by1 = by - dy, cx1 = cx - dx, cy1 = cy - dy;
        double bc = bx1 * cy1, cb = cx1 * by1, ca = cx1 * ay1, ac = ax1 * cy1, ab = ax1 * by1, ba = bx1 * ay1;
        double a = ax1 * ax1 + ay1 * ay1, b = bx1 * bx1 + by1 * by1, c = cx1 * cx1 + cy1 * cy1;
        double det = a * (bc - cb) + b * (ca - ac) + c * (ab - ba);
        double bound = CircleBound * ((Math.Abs(bc) + Math.Abs(cb)) * a + (Math.Abs(ca) + Math.Abs(ac)) * b
            + (Math.Abs(ab) + Math.Abs(ba)) * c);
        if (Math.Abs(det) > bound) return det;

        var xa = Diff(ax, dx, adx); var ya = Diff(ay, dy, ady);
        var xb = Diff(bx, dx, bdx); var yb = Diff(by, dy, bdy);
        var xc = Diff(cx, dx, cdx); var yc = Diff(cy, dy, cdy);
        int n = Term(xa, ya, xb, yb, xc, yc, sum);
        int m = Term(xb, yb, xc, yc, xa, ya, term);
        n = Add(sum.AsSpan(0, n), term.AsSpan(0, m), total);
        m = Term(xc, yc, xa, ya, xb, yb, term);
        return Sign(Add(total.AsSpan(0, n), term.AsSpan(0, m), sum), sum);
    }

    // (x² + y²) (px qy - qx py)
    private int Term(ReadOnlySpan<double> x, ReadOnlySpan<double> y, ReadOnlySpan<double> px, ReadOnlySpan<double> py,
        ReadOnlySpan<double> qx, ReadOnlySpan<double> qy, double[] result)
    {
        int m = Minor(px, py, qx, qy, minor);
        if (m == 0) return 0;
        int l = Times(x, x, left), r = Times(y, y, right);
        int n = Add(left.AsSpan(0, l), right.AsSpan(0, r), lift);
        return Times(minor.AsSpan(0, m), lift.AsSpan(0, n), result);
    }

    // ax by - bx ay
    private int Minor(ReadOnlySpan<double> ax, ReadOnlySpan<double> ay, ReadOnlySpan<double> bx, ReadOnlySpan<double> by, double[] result)
    {
        int l = Times(ax, by, left), r = Times(bx, ay, right);
        for (int i = 0; i < r; i++) right[i] = -right[i];
        return Add(left.AsSpan(0, l), right.AsSpan(0, r), result);
    }

    // The largest part comes last and outweighs all others.
    private static double Sign(int count, double[] parts) => count == 0 ? 0 : parts[count - 1];

    private static ReadOnlySpan<double> Diff(double a, double b, double[] result)
    {
        double high = a - b, virtualB = a - high, low = a - (high + virtualB) + (virtualB - b);
        if (low == 0)
        {
            result[0] = high;
            return result.AsSpan(0, high == 0 ? 0 : 1);
        }
        result[0] = low;
        result[1] = high;
        return result;
    }

    private int Times(ReadOnlySpan<double> e, ReadOnlySpan<double> f, double[] result)
    {
        if (e.Length == 0 || f.Length == 0) return 0;
        if (f.Length == 1) return Scale(e, f[0], result);
        // Alternate between two buffers so that the last sum lands in the result.
        double[] from = f.Length % 2 == 1 ? result : partial, to = f.Length % 2 == 1 ? partial : result;
        int count = Scale(e, f[0], from);
        for (int i = 1; i < f.Length; i++)
        {
            int n = Scale(e, f[i], scaled);
            count = Add(from.AsSpan(0, count), scaled.AsSpan(0, n), to);
            (from, to) = (to, from);
        }
        return count;
    }

    private static int Scale(ReadOnlySpan<double> e, double factor, Span<double> result)
    {
        int count = 0;
        double q = e[0] * factor, rest = Math.FusedMultiplyAdd(e[0], factor, -q);
        if (rest != 0) result[count++] = rest;
        for (int i = 1; i < e.Length; i++)
        {
            double high = e[i] * factor, low = Math.FusedMultiplyAdd(e[i], factor, -high);
            double s = q + low, v = s - q;
            rest = q - (s - v) + (low - v);
            if (rest != 0) result[count++] = rest;
            q = high + s;
            rest = s - (q - high);
            if (rest != 0) result[count++] = rest;
        }
        if (q != 0) result[count++] = q;
        return count;
    }

    private static int Add(ReadOnlySpan<double> e, ReadOnlySpan<double> f, Span<double> result)
    {
        if (e.Length == 0) { f.CopyTo(result); return f.Length; }
        if (f.Length == 0) { e.CopyTo(result); return e.Length; }
        int i = 0, j = 0, count = 0;
        double q = Next(e, f, ref i, ref j);
        while (i < e.Length || j < f.Length)
        {
            double next = Next(e, f, ref i, ref j);
            double s = q + next, v = s - q, rest = q - (s - v) + (next - v);
            if (rest != 0) result[count++] = rest;
            q = s;
        }
        if (q != 0) result[count++] = q;
        return count;

        static double Next(ReadOnlySpan<double> e, ReadOnlySpan<double> f, ref int i, ref int j) =>
            j >= f.Length || i < e.Length && Math.Abs(e[i]) < Math.Abs(f[j]) ? e[i++] : f[j++];
    }
}
