using System.Numerics;
using Rhino.Geometry;

namespace Slg;

/// <summary>The Delaunay triangulation of points in a plane. Points are added one at a time and edges flipped
/// until every circle through a triangle is empty. The signs behind each decision are exact, so grids, points
/// on a line and points on a circle need no special care.</summary>
internal sealed class Triangulation
{
    private readonly Point2d[] points;
    // Triangle t has the corners 3t, 3t + 1 and 3t + 2. Edge e runs from corner e to the next one, and twins[e]
    // is the same edge in the other triangle. One endless point, numbered like the next point after the last,
    // closes the outside with triangles too.
    private int[] corners = [], twins = [];
    private readonly int endless;
    private readonly Exact exact = new();
    private readonly List<int> pending = [];
    private int count;

    /// <summary>For every point the first one at the same place: itself, unless it repeats an earlier one.</summary>
    internal int[] Firsts { get; }
    /// <summary>False when all points lie on one line.</summary>
    internal bool HasTriangles => count > 0;

    internal Triangulation(Point2d[] points)
    {
        this.points = points;
        endless = points.Length;
        Firsts = new int[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            if (!points[i].IsValid) throw new ArgumentException($"Point {i} is not valid.");
            Firsts[i] = i;
        }
        var order = Order();
        int b = 1;
        while (b < order.Length && points[order[b]] == points[order[0]]) Firsts[order[b++]] = order[0];
        int c = b + 1;
        while (c < order.Length && Side(order[0], order[b], order[c]) == 0) c++;
        if (c >= order.Length)
        {
            MarkRepeats();
            return;
        }
        corners = new int[6 * points.Length];
        twins = new int[6 * points.Length];
        Start(order[0], order[b], order[c]);
        for (int i = b + 1; i < order.Length; i++)
            if (i != c) Insert(order[i]);
    }

    // Nearby points follow each other, so the walk to the next one is short. Each round holds half of the
    // points that are left, which keeps the number of flips low even for points in a few long rows.
    private int[] Order()
    {
        if (points.Length == 0) return [];
        double left = points.Min(p => p.X), bottom = points.Min(p => p.Y);
        double size = Math.Max(points.Max(p => p.X) - left, points.Max(p => p.Y) - bottom);
        double scale = size > 0 ? 65535 / size : 0;
        var keys = new ulong[points.Length];
        var order = new int[points.Length];
        int rounds = BitOperations.Log2((uint)points.Length);
        for (int i = 0; i < keys.Length; i++)
        {
            var p = points[i];
            order[i] = i;
            // Repeated points share a key, and adding zero gives both zeros the same bits.
            ulong mixed = Rng.Mix((ulong)BitConverter.DoubleToInt64Bits(p.X + 0.0)
                + Rng.Mix((ulong)BitConverter.DoubleToInt64Bits(p.Y + 0.0) + 1));
            int round = Math.Max(0, rounds - BitOperations.TrailingZeroCount(mixed));
            keys[i] = (ulong)round << 32 | Hilbert((uint)((p.X - left) * scale), (uint)((p.Y - bottom) * scale));
        }
        Array.Sort(keys, order);
        // Sorting is not stable. Put equal keys back into the order of the list, so the first point of every
        // repeated one is added first.
        for (int i = 0, j; i < order.Length; i = j)
        {
            for (j = i + 1; j < order.Length && keys[j] == keys[i]; j++) { }
            if (j > i + 1) Array.Sort(order, i, j - i);
        }
        return order;
    }

    // Position of a cell along a Hilbert curve through 65536 by 65536 cells.
    private static uint Hilbert(uint x, uint y)
    {
        uint position = 0;
        for (uint s = 1u << 15; s > 0; s >>= 1)
        {
            uint right = (x & s) != 0 ? 1u : 0, up = (y & s) != 0 ? 1u : 0;
            position = position << 2 | (3 * right) ^ up;
            if (up != 0) continue;
            if (right != 0) { x = ~x; y = ~y; }
            (x, y) = (y, x);
        }
        return position;
    }

    private void MarkRepeats()
    {
        var known = new Dictionary<Point2d, int>();
        for (int i = 0; i < points.Length; i++)
            if (!known.TryAdd(points[i], i)) Firsts[i] = known[points[i]];
    }

    private double Side(int a, int b, int c) =>
        exact.Orient(points[a].X, points[a].Y, points[b].X, points[b].Y, points[c].X, points[c].Y);

    private static int Next(int edge) => edge % 3 == 2 ? edge - 2 : edge + 1;
    private static int Previous(int edge) => edge % 3 == 0 ? edge + 2 : edge - 1;

    private void Set(int triangle, int a, int b, int c)
    {
        corners[3 * triangle] = a;
        corners[3 * triangle + 1] = b;
        corners[3 * triangle + 2] = c;
    }

    private void Link(int a, int b)
    {
        twins[a] = b;
        twins[b] = a;
    }

    private void Start(int a, int b, int c)
    {
        if (Side(a, b, c) < 0) (b, c) = (c, b);
        Set(0, a, b, c);
        Set(1, b, a, endless);
        Set(2, c, b, endless);
        Set(3, a, c, endless);
        count = 4;
        Link(0, 3); Link(1, 6); Link(2, 9);
        Link(4, 11); Link(5, 7); Link(8, 10);
    }

