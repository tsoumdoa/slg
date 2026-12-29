using Rhino.Geometry;

namespace Slg;

internal static class VectorOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        var point = (Native)lib["point"];
        var vector = (Native)lib["vector"];
        lib["point"] = (Native)(args => args switch
        {
            [Vector3d v] when v.IsValid => new Point3d(v.X, v.Y, v.Z),
            [double, double] or [double, double, double] => point(args),
            _ => throw Expected("point(x, y[, z]) or point(vector)")
        });
        lib["vector"] = (Native)(args => args switch
        {
            [Point3d p] when p.IsValid => p - Point3d.Origin,
            [Point3d a, Point3d b] when a.IsValid && b.IsValid => b - a,
            [double, double] or [double, double, double] => vector(args),
            _ => throw Expected("vector(x, y[, z]), vector(point) or vector(from: Point, to: Point)")
        });

        lib["unit"] = (Native)(args => args is [Vector3d v] ? Unit(v) : throw Expected("unit(vector)"));
        lib["amplitude"] = (Native)(args => args is [Vector3d v, double n] && double.IsFinite(n)
            ? Unit(v) * n : throw Expected("amplitude(vector, length)"));
        lib["distance"] = (Native)(args => args is [Point3d a, Point3d b] && a.IsValid && b.IsValid
            ? (b - a).Length : throw Expected("distance(from: Point, to: Point)"));
        lib["dot"] = Pair("dot", (a, b) => a * b);
        lib["cross"] = Pair("cross", (a, b) => Vector3d.CrossProduct(a, b));
        lib["angle"] = Pair("angle", (a, b) =>
        {
            var u = Unit(a);
            var v = Unit(b);
            return Math.Atan2(Vector3d.CrossProduct(u, v).Length, u * v);
        });
        lib["project_vector"] = Pair("project_vector", (v, axis) =>
        {
            var direction = Unit(axis);
            return (v * direction) * direction;
        });
        lib["lerp"] = (Native)(args => args switch
        {
            [double a, double b, double t] when double.IsFinite(a) && double.IsFinite(b) && double.IsFinite(t)
                => (1 - t) * a + t * b,
            [Point3d a, Point3d b, double t] when a.IsValid && b.IsValid && double.IsFinite(t)
                => (1 - t) * a + t * b,
            [Vector3d a, Vector3d b, double t] when a.IsValid && b.IsValid && double.IsFinite(t)
                => (1 - t) * a + t * b,
            _ => throw Expected("lerp(a, b, t) with two numbers, two points or two vectors and a finite factor")
        });
    }

    private static Native Pair(string name, Func<Vector3d, Vector3d, object> operation) => args =>
        args is [Vector3d a, Vector3d b] && a.IsValid && b.IsValid
            ? operation(a, b) : throw Expected($"{name}(a: Vector, b: Vector)");

    // Scale first so lengths for very large or very small directions remain representable.
    internal static Vector3d Unit(Vector3d v)
    {
        if (!v.IsValid || v.IsZero) throw Expected("a nonzero finite direction");
        double scale = Math.Max(Math.Abs(v.X), Math.Max(Math.Abs(v.Y), Math.Abs(v.Z)));
        var scaled = new Vector3d(v.X / scale, v.Y / scale, v.Z / scale);
        return scaled / scaled.Length;
    }

    private static ArgumentException Expected(string signature) => new($"Expected {signature}.");
}
