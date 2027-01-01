using Rhino.Geometry;
using Rhino.Geometry.Intersect;

namespace Slg;

internal static class QueryOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        double meter = (double)lib["meter"];
        lib["closest_point"] = (Native)(args => args is [var target, Point3d p] && p.IsValid
            ? Closest(target, p) : throw new ArgumentException("Expected closest_point(geometry, point)."));
        lib["intersections"] = (Native)(args => args.Length is 2 or 3
            ? Intersections(args[0], args[1], Geometry.Tolerance(args.ElementAtOrDefault(2), meter))
            : throw new ArgumentException("Expected intersections(curveA, curveB [, tolerance])."));
        lib["divide_length"] = (Native)(args => args is [var profile, double step] && step > 0 && double.IsFinite(step)
            ? Divide(profile, step) : throw new ArgumentException("Expected divide_length(curve, positive finite length)."));
    }

    private static Point3d Closest(object target, Point3d point)
    {
        Point3d result;
        switch (target)
        {
            case Line l:
                var direction = VectorMath.Unit(l.Direction);
                result = l.From + direction * Math.Clamp((point - l.From) * direction, 0, l.Length);
                break;
            case Plane plane: result = plane.ClosestPoint(point); break;
            case Rectangle3d rect: result = rect.ClosestPoint(point, false); break;
            case Circle c:
                var delta = c.Plane.ClosestPoint(point) - c.Center;
                result = delta.IsZero ? c.PointAt(0) : c.Center + c.Radius * VectorMath.Unit(delta);
                break;
            case Arc arc: result = ClosestArc(arc, point); break;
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
            case Curve or Ellipse:
                result = Geometry.WithCurve(target, curve =>
                    curve.ClosestPoint(point, out double t) ? curve.PointAt(t) : Point3d.Unset);
                break;
            default: throw new ArgumentException("Expected a curve, plane, sphere, mesh, Brep or surface.");
        }
        return result.IsValid ? result : throw new ArgumentException("Could not find a closest point.");
    }

    private static Point3d ClosestArc(Arc arc, Point3d point)
    {
        var plane = arc.Plane;
        if (!plane.Origin.IsValid || !plane.XAxis.IsValid || !plane.YAxis.IsValid
            || !(arc.Radius > 0 && double.IsFinite(arc.Radius))
            || !double.IsFinite(arc.StartAngle) || !double.IsFinite(arc.EndAngle))
            return Point3d.Unset;
        var delta = plane.ClosestPoint(point) - arc.Center;
        if (delta.IsZero) return arc.StartPoint;
        double angle = Math.Atan2(delta * plane.YAxis, delta * plane.XAxis);
        double start = arc.StartAngle;
        double span = arc.Angle;
        if (span < 0) { start = arc.EndAngle; span = -span; }
        double offset = (angle - start) % Math.Tau;
        if (offset < 0) offset += Math.Tau;
        if (offset <= span) return arc.PointAt(start + offset);
        var startPoint = arc.StartPoint;
        var endPoint = arc.EndPoint;
        return point.DistanceToSquared(startPoint) <= point.DistanceToSquared(endPoint) ? startPoint : endPoint;
    }

    private static object Intersections(object first, object second, double tolerance)
    {
        if (first is Line a && second is Line b) return SegmentHits(a, b, tolerance);
        return Geometry.WithCurve(first, left => Geometry.WithCurve(second, right =>
        {
            using var events = Intersection.CurveCurve(left, right, tolerance, tolerance)
                ?? throw new ArgumentException("Curve intersection failed.");
            var points = new List<object>(events.Count);
            foreach (var hit in events)
            {
                points.Add(hit.PointA);
                if (hit.IsOverlap) points.Add(hit.PointA2);
            }
            return points.ToArray();
        }));
    }

    // Work in distances along each segment. Return points on the first one,
    // even if the second misses it by less than the requested tolerance.
    private static object[] SegmentHits(Line a, Line b, double tolerance)
    {
        var u = VectorMath.Unit(a.Direction);
        var v = VectorMath.Unit(b.Direction);
        var normal = Vector3d.CrossProduct(u, v);
        var delta = b.From - a.From;
        double denominator = normal.SquareLength;
        // A tiny angle can still separate the ends of two long segments by
        // much more than the model tolerance. Test both projected limits.
        // A loose distance tolerance alone cannot make angled lines parallel.
        if (denominator == 0 || denominator <= 1e-28 && normal.Length * Math.Min(a.Length, b.Length) <= tolerance)
        {
            double start = delta * u, end = (b.To - a.From) * u;
            double lo = Math.Clamp(Math.Min(start, end), 0, a.Length);
            double hi = Math.Clamp(Math.Max(start, end), 0, a.Length);
            var p = a.From + lo * u;
            var endPoint = a.From + hi * u;
            bool nearStart = (p - Closest(b, p)).Length <= tolerance;
            bool nearEnd = (endPoint - Closest(b, endPoint)).Length <= tolerance;
            if (nearStart && nearEnd) return p == endPoint ? [p] : [p, endPoint];
            if (denominator == 0) return nearStart ? [p] : nearEnd ? [endPoint] : [];
        }

        double x = Math.Clamp(Vector3d.CrossProduct(delta, v) * normal / denominator, 0, a.Length);
        // Reproject if the infinite-lines solution lies beyond an endpoint.
        var q = Closest(b, a.From + x * u);
        var hit = Closest(a, q);
        return (hit - q).Length <= tolerance ? [hit] : [];
    }

    private static object Divide(object profile, double step) => profile switch
    {
        Line l => Samples(l.Length, step, false, t => l.PointAt(t)),
        Circle c => Samples(c.Circumference, step, true, t => c.PointAt(Math.Tau * t)),
        Arc a => Samples(a.Length, step, a.IsCircle, t => a.PointAt(a.AngleDomain.ParameterAt(t))),
        _ => Geometry.WithCurve(profile, curve =>
            Samples(GeometrySolveCache.Length(curve, static c => c.GetLength()), step,
                GeometrySolveCache.IsClosed(curve, static c => c.IsClosed), curve.PointAt, curve))
    };

    private static object[] Samples(double length, double step, bool closed, Func<double, Point3d> at,
        Curve? curve = null)
    {
        if (!double.IsFinite(length) || length <= 0)
            throw new ArgumentException("Expected a curve of positive finite length.");
        double spans = length / step;
        // Ignore rounding noise at an exact multiple, especially at a closed seam.
        double rounded = Math.Ceiling(spans - 1e-14 * spans);
        if (!double.IsFinite(rounded) || rounded > 100000)
            throw new ArgumentException("divide_length allows up to 100000 spans.");
        int count = Math.Max(1, (int)rounded);
        var result = new object[count + (closed ? 0 : 1)];
        double Fraction(int i) => i == count ? 1 : i * step / length;
        // Solve all arc-length inversions together instead of integrating the
        // entire native curve again for every single division point.
        double[]? parameters = null;
        if (curve != null)
        {
            if (result.Length == 1) return [curve.PointAtStart];
            var fractions = new double[result.Length];
            for (int i = 0; i < fractions.Length; i++) fractions[i] = Fraction(i);
            parameters = curve.NormalizedLengthParameters(fractions, 0);
            if (parameters?.Length != result.Length)
                throw new ArgumentException("Could not divide the curve by length.");
        }
        for (int i = 0; i < result.Length; i++)
        {
            var point = at(parameters?[i] ?? Fraction(i));
            if (!point.IsValid) throw new ArgumentException("Could not evaluate a division point.");
            result[i] = point;
        }
        return result;
    }
}
