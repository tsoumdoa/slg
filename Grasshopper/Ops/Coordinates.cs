using Rhino.Geometry;

namespace Slg;

/// <summary>Number functions for points and vectors, which apply to each coordinate like in a shader. A
/// function is a type here, so the compiler writes it out for every coordinate without calling a delegate.</summary>
internal static class CoordinateKit
{
    private interface IOne { static abstract double Of(double n); }
    private interface ITwo { static abstract double Of(double n, double other); }
    private interface IThree { static abstract double Of(double n, double low, double high); }

    private readonly struct Abs : IOne { public static double Of(double n) => Math.Abs(n); }
    private readonly struct Floor : IOne { public static double Of(double n) => Math.Floor(n); }
    private readonly struct Ceil : IOne { public static double Of(double n) => Math.Ceiling(n); }
    private readonly struct Trunc : IOne { public static double Of(double n) => Math.Truncate(n); }
    private readonly struct Fract : IOne { public static double Of(double n) => n - Math.Floor(n); }
    private readonly struct Sign : IOne { public static double Of(double n) => Math.Sign(n); }
    private readonly struct Min : ITwo { public static double Of(double n, double other) => Math.Min(n, other); }
    private readonly struct Max : ITwo { public static double Of(double n, double other) => Math.Max(n, other); }

    private readonly struct Mod : ITwo
    {
        public static double Of(double n, double divisor) => divisor != 0 ? n - divisor * Math.Floor(n / divisor)
            : throw new ArgumentException("divisor must not be 0.");
    }

    private readonly struct Snap : ITwo
    {
        public static double Of(double n, double step) => step != 0 ? step * Math.Round(n / step, MidpointRounding.AwayFromZero)
            : throw new ArgumentException("step must not be 0.");
    }

    private readonly struct Clamp : IThree
    {
        public static double Of(double n, double low, double high) => low <= high ? Math.Clamp(n, low, high)
            : throw new ArgumentException("low must not be greater than high.");
    }

    private readonly struct Smoothstep : IThree
    {
        public static double Of(double n, double low, double high)
        {
            if (low == high) throw new ArgumentException("low and high must be different.");
            double t = Math.Clamp((n - low) / (high - low), 0, 1);
            return t * t * (3 - 2 * t);
        }
    }

    private static readonly string[] Pairs =
    [
        .. Twice("(a: Point, b: Number|Point) → Point"), "(a: Number, b: Point) → Point",
        .. Twice("(a: Vector, b: Number|Vector) → Vector"), "(a: Number, b: Vector) → Vector",
        "(points: Point[]) → Point", "(vectors: Vector[]) → Vector"
    ];

    // For a function that takes numbers and one that takes another point or vector.
    private static string[] Twice(params string[] texts) => [.. texts.SelectMany(text => new[] { text, text })];

