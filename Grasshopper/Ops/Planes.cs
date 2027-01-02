using Rhino.Geometry;

namespace Slg;

/// <summary>Planes, their own coordinates, and the plane, line or circle that fits points best.</summary>
internal static class PlaneKit
{
    internal static readonly Op[] All =
    [
        new("plane", "A flat frame with an origin and axes. Give a normal, or the x and y axes to control how it is turned.",
            "plane(origin, :Z)",
            (Point3d origin, Vector3d normal) => VectorMath.Frame(origin, normal),
            (Point3d origin) => VectorMath.Of(origin, Vector3d.XAxis, Vector3d.YAxis, Vector3d.ZAxis),
            (Point3d origin, Vector3d xAxis, Vector3d yAxis) => VectorMath.Frame(origin, xAxis, yAxis))
            { Shows = ["(origin: Point, [normal: Vector]) → Plane", "(origin: Point, [normal: Vector]) → Plane", "(origin: Point, x_axis: Vector, y_axis: Vector) → Plane"] },
        new(".origin", "The point where the axes of a plane start.", "world_yz.origin", (Plane plane) => plane.Origin),
        new("decompose_plane", "The origin and the x, y and z axes of a plane, as a list.", "decompose_plane(world_yz)",
            (Plane plane) => new object[] { plane.Origin, plane.XAxis, plane.YAxis, plane.ZAxis }),
        new("local_point", "The point at these coordinates of a plane.", "local_point(world_yz, 1m, 2m)",
            (Plane plane, double u, double v, double w = 0) => plane.PointAt(u, v, w)),
        new("local_coordinates", "The coordinates of a point in a plane, as a point. Its z is the height above the plane.",
            "local_coordinates(point(1m, 2m, 3m), world_yz)",
            (Point3d point, Plane plane) =>
            {
                var offset = point - plane.Origin;
                return new Point3d(offset * plane.XAxis, offset * plane.YAxis, offset * plane.ZAxis);
            }),
        new("fit_plane", "The plane closest to all points, through their center. Its normal points up.",
            "fit_plane([origin, point(4m, 0), point(0, 3m, 1m)])", (Point3d[] points) => Fit.Plane(points)),
        new("fit_line", "The line closest to all points, as long as they reach. It runs from the first points to the last.",
            "fit_line([origin, point(1m, 10cm), point(2m, 0)])", (Point3d[] points) => Fit.Line(points)),
        new("fit_circle", "The circle closest to all points.",
            "fit_circle([point(1m, 0), point(0, 1m), point(-1m, 0)])", (Point3d[] points) => Fit.Circle(points)),
    ];
}

/// <summary>Least squares fits. Distances are measured straight to the result.</summary>
internal static class Fit
{
    internal static Plane Plane(Point3d[] points)
    {
        if (points.Length < 3) throw new ArgumentException("A plane needs at least 3 points.");
        var (center, axes, spread) = Spread(points);
        if (spread[0] == 0) throw new ArgumentException("All points are in the same place, so they fit no single plane.");
        // These are squared widths. Rounding alone makes up about 1e-16 of the longest one.
        if (spread[1] <= 1e-14 * spread[0]) throw new ArgumentException("The points lie on one line, so they fit no single plane.");
        var normal = axes[2];
        bool down = Math.Abs(normal.Z) > 1e-9 ? normal.Z < 0 : Math.Abs(normal.Y) > 1e-9 ? normal.Y < 0 : normal.X < 0;
        return VectorMath.Frame(center, down ? -normal : normal);
    }

    internal static Line Line(Point3d[] points)
    {
        if (points.Length < 2) throw new ArgumentException("A line needs at least 2 points.");
        var (center, axes, spread) = Spread(points);
        if (spread[0] == 0) throw new ArgumentException("All points are in the same place, so they fit no single line.");
        var direction = axes[0];
        double low = double.MaxValue, high = double.MinValue, order = 0;
        for (int i = 0; i < points.Length; i++)
        {
            double t = (points[i] - center) * direction;
            (low, high) = (Math.Min(low, t), Math.Max(high, t));
            order += t * (2d * i - (points.Length - 1));
        }
        var (start, end) = (center + direction * low, center + direction * high);
        return order < 0 ? new(end, start) : new(start, end);
    }

