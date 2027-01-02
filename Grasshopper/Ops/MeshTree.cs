using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Rhino.Geometry;

namespace Slg;

/// <summary>A bounding volume tree over the triangles of a mesh. It answers closest point, ray and inside
/// queries in about the logarithm of the number of faces. Any number of threads can query it.</summary>
internal sealed class MeshTree
{
    private const int LeafSize = 4, Bins = 12, ParallelSize = 4096;

    // 32 bytes, so two fit a cache line. Bounds are rounded outward, relative to a corner of the mesh.
    private struct Node
    {
        // The order of the fields lets each corner load as one vector of four.
        internal float MinX, MinY, MinZ;
        /// <summary>The second child, or the first triangle of a leaf. The first child follows its parent.</summary>
        internal int Right;
        internal float MaxX, MaxY, MaxZ;
        /// <summary>Number of triangles in a leaf, or 0.</summary>
        internal int Count;

        /// <summary>The fourth number of the point is 0. The integers read as tiny fractions there, whose square is 0.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal readonly double DistanceSquared(Vector256<double> point)
        {
            var min = Vector256.WidenLower(Vector256.LoadUnsafe(in MinX));
            var max = Vector256.WidenUpper(Vector256.LoadUnsafe(in MinX));
            var d = Vector256.Max(Vector256.Max(min - point, point - max), Vector256<double>.Zero);
            return Vector256.Dot(d, d);
        }
    }

    private struct Triangle { internal double Ax, Ay, Az, Bx, By, Bz, Cx, Cy, Cz; }

    private struct Box
    {
        internal float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        internal static readonly Box Empty = new() { MinX = float.MaxValue, MinY = float.MaxValue, MinZ = float.MaxValue,
            MaxX = float.MinValue, MaxY = float.MinValue, MaxZ = float.MinValue };

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Add(in Box b)
        {
            MinX = Math.Min(MinX, b.MinX); MinY = Math.Min(MinY, b.MinY); MinZ = Math.Min(MinZ, b.MinZ);
            MaxX = Math.Max(MaxX, b.MaxX); MaxY = Math.Max(MaxY, b.MaxY); MaxZ = Math.Max(MaxZ, b.MaxZ);
        }

        internal readonly float HalfArea
        {
            get
            {
                float x = MaxX - MinX, y = MaxY - MinY, z = MaxZ - MinZ;
                return x * y + y * z + z * x;
            }
        }

        internal readonly float Low(int axis) => axis == 0 ? MinX : axis == 1 ? MinY : MinZ;
        internal readonly float High(int axis) => axis == 0 ? MaxX : axis == 1 ? MaxY : MaxZ;
        internal readonly float Middle(int axis) => axis == 0 ? (MinX + MaxX) / 2 : axis == 1 ? (MinY + MaxY) / 2 : (MinZ + MaxZ) / 2;
    }

    private readonly Node[] nodes;
    private readonly Triangle[] triangles;
    private readonly Vector3d origin;
    private readonly double size;

    internal MeshTree(PolyMesh mesh)
    {
        var (corners, _) = mesh.Triangles();
        var points = mesh.Vertices;
        int count = corners.Length / 3;
        if (count == 0) throw new ArgumentException("The mesh has no faces.");
        size = mesh.Size;
        // Single precision is only fine enough near zero.
        origin = new Vector3d(points[corners[0]]);

        var unordered = new Triangle[count];
        var boxes = new Box[count];
        Work.For(count, 20, (from, to) =>
        {
            for (int i = from; i < to; i++)
            {
                Point3d a = points[corners[3 * i]] - origin, b = points[corners[3 * i + 1]] - origin, c = points[corners[3 * i + 2]] - origin;
                unordered[i] = new() { Ax = a.X, Ay = a.Y, Az = a.Z, Bx = b.X, By = b.Y, Bz = b.Z, Cx = c.X, Cy = c.Y, Cz = c.Z };
                boxes[i] = new()
                {
                    MinX = Down(Math.Min(a.X, Math.Min(b.X, c.X))), MaxX = Up(Math.Max(a.X, Math.Max(b.X, c.X))),
                    MinY = Down(Math.Min(a.Y, Math.Min(b.Y, c.Y))), MaxY = Up(Math.Max(a.Y, Math.Max(b.Y, c.Y))),
                    MinZ = Down(Math.Min(a.Z, Math.Min(b.Z, c.Z))), MaxZ = Up(Math.Max(a.Z, Math.Max(b.Z, c.Z)))
                };
            }
        });
        // A part with n triangles takes at most 2n - 1 nodes. Reserving them lets threads fill their own ranges.
        nodes = new Node[2 * count - 1];
        var order = new int[count];
        for (int i = 0; i < count; i++) order[i] = i;
        Build(boxes, order, 0, count, 0, 0);
        triangles = new Triangle[count];
        for (int i = 0; i < count; i++) triangles[i] = unordered[order[i]];

        static float Down(double v) => MathF.BitDecrement((float)v);
        static float Up(double v) => MathF.BitIncrement((float)v);
    }

