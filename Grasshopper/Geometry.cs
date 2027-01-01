using System.Collections.Frozen;
using Rhino.Geometry;

namespace Slg;

/// <summary>All lengths are in the host model's units. No access to the active document.</summary>
public static class Geometry
{
    // Registrations capture scale-dependent tolerances, never the active document.
    // Retain a small working set even if a caller supplies arbitrary custom scales.
    private static readonly Dictionary<double, FrozenDictionary<string, object>> Libraries = new();
    private static readonly Queue<double> Scales = new();

    internal static IDisposable BeginSolve() => GeometrySolveCache.Begin();

    public static IReadOnlyDictionary<string, object> Library(double modelUnitsPerMeter)
    {
        if (!double.IsFinite(modelUnitsPerMeter) || modelUnitsPerMeter <= 0)
            throw new ArgumentOutOfRangeException(nameof(modelUnitsPerMeter));
        lock (Libraries)
        {
            if (Libraries.TryGetValue(modelUnitsPerMeter, out var cached)) return cached;
            var library = CreateLibrary(modelUnitsPerMeter);
            if (Libraries.Count == 4) Libraries.Remove(Scales.Dequeue());
            Libraries.Add(modelUnitsPerMeter, library);
            Scales.Enqueue(modelUnitsPerMeter);
            return library;
        }
    }

