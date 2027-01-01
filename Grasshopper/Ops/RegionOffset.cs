using Rhino.Geometry;

namespace Slg;

/// <summary>Any curve, kept as the value it is, so an exact circle or a polyline can take its own way.</summary>
internal readonly record struct Profile(object Value)
{
    internal static object? From(object value) =>
        value is Line or Circle or Arc or Ellipse or Rectangle3d or PolyPath or Curve ? new Profile(value) : null;
}

/// <summary>Moves closed outlines outward or inward. Open and freeform curves go through the Rhino kernel.</summary>
internal static class RegionOffset
{
    // A miter reaches this many distances from its corner. The rest of a sharper tip is cut off.
    private const double MiterLimit = 4;

    internal static object[] Offset(Profile profile, double distance, string corner, Plane? plane, double tolerance)
    {
        if (distance == 0) throw new ArgumentException("distance must be nonzero.");
        if (corner is not ("miter" or "round" or "bevel")) throw new ArgumentException("corner must be \"miter\", \"round\" or \"bevel\".");
        if (!(tolerance > 0)) throw new ArgumentException("tolerance must be positive.");
        if (profile.Value is Circle circle)
        {
            CheckParallel(plane, circle.Plane);
            return circle.Radius + distance > tolerance ? [new Circle(circle.Plane, circle.Radius + distance)] : [];
        }
        if (Geometry.AsPath(profile.Value) is { IsClosed: true } path)
        {
            var region = PlanarRegion.Of(path.Points);
            CheckParallel(plane, region.Plane);
            return Array.ConvertAll<PolyPath, object>(Offset(region, distance, corner, tolerance), p => p);
        }
        return Geometry.WithCurve(profile.Value, curve => Kernel(profile.Value, curve, distance, corner, plane, tolerance));
    }

    private static void CheckParallel(Plane? plane, Plane own)
    {
        if (plane is { } p && Vector3d.CrossProduct(VectorMath.Unit(p.ZAxis), own.ZAxis).Length > 1e-6)
            throw new ArgumentException("plane must be parallel to the curve.");
    }

    internal static PolyPath[] Offset(PlanarRegion outline, double distance, string corner, double tolerance)
    {
        var region = OutlineSet.Of(outline.Plane, outline.Corners);
        var loops = Outline.IsConvex(outline.Corners) ? region.Outlines
            : new Arrangement(region.Outlines, [], [], tolerance).Outlines(static (a, _) => (a & 1) != 0);
        var moved = Array.ConvertAll(loops, loop => Shift(loop, distance, corner));
        return region.Paths(new Arrangement(moved, [], [], tolerance).Outlines(static (a, _) => a > 0));
    }

    // Growing adds a strip along every edge and a wedge at every gap between two strips. Shrinking takes them away.
    // The sides where strips and wedges meet cancel out. What is left is one closed path that turns around the
    // result a positive number of times and around everything else zero or a negative number of times.
    private static Point2d[] Shift(Point2d[] outline, double distance, string corner)
    {
        var path = new List<Point2d>(3 * outline.Length);
        for (int i = 0; i < outline.Length; i++)
        {
            Point2d before = outline[i == 0 ? ^1 : i - 1], v = outline[i], after = outline[i + 1 == outline.Length ? 0 : i + 1];
            var (ax, ay) = Direction(before, v);
            var (bx, by) = Direction(v, after);
            // The inside is on the left, so the right side points outward.
            Point2d start = new(v.X + ay * distance, v.Y - ax * distance), end = new(v.X + by * distance, v.Y - bx * distance);
            double sin = ax * by - ay * bx, cos = ax * bx + ay * by;
            path.Add(start);
            if (Math.Abs(sin) < 1e-12 && cos > 0) continue;
            if (sin * distance <= 0 && cos > -1 + 1e-12) path.Add(v);
            else if (corner == "round")
            {
                double turn = Math.Atan2(Math.Abs(sin), cos) * Math.Sign(distance);
                int steps = (int)Math.Ceiling(PlanarRegion.CurvedSides * Math.Abs(turn) / Math.Tau - 1e-9);
                for (int k = 1; k < steps; k++)
                {
                    var (s, c) = Math.SinCos(turn * k / steps);
                    double nx = ay * c + ax * s, ny = -ax * c + ay * s;
                    path.Add(new(v.X + nx * distance, v.Y + ny * distance));
                }
            }
            else if (corner == "miter")
            {
                // Both moved edges run on for this many distances, up to the line that cuts the tip off.
                double half = Math.Sqrt(Math.Max(0, (1 + cos) / 2)), tip = Math.Sqrt(Math.Max(0, (1 - cos) / 2));
                bool whole = half * MiterLimit >= 1;
                double reach = (whole ? tip / half : (MiterLimit - half) / tip) * Math.Abs(distance);
                path.Add(new(start.X + ax * reach, start.Y + ay * reach));
                if (!whole) path.Add(new(end.X - bx * reach, end.Y - by * reach));
            }
            path.Add(end);
        }
        return [.. path];
    }

    private static (double X, double Y) Direction(Point2d a, Point2d b)
    {
        double x = b.X - a.X, y = b.Y - a.Y, length = Math.Sqrt(x * x + y * y);
        return (x / length, y / length);
    }

    private static object[] Kernel(object profile, Curve curve, double distance, string corner, Plane? supplied, double tolerance)
    {
        var style = corner switch
        {
            "round" => CurveOffsetCornerStyle.Round,
            "bevel" => CurveOffsetCornerStyle.Chamfer,
            _ => CurveOffsetCornerStyle.Sharp
        };
        Curve[]? moved;
        if (curve.IsClosed)
        {
            // Rhino takes the side from a point next to the curve, so growing works for both directions.
            var region = PlanarRegion.From(curve)!;
            CheckParallel(supplied, region.Plane);
            moved = curve.Offset(Beside(region, distance > 0), region.Plane.ZAxis, Math.Abs(distance), tolerance, style);
        }
        else
        {
            var plane = supplied ?? (profile switch
            {
                Arc arc => arc.Plane,
                _ when curve.IsLinear(tolerance) => Plane.WorldXY,
                _ when curve.TryGetPlane(out var detected, tolerance) => detected,
                _ => throw new ArgumentException("The curve must be planar.")
            });
            // Only the orientation matters. Work through the start point so elevated
            // XY profiles can use world_xy without being projected onto the ground.
            plane.Origin = curve.PointAtStart;
            if (!plane.IsValid || !curve.IsInPlane(plane, tolerance))
                throw new ArgumentException("plane must be parallel to the curve. A tilted line needs its own plane.");
            moved = curve.Offset(plane, distance, tolerance, style);
        }
        if (moved is { Length: > 0 } && moved.All(c => c is { IsValid: true })) return [.. moved];
        if (moved != null) foreach (var c in moved) c?.Dispose();
        throw new ArgumentException("The curve could not be offset. Try a smaller distance and check that it does not cross itself.");
    }

    // A point near the longest edge, on the outer or the inner side.
    private static Point3d Beside(PlanarRegion region, bool outside)
    {
        int longest = 0;
        for (int i = 1; i < region.Corners.Length; i++)
            if (Length(i) > Length(longest)) longest = i;
        Point2d a = region.Corners[longest], b = region.Corners[(longest + 1) % region.Corners.Length];
        double side = outside ? 0.05 : -0.05;
        return region.At((a.X + b.X) / 2 + (b.Y - a.Y) * side, (a.Y + b.Y) / 2 - (b.X - a.X) * side);

        double Length(int i) => Outline.Distance(region.Corners[i], region.Corners[(i + 1) % region.Corners.Length]);
    }
}
