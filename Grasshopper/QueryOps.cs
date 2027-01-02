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
            case Sphere s:
                result = s.Center + s.Radius * (point == s.Center ? s.EquatorialPlane.XAxis : VectorMath.Unit(point - s.Center));
                break;
            case Mesh m: result = m.ClosestPoint(point); break;
            case Brep b: result = b.ClosestPoint(point); break;
            case BrepFace face:
                if (face.IsSurface)
                {
                    result = face.ClosestPoint(point, out double fu, out double fv) ? face.PointAt(fu, fv) : Point3d.Unset;
                }
                else if (GeometrySolveCache.TryGetOrCreateTrimmedFacePatch(face, out var cachedPatch))
                {
                    result = cachedPatch?.ClosestPoint(point) ?? Point3d.Unset;
                }
                else
                {
                    // Surface.ClosestPoint ignores trims.
                    using var patch = face.DuplicateFace(false);
                    result = patch?.ClosestPoint(point) ?? Point3d.Unset;
                }
                break;
            case Surface surface:
                result = surface.ClosestPoint(point, out double u, out double v) ? surface.PointAt(u, v) : Point3d.Unset;
                break;
            default: throw new ArgumentException("Expected closest_point(geometry, point) with a curve, plane, sphere, mesh, Brep or surface.");
        }
        return result.IsValid ? result : throw new ArgumentException("Could not find a closest point.");
    }
}
