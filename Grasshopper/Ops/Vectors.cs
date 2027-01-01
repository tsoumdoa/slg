using Rhino.Geometry;

namespace Slg;

/// <summary>Directions, angles and distances, and points from angles or at random.</summary>
internal static class VectorKit
{
    internal static readonly Dictionary<string, object> Constants = new()
    {
        ["x"] = Vector3d.XAxis, ["y"] = Vector3d.YAxis, ["z"] = Vector3d.ZAxis,
        [":X"] = Vector3d.XAxis, [":Y"] = Vector3d.YAxis, [":Z"] = Vector3d.ZAxis,
        ["origin"] = Point3d.Origin, ["world_xy"] = Plane.WorldXY, ["world_yz"] = Plane.WorldYZ, ["world_zx"] = Plane.WorldZX
    };

    internal static readonly Op[] All =
    [
        new(".length", "How long a vector is.", "vector(3, 4).length", (Vector3d vector) => vector.Length),
        new("unit", "A vector of length 1 in the same direction.", "unit(vector(3, 4))", (Vector3d vector) => VectorMath.Unit(vector)),
        new("amplitude", "A vector of another length in the same direction.", "amplitude(:X, 3m)",
            (Vector3d vector, double length) => VectorMath.Unit(vector) * length),
        new("distance", "How far two points are apart.", "distance(origin, point(3m, 4m))", (Point3d from, Point3d to) => from.DistanceTo(to)),
        new("dot", "The dot product: positive when two vectors point the same way, 0 when they are perpendicular.", "dot(:X, vector(3, 4))",
            (Vector3d a, Vector3d b) => a * b),
        new("cross", "The cross product: a vector perpendicular to two others.", "cross(:X, :Y)",
            (Vector3d a, Vector3d b) => Vector3d.CrossProduct(a, b)),
        new("angle", "The angle between two vectors, from 0 to pi. With a normal, the turn from one to the other seen " +
            "against the normal, from -pi to pi.", "degrees(angle(:X, vector(1, 1)))",
            (Vector3d a, Vector3d b) => Angle(a, b), (Vector3d a, Vector3d b, Vector3d normal) => Angle(a, b, normal)),
        new("project_vector", "The part of a vector that runs along an axis.", "project_vector(vector(2, 3), :X)",
            (Vector3d vector, Vector3d axis) =>
            {
                var direction = VectorMath.Unit(axis);
                return vector * direction * direction;
            }),
        new("reflect", "The direction after bouncing off a surface with this normal.", "reflect(vector(1, 0, -1), :Z)",
            (Vector3d vector, Vector3d normal) =>
            {
                var n = VectorMath.Unit(normal);
                return vector - n * (2 * (vector * n));
            }),
        new("refract", "The direction after entering another material. ratio is the index of refraction before the surface divided " +
            "by the one behind it. The result is empty when all light reflects.", "refract(vector(1, 0, -1), :Z, 1 / 1.5)", Refract)
            { Shows = ["(vector: Vector, normal: Vector, ratio) → Vector"] },
        new("slerp", "Turn evenly from one vector to another. lerp goes straight instead.", "slerp(:X, :Y, 0.5)", Slerp),
        new("polar", "A point at an angle from the x axis and a distance from the z axis.", "polar(30deg, 2m)",
            (double angle, double radius, double height = 0) =>
            {
                var (sin, cos) = Math.SinCos(angle);
                return new Point3d(radius * cos, radius * sin, height);
            }),
        new("spherical", "A point on a sphere around the origin. azimuth turns from the x axis and elevation rises from the ground.",
            "spherical(45deg, 30deg, 2m)",
            (double azimuth, double elevation, double radius) =>
            {
                var (sin, cos) = Math.SinCos(azimuth);
                var (rise, flat) = Math.SinCos(elevation);
                return new Point3d(radius * flat * cos, radius * flat * sin, radius * rise);
            }),
        new("near", "Whether two values are equal within a tolerance. Without one, the tolerance of the model applies.", "near(0.1 + 0.2, 0.3)",
            (double a, double b, Units units, double? tolerance = null) => Within(Math.Abs(a - b), tolerance, units),
            (Point3d a, Point3d b, Units units, double? tolerance = null) => Within(a.DistanceTo(b), tolerance, units),
            (Vector3d a, Vector3d b, Units units, double? tolerance = null) => Within((a - b).Length, tolerance, units)),
        new("random_vectors", "Random vectors of length 1. Every direction is equally likely.", "random_vectors(5)", RandomVectors),
        new("jitter", "Move every point by a random amount, up to a distance.", "jitter([origin, point(2m, 0)], 10cm)", Jitter),
    ];

