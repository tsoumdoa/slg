using Rhino.Geometry;

namespace Slg;

/// <summary>Closest points on shapes that are not curves.</summary>
internal static class QueryOps
{
    public static void Register(Dictionary<string, object> lib) =>
        lib["closest_point"] = (Native)(args => args is [var target, Point3d p] && p.IsValid
            ? Closest(target, p) : throw new ArgumentException("Expected closest_point(geometry, point)."));

    private static Point3d Closest(object target, Point3d point)
    {
        Point3d result;
        switch (target)
        {
            case Plane plane: result = plane.ClosestPoint(point); break;
            case Mesh m: result = m.ClosestPoint(point); break;
            default: throw new ArgumentException("Expected closest_point(geometry, point) with a curve, plane, mesh, solid, Brep or surface.");
        }
        return result.IsValid ? result : throw new ArgumentException("Could not find a closest point.");
    }
}