    private void Build(Box[] boxes, int[] order, int from, int to, int at, int depth)
    {
        Box all = Box.Empty, middles = Box.Empty;
        for (int i = from; i < to; i++)
        {
            ref readonly var b = ref boxes[order[i]];
            all.Add(b);
            float x = b.Middle(0), y = b.Middle(1), z = b.Middle(2);
            middles.Add(new() { MinX = x, MaxX = x, MinY = y, MaxY = y, MinZ = z, MaxZ = z });
        }
        ref var node = ref nodes[at];
        (node.MinX, node.MinY, node.MinZ, node.MaxX, node.MaxY, node.MaxZ) = (all.MinX, all.MinY, all.MinZ, all.MaxX, all.MaxY, all.MaxZ);
        int count = to - from;
        if (count <= LeafSize)
        {
            (node.Right, node.Count) = (from, count);
            return;
        }
        int split = Split(boxes, order, from, to, middles, depth);
        int right = at + 2 * (split - from);
        node.Right = right;
        if (count > ParallelSize)
            Parallel.Invoke(() => Build(boxes, order, from, split, at + 1, depth + 1), () => Build(boxes, order, split, to, right, depth + 1));
        else
        {
            Build(boxes, order, from, split, at + 1, depth + 1);
            Build(boxes, order, split, to, right, depth + 1);
        }
    }

    // Divide where the two halves are cheapest to search: their surface times their number of triangles.
    private static int Split(Box[] boxes, int[] order, int from, int to, in Box middles, int depth)
    {
        int axis = 0;
        for (int i = 1; i < 3; i++)
            if (middles.High(i) - middles.Low(i) > middles.High(axis) - middles.Low(axis)) axis = i;
        float low = middles.Low(axis), width = middles.High(axis) - low;
        int half = from + (to - from) / 2;
        // Equal middles cannot be told apart, and halving keeps an uneven tree from getting deep.
        if (!(width > 0)) return half;
        if (depth > 40)
        {
            Array.Sort(order, from, to - from, Comparer<int>.Create((p, q) =>
                boxes[p].Middle(axis).CompareTo(boxes[q].Middle(axis)) is var c and not 0 ? c : p.CompareTo(q)));
            return half;
        }
        float scale = Bins * 0.9999f / width;
        Span<Box> bins = stackalloc Box[Bins];
        Span<int> counts = stackalloc int[Bins];
        Span<float> leftCost = stackalloc float[Bins];
        bins.Fill(Box.Empty);
        counts.Clear();
        for (int i = from; i < to; i++)
        {
            ref readonly var b = ref boxes[order[i]];
            int bin = Math.Min(Bins - 1, (int)((b.Middle(axis) - low) * scale));
            bins[bin].Add(b);
            counts[bin]++;
        }
        var part = Box.Empty;
        int n = 0;
        for (int i = 0; i < Bins; i++)
        {
            part.Add(bins[i]);
            n += counts[i];
            leftCost[i] = n == 0 ? 0 : n * part.HalfArea;
        }
        part = Box.Empty;
        n = 0;
        int best = -1;
        float bestCost = float.MaxValue;
        for (int i = Bins - 1; i > 0; i--)
        {
            part.Add(bins[i]);
            n += counts[i];
            if (n == 0 || n == to - from) continue;
            float cost = leftCost[i - 1] + n * part.HalfArea;
            if (cost < bestCost) (best, bestCost) = (i, cost);
        }
        if (best < 0) return half;
        int left = from, right = to - 1;
        while (left <= right)
        {
            if (Math.Min(Bins - 1, (int)((boxes[order[left]].Middle(axis) - low) * scale)) < best) left++;
            else
            {
                (order[left], order[right]) = (order[right], order[left]);
                right--;
            }
        }
        return left;
    }