    internal static readonly Op[] All =
    [
        new("abs", "Every coordinate without its sign.", "abs(vector(-3, 4))", Each<Abs>()),
        new("floor", "Round every coordinate down.", "floor(point(2.7, -1.2))", Each<Floor>()),
        new("ceil", "Round every coordinate up.", "ceil(point(2.7, -1.2))", Each<Ceil>()),
        new("round", "Round every coordinate to a whole number or to a number of digits.", "round(point(1.26, 2.5), 1)",
            (Point3d point, int digits = 0) => new Point3d(Round(point.X, digits), Round(point.Y, digits), Round(point.Z, digits)),
            (Vector3d vector, int digits = 0) => new Vector3d(Round(vector.X, digits), Round(vector.Y, digits), Round(vector.Z, digits))),
        new("trunc", "Drop the digits after the point of every coordinate.", "trunc(point(2.7, -1.2))", Each<Trunc>()),
        new("fract", "What remains of every coordinate after rounding it down.", "fract(point(2.7, -1.2))", Each<Fract>()),
        new("sign", "-1, 0 or 1 for every coordinate.", "sign(vector(-3, 4))", Each<Sign>()),
        new("mod", "The remainder of every coordinate, which repeats space like tiles.", "mod(point(7, -1), 5)",
            (Point3d point, Point3d divisor) => Each<Mod>(point, divisor), (Point3d point, double divisor) => Each<Mod>(point, divisor),
            (Vector3d vector, Vector3d divisor) => Each<Mod>(vector, divisor), (Vector3d vector, double divisor) => Each<Mod>(vector, divisor))
            { Shows = Twice("(point: Point, divisor: Number|Point) → Point",
                "(vector: Vector, divisor: Number|Vector) → Vector") },
        new("snap", "Move every coordinate to the nearest multiple of a step.", "snap(point(7, 12), 5)",
            (Point3d point, Point3d step) => Each<Snap>(point, step), (Point3d point, double step) => Each<Snap>(point, step),
            (Vector3d vector, Vector3d step) => Each<Snap>(vector, step), (Vector3d vector, double step) => Each<Snap>(vector, step))
            { Shows = Twice("(point: Point, step: Number|Point) → Point",
                "(vector: Vector, step: Number|Vector) → Vector") },
        new("min", "The smaller of each coordinate.", "min(point(1, 5), point(3, 2))", Extreme<Min>())
            { Shows = Pairs },
        new("max", "The larger of each coordinate.", "max(point(1, 5), point(3, 2))", Extreme<Max>())
            { Shows = Pairs },
        new("clamp", "Keep every coordinate between two limits.", "clamp(point(-2, 12), 0, 10)",
            (Point3d point, double low = 0, double high = 1) => Each<Clamp>(point, low, high),
            (Point3d point, Point3d low, Point3d high) => Each<Clamp>(point, low, high),
            (Vector3d vector, double low = 0, double high = 1) => Each<Clamp>(vector, low, high),
            (Vector3d vector, Vector3d low, Vector3d high) => Each<Clamp>(vector, low, high))
            { Shows = Twice("(point: Point, [low: Number|Point = 0], [high: Number|Point = 1]) → Point",
                "(vector: Vector, [low: Number|Vector = 0], [high: Number|Vector = 1]) → Vector") },
        new("smoothstep", "Rise smoothly from 0 to 1 while a coordinate passes from low to high.", "smoothstep(point(2, 5), 0, 10)",
            (Point3d point, double low, double high) => Each<Smoothstep>(point, low, high),
            (Point3d point, Point3d low, Point3d high) => Each<Smoothstep>(point, low, high),
            (Vector3d vector, double low, double high) => Each<Smoothstep>(vector, low, high),
            (Vector3d vector, Vector3d low, Vector3d high) => Each<Smoothstep>(vector, low, high))
            { Shows = Twice("(point: Point, low: Number|Point, high: Number|Point) → Point",
                "(vector: Vector, low: Number|Vector, high: Number|Vector) → Vector") },
        new("lerp", "Go straight from one value to another. t is 0 at the first and 1 at the second.", "lerp(origin, point(4m, 2m), 0.5)",
            (Point3d a, Point3d b, double t) => (1 - t) * a + t * b,
            (Vector3d a, Vector3d b, double t) => (1 - t) * a + t * b),
        // The kit for numbers will declare this one.
        new("lerp", "Go straight from one number to another.", "lerp(2, 10, 0.5)", (double a, double b, double t) => (1 - t) * a + t * b),

        // Script adds numbers itself and only passes other lists on.
        new("sum", "Add all items.", "sum([vector(1, 2), vector(3, 4)])",
            (double[] items) => items.Sum(), (Point3d[] points) => new Point3d(Total(points)), (Vector3d[] vectors) => Total(vectors)),
        new("average", "The mean of all items. For points it is their center.", "average([origin, point(4m, 2m)])",
            (double[] items) => items.Length > 0 ? (object)items.Average() : Array.Empty<object>(),
            (Point3d[] points) => new Point3d(Total(points) / points.Length),
            (Vector3d[] vectors) => Total(vectors) / vectors.Length)
            { Shows = ["(items: Number[]) → Number", "(points: Point[]) → Point", "(vectors: Vector[]) → Vector"] },

        new("==", "Whether two values are exactly equal. near allows for rounding.", "origin == point(0, 0)",
            (Point3d a, Point3d b) => a == b, (Vector3d a, Vector3d b) => a == b, (Color a, Color b) => a.ToArgb() == b.ToArgb()),
        new("!=", "Whether two values differ at all. near allows for rounding.", "origin != point(0, 1)",
            (Point3d a, Point3d b) => a != b, (Vector3d a, Vector3d b) => a != b, (Color a, Color b) => a.ToArgb() != b.ToArgb()),

        // Each of these keeps two coordinates.
        new(".xy", "The x and y coordinates, with z at 0.", "point(3, 4, 5).xy",
            (Point3d point) => new Point3d(point.X, point.Y, 0), (Vector3d vector) => new Vector3d(vector.X, vector.Y, 0)),
        new(".yz", "The y and z coordinates, with x at 0.", "point(3, 4, 5).yz",
            (Point3d point) => new Point3d(0, point.Y, point.Z), (Vector3d vector) => new Vector3d(0, vector.Y, vector.Z)),
        new(".xz", "The x and z coordinates, with y at 0.", "point(3, 4, 5).xz",
            (Point3d point) => new Point3d(point.X, 0, point.Z), (Vector3d vector) => new Vector3d(vector.X, 0, vector.Z)),
    ];

