using Rhino.Geometry;

namespace Slg;

/// <summary>Boxes around runs of neighboring segments, for fast searches on a long polyline. Neighbors in a
/// polyline are also close in space, so halving the run again and again makes a good tree without sorting.</summary>
internal sealed class SegmentTree
{
    private const int LeafSize = 8;
    private readonly Point3d[] points;
    // The children of node i are 2i + 1 and 2i + 2. Each node stores its lowest and highest corner.
    private readonly double[] boxes;
    private readonly int leaves, firstLeaf;

    internal int Count => points.Length - 1;

    internal SegmentTree(Point3d[] points)
    {
        this.points = points;
        leaves = 1;
        while (leaves * LeafSize < Count) leaves *= 2;
        firstLeaf = leaves - 1;
        boxes = new double[6 * (firstLeaf + leaves)];
        for (int node = firstLeaf + leaves - 1; node >= 0; node--)
        {
            var box = boxes.AsSpan(6 * node, 6);
            box[..3].Fill(double.MaxValue);
            box[3..].Fill(double.MinValue);
            if (node >= firstLeaf)
            {
                var (from, to) = Segments(node);
                // The box holds both ends of every segment.
                for (int i = from; i <= to && from < to; i++) Include(box, points[i].X, points[i].Y, points[i].Z);
                continue;
            }
            for (int child = 2 * node + 1; child <= 2 * node + 2; child++)
            {
                if (boxes[6 * child] > boxes[6 * child + 3]) continue;
                Include(box, boxes[6 * child], boxes[6 * child + 1], boxes[6 * child + 2]);
                Include(box, boxes[6 * child + 3], boxes[6 * child + 4], boxes[6 * child + 5]);
            }
        }

        static void Include(Span<double> box, double x, double y, double z)
        {
            if (x < box[0]) box[0] = x;
            if (y < box[1]) box[1] = y;
            if (z < box[2]) box[2] = z;
            if (x > box[3]) box[3] = x;
            if (y > box[4]) box[4] = y;
            if (z > box[5]) box[5] = z;
        }
    }

    private (int From, int To) Segments(int node)
    {
        int from = Math.Min((node - firstLeaf) * LeafSize, Count);
        return (from, Math.Min(from + LeafSize, Count));
    }

    /// <summary>The segment closest to a point and how far along it from 0 to 1.</summary>
    internal int Closest(Point3d point, out double along)
    {
        int found = 0;
        along = 0;
        double best = double.MaxValue;
        Span<int> stack = stackalloc int[64];
        Span<double> bounds = stackalloc double[64];
        int depth = 1;
        while (depth > 0)
        {
            int node = stack[--depth];
            if (bounds[depth] >= best) continue;
            if (node >= firstLeaf)
            {
                var (from, to) = Segments(node);
                for (int i = from; i < to; i++)
                {
                    double distance = Distance(point, points[i], points[i + 1], out double t);
                    if (distance < best) (best, found, along) = (distance, i, t);
                }
                continue;
            }
            int near = 2 * node + 1, far = near + 1;
            double a = BoxDistance(near, point), b = BoxDistance(far, point);
            if (b < a) (near, far, a, b) = (far, near, b, a);
            if (b < best) (stack[depth], bounds[depth++]) = (far, b);
            if (a < best) (stack[depth], bounds[depth++]) = (near, a);
        }
        return found;
    }

    /// <summary>All segments within a distance.</summary>
    internal List<int> Near(Point3d point, double distance)
    {
        var result = new List<int>();
        double limit = distance * distance;
        Visit(0);
        return result;

        void Visit(int node)
        {
            if (BoxDistance(node, point) > limit) return;
            if (node < firstLeaf)
            {
                Visit(2 * node + 1);
                Visit(2 * node + 2);
                return;
            }
            var (from, to) = Segments(node);
            for (int i = from; i < to; i++)
                if (Distance(point, points[i], points[i + 1], out _) <= limit) result.Add(i);
        }
    }

    /// <summary>Calls visit for every pair of segments whose boxes come within a tolerance.</summary>
    internal void Meet(SegmentTree other, double tolerance, Action<int, int> visit)
    {
        Visit(0, 0);

        void Visit(int a, int b)
        {
            for (int axis = 0; axis < 3; axis++)
                if (boxes[6 * a + axis] > other.boxes[6 * b + axis + 3] + tolerance
                    || other.boxes[6 * b + axis] > boxes[6 * a + axis + 3] + tolerance) return;
            bool leafA = a >= firstLeaf, leafB = b >= other.firstLeaf;
            if (!leafA && (leafB || Count >= other.Count))
            {
                Visit(2 * a + 1, b);
                Visit(2 * a + 2, b);
            }
            else if (!leafB)
            {
                Visit(a, 2 * b + 1);
                Visit(a, 2 * b + 2);
            }
            else
            {
                var (from, to) = Segments(a);
                var (otherFrom, otherTo) = other.Segments(b);
                for (int i = from; i < to; i++)
                    for (int j = otherFrom; j < otherTo; j++)
                        if (Overlap(points[i], points[i + 1], other.points[j], other.points[j + 1], tolerance)) visit(i, j);
            }
        }
    }

    private static bool Overlap(in Point3d a, in Point3d b, in Point3d c, in Point3d d, double tolerance) =>
        Math.Min(a.X, b.X) <= Math.Max(c.X, d.X) + tolerance && Math.Min(c.X, d.X) <= Math.Max(a.X, b.X) + tolerance
        && Math.Min(a.Y, b.Y) <= Math.Max(c.Y, d.Y) + tolerance && Math.Min(c.Y, d.Y) <= Math.Max(a.Y, b.Y) + tolerance
        && Math.Min(a.Z, b.Z) <= Math.Max(c.Z, d.Z) + tolerance && Math.Min(c.Z, d.Z) <= Math.Max(a.Z, b.Z) + tolerance;

    private double BoxDistance(int node, Point3d p)
    {
        double x = Math.Max(0, Math.Max(boxes[6 * node] - p.X, p.X - boxes[6 * node + 3]));
        double y = Math.Max(0, Math.Max(boxes[6 * node + 1] - p.Y, p.Y - boxes[6 * node + 4]));
        double z = Math.Max(0, Math.Max(boxes[6 * node + 2] - p.Z, p.Z - boxes[6 * node + 5]));
        return x * x + y * y + z * z;
    }

    /// <summary>The squared distance from a point to a segment.</summary>
    internal static double Distance(in Point3d p, in Point3d a, in Point3d b, out double along)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
        double x = p.X - a.X, y = p.Y - a.Y, z = p.Z - a.Z;
        double square = dx * dx + dy * dy + dz * dz;
        along = square > 0 ? Math.Clamp((x * dx + y * dy + z * dz) / square, 0, 1) : 0;
        x -= along * dx;
        y -= along * dy;
        z -= along * dz;
        return x * x + y * y + z * z;
    }
}
