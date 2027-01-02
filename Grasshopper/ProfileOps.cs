using Rhino.Geometry;

namespace Slg;

internal static class ProfileOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        double meter = (double)lib["meter"];
        lib["offset"] = (Native)(args => args switch
        {
            [var profile, double d] => Offset(profile, d, null, Geometry.Tolerance(null, meter)),
            [var profile, double d, Plane plane] => Offset(profile, d, plane, Geometry.Tolerance(null, meter)),
            [var profile, double d, double tol] => Offset(profile, d, null, Geometry.Tolerance(tol, meter)),
            [var profile, double d, Plane plane, double tol] => Offset(profile, d, plane, Geometry.Tolerance(tol, meter)),
            _ => throw new ArgumentException("Expected offset(profile, distance [, plane] [, tolerance]).")
        });
    }

    private static object[] Offset(object profile, double distance, Plane? supplied, double tolerance)
    {
        if (distance == 0 || !double.IsFinite(distance))
            throw new ArgumentException("Offset distance must be finite and nonzero.");
        return Geometry.WithCurve(profile, curve =>
        {
            Plane plane = supplied ?? (profile switch
            {
                Circle circle => circle.Plane,
                Arc arc => arc.Plane,
                Ellipse ellipse => ellipse.Plane,
                Rectangle3d rectangle => rectangle.Plane,
                _ when curve.IsLinear(tolerance) => Plane.WorldXY,
                _ when curve.TryGetPlane(out var detected, tolerance) => detected,
                _ => throw new ArgumentException("Offset requires a planar profile.")
            });
            // Only the orientation matters. Work through the start point so elevated
            // XY profiles can use world_xy without being projected onto the ground.
            plane.Origin = curve.PointAtStart;
            if (!plane.IsValid || !curve.IsInPlane(plane, tolerance))
                throw new ArgumentException("Expected a plane parallel to the profile. For tilted lines supply an explicit plane.");
            return Checked(curve.Offset(plane, distance, tolerance, CurveOffsetCornerStyle.Sharp),
                "Offset failed. Check distance, tolerance and self-intersections.");
        });
    }

    private static object[] Checked(Curve[]? curves, string message)
    {
        if (curves is { Length: > 0 } && curves.All(c => c is { IsValid: true }))
        {
            var result = new object[curves.Length];
            for (int i = 0; i < curves.Length; i++) result[i] = curves[i];
            return result;
        }
        if (curves != null) foreach (var curve in curves) curve?.Dispose();
        throw new ArgumentException(message);
    }
}
