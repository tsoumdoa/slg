using Rhino.Geometry;

namespace Slg;

/// <summary>All lengths are in the host model's units. No access to the active document.</summary>
public static class Geometry
{
    public static IReadOnlyDictionary<string, object> Library(double modelUnitsPerMeter)
    {
        if (!double.IsFinite(modelUnitsPerMeter) || modelUnitsPerMeter <= 0)
            throw new ArgumentOutOfRangeException(nameof(modelUnitsPerMeter));

        return new Dictionary<string, object>
        {
            ["meter"] = modelUnitsPerMeter,
            ["x"] = Vector3d.XAxis,
            ["y"] = Vector3d.YAxis,
            ["z"] = Vector3d.ZAxis,
            ["origin"] = Point3d.Origin,
            ["point"] = (Native)(args => args switch
            {
                [double x, double y] => new Point3d(x, y, 0),
                [double x, double y, double z] => new Point3d(x, y, z),
                _ => throw Expected("point(x, y[, z])")
            }),
            ["vector"] = (Native)(args => args switch
            {
                [double x, double y] => new Vector3d(x, y, 0),
                [double x, double y, double z] => new Vector3d(x, y, z),
                _ => throw Expected("vector(x, y[, z])")
            }),
            [".x"] = Coordinate(0),
            [".y"] = Coordinate(1),
            [".z"] = Coordinate(2),
            ["+"] = (Native)(args => args switch
            {
                [Point3d p, Vector3d v] => p + v,
                [Vector3d v, Point3d p] => p + v,
                [Vector3d a, Vector3d b] => a + b,
                _ => throw Expected("point + vector or vector + vector")
            }),
            ["-"] = (Native)(args => args switch
            {
                [Vector3d v] => -v,
                [Point3d p, Vector3d v] => p - v,
                [Point3d a, Point3d b] => a - b,
                [Vector3d a, Vector3d b] => a - b,
                _ => throw Expected("point - vector, point - point or vector - vector")
            }),
            ["*"] = (Native)(args => args switch
            {
                [Vector3d v, double n] => v * n,
                [double n, Vector3d v] => v * n,
                _ => throw Expected("vector * number or number * vector")
            }),
            ["/"] = (Native)(args => args switch
            {
                [Vector3d v, double n] when n != 0 => v / n,
                _ => throw Expected("vector / nonzero number")
            }),
            ["circle"] = (Native)(args => args switch
            {
                [double r] when r > 0 => new Circle(Point3d.Origin, r),
                [Point3d p, double r] when r > 0 => new Circle(p, r),
                _ => throw Expected("circle([center,] positive radius)")
            }),
            ["line"] = (Native)(args => args switch
            {
                [Point3d a, Point3d b] when a != b => new Line(a, b),
                _ => throw Expected("line(start, end) with distinct points")
            }),
            ["rec"] = (Native)(args => args switch
            {
                [double w, double h] => Rectangle(Point3d.Origin, w, h),
                [Point3d corner, double w, double h] => Rectangle(corner, w, h),
                _ => throw Expected("rec([corner: Point], width, height)")
            }),
            ["trim"] = (Native)(args => args switch
            {
                [var shape, double a, double b] when a >= 0 && a < b && b <= 1 =>
                    shape is Line l ? new Line(l.PointAt(a), l.PointAt(b)) :
                        WithCurve(shape, c => c.Trim(c.Domain.ParameterAt(a), c.Domain.ParameterAt(b))
                            ?? throw new InvalidOperationException("trim could not produce a curve.")),
                _ => throw Expected("trim(curve, from, to) with 0 <= from < to <= 1")
            }),
            [".center"] = Member("center", v => v switch { Circle c => c.Center, Rectangle3d r => r.Center, _ => null }),
            [".area"] = Member("area", v => v switch { Circle c => Math.PI * c.Radius * c.Radius, Rectangle3d r => r.Area, _ => null }),
            [".width"] = Member("width", v => v is Rectangle3d r ? r.Width : null),
            [".height"] = Member("height", v => v is Rectangle3d r ? r.Height : null),
            [".radius"] = Member("radius", v => v is Circle c ? c.Radius : null),
            [".start"] = Member("start", v => v switch { Line l => l.From, Curve c => c.PointAtStart, _ => null }),
            [".end"] = Member("end", v => v switch { Line l => l.To, Curve c => c.PointAtEnd, _ => null }),
            [".length"] = Member("length", v => v switch
            {
                Line l => l.Length, Vector3d d => d.Length, Curve c => c.GetLength(),
                Circle c => c.Circumference, Rectangle3d r => r.Circumference, _ => null
            }),
            ["move"] = (Native)Move,
            ["polyline"] = (Raw)(args => args is [var points]
                ? MakePolyline(points) : throw Expected("polyline(points)")),
            ["divide"] = (Native)(args => args switch
            {
                [var profile, double n] when n is >= 1 and <= 100000 && n == Math.Truncate(n)
                    => WithCurve(profile, curve =>
                    {
                        if (curve.DivideByCount((int)n, true, out var points) == null || points == null)
                            throw new InvalidOperationException("Could not divide this curve.");
                        return points.Cast<object>().ToArray();
                    }),
                _ => throw Expected("divide(curve, count) with an integer count from 1 to 100000")
            }),
            ["extrude"] = (Native)(args => args switch
            {
                [var profile, Vector3d v] when v.IsValid && !v.IsZero =>
                    WithCurve(profile, curve => Surface.CreateExtrusion(curve, v)
                        ?? throw new InvalidOperationException("Could not extrude this curve.")),
                _ => throw Expected("extrude(curve, nonzero vector)")
            })
        };
    }

