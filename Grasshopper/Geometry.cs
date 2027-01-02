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
            [".center"] = Member("center", v => v switch { Circle c => c.Center, Rectangle3d r => r.Center, _ => null }),
            [".area"] = Member("area", v => v switch { Circle c => Math.PI * c.Radius * c.Radius, Rectangle3d r => r.Area, _ => null }),
            [".length"] = Member("length", v => v is Vector3d d ? d.Length : null),
            ["move"] = (Native)Move,
            ["extrude"] = (Native)(args => args switch
            {
                [var profile, Vector3d v] when v.IsValid && !v.IsZero =>
                    WithCurve(profile, curve => Surface.CreateExtrusion(curve, v)
                        ?? throw new InvalidOperationException("Could not extrude this curve.")),
                _ => throw Expected("extrude(curve, nonzero vector)")
            })
        };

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
        lib["type_of"] = (Native)(args => args is [var value]
            ? TypeName(value.GetType()) ?? "Unknown" : throw Expected("type_of(value)"));
        lib["is_type"] = (Native)(args => args is [var value, string name]
            ? SlgTypes.Is(TypeName(value.GetType()), name)
            : throw Expected("is_type(value, typeName)"));
        // Declared operations come first. An older function of the same name still serves the types that no
        // declaration takes.
        var units = new Units(modelUnitsPerMeter);
        foreach (var op in Catalog.HostOps(lib)) lib[op.Name] = op.Bind(units, lib.GetValueOrDefault(op.Name) as Delegate);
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
        static bool IsManaged(object item) => item is CurvePath or PolyMesh || item is object[] items && Array.Exists(items, IsManaged)
            || item is Tree tree && tree.Branches.Values.Any(branch => Array.Exists(branch, IsManaged));
        static object Item(object item) => item switch
        {
            CurvePath path => path.ToCurve(),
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
        if (typeof(CurvePath).IsAssignableFrom(type)) return "Curve";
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

    private static Native Member(string name, Func<object, object?> read) => args =>
        args is [var value] ? read(value) ?? throw Expected($"a valid .{name} receiver, got {TypeName(value.GetType()) ?? value.GetType().Name}")
            : throw Expected($".{name} without arguments");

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
        CurvePath path => path.ToCurve(),
        _ => throw Expected("a curve, circle, rectangle, line, arc or ellipse")
    };

    /// <summary>The value as a polyline, or null when it is curved.</summary>
    internal static PolyPath? AsPath(object profile) => CurvePath.Of(profile) as PolyPath;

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

    private static ArgumentException Expected(string signature) => new($"Expected {signature}.");
}
