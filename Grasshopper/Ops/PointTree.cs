using System.Runtime.CompilerServices;
using Rhino.Geometry;

namespace Slg;

/// <summary>A balanced k-d tree over a list of points. As a parameter type it receives the whole list and is
/// built once per evaluation, however often a callback asks. Equal distances are settled by the lower index,
/// so every answer is the one a search through the whole list gives.</summary>
internal sealed class PointTree
{
    private const int LeafSize = 8;

    private struct Item { public double X, Y, Z; public int Index; }
    private struct Split { public double At; public int Axis; }

    // Every range is halved in place, so a node needs no links: 2k and 2k + 1 are the halves of node k.
    private readonly Item[] items;
    private readonly Split[] splits;

    /// <summary>In the order of the list. Never change these.</summary>
    public Point3d[] Points { get; }
    public int Count => Points.Length;

    public PointTree(Point3d[] points)
    {
        Points = points;
        items = new Item[points.Length];
        for (int i = 0; i < items.Length; i++)
        {
            var p = points[i];
            if (!p.IsValid) throw new ArgumentException($"Point {i} is not valid.");
            items[i] = new() { X = p.X, Y = p.Y, Z = p.Z, Index = i };
        }
        int nodes = 1;
        for (int size = items.Length; size > LeafSize; size -= size / 2) nodes *= 2;
        splits = new Split[nodes];
        // The halves of a range are independent, so the 32 ranges of the sixth level can be built side by side.
        const int level = 32;
        if (nodes < 2 * level) { Build(1, 0, items.Length, int.MaxValue); return; }
        Build(1, 0, items.Length, level);
        Work.For(level, 20 * (items.Length / level), (from, to) =>
        {
            for (int k = from; k < to; k++)
            {
                int lo = 0, hi = items.Length;
                for (int bit = level / 2; bit > 0; bit /= 2)
                    if ((k & bit) == 0) hi = (lo + hi) / 2;
                    else lo = (lo + hi) / 2;
                Build(level + k, lo, hi, int.MaxValue);
            }
        });
    }

    /// <summary>The tree for a list of points or for a single one, and null for anything else.</summary>
    internal static PointTree? From(object value)
    {
        if (value is not object[] list) list = [value];
        var points = new Point3d[list.Length];
        for (int i = 0; i < points.Length; i++)
            if (list[i] is Point3d p) points[i] = p;
            else if (list[i] is Vector3d v) points[i] = new(v);
            else return null;
        return new(points);
    }

    private void Build(int node, int lo, int hi, int stop)
    {
        while (hi - lo > LeafSize && node < stop)
        {
            var low = items[lo];
            var high = low;
            for (int i = lo + 1; i < hi; i++)
            {
                ref var p = ref items[i];
                if (p.X < low.X) low.X = p.X; else if (p.X > high.X) high.X = p.X;
                if (p.Y < low.Y) low.Y = p.Y; else if (p.Y > high.Y) high.Y = p.Y;
                if (p.Z < low.Z) low.Z = p.Z; else if (p.Z > high.Z) high.Z = p.Z;
            }
            double x = high.X - low.X, y = high.Y - low.Y, z = high.Z - low.Z;
            int axis = x >= y && x >= z ? 0 : y >= z ? 1 : 2;
            int middle = (lo + hi) / 2;
            Select(lo, hi - 1, middle, axis);
            splits[node] = new() { At = Along(in items[middle], axis), Axis = axis };
            Build(2 * node, lo, middle, stop);
            node = 2 * node + 1;
            lo = middle;
        }
    }

    // Move the item that belongs at this position there, smaller ones before it and larger ones after it.
    private void Select(int lo, int hi, int position, int axis)
    {
        while (lo < hi)
        {
            double a = Along(in items[lo], axis), b = Along(in items[(lo + hi) / 2], axis), c = Along(in items[hi], axis);
            double pivot = Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));
            int i = lo, j = hi;
            while (i <= j)
            {
                while (Along(in items[i], axis) < pivot) i++;
                while (Along(in items[j], axis) > pivot) j--;
                if (i > j) break;
                (items[i], items[j]) = (items[j], items[i]);
                i++;
                j--;
            }
            if (position <= j) hi = j;
            else if (position >= i) lo = i;
            else return;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double Along(in Item p, int axis) => axis == 0 ? p.X : axis == 1 ? p.Y : p.Z;

    // What a search keeps. As a struct it is compiled into the walk, without calls.
    private interface IProbe
    {
        /// <summary>The square of the distance that is still of interest.</summary>
        double Reach { get; }
        void Visit(double square, int index);
        bool Skips(int node);
    }

    private void Walk<T>(int node, int lo, int hi, in Point3d q, double x, double y, double z, ref T probe) where T : struct, IProbe
    {
        if (probe.Skips(node)) return;
        if (hi - lo <= LeafSize)
        {
            foreach (ref var p in items.AsSpan(lo, hi - lo))
            {
                double dx = q.X - p.X, dy = q.Y - p.Y, dz = q.Z - p.Z;
                double square = dx * dx + dy * dy + dz * dz;
                if (square <= probe.Reach) probe.Visit(square, p.Index);
            }
            return;
        }
        var split = splits[node];
        int middle = (lo + hi) / 2;
        double offset = (split.Axis == 0 ? q.X : split.Axis == 1 ? q.Y : q.Z) - split.At;
        if (offset < 0) Walk(2 * node, lo, middle, q, x, y, z, ref probe);
        else Walk(2 * node + 1, middle, hi, q, x, y, z, ref probe);
        // x, y and z are the squared distances to the box of the other half. Rounding keeps their order, so a
        // point at exactly the same distance is never missed.
        if (split.Axis == 0) x = offset * offset;
        else if (split.Axis == 1) y = offset * offset;
        else z = offset * offset;
        if (x + y + z > probe.Reach) return;
        if (offset < 0) Walk(2 * node + 1, middle, hi, q, x, y, z, ref probe);
        else Walk(2 * node, lo, middle, q, x, y, z, ref probe);
    }