    private static Rectangle3d Rectangle(Point3d corner, double width, double height)
    {
        if (!(width > 0 && height > 0 && double.IsFinite(width) && double.IsFinite(height)))
            throw Expected("rec with positive finite width and height");
        var plane = Plane.WorldXY;
        plane.Origin = corner;
        return new Rectangle3d(plane, width, height);
    }

    private static Native Member(string name, Func<object, object?> read) => args =>
        args is [var value] ? read(value) ?? throw Expected($"a valid .{name} receiver, got {value.GetType().Name}")
            : throw Expected($".{name} without arguments");

    private static Native Coordinate(int index) => args => args switch
    {
        [Point3d p] => p[index],
        [Vector3d v] => v[index],
        _ => throw Expected("a point or vector for coordinate access")
    };

    private static object Move(object[] args)
    {
        if (args is not [var geometry, Vector3d v] || !v.IsValid)
            throw Expected("move(geometry, vector)");

        // Struct patterns unbox a copy. Reference geometry requires a deep copy.
        switch (geometry)
        {
            case Point3d point:
                return point + v;
            case Line line:
                return new Line(line.From + v, line.To + v);
            case Circle circle when circle.Translate(v):
                return circle;
            case Rectangle3d rectangle:
                var plane = rectangle.Plane;
                plane.Origin += v;
                return new Rectangle3d(plane, rectangle.X, rectangle.Y);
            case GeometryBase source:
                var copy = source.Duplicate();
                if (copy != null && copy.Translate(v)) return copy;
                copy?.Dispose();
                throw new InvalidOperationException("Could not translate this geometry.");
            default:
                throw Expected("move(geometry, vector)");
        }
    }

    private static object WithCurve(object profile, Func<Curve, object> evaluate)
    {
        if (profile is Curve curve) return evaluate(curve);
        using Curve temporary = profile switch
        {
            Circle circle => new ArcCurve(circle),
            Rectangle3d rectangle => new PolylineCurve(rectangle.ToPolyline()),
            Line line => new LineCurve(line),
            _ => throw Expected("a curve, circle or line")
        };
        return evaluate(temporary);
    }

    // Consume exactly the innermost point list and retain all enclosing paths.
    private static object MakePolyline(object value)
    {
        if (value is Tree tree)
            return new Tree(tree.Branches.Select(branch =>
            {
                var result = MakePolyline(branch.Value);
                return KeyValuePair.Create(branch.Key, result as object[] ?? [result]);
            }));

        if (value is object[] items)
        {
            if (items.Length == 0) return Array.Empty<object>();
            if (items.All(item => item is object[])) return items.Select(MakePolyline).ToArray();
            if (items.Length >= 2 && items.All(item => item is Point3d))
            {
                var polyline = new Polyline(items.Cast<Point3d>());
                if (polyline.IsValid) return new PolylineCurve(polyline);
            }
        }
        throw Expected("polyline(points) with at least two points and no zero-length segments");
    }

    private static ArgumentException Expected(string signature) => new($"Expected {signature}.");
}
