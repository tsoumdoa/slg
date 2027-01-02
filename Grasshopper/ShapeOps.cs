using Rhino.Geometry;

namespace Slg;

// Keep analytic Rhino structs intact while moving them.
internal static class ShapeOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        var move = (Native)lib["move"];
        lib["move"] = (Native)(a => a is [Arc or Ellipse or Sphere or Box or Cylinder, ..]
            ? Translate(a[0], PlaneOps.Offset(a)) : move(a));
    }

    private static object Translate(object shape, Vector3d offset)
    {
        Plane Shift(Plane plane) { plane.Origin += offset; return plane; }
        switch (shape)
        {
            case Arc a: a.Plane = Shift(a.Plane); return a;
            case Ellipse e: return new Ellipse(Shift(e.Plane), e.Radius1, e.Radius2);
            case Sphere s: return new Sphere(Shift(s.EquatorialPlane), s.Radius);
            case Box b: return new Box(Shift(b.Plane), b.X, b.Y, b.Z);
            case Cylinder c: c.BasePlane = Shift(c.BasePlane); return c;
            default: throw new ArgumentException("Expected a movable shape.");
        }
    }
}