    private static FrozenDictionary<string, object> CreateLibrary(double modelUnitsPerMeter)
    {
        var lib = new Dictionary<string, object>
        {
            ["meter"] = modelUnitsPerMeter,
            ["x"] = Vector3d.XAxis,
            ["y"] = Vector3d.YAxis,
            ["z"] = Vector3d.ZAxis,
            ["origin"] = Point3d.Origin,
            ["point"] = (Native)(args => args switch
            {
                [double x, double y] when Finite(x, y) => new Point3d(x, y, 0),
                [double x, double y, double z] when Finite(x, y, z) => new Point3d(x, y, z),
                _ => throw Expected("point(x, y[, z])")
            }),
            ["vector"] = (Native)(args => args switch
            {
                [double x, double y] when Finite(x, y) => new Vector3d(x, y, 0),
                [double x, double y, double z] when Finite(x, y, z) => new Vector3d(x, y, z),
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
                [double r] when r > 0 && double.IsFinite(r) => new Circle(Point3d.Origin, r),
                [Point3d p, double r] when p.IsValid && r > 0 && double.IsFinite(r) => new Circle(p, r),
                _ => throw Expected("circle([center,] positive radius)")
            }),
            ["line"] = (Native)(args => args switch
            {
                [Point3d a, Point3d b] when a.IsValid && b.IsValid && a != b => new Line(a, b),
                [Point3d p, Vector3d direction, double distance] when p.IsValid && distance != 0 &&
                    p + VectorOps.Unit(direction) * distance is { IsValid: true } tip && tip != p => new Line(p, tip),
                _ => throw Expected("line(start, end) with distinct points or line(start, direction, nonzero length)")
            }),
            ["rec"] = (Native)(args => args switch
            {
                [double w, double h] => Rectangle(Point3d.Origin, w, h),
                [Point3d corner, double w, double h] => Rectangle(corner, w, h),
                _ => throw Expected("rec([corner: Point], width, height)")
            }),
            ["trim"] = (Native)(args => args switch
            {
                [var shape, double a, double b] when a >= 0 && a < b && b <= 1 => Trim(shape, a, b),
                _ => throw Expected("trim(curve, from, to) with 0 <= from < to <= 1")
            }),
            ["point_at"] = (Native)(args => args switch
            {
                [var profile, double t] when t is >= 0 and <= 1 => PointAt(profile, t),
                _ => throw Expected("point_at(profile, t) with 0 <= t <= 1")
            }),
            [".direction"] = Member("direction", v => v is Line l ? l.Direction : null),
            [".closed"] = Member("closed", v => v is Curve c ? GeometrySolveCache.IsClosed(c, static curve => curve.IsClosed) : null),
            [".corners"] = Member("corners", v => v is Rectangle3d r
                ? new object[] { r.Corner(0), r.Corner(1), r.Corner(2), r.Corner(3) } : null),
            [".diameter"] = Member("diameter", v => v is Circle c ? 2 * c.Radius : null),
            [".center"] = Member("center", v => v switch { Circle c => c.Center, Rectangle3d r => r.Center, _ => null }),
            [".area"] = Member("area", v => v switch { Circle c => Math.PI * c.Radius * c.Radius, Rectangle3d r => r.Area, _ => null }),
            [".width"] = Member("width", v => v is Rectangle3d r ? r.Width : null),
            [".height"] = Member("height", v => v is Rectangle3d r ? r.Height : null),
            [".radius"] = Member("radius", v => v is Circle c ? c.Radius : null),
            [".start"] = Member("start", v => v switch { Line l => l.From, Curve c => c.PointAtStart, _ => null }),
            [".end"] = Member("end", v => v switch { Line l => l.To, Curve c => c.PointAtEnd, _ => null }),
            [".length"] = Member("length", v => v switch
            {
                Line l => l.Length, Vector3d d => d.Length,
                Curve c => GeometrySolveCache.Length(c, static curve => curve.GetLength()),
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
                        ExpansionBudget.Reserve((long)n + 1);
                        if (curve.DivideByCount((int)n, true, out var points) == null || points == null)
                            throw new InvalidOperationException("Could not divide this curve.");
                        var boxed = new object[points.Length];
                        for (int i = 0; i < points.Length; i++) boxed[i] = points[i];
                        return boxed;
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

        lib["type_of"] = (Native)(args => args is [var value]
            ? TypeName(value.GetType()) ?? "Unknown" : throw Expected("type_of(value)"));
        lib["is_type"] = (Native)(args => args is [var value, string name]
            ? SlgTypes.Is(TypeName(value.GetType()), name)
            : throw Expected("is_type(value, typeName)"));
        VectorOps.Register(lib);
        PlaneOps.Register(lib);
        ShapeOps.Register(lib);
        CurveOps.Register(lib);
        TransformOps.Register(lib);
        ProfileOps.Register(lib);
        QueryOps.Register(lib);
        SurfaceOps.Register(lib);
        SolidOps.Register(lib);
        MeshOps.Register(lib);
        FaceOps.Register(lib);
        foreach (var (name, value) in lib.ToArray()) lib[name] = ForRhino(value);
        // Declared operations replace older functions. Members and operators extend them instead,
        // since each type brings its own.
        var units = new Units(modelUnitsPerMeter);
        foreach (var op in Catalog.Ops)
            lib[op.Name] = op.Bind(units, char.IsAsciiLetter(op.Name[0]) ? null : lib.GetValueOrDefault(op.Name) as Delegate);
        return lib.ToFrozenDictionary(StringComparer.Ordinal);
    }

    // The functions registered above only know Rhino's own curves and meshes.
    private static object ForRhino(object value)
    {
        return value switch
        {
            Native native => (Native)(args => native(Convert(args))),
            Raw raw => (Raw)(args => raw(Convert(args))),
            _ => value
        };

        static object[] Convert(object[] items) => Array.Exists(items, IsManaged) ? Array.ConvertAll(items, Item) : items;
        static bool IsManaged(object item) => item is PolyPath or PolyMesh || item is object[] items && Array.Exists(items, IsManaged)
            || item is Tree tree && tree.Branches.Values.Any(branch => Array.Exists(branch, IsManaged));
        static object Item(object item) => item switch
        {
            PolyPath path => path.ToCurve(),
            PolyMesh mesh => mesh.ToMesh(),
            object[] items => Convert(items),
            Tree tree => new Tree(tree.Branches.Select(branch => KeyValuePair.Create(branch.Key, Convert(branch.Value)))),
            _ => item
        };
    }

    internal static string? TypeName(Type? type)
    {
        if (type == typeof(Plane)) return "Plane";
        if (type == typeof(Box)) return "Box";
        if (type == typeof(Arc)) return "Arc";
        if (type == typeof(Interval)) return "Interval";
        if (type == typeof(Transform)) return "Transform";
        if (type == typeof(Color)) return "Color";
        if (type == typeof(string)) return "Text";
        if (typeof(Mesh).IsAssignableFrom(type) || type == typeof(PolyMesh)) return "Mesh";
        if (type == typeof(PolyPath)) return "Curve";
        if (typeof(Brep).IsAssignableFrom(type)) return "Brep";
        if (type == typeof(Sphere)) return "Sphere";
        if (type == typeof(Cylinder)) return "Cylinder";
        if (type == typeof(Ellipse)) return "Ellipse";
        if (type == typeof(Point3d)) return "Point";
        if (type == typeof(Vector3d)) return "Vector";
        if (type == typeof(Line)) return "Line";
        if (type == typeof(Circle)) return "Circle";
        if (type == typeof(Rectangle3d)) return "Rectangle";
        if (typeof(Curve).IsAssignableFrom(type)) return "Curve";
        if (typeof(Surface).IsAssignableFrom(type)) return "Surface";
        if (type == typeof(bool)) return "Boolean";
        if (type == typeof(double) || type == typeof(int) || type == typeof(float) || type == typeof(long)) return "Number";
        return null;
    }

    private static bool Finite(double x, double y, double z = 0) =>
        double.IsFinite(x) && double.IsFinite(y) && double.IsFinite(z);

    // Match the unit interval to the native parameter domain, not arc length.
    // Each edge of the rectangle's polyline spans one parameter unit.
    private static Point3d PointAt(object profile, double t)
    {
        var point = profile switch
        {
            Line l => l.PointAt(t),
            Rectangle3d r => r.PointAt(4 * t),
            Circle c => c.PointAt(2 * Math.PI * t),
            Curve c => c.PointAt(c.Domain.ParameterAt(t)),
            _ => throw Expected("point_at on a curve, circle, rectangle or line")
        };
        return point.IsValid ? point : throw Expected("a valid profile for point_at");
    }

    private static object Trim(object profile, double start, double end)
    {
        if (profile is Line line)
        {
            var segment = new Line(PointAt(line, start), PointAt(line, end));
            return segment.IsValid ? segment : throw Expected("a trim interval with distinct endpoints");
        }

        return WithCurve(profile, curve =>
        {
            var domain = curve.Domain;
            var a = domain.ParameterAt(start);
            var b = domain.ParameterAt(end);
            if (!(a < b)) throw Expected("a trim interval spanning distinct curve parameters");
            // Return an independent curve even when the full domain was requested.
            var result = start == 0 && end == 1 ? curve.DuplicateCurve() : curve.Trim(a, b);
            if (result is { IsValid: true }) return result;
            result?.Dispose();
            throw Expected("a valid curve and a nondegenerate trim interval");
        });
    }

    private static Rectangle3d Rectangle(Point3d corner, double width, double height)
    {
        if (!corner.IsValid) throw Expected("a valid corner for rec");
        if (!(width > 0 && height > 0 && Finite(width, height)))
            throw Expected("rec with positive finite width and height");
        var plane = Plane.WorldXY;
        plane.Origin = corner;
        return new Rectangle3d(plane, width, height);
    }

    private static Native Member(string name, Func<object, object?> read) => args =>
        args is [var value] ? read(value) ?? throw Expected($"a valid .{name} receiver, got {TypeName(value.GetType()) ?? value.GetType().Name}")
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

    // All modeling operations take a positive tolerance in model units.
    // Keep the fallback independent of the active document for headless evaluation.
    internal static double Tolerance(object? value, double meter) =>
        (value ?? meter * 0.00001) is double d && d > 0 && double.IsFinite(d)
            ? d : throw Expected("a positive finite tolerance in model units");

    // The caller owns the result. Never dispose a curve borrowed from a GH input.
    internal static Curve CopyCurve(object profile) => profile switch
    {
        Curve curve => curve.DuplicateCurve() ?? throw Expected("a duplicable curve"),
        Circle circle => new ArcCurve(circle),
        Arc arc => new ArcCurve(arc),
        Ellipse ellipse => ellipse.ToNurbsCurve() ?? throw Expected("a valid ellipse"),
        Rectangle3d rectangle => new PolylineCurve(rectangle.ToPolyline()),
        Line line => new LineCurve(line),
        PolyPath path => path.ToCurve(),
        _ => throw Expected("a curve, circle, rectangle, line, arc or ellipse")
    };

    /// <summary>The value as a polyline, or null when it is curved.</summary>
    internal static PolyPath? AsPath(object profile) => profile switch
    {
        PolyPath path => path,
        Line line => new PolyPath([line.From, line.To]),
        Rectangle3d r => new PolyPath([r.Corner(0), r.Corner(1), r.Corner(2), r.Corner(3), r.Corner(0)]),
        Curve curve when curve.TryGetPolyline(out var points) => new PolyPath([.. points]),
        _ => null
    };

    /// <summary>A new Brep for a box, sphere, cylinder or surface. The caller owns it.</summary>
    internal static Brep? AsBrep(object shape) => shape switch
    {
        Box box => Brep.CreateFromBox(box),
        Sphere sphere => Brep.CreateFromSphere(sphere),
        Cylinder cylinder when cylinder.IsFinite => Brep.CreateFromCylinder(cylinder, true, true),
        BrepFace face => face.DuplicateFace(false),
        Surface surface => surface.ToBrep(),
        _ => null
    };

    internal static T WithCurve<T>(object profile, Func<Curve, T> evaluate)
    {
        if (profile is Curve curve) return evaluate(curve);
        using var temporary = CopyCurve(profile);
        return evaluate(temporary);
    }

    internal static object WithCurve(object profile, Func<Curve, object> evaluate) =>
        WithCurve<object>(profile, evaluate);

    // Borrow existing Curves without duplicating; dispose only temporary curves
    // materialized from analytic structs. The callback must never retain or
    // dispose borrowed inputs.
    internal static T WithCurves<T>(object[] profiles, Func<Curve[], T> evaluate)
    {
        var curves = new Curve[profiles.Length];
        List<Curve>? owned = null;
        try
        {
            for (int i = 0; i < profiles.Length; i++)
            {
                if (profiles[i] is Curve existing) curves[i] = existing;
                else
                {
                    var temporary = CopyCurve(profiles[i]);
                    curves[i] = temporary;
                    (owned ??= new List<Curve>()).Add(temporary);
                }
            }
            return evaluate(curves);
        }
        finally
        {
            if (owned != null)
                foreach (var curve in owned) curve.Dispose();
        }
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
            if (items.Length >= 2 && items[0] is Point3d)
            {
                var polyline = new Polyline(items.Length);
                bool allPoints = true;
                for (int i = 0; i < items.Length; i++)
                {
                    if (items[i] is not Point3d pt) { allPoints = false; break; }
                    polyline.Add(pt);
                }
                if (allPoints && polyline.IsValid) return new PolylineCurve(polyline);
            }
        }
        throw Expected("polyline(points) with at least two points and no zero-length segments");
    }

    private static ArgumentException Expected(string signature) => new($"Expected {signature}.");
}