    private void Search<T>(in Point3d q, ref T probe) where T : struct, IProbe
    {
        if (!q.IsValid) throw new ArgumentException("Expected a finite point.");
        Walk(1, 0, items.Length, q, 0, 0, 0, ref probe);
    }

    private struct One() : IProbe
    {
        internal int Index = -1;
        public double Reach { get; private set; } = double.PositiveInfinity;
        public readonly bool Skips(int node) => false;
        public void Visit(double square, int index)
        {
            if (square == Reach && index > Index && Index >= 0) return;
            Reach = square;
            Index = index;
        }
    }

    /// <summary>The index of the nearest point, or -1 without any points.</summary>
    public int Nearest(Point3d point)
    {
        var probe = new One();
        Search(point, ref probe);
        return probe.Index;
    }

    // A heap with the farthest point on top, which the next closer one replaces.
    private struct Several(int count) : IProbe
    {
        private readonly (double Square, int Index)[] heap = new (double, int)[count];
        private int size;
        public double Reach { get; private set; } = double.PositiveInfinity;
        public readonly bool Skips(int node) => false;

        public void Visit(double square, int index)
        {
            var item = (square, index);
            int i;
            if (size < heap.Length)
            {
                for (i = size++; i > 0 && After(item, heap[(i - 1) / 2]); i = (i - 1) / 2) heap[i] = heap[(i - 1) / 2];
            }
            else
            {
                if (!After(heap[0], item)) return;
                i = 0;
                for (int child; (child = 2 * i + 1) < size; i = child)
                {
                    if (child + 1 < size && After(heap[child + 1], heap[child])) child++;
                    if (!After(heap[child], item)) break;
                    heap[i] = heap[child];
                }
            }
            heap[i] = item;
            if (size == heap.Length) Reach = heap[0].Square;
        }

        private static bool After((double Square, int Index) a, (double Square, int Index) b) =>
            a.Square > b.Square || a.Square == b.Square && a.Index > b.Index;

        internal readonly int[] Sorted()
        {
            Array.Sort(heap);
            return Array.ConvertAll(heap, h => h.Index);
        }
    }

    /// <summary>The indices of the nearest points, nearest first. Fewer when the list is shorter.</summary>
    public int[] Nearest(Point3d point, int count)
    {
        count = Math.Min(count, Count);
        if (count == 0) return [];
        if (count == 1) return [Nearest(point)];
        var probe = new Several(count);
        Search(point, ref probe);
        return probe.Sorted();
    }

    private struct Close(double reach, List<int> found) : IProbe
    {
        public readonly double Reach => reach;
        public readonly bool Skips(int node) => false;
        public readonly void Visit(double square, int index) => found.Add(index);
    }

    /// <summary>Add the indices of all points up to this distance away, in no particular order.</summary>
    public void Within(Point3d point, double radius, List<int> found)
    {
        var probe = new Close(radius * radius, found);
        Search(point, ref probe);
    }

    private struct Foreign(int[] groups, int[] nodeGroups, int own) : IProbe
    {
        private One one = new();
        internal readonly int Index => one.Index;
        internal readonly double Square => one.Reach;
        public readonly double Reach => one.Reach;
        public readonly bool Skips(int node) => nodeGroups[node] == own;
        public void Visit(double square, int index)
        {
            if (groups[index] != own) one.Visit(square, index);
        }
    }

    /// <summary>The nearest point of another group and its squared distance.</summary>
    /// <param name="nodeGroups">From Groups, so parts of the tree in the same group are skipped.</param>
    internal (int Index, double Square) NearestForeign(int index, int[] groups, int[] nodeGroups)
    {
        var probe = new Foreign(groups, nodeGroups, groups[index]);
        Search(Points[index], ref probe);
        return (probe.Index, probe.Square);
    }

    /// <summary>The group that all points of a node share, or -1.</summary>
    internal int[] Groups(int[] groups)
    {
        var shared = new int[2 * splits.Length];
        Fill(1, 0, items.Length);
        return shared;

        int Fill(int node, int lo, int hi)
        {
            int group;
            if (hi - lo <= LeafSize)
            {
                group = hi > lo ? groups[items[lo].Index] : -1;
                for (int i = lo + 1; i < hi; i++) if (groups[items[i].Index] != group) group = -1;
            }
            else
            {
                int middle = (lo + hi) / 2;
                int left = Fill(2 * node, lo, middle), right = Fill(2 * node + 1, middle, hi);
                group = left == right ? left : -1;
            }
            return shared[node] = group;
        }
    }

    /// <summary>For every point, the first one in the list that stands for it: itself, or an earlier one up to
    /// this distance away.</summary>
    internal int[] Firsts(double tolerance)
    {
        var first = new int[Count];
        Array.Fill(first, -1);
        var close = new List<int>();
        for (int i = 0; i < first.Length; i++)
        {
            if (first[i] >= 0) continue;
            close.Clear();
            Within(Points[i], tolerance, close);
            foreach (int j in close) if (first[j] < 0) first[j] = i;
        }
        return first;
    }

    /// <summary>The points that stand for themselves.</summary>
    internal Point3d[] Distinct(double tolerance)
    {
        var first = Firsts(tolerance);
        return Points.Where((_, i) => first[i] == i).ToArray();
    }
}
