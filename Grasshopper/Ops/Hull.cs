using Rhino.Geometry;

namespace Slg;

/// <summary>Shapes that enclose points in the plane that fits them best.</summary>
internal static class Hull
{
    /// <summary>Corners counterclockwise, in the coordinates of the plane.</summary>
    internal static (Plane Plane, Point2d[] Corners) Around(Point3d[] points, double tolerance)
    {
        double size = PlanarRegion.Size(points);
        if (points.Length < 3 || size == 0) throw Flat();
        var plane = PlaneThrough(points, Math.Min(tolerance, 1e-6 * size));
        var flat = new Point2d[points.Length];
        var order = new double[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            var offset = points[i] - plane.Origin;
            flat[i] = new(offset * plane.XAxis, offset * plane.YAxis);
            order[i] = flat[i].X;
        }
        Array.Sort(order, flat);
        // Points above each other have no order yet.
        for (int i = 0, j; i < flat.Length; i = j)
        {
            for (j = i + 1; j < flat.Length && flat[j].X == flat[i].X; j++) { }
            if (j > i + 1) Array.Sort(flat, i, j - i, Comparer<Point2d>.Create(static (a, b) => a.Y.CompareTo(b.Y)));
        }
        double straight = 1e-9 * size;
        var hull = new List<Point2d>();
        for (int side = 0; side < 2; side++)
        {
            int first = hull.Count;
            foreach (var p in flat)
            {
                while (hull.Count > first + 1 && Outline.Cross(hull[^2], hull[^1], p) <= straight * Outline.Distance(hull[^2], p)) hull.RemoveAt(hull.Count - 1);
                if (hull.Count == first || hull[^1] != p) hull.Add(p);
            }
            hull.RemoveAt(hull.Count - 1);
            Array.Reverse(flat);
        }
        var corners = hull.Count < 3 ? [] : Outline.Simplify(hull, straight);
        if (corners.Length < 3) throw Flat();
        return (plane, corners);
    }

    /// <summary>The rectangle with the smallest area. One of its sides always lies on an edge of the hull.</summary>
    internal static Rectangle3d Rectangle(Point3d[] points, double tolerance)
    {
        var (plane, hull) = Around(points, tolerance);
        int count = hull.Length, right = 0, top = 0, left = 0;
        double best = double.MaxValue, width = 0, height = 0, cos = 1, sin = 0;
        Point2d corner = default;
        for (int i = 0; i < count; i++)
        {
            Point2d a = hull[i], b = hull[(i + 1) % count];
            double length = Outline.Distance(a, b), dx = (b.X - a.X) / length, dy = (b.Y - a.Y) / length;
            // The farthest corners only move on as the edge turns around the hull.
            if (i == 0) right = top = left = 1 % count;
            while (Along(right + 1) > Along(right)) right++;
            if (top < right) top = right;
            while (Up(top + 1) > Up(top)) top++;
            if (left < top) left = top;
            while (Along(left + 1) < Along(left)) left++;
            double low = Along(left), high = Along(right), up = Up(top), area = (high - low) * up;
            if (!(area < best * (1 - 1e-9))) continue;
            (best, width, height, cos, sin) = (area, high - low, up, dx, dy);
            corner = new(a.X + dx * low, a.Y + dy * low);

            double Along(int k) => (hull[k % count].X - a.X) * dx + (hull[k % count].Y - a.Y) * dy;
            double Up(int k) => (hull[k % count].Y - a.Y) * dx - (hull[k % count].X - a.X) * dy;
        }
        // Of the four ways to name the sides, take the one closest to the axes of the plane.
        for (int turn = 0; turn < 3 && !(cos > -sin + 1e-9 && cos >= sin - 1e-9); turn++)
        {
            corner = new(corner.X + cos * width, corner.Y + sin * width);
            (cos, sin, width, height) = (-sin, cos, height, width);
        }
        var origin = plane.Origin + plane.XAxis * corner.X + plane.YAxis * corner.Y;
        var x = plane.XAxis * cos + plane.YAxis * sin;
        return new(VectorMath.Of(origin, x, Vector3d.CrossProduct(plane.ZAxis, x), plane.ZAxis), width, height);
    }

    private static Plane PlaneThrough(Point3d[] points, double tolerance)
    {
        double low = points[0].Z, high = low;
        foreach (var p in points)
        {
            low = Math.Min(low, p.Z);
            high = Math.Max(high, p.Z);
        }
        if (high - low <= tolerance) return PlanarRegion.Upright(points[0], Vector3d.ZAxis, out _);

        var origin = points[0];
        var mean = Vector3d.Zero;
        foreach (var p in points) mean += p - origin;
        mean /= points.Length;
        double xx = 0, yy = 0, zz = 0, xy = 0, yz = 0, zx = 0;
        foreach (var p in points)
        {
            var d = p - origin - mean;
            xx += d.X * d.X; yy += d.Y * d.Y; zz += d.Z * d.Z;
            xy += d.X * d.Y; yz += d.Y * d.Z; zx += d.Z * d.X;
        }
        return PlanarRegion.Upright(origin + mean, Thinnest(xx, yy, zz, xy, yz, zx), out _);
    }

    // The direction in which the points spread least: rotate the symmetric matrix until only its diagonal is left.
    private static Vector3d Thinnest(double xx, double yy, double zz, double xy, double yz, double zx)
    {
        double[,] m = { { xx, xy, zx }, { xy, yy, yz }, { zx, yz, zz } }, axes = { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        for (int round = 0; round < 30; round++)
        {
            for (int p = 0; p < 2; p++)
                for (int q = p + 1; q < 3; q++)
                {
                    if (m[p, q] == 0) continue;
                    double theta = (m[q, q] - m[p, p]) / (2 * m[p, q]);
                    double t = (theta < 0 ? -1 : 1) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                    double c = 1 / Math.Sqrt(t * t + 1), s = t * c;
                    for (int k = 0; k < 3; k++) (m[k, p], m[k, q]) = (c * m[k, p] - s * m[k, q], s * m[k, p] + c * m[k, q]);
                    for (int k = 0; k < 3; k++) (m[p, k], m[q, k]) = (c * m[p, k] - s * m[q, k], s * m[p, k] + c * m[q, k]);
                    for (int k = 0; k < 3; k++) (axes[k, p], axes[k, q]) = (c * axes[k, p] - s * axes[k, q], s * axes[k, p] + c * axes[k, q]);
                }
            if (Math.Abs(m[0, 1]) + Math.Abs(m[1, 2]) + Math.Abs(m[0, 2]) <= 1e-18 * (m[0, 0] + m[1, 1] + m[2, 2])) break;
        }
        int least = m[0, 0] <= m[1, 1] && m[0, 0] <= m[2, 2] ? 0 : m[1, 1] <= m[2, 2] ? 1 : 2;
        return new(axes[0, least], axes[1, least], axes[2, least]);
    }

    private static ArgumentException Flat() => new("This needs at least three points that are not on one line.");
}