    // Halving below depth 40 leaves room for more triangles than fit in memory.
    private const int StackSize = 80;

     
    internal Point3d Closest(Point3d point, out double distance)
    {
        double x = point.X - origin.X, y = point.Y - origin.Y, z = point.Z - origin.Z;
        var wide = Vector256.Create(x, y, z, 0);
        double bestSquared = double.MaxValue, bx = 0, by = 0, bz = 0;
        Span<(int Node, double Distance)> stack = stackalloc (int, double)[StackSize];
        int depth = 0, at = 0;
        while (true)
        {
            ref readonly var node = ref nodes[at];
            if (node.Count > 0)
            {
                var d = DistancesSquared(node.Right, node.Count, x, y, z);
                int best = 0;
                for (int i = 1; i < node.Count; i++) if (d[i] < d[best]) best = i;
                if (d[best] < bestSquared)
                {
                    Nearest(in triangles[node.Right + best], x, y, z, out bx, out by, out bz);
                    bestSquared = d[best];
                }
            }
            else
            {
                int near = at + 1, far = node.Right;
                double a = nodes[near].DistanceSquared(wide), b = nodes[far].DistanceSquared(wide);
                if (b < a) (near, far, a, b) = (far, near, b, a);
                if (b < bestSquared) stack[depth++] = (far, b);
                if (a < bestSquared) { at = near; continue; }
            }
            while (depth > 0 && stack[depth - 1].Distance >= bestSquared) depth--;
            if (depth == 0) break;
            at = stack[--depth].Node;
        }
        distance = Math.Sqrt((bx - x) * (bx - x) + (by - y) * (by - y) + (bz - z) * (bz - z));
        return new(bx + origin.X, by + origin.Y, bz + origin.Z);
    }

