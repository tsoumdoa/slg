using System.Runtime.CompilerServices;
using Rhino.Geometry;

[assembly: InternalsVisibleTo("Slg.GeometryTests")]

namespace Slg;

/// <summary>Any geometry. Operations that keep the type of what they receive take and return one.</summary>
public readonly record struct Shape(object Value);

/// <summary>Names the Rhino types in the language and adds the geometry operations to the catalogue.</summary>
internal static class HostTypes
{
    // Completion can ask for a name before any component exists, so nothing later is early enough.
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        const string profiles = "Line Circle Arc Ellipse Rectangle";
        Conversions.Register<Point3d>("Point", "Vector", v => v is Vector3d d ? new Point3d(d) : null, valid: p => p.IsValid);
        Conversions.Register<Vector3d>("Vector", "Point", v => v is Point3d p ? new Vector3d(p) : null, valid: d => d.IsValid);
        Conversions.Register<Plane>("Plane", "Point", v => v is Point3d p ? At(p) : null, valid: p => p.Origin.IsValid && p.ZAxis.IsValid);
        Conversions.Register<Line>("Line", valid: l => l.IsValid);
        Conversions.Register<Circle>("Circle");
        Conversions.Register<Arc>("Arc");
        Conversions.Register<Ellipse>("Ellipse");
        Conversions.Register<Rectangle3d>("Rectangle");
        Conversions.Register<Box>("Box");
        Conversions.Register<Sphere>("Sphere");
        Conversions.Register<Cylinder>("Cylinder");
        Conversions.Register<Interval>("Interval");
        Conversions.Register<Transform>("Transform");
        // A Rhino curve made from an analytic shape or a polyline lasts for one call.
        Conversions.Register<Curve>("Curve", profiles, v => v is Line or Circle or Arc or Ellipse or Rectangle3d or CurvePath ? Geometry.CopyCurve(v) : null);
        // This one remembers what it made from a Rhino curve. Making it from a shape costs less than remembering.
        Conversions.Register<CurvePath>("Curve", profiles, CurvePath.Of, to: c => c.Value, size: c => c.Size);
        Conversions.Register<PolyPath>("Curve", profiles, v => Geometry.AsPath(v), shared: true, size: p => p.Size);
        Conversions.Register<NurbsPath>("Curve", size: n => n.Size);
        Conversions.Register<PlanarRegion>("Curve", profiles, PlanarRegion.From, shared: true, to: r => r.Outline());
        Conversions.Register<OutlineSet>("Curve[]", from: OutlineSet.From, shared: true);
        Conversions.Register<Mesh>("Mesh", from: v => (v as PolyMesh)?.ToMesh(), shared: true);
        Conversions.Register<PolyMesh>("Mesh", from: v => v is Mesh m ? PolyMesh.From(m) : null, shared: true,
            size: m => m.Vertices.Length + m.FaceCount);
        Conversions.Register<Brep>("Brep", "Box Sphere Cylinder Surface", Geometry.AsBrep);
        Conversions.Register<Body>("Brep", "Box Sphere Cylinder Surface", Body.From, shared: true);
        Conversions.Register<Surface>("Surface", "Brep", SurfaceKit.OneFace, shared: true);
        Conversions.Register<Profile>("Curve", profiles, Profile.From, shared: true);
        Conversions.Register<PointTree>("Point[]", shared: true, from: PointTree.From);
        Conversions.Register<Network>("Curve[]", shared: true, from: Network.From);
        Conversions.Register<Shape>("Geometry", SlgTypes.Geometry, v => IsGeometry(v) ? new Shape(v) : null, to: s => s.Value);
        Catalog.Add([.. ArithmeticKit.All, .. VectorKit.All, .. CurveKit.All, .. RegionKit.All, .. SurfaceKit.All, .. SolidKit.All, .. MeshKit.All, .. FieldKit.All, .. NoiseKit.All, .. SpatialKit.All]);
    }

    private static Plane At(Point3d origin)
    {
        var plane = Plane.WorldXY;
        plane.Origin = origin;
        return plane;
    }

    private static bool IsGeometry(object value) => SlgTypes.Is(Geometry.TypeName(value.GetType()), "Geometry");
}