    private void Insert(int p)
    {
        int t = Locate(p);
        int a = corners[3 * t], b = corners[3 * t + 1], c = corners[3 * t + 2];
        int same = Same(a) ? a : Same(b) ? b : Same(c) ? c : -1;
        if (same >= 0) { Firsts[p] = same; return; }
        // Split the triangle in three. The new point is always the last corner.
        int u = count++, v = count++;
        int bc = twins[3 * t + 1], ca = twins[3 * t + 2];
        Set(t, a, b, p);
        Set(u, b, c, p);
        Set(v, c, a, p);
        Link(3 * u, bc);
        Link(3 * v, ca);
        Link(3 * t + 1, 3 * u + 2);
        Link(3 * u + 1, 3 * v + 2);
        Link(3 * v + 1, 3 * t + 2);
        pending.Add(t);
        pending.Add(u);
        pending.Add(v);
        while (pending.Count > 0)
        {
            t = pending[^1];
            pending.RemoveAt(pending.Count - 1);
            int edge = 3 * t, twin = twins[edge];
            u = twin / 3;
            if (!Encloses(u, p)) continue;
            a = corners[edge];
            b = corners[edge + 1];
            int far = corners[Previous(twin)], nearA = twins[Next(twin)], nearB = twins[Previous(twin)], nearP = twins[edge + 1];
            Set(t, a, far, p);
            Set(u, far, b, p);
            Link(3 * t, nearA);
            Link(3 * u, nearB);
            Link(3 * u + 1, nearP);
            Link(3 * t + 1, 3 * u + 2);
            pending.Add(t);
            pending.Add(u);
        }

        bool Same(int corner) => corner != endless && points[corner] == points[p];
    }

    // Cross every edge that has the point on its outer side.
    private int Locate(int p)
    {
        int t = count - 1, entered = -1;
        for (int e = 3 * t; e < 3 * t + 3; e++)
            if (corners[e] == endless) { t = twins[Next(e)] / 3; break; }
        while (true)
        {
            int cross = -1;
            for (int e = 3 * t; e < 3 * t + 3; e++)
            {
                if (e == entered || Side(corners[e], corners[Next(e)], p) >= 0) continue;
                cross = e;
                break;
            }
            if (cross < 0) return t;
            entered = twins[cross];
            t = entered / 3;
            if (corners[3 * t] == endless || corners[3 * t + 1] == endless || corners[3 * t + 2] == endless) return t;
        }
    }

    // Whether the circle of a triangle holds the point. The circle of an outer triangle is everything beyond its
    // edge, and the edge itself without its ends.
    private bool Encloses(int triangle, int p)
    {
        int a = corners[3 * triangle], b = corners[3 * triangle + 1], c = corners[3 * triangle + 2];
        if (a == endless) (a, b) = (b, c);
        else if (b == endless) (a, b) = (c, a);
        else if (c != endless)
        {
            Point2d s = points[a], t = points[b], u = points[c], v = points[p];
            return exact.InCircle(s.X, s.Y, t.X, t.Y, u.X, u.Y, v.X, v.Y) > 0;
        }
        double side = Side(a, b, p);
        if (side != 0) return side > 0;
        Point2d from = points[a], to = points[b], q = points[p];
        return from.X != to.X ? q.X > Math.Min(from.X, to.X) && q.X < Math.Max(from.X, to.X)
            : q.Y > Math.Min(from.Y, to.Y) && q.Y < Math.Max(from.Y, to.Y);
    }

    /// <summary>Three point indices per triangle, counterclockwise.</summary>
    internal int[] Triangles()
    {
        var result = new List<int>(3 * count);
        for (int t = 0; t < count; t++)
        {
            int a = corners[3 * t], b = corners[3 * t + 1], c = corners[3 * t + 2];
            if (a == endless || b == endless || c == endless) continue;
            result.Add(a);
            result.Add(b);
            result.Add(c);
        }
        return [.. result];
    }

    /// <summary>The points that share an edge with each point. Those of point i start at Starts[i]. Points on
    /// one line are linked along it.</summary>
    internal (int[] Starts, int[] Others) Neighbors()
    {
        var pairs = new List<(int A, int B)>(3 * count);
        for (int e = 0; e < 3 * count; e++)
            if (corners[e] != endless && corners[Next(e)] != endless) pairs.Add((corners[e], corners[Next(e)]));
        if (count == 0)
        {
            var line = Enumerable.Range(0, points.Length).Where(i => Firsts[i] == i)
                .OrderBy(i => points[i].X).ThenBy(i => points[i].Y).ToArray();
            for (int i = 1; i < line.Length; i++)
            {
                pairs.Add((line[i - 1], line[i]));
                pairs.Add((line[i], line[i - 1]));
            }
        }
        var starts = new int[points.Length + 1];
        foreach (var (a, _) in pairs) starts[a + 1]++;
        for (int i = 0; i < points.Length; i++) starts[i + 1] += starts[i];
        var others = new int[pairs.Count];
        var next = starts[..^1];
        foreach (var (a, b) in pairs) others[next[a]++] = b;
        return (starts, others);
    }
}
