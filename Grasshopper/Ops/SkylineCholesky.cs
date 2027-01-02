using System.Numerics;
using System.Runtime.InteropServices;

namespace Slg;

/// <summary>Solves the sparse symmetric system of a net again and again: at each free point, the sum of the
/// differences to its neighbors equals the given value. Points are numbered in waves through the net, which
/// keeps the numbers of the factor close to its diagonal.</summary>
internal sealed class SkylineCholesky
{
    private readonly int[] order; // free points in the order of the rows
    private readonly int[] first; // first column of each row
    private readonly double[][] rows; // from that column up to the diagonal

    internal SkylineCholesky(int[] start, int[] neighbors, bool[] anchored)
    {
        int count = anchored.Length;
        order = Waves(start, neighbors, anchored);
        var rowOf = new int[count];
        Array.Fill(rowOf, -1);
        for (int i = 0; i < order.Length; i++) rowOf[order[i]] = i;
        first = new int[order.Length];
        rows = new double[order.Length][];
        long size = 0;
        for (int i = 0; i < order.Length; i++)
        {
            int point = order[i];
            first[i] = i;
            for (int j = start[point]; j < start[point + 1]; j++)
                if (rowOf[neighbors[j]] is >= 0 and var column && column < first[i]) first[i] = column;
            size += i - first[i] + 1;
            if (size > 150_000_000) throw new ArgumentException("This mesh has too many vertices to relax. Use a coarser one and subdivide the result.");
        }
        for (int i = 0; i < order.Length; i++)
        {
            int point = order[i];
            var row = rows[i] = new double[i - first[i] + 1];
            row[^1] = start[point + 1] - start[point];
            for (int j = start[point]; j < start[point + 1]; j++)
                if (rowOf[neighbors[j]] is >= 0 and var column && column < i) row[column - first[i]] = -1;
            for (int j = first[i]; j < i; j++)
            {
                int from = Math.Max(first[i], first[j]);
                row[j - first[i]] = (row[j - first[i]] - Dot(row.AsSpan(from - first[i], j - from), rows[j].AsSpan(from - first[j], j - from))) / rows[j][^1];
            }
            var left = row.AsSpan(0, row.Length - 1);
            row[^1] = Math.Sqrt(row[^1] - Dot(left, left));
        }
    }

    /// <summary>Replace the values of the free points by the solution.</summary>
    internal void Solve(double[] values)
    {
        var x = new double[order.Length];
        for (int i = 0; i < x.Length; i++)
            x[i] = (values[order[i]] - Dot(rows[i].AsSpan(0, i - first[i]), x.AsSpan(first[i], i - first[i]))) / rows[i][^1];
        for (int i = x.Length - 1; i >= 0; i--)
        {
            double value = x[i] /= rows[i][^1];
            Add(x.AsSpan(first[i], i - first[i]), rows[i].AsSpan(0, i - first[i]), -value);
        }
        for (int i = 0; i < x.Length; i++) values[order[i]] = x[i];
    }

    // Cuthill and McKee, 1969: breadth first from a point at the far end, and backward in the end.
    private static int[] Waves(int[] start, int[] neighbors, bool[] anchored)
    {
        var seen = new int[anchored.Length];
        var order = new List<int>(anchored.Length);
        for (int i = 0; i < seen.Length; i++)
        {
            if (anchored[i] || seen[i] != 0) continue;
            int from = order.Count, seed = i;
            for (int round = 1; round <= 3; round++)
            {
                order.RemoveRange(from, order.Count - from);
                order.Add(seed);
                seen[seed] = round;
                for (int k = from; k < order.Count; k++)
                    for (int j = start[order[k]]; j < start[order[k] + 1]; j++)
                    {
                        int next = neighbors[j];
                        if (anchored[next] || seen[next] == round) continue;
                        seen[next] = round;
                        order.Add(next);
                    }
                seed = order[^1];
            }
        }
        order.Reverse();
        return [.. order];
    }

    internal static double Dot(ReadOnlySpan<double> a, ReadOnlySpan<double> b)
    {
        var sum = Vector<double>.Zero;
        var va = MemoryMarshal.Cast<double, Vector<double>>(a);
        var vb = MemoryMarshal.Cast<double, Vector<double>>(b);
        for (int i = 0; i < va.Length; i++) sum += va[i] * vb[i];
        double result = Vector.Sum(sum);
        for (int i = va.Length * Vector<double>.Count; i < a.Length; i++) result += a[i] * b[i];
        return result;
    }

    internal static void Add(Span<double> to, ReadOnlySpan<double> row, double factor)
    {
        var vt = MemoryMarshal.Cast<double, Vector<double>>(to);
        var vr = MemoryMarshal.Cast<double, Vector<double>>(row);
        for (int i = 0; i < vt.Length; i++) vt[i] += vr[i] * factor;
        for (int i = vt.Length * Vector<double>.Count; i < to.Length; i++) to[i] += row[i] * factor;
    }
}