    internal static Circle Circle(Point3d[] points)
    {
        if (points.Length < 3) throw new ArgumentException("A circle needs at least 3 points.");
        var plane = Plane(points);
        int count = points.Length;
        double[] u = new double[count], v = new double[count];
        double uu = 0, uv = 0, vv = 0, right = 0, up = 0;
        for (int i = 0; i < count; i++)
        {
            var offset = points[i] - plane.Origin;
            double a = u[i] = offset * plane.XAxis, b = v[i] = offset * plane.YAxis, square = a * a + b * b;
            uu += a * a; uv += a * b; vv += b * b;
            right += a * square; up += b * square;
        }
        // Start from the circle with the smallest error in squared radius, which has a closed solution.
        double determinant = 2 * (uu * vv - uv * uv);
        double x = (right * vv - up * uv) / determinant, y = (up * uu - right * uv) / determinant;
        // It comes out too small for a short arc. Improve it until the distances themselves are smallest.
        var (radius, error, stepX, stepY) = Improve(x, y);
        for (int i = 0; i < 100 && Math.Abs(stepX) + Math.Abs(stepY) > 1e-13 * radius; i++)
        {
            var next = Improve(x + stepX, y + stepY);
            if (!(next.Error < error)) break;
            (x, y) = (x + stepX, y + stepY);
            (radius, error, stepX, stepY) = next;
        }
        plane.Origin += plane.XAxis * x + plane.YAxis * y;
        return new(plane, radius);

        // The best radius around this center, the error that remains and where to move the center next.
        (double Radius, double Error, double StepX, double StepY) Improve(double x, double y)
        {
            double mean = 0, meanC = 0, meanS = 0;
            for (int i = 0; i < count; i++)
            {
                double a = u[i] - x, b = v[i] - y, r = Math.Sqrt(a * a + b * b);
                mean += r;
                if (r > 0) { meanC += a / r; meanS += b / r; }
            }
            mean /= count; meanC /= count; meanS /= count;
            double cc = 0, cs = 0, ss = 0, c = 0, s = 0, error = 0;
            for (int i = 0; i < count; i++)
            {
                double a = u[i] - x, b = v[i] - y, r = Math.Sqrt(a * a + b * b), d = r - mean;
                double p = (r > 0 ? a / r : 0) - meanC, q = (r > 0 ? b / r : 0) - meanS;
                cc += p * p; cs += p * q; ss += q * q;
                c += p * d; s += q * d;
                error += d * d;
            }
            double det = cc * ss - cs * cs;
            return det > 0 ? (mean, error, (c * ss - s * cs) / det, (s * cc - c * cs) / det) : (mean, error, 0, 0);
        }
    }

    // The center of the points, the perpendicular directions in which they spread and how far, largest first.
    private static (Point3d Center, Vector3d[] Axes, double[] Spread) Spread(Point3d[] points)
    {
        // Measuring from the first point keeps precision far away from the world origin.
        var sum = Vector3d.Zero;
        foreach (var p in points) sum += p - points[0];
        var center = points[0] + sum / points.Length;
        double xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        foreach (var p in points)
        {
            var d = p - center;
            xx += d.X * d.X; xy += d.X * d.Y; xz += d.X * d.Z;
            yy += d.Y * d.Y; yz += d.Y * d.Z; zz += d.Z * d.Z;
        }
        double[,] m = { { xx, xy, xz }, { xy, yy, yz }, { xz, yz, zz } };
        Vector3d[] axes = [Vector3d.XAxis, Vector3d.YAxis, Vector3d.ZAxis];
        // Jacobi: turn two axes at a time until nothing is left outside the diagonal.
        for (int sweep = 0; sweep < 30; sweep++)
        {
            double rest = Math.Abs(m[0, 1]) + Math.Abs(m[0, 2]) + Math.Abs(m[1, 2]);
            if (rest <= 1e-18 * (m[0, 0] + m[1, 1] + m[2, 2])) break;
            for (int i = 0; i < 2; i++)
                for (int j = i + 1; j < 3; j++)
                {
                    if (m[i, j] == 0) continue;
                    double theta = (m[j, j] - m[i, i]) / (2 * m[i, j]);
                    double t = (theta < 0 ? -1 : 1) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                    double c = 1 / Math.Sqrt(t * t + 1), s = t * c;
                    for (int k = 0; k < 3; k++) (m[k, i], m[k, j]) = (c * m[k, i] - s * m[k, j], s * m[k, i] + c * m[k, j]);
                    for (int k = 0; k < 3; k++) (m[i, k], m[j, k]) = (c * m[i, k] - s * m[j, k], s * m[i, k] + c * m[j, k]);
                    (axes[i], axes[j]) = (axes[i] * c - axes[j] * s, axes[i] * s + axes[j] * c);
                }
        }
        double[] spread = [m[0, 0], m[1, 1], m[2, 2]];
        Array.Sort(spread, axes, Comparer<double>.Create((a, b) => b.CompareTo(a)));
        return (center, axes, spread);
    }
}