    // All triangles of a leaf at once and without branches, which is several times as fast as one by one.
    private Vector256<double> DistancesSquared(int first, int count, double x, double y, double z)
    {
        ref readonly var p = ref triangles[first];
        ref readonly var q = ref triangles[first + Math.Min(1, count - 1)];
        ref readonly var r = ref triangles[first + Math.Min(2, count - 1)];
        ref readonly var s = ref triangles[first + count - 1];
        var ax = Vector256.Create(p.Ax, q.Ax, r.Ax, s.Ax) - Vector256.Create(x);
        var ay = Vector256.Create(p.Ay, q.Ay, r.Ay, s.Ay) - Vector256.Create(y);
        var az = Vector256.Create(p.Az, q.Az, r.Az, s.Az) - Vector256.Create(z);
        var bx = Vector256.Create(p.Bx, q.Bx, r.Bx, s.Bx) - Vector256.Create(x);
        var by = Vector256.Create(p.By, q.By, r.By, s.By) - Vector256.Create(y);
        var bz = Vector256.Create(p.Bz, q.Bz, r.Bz, s.Bz) - Vector256.Create(z);
        var cx = Vector256.Create(p.Cx, q.Cx, r.Cx, s.Cx) - Vector256.Create(x);
        var cy = Vector256.Create(p.Cy, q.Cy, r.Cy, s.Cy) - Vector256.Create(y);
        var cz = Vector256.Create(p.Cz, q.Cz, r.Cz, s.Cz) - Vector256.Create(z);
        Vector256<double> ux = bx - ax, uy = by - ay, uz = bz - az, vx = cx - ax, vy = cy - ay, vz = cz - az;
        Vector256<double> nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
        var square = nx * nx + ny * ny + nz * nz;
        // The plane of a needle is mostly rounding, and its edges are as close.
        var inside = Vector256.GreaterThan(square, 1e-20 * (ux * ux + uy * uy + uz * uz) * (vx * vx + vy * vy + vz * vz));
        var edges = Vector256.Min(Vector256.Min(
            Edge(ax, ay, az, bx, by, bz, nx, ny, nz, ref inside),
            Edge(bx, by, bz, cx, cy, cz, nx, ny, nz, ref inside)),
            Edge(cx, cy, cz, ax, ay, az, nx, ny, nz, ref inside));
        var height = nx * ax + ny * ay + nz * az;
        return Vector256.ConditionalSelect(inside, height * height / square, edges);

        // The distance to the edge from a to b, and whether the point is on the inner side of it.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector256<double> Edge(Vector256<double> ax, Vector256<double> ay, Vector256<double> az, Vector256<double> bx, Vector256<double> by, Vector256<double> bz,
            Vector256<double> nx, Vector256<double> ny, Vector256<double> nz, ref Vector256<double> inside)
        {
            Vector256<double> ex = bx - ax, ey = by - ay, ez = bz - az, zero = Vector256<double>.Zero;
            inside &= Vector256.GreaterThanOrEqual(nx * (ay * ez - az * ey) + ny * (az * ex - ax * ez) + nz * (ax * ey - ay * ex), zero);
            var length = ex * ex + ey * ey + ez * ez;
            var t = -(ax * ex + ay * ey + az * ez) / length;
            t = Vector256.ConditionalSelect(Vector256.GreaterThan(length, zero), Vector256.Min(Vector256.Max(t, zero), Vector256<double>.One), zero);
            Vector256<double> dx = ax + t * ex, dy = ay + t * ey, dz = az + t * ez;
            return dx * dx + dy * dy + dz * dz;
        }
    }

    // Christer Ericson, Real-Time Collision Detection, 5.1.5.
    private static void Nearest(in Triangle t, double x, double y, double z, out double qx, out double qy, out double qz)
    {
        double abx = t.Bx - t.Ax, aby = t.By - t.Ay, abz = t.Bz - t.Az;
        double acx = t.Cx - t.Ax, acy = t.Cy - t.Ay, acz = t.Cz - t.Az;
        double px = x - t.Ax, py = y - t.Ay, pz = z - t.Az;
        double d1 = abx * px + aby * py + abz * pz, d2 = acx * px + acy * py + acz * pz;
        double v, w;
        if (d1 <= 0 && d2 <= 0) { v = 0; w = 0; }
        else
        {
            px = x - t.Bx; py = y - t.By; pz = z - t.Bz;
            double d3 = abx * px + aby * py + abz * pz, d4 = acx * px + acy * py + acz * pz;
            px = x - t.Cx; py = y - t.Cy; pz = z - t.Cz;
            double d5 = abx * px + aby * py + abz * pz, d6 = acx * px + acy * py + acz * pz;
            double va = d3 * d6 - d5 * d4, vb = d5 * d2 - d1 * d6, vc = d1 * d4 - d3 * d2;
            if (d3 >= 0 && d4 <= d3) { v = 1; w = 0; }
            else if (d6 >= 0 && d5 <= d6) { v = 0; w = 1; }
            else if (vc <= 0 && d1 >= 0 && d3 <= 0) { v = d1 == d3 ? 0 : d1 / (d1 - d3); w = 0; }
            else if (vb <= 0 && d2 >= 0 && d6 <= 0) { v = 0; w = d2 == d6 ? 0 : d2 / (d2 - d6); }
            else if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
            {
                double sum = d4 - d3 + (d5 - d6);
                w = sum == 0 ? 0 : (d4 - d3) / sum;
                v = 1 - w;
            }
            else
            {
                double sum = va + vb + vc;
                v = vb / sum;
                w = vc / sum;
            }
        }
        qx = t.Ax + v * abx + w * acx;
        qy = t.Ay + v * aby + w * acy;
        qz = t.Az + v * abz + w * acz;
    }

    /// <summary>Whether any triangle lies within this distance.</summary>
    private bool Near(double x, double y, double z, double distance)
    {
        double limit = distance * distance;
        var wide = Vector256.Create(x, y, z, 0);
        Span<int> stack = stackalloc int[StackSize];
        int depth = 1;
        stack[0] = 0;
        while (depth > 0)
        {
            int at = stack[--depth];
            ref readonly var node = ref nodes[at];
            if (node.DistanceSquared(wide) > limit) continue;
            if (node.Count == 0)
            {
                stack[depth++] = node.Right;
                stack[depth++] = at + 1;
                continue;
            }
            for (int i = node.Right; i < node.Right + node.Count; i++)
            {
                Nearest(in triangles[i], x, y, z, out double qx, out double qy, out double qz);
                double dx = qx - x, dy = qy - y, dz = qz - z;
                if (dx * dx + dy * dy + dz * dz <= limit) return true;
            }
        }
        return false;
    }

    /// <summary>Whether a closed mesh whose faces point to one side contains a point. Its surface counts as inside.</summary>
    internal bool Contains(Point3d point, double tolerance)
    {
        double x = point.X - origin.X, y = point.Y - origin.Y, z = point.Z - origin.Z;
        // Count the faces above the point, those that face up against those that face down. Two faces
        // decide about a shared edge with the same numbers, so none is counted twice or missed.
        int winding = 0;
        Span<int> stack = stackalloc int[StackSize];
        int depth = 1;
        stack[0] = 0;
        while (depth > 0)
        {
            int at = stack[--depth];
            ref readonly var node = ref nodes[at];
            if (x < node.MinX || x > node.MaxX || y < node.MinY || y > node.MaxY || z > node.MaxZ) continue;
            if (node.Count == 0)
            {
                stack[depth++] = node.Right;
                stack[depth++] = at + 1;
                continue;
            }
            for (int i = node.Right; i < node.Right + node.Count; i++)
            {
                ref readonly var t = ref triangles[i];
                if (!(Passes(x, y, t.Ax, t.Ay, t.Bx, t.By) ^ Passes(x, y, t.Bx, t.By, t.Cx, t.Cy) ^ Passes(x, y, t.Cx, t.Cy, t.Ax, t.Ay))) continue;
                double ux = t.Bx - t.Ax, uy = t.By - t.Ay, uz = t.Bz - t.Az, vx = t.Cx - t.Ax, vy = t.Cy - t.Ay, vz = t.Cz - t.Az;
                double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
                double side = nx * (x - t.Ax) + ny * (y - t.Ay) + nz * (z - t.Az);
                if (nz > 0 && side < 0) winding++;
                else if (nz < 0 && side > 0) winding--;
            }
        }
        return winding != 0 || Near(x, y, z, tolerance);

        // Whether the edge crosses the line from the point toward +x.
        static bool Passes(double x, double y, double ax, double ay, double bx, double by)
        {
            if (ay > y == by > y) return false;
            return ay < by ? ax + (y - ay) * (bx - ax) / (by - ay) > x : bx + (y - by) * (ax - bx) / (ay - by) > x;
        }
    }

    /// <summary>The points where a ray meets the mesh, in order. A surface it starts on does not count.</summary>
    internal Point3d[] Hits(Point3d start, Vector3d direction, double tolerance)
    {
        var d = VectorMath.Unit(direction);
        // Shear space so that the ray becomes the z axis. Shared corners move alike, so a ray cannot slip
        // through the edge between two triangles. Woop, Benthin and Wald, 2013.
        int kz = Math.Abs(d.X) > Math.Abs(d.Y) ? Math.Abs(d.X) > Math.Abs(d.Z) ? 0 : 2 : Math.Abs(d.Y) > Math.Abs(d.Z) ? 1 : 2;
        int kx = (kz + 1) % 3, ky = (kx + 1) % 3;
        double sx = d[kx] / d[kz], sy = d[ky] / d[kz];
        var local = start - origin;
        double ox = local[kx], oy = local[ky], oz = local[kz];
        // Shifting by the start rounds differently than the boxes do.
        double slack = 1e-12 * (size + local.DistanceTo(Point3d.Origin));

        var found = new List<double>();
        Span<int> stack = stackalloc int[StackSize];
        int depth = 1;
        stack[0] = 0;
        while (depth > 0)
        {
            int at = stack[--depth];
            ref readonly var node = ref nodes[at];
            double near = -slack, far = double.MaxValue;
            if (!Slab(local.X, d.X, node.MinX, node.MaxX, slack, ref near, ref far)
                || !Slab(local.Y, d.Y, node.MinY, node.MaxY, slack, ref near, ref far)
                || !Slab(local.Z, d.Z, node.MinZ, node.MaxZ, slack, ref near, ref far)) continue;
            if (node.Count == 0)
            {
                stack[depth++] = node.Right;
                stack[depth++] = at + 1;
                continue;
            }
            for (int i = node.Right; i < node.Right + node.Count; i++)
            {
                var t = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<Triangle, double>(ref triangles[i]), 9);
                double az = t[kz] - oz, bz = t[3 + kz] - oz, cz = t[6 + kz] - oz;
                double ax = t[kx] - ox - sx * az, ay = t[ky] - oy - sy * az;
                double bx = t[3 + kx] - ox - sx * bz, by = t[3 + ky] - oy - sy * bz;
                double cx = t[6 + kx] - ox - sx * cz, cy = t[6 + ky] - oy - sy * cz;
                double u = cx * by - cy * bx, v = ax * cy - ay * cx, w = bx * ay - by * ax;
                if ((u < 0 || v < 0 || w < 0) && (u > 0 || v > 0 || w > 0)) continue;
                double sum = u + v + w;
                if (sum == 0) continue;
                double distance = (u * az + v * bz + w * cz) / sum / d[kz];
                if (distance > tolerance) found.Add(distance);
            }
        }
        found.Sort();
        var hits = new List<Point3d>(found.Count);
        double last = double.NegativeInfinity;
        foreach (double distance in found)
        {
            // Both faces at an edge report the same point.
            if (distance - last <= tolerance) continue;
            hits.Add(start + d * distance);
            last = distance;
        }
        return [.. hits];

        static bool Slab(double start, double direction, double min, double max, double slack, ref double near, ref double far)
        {
            min -= slack;
            max += slack;
            if (direction == 0) return start >= min && start <= max;
            double a = (min - start) / direction, b = (max - start) / direction;
            near = Math.Max(near, Math.Min(a, b));
            far = Math.Min(far, Math.Max(a, b));
            return near <= far;
        }
    }
}
