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
        var library = new Dictionary<string, object>(VectorKit.Constants) { ["meter"] = modelUnitsPerMeter };
        var units = new Units(modelUnitsPerMeter);
        foreach (var op in Catalog.HostOps) library[op.Name] = op.Bind(units);
        return library.ToFrozenDictionary(StringComparer.Ordinal);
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

    private static ArgumentException Expected(string signature) => new($"Expected {signature}.");
}
