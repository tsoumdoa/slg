using Rhino.Geometry;

namespace Slg;

/// <summary>Points and vectors, which calculate per coordinate like a vec3 in a shader. A result is a point
/// when either side is one. Only the difference of two points is a vector.</summary>
internal static class ArithmeticKit
{
    internal static readonly Op[] All =
    [
        new("point", "A position in space. Without z it lies on the world XY plane.", "point(1m, 2m, 3m)",
            (double x, double y, double z = 0) => new Point3d(x, y, z),
            (Vector3d vector) => new Point3d(vector)),
        new("vector", "A direction with a length, from its coordinates or from one point to another.", "vector(1m, 2m)",
            (double x, double y, double z = 0) => new Vector3d(x, y, z),
            (Point3d point) => new Vector3d(point),
            (Point3d from, Point3d to) => to - from),
        new(".x", "The first coordinate, or the x axis of a plane.", "point(3, 4, 5).x",
            (Point3d point) => point.X, (Vector3d vector) => vector.X, (Plane plane) => plane.XAxis),
        new(".y", "The second coordinate, or the y axis of a plane.", "point(3, 4, 5).y",
            (Point3d point) => point.Y, (Vector3d vector) => vector.Y, (Plane plane) => plane.YAxis),
        new(".z", "The third coordinate, or the normal of a plane.", "point(3, 4, 5).z",
            (Point3d point) => point.Z, (Vector3d vector) => vector.Z, (Plane plane) => plane.ZAxis),

        new("+", "Add per coordinate.", "point(1, 2) + vector(3, 0)",
            (Point3d a, Vector3d b) => a + b,
            (Vector3d a, Vector3d b) => a + b,
            (Point3d a, Point3d b) => Point(a.X + b.X, a.Y + b.Y, a.Z + b.Z),
            (Vector3d a, Point3d b) => b + a,
            (Point3d a, double n) => Point(a.X + n, a.Y + n, a.Z + n),
            (Vector3d a, double n) => Vector(a.X + n, a.Y + n, a.Z + n),
            (double n, Point3d a) => Point(n + a.X, n + a.Y, n + a.Z),
            (double n, Vector3d a) => Vector(n + a.X, n + a.Y, n + a.Z)),
        new("-", "Subtract per coordinate. One point minus another is the vector between them.", "point(5, 5) - point(2, 1)",
            (Point3d a, Point3d b) => a - b,
            (Point3d a, Vector3d b) => a - b,
            (Vector3d a, Vector3d b) => a - b,
            (Vector3d a, Point3d b) => Point(a.X - b.X, a.Y - b.Y, a.Z - b.Z),
            (Point3d a, double n) => Point(a.X - n, a.Y - n, a.Z - n),
            (Vector3d a, double n) => Vector(a.X - n, a.Y - n, a.Z - n),
            (double n, Point3d a) => Point(n - a.X, n - a.Y, n - a.Z),
            (double n, Vector3d a) => Vector(n - a.X, n - a.Y, n - a.Z),
            (Vector3d a) => -a,
            (Point3d a) => Point(-a.X, -a.Y, -a.Z)),
        new("*", "Multiply per coordinate.", "vector(1, 2) * 3",
            (Vector3d a, double n) => a * n,
            (double n, Vector3d a) => a * n,
            (Point3d a, double n) => Point(a.X * n, a.Y * n, a.Z * n),
            (double n, Point3d a) => Point(a.X * n, a.Y * n, a.Z * n),
            (Vector3d a, Vector3d b) => Vector(a.X * b.X, a.Y * b.Y, a.Z * b.Z),
            (Point3d a, Point3d b) => Point(a.X * b.X, a.Y * b.Y, a.Z * b.Z),
            (Point3d a, Vector3d b) => Point(a.X * b.X, a.Y * b.Y, a.Z * b.Z),
            (Vector3d a, Point3d b) => Point(a.X * b.X, a.Y * b.Y, a.Z * b.Z)),
        new("/", "Divide per coordinate.", "vector(3, 6) / 3",
            (Vector3d a, double n) => Vector(a.X / n, a.Y / n, a.Z / n),
            (Point3d a, double n) => Point(a.X / n, a.Y / n, a.Z / n),
            (double n, Vector3d a) => Vector(n / a.X, n / a.Y, n / a.Z),
            (double n, Point3d a) => Point(n / a.X, n / a.Y, n / a.Z),
            (Vector3d a, Vector3d b) => Vector(a.X / b.X, a.Y / b.Y, a.Z / b.Z),
            (Point3d a, Point3d b) => Point(a.X / b.X, a.Y / b.Y, a.Z / b.Z),
            (Point3d a, Vector3d b) => Point(a.X / b.X, a.Y / b.Y, a.Z / b.Z),
            (Vector3d a, Point3d b) => Point(a.X / b.X, a.Y / b.Y, a.Z / b.Z)),
    ];

    private static Point3d Point(double x, double y, double z) => new(x, y, z);
    private static Vector3d Vector(double x, double y, double z) => new(x, y, z);
}