    private static double Angle(Vector3d a, Vector3d b)
    {
        Vector3d u = VectorMath.Unit(a), v = VectorMath.Unit(b);
        return Math.Atan2(Vector3d.CrossProduct(u, v).Length, u * v);
    }

    private static double Angle(Vector3d a, Vector3d b, Vector3d normal)
    {
        Vector3d u = VectorMath.Unit(a), v = VectorMath.Unit(b), n = VectorMath.Unit(normal);
        // Look along the normal, so only the parts across it count.
        u -= n * (u * n);
        v -= n * (v * n);
        if (u.Length < 1e-10 || v.Length < 1e-10) throw new ArgumentException("a and b must not be parallel to the normal.");
        return Math.Atan2(Vector3d.CrossProduct(u, v) * n, u * v);
    }

    private static object Refract(Vector3d vector, Vector3d normal, double ratio)
    {
        if (!(ratio > 0)) throw new ArgumentException("ratio must be positive.");
        Vector3d direction = VectorMath.Unit(vector), n = VectorMath.Unit(normal);
        double cos = -(direction * n);
        // The normal may point to either side.
        if (cos < 0) (cos, n) = (-cos, -n);
        double rest = 1 - ratio * ratio * (1 - cos * cos);
        return rest < 0 ? Array.Empty<object>() : (direction * ratio + n * (ratio * cos - Math.Sqrt(rest))) * vector.Length;
    }

    private static Vector3d Slerp(Vector3d a, Vector3d b, double t)
    {
        Vector3d u = VectorMath.Unit(a), v = VectorMath.Unit(b);
        var across = Vector3d.CrossProduct(u, v);
        double angle = Math.Atan2(across.Length, u * v), length = (1 - t) * a.Length + t * b.Length;
        // Opposite vectors have no shortest turn between them, so take a fixed one.
        if (across.Length < 1e-12) across = VectorMath.Frame(Point3d.Origin, u).XAxis;
        return VectorMath.Turn(u, VectorMath.Unit(across), angle * t) * length;
    }

    private static bool Within(double difference, double? tolerance, Units units) => tolerance is not < 0
        ? difference <= (tolerance ?? units.Tolerance) : throw new ArgumentException("tolerance must not be negative.");

    private static Vector3d[] RandomVectors(int count, int seed = 0)
    {
        if (count < 0) throw new ArgumentException("count must not be negative.");
        ExpansionBudget.Reserve(count);
        var vectors = new Vector3d[count];
        var random = new Rng(seed);
        for (int i = 0; i < count; i++) vectors[i] = Direction(ref random);
        return vectors;
    }

    private static Point3d[] Jitter(Point3d[] points, double amount, int seed = 0)
    {
        if (!(amount >= 0)) throw new ArgumentException("amount must not be negative.");
        var moved = new Point3d[points.Length];
        var random = new Rng(seed);
        // The cube root fills the sphere evenly instead of crowding its center.
        for (int i = 0; i < moved.Length; i++) moved[i] = points[i] + Direction(ref random) * (amount * Math.Cbrt(random.Next()));
        return moved;
    }

    // Slices of equal height have the same area on a sphere, so an even height is an even direction.
    private static Vector3d Direction(ref Rng random)
    {
        double z = random.Next(-1, 1), flat = Math.Sqrt(1 - z * z);
        var (sin, cos) = Math.SinCos(Math.Tau * random.Next());
        return new(flat * cos, flat * sin, z);
    }
}