    private static Delegate[] Each<F>() where F : struct, IOne =>
    [
        (Point3d point) => new Point3d(F.Of(point.X), F.Of(point.Y), F.Of(point.Z)),
        (Vector3d vector) => new Vector3d(F.Of(vector.X), F.Of(vector.Y), F.Of(vector.Z))
    ];

    private static Point3d Each<F>(Point3d a, Point3d b) where F : struct, ITwo => new(F.Of(a.X, b.X), F.Of(a.Y, b.Y), F.Of(a.Z, b.Z));
    private static Point3d Each<F>(Point3d a, double n) where F : struct, ITwo => new(F.Of(a.X, n), F.Of(a.Y, n), F.Of(a.Z, n));
    private static Vector3d Each<F>(Vector3d a, Vector3d b) where F : struct, ITwo => new(F.Of(a.X, b.X), F.Of(a.Y, b.Y), F.Of(a.Z, b.Z));
    private static Vector3d Each<F>(Vector3d a, double n) where F : struct, ITwo => new(F.Of(a.X, n), F.Of(a.Y, n), F.Of(a.Z, n));

    private static Point3d Each<F>(Point3d p, Point3d a, Point3d b) where F : struct, IThree =>
        new(F.Of(p.X, a.X, b.X), F.Of(p.Y, a.Y, b.Y), F.Of(p.Z, a.Z, b.Z));
    private static Point3d Each<F>(Point3d p, double a, double b) where F : struct, IThree => new(F.Of(p.X, a, b), F.Of(p.Y, a, b), F.Of(p.Z, a, b));
    private static Vector3d Each<F>(Vector3d v, Vector3d a, Vector3d b) where F : struct, IThree =>
        new(F.Of(v.X, a.X, b.X), F.Of(v.Y, a.Y, b.Y), F.Of(v.Z, a.Z, b.Z));
    private static Vector3d Each<F>(Vector3d v, double a, double b) where F : struct, IThree => new(F.Of(v.X, a, b), F.Of(v.Y, a, b), F.Of(v.Z, a, b));

    private static Delegate[] Extreme<F>() where F : struct, ITwo =>
    [
        (Point3d a, Point3d b) => Each<F>(a, b), (Point3d a, double b) => Each<F>(a, b), (double a, Point3d b) => Each<F>(b, a),
        (Vector3d a, Vector3d b) => Each<F>(a, b), (Vector3d a, double b) => Each<F>(a, b), (double a, Vector3d b) => Each<F>(b, a),
        // The overload for numbers comes first and takes the empty list.
        (Point3d[] points) =>
        {
            var found = points[0];
            foreach (var p in points) found = Each<F>(found, p);
            return found;
        },
        (Vector3d[] vectors) =>
        {
            var found = vectors[0];
            foreach (var v in vectors) found = Each<F>(found, v);
            return found;
        }
    ];

    private static double Round(double n, int digits) => digits is >= 0 and <= 15 ? Math.Round(n, digits, MidpointRounding.AwayFromZero)
        : throw new ArgumentException("digits must be between 0 and 15.");

    private static Vector3d Total(Vector3d[] vectors)
    {
        double x = 0, y = 0, z = 0;
        foreach (var v in vectors) { x += v.X; y += v.Y; z += v.Z; }
        return new(x, y, z);
    }

    private static Vector3d Total(Point3d[] points)
    {
        double x = 0, y = 0, z = 0;
        foreach (var p in points) { x += p.X; y += p.Y; z += p.Z; }
        return new(x, y, z);
    }
}
