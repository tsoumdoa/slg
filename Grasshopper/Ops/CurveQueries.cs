using Rhino.Geometry;

namespace Slg;

/// <summary>Points, directions, frames and distances on curves.</summary>
internal static class CurveQueries
{
    private const int Most = 100_000;

    internal static readonly Op[] All =
    [
        // Lines, circles and arcs answer directly. They show the signature for curves, so it appears once.
        new("point_at", "The point at a position from 0 to 1 along the curve's own parameter. Every side of a polyline or a rectangle "
            + "takes an equal share of it, whatever its length.", "circle(2m)\n  |> point_at(0.25)",
            (Line line, double t) => At(line, Position(t)),
            (Circle circle, double t) => OvalPath.At(circle.Plane, circle.Radius, circle.Radius, Position(t) * Math.Tau),
            (Arc arc, double t) => OvalPath.At(arc.Plane, arc.Radius, arc.Radius, arc.AngleDomain.ParameterAt(Position(t))))
            { Shows = ["(curve: Curve, t) → Point", "(curve: Curve, t) → Point", "(curve: Curve, t) → Point"] },
        new("point_at", "The point at a position on any other curve.", "rec(3m, 2m)\n  |> point_at(0.25)",
            (CurvePath curve, double t) => curve.At(Position(t))),
        new("point_at_length", "The point at a distance along a curve.", "circle(2m)\n  |> point_at_length(1m)",
            (CurvePath curve, double length) => curve.At(AtLength(curve, length))),
        new("divide", "Points that divide a curve into parts of equal length. An open curve has one point more than it has parts.",
            "circle(2m)\n  |> divide(12)", (CurvePath curve, int count) => Array.ConvertAll(Divide(curve, count), curve.At)),
        new("divide_length", "Points at every step of this length along a curve. The last part of an open curve can be shorter.",
            "circle(2m)\n  |> divide_length(500mm)", DivideLength),
        new("tangent_at", "The direction of a curve at a position from 0 to 1, as a unit vector. A corner has the direction of the side after it.",
            "circle(2m)\n  |> tangent_at(0.25)", (CurvePath curve, double t) => curve.Tangent(Position(t))),
        new("curvature_at", "How sharply a curve bends at a position from 0 to 1: one divided by the radius there. A straight line has 0.",
            "circle(2m)\n  |> curvature_at(0.25)", (CurvePath curve, double t) => Curvature(curve, Position(t))),
        new("frame_at", "A plane across a curve at a position from 0 to 1. Its normal follows the curve and its y axis points up.",
            "circle(2m)\n  |> frame_at(0.25)", (CurvePath curve, double t) => Upright(curve.At(Position(t)), curve.Tangent(t))),
        new("frames", "Planes across a curve at the points of divide. They turn as little as possible from one to the next, which suits ribs and sweeps.",
            "circle(2m)\n  |> frames(12)", Frames),
        new("closest_point", "The point on a shape that is closest to another point.", "circle(2m)\n  |> closest_point(point(3m, 1m))",
            (Line line, Point3d point) => Closest(line, point),
            (Circle circle, Point3d point) => OvalPath.Closest(circle.Plane, circle.Radius, 0, Math.Tau, point),
            (Arc arc, Point3d point) => OvalPath.Closest(arc.Plane, arc.Radius, arc.AngleDomain.T0, arc.AngleDomain.T1 - arc.AngleDomain.T0, point))
            { Shows = ["(curve: Curve, point: Point) → Point", "(curve: Curve, point: Point) → Point", "(curve: Curve, point: Point) → Point"] },
        new("closest_point", "The closest point on any other curve.", "rec(3m, 2m)\n  |> closest_point(point(4m, 1m))",
            (CurvePath curve, Point3d point) => curve.At(curve.Closest(point))),
        new("closest_parameter", "The position from 0 to 1 where a curve is closest to a point, for use with point_at.",
            "circle(2m)\n  |> closest_parameter(point(3m, 1m))", (CurvePath curve, Point3d point) => curve.Closest(point)),
        new("distance", "The distance between a point and the closest place on a curve.", "distance(point(3m, 4m), circle(2m))",
            (Point3d point, CurvePath curve) => point.DistanceTo(curve.At(curve.Closest(point))),
            (CurvePath curve, Point3d point) => point.DistanceTo(curve.At(curve.Closest(point)))),
        new("intersections", "The points where two curves meet, in the direction of the first. Where they run together, both ends of that stretch.",
            "circle(2m)\n  |> intersections(line(origin, point(3m, 1m)))",
            (CurvePath curve, CurvePath other, Units units, double? tolerance = null) => Crossings.Of(curve, other, Tolerance(tolerance, units))),
    ];

    internal static double Tolerance(double? given, Units units) => given is not { } tolerance ? units.Tolerance
        : tolerance > 0 ? tolerance : throw new ArgumentException("tolerance must be positive.");

    private static double Position(double t) => t is >= 0 and <= 1 ? t : throw new ArgumentException("t must be between 0 and 1.");

    private static Point3d At(Line line, double t) => t == 1 ? line.To : line.From + (line.To - line.From) * t;

    private static Point3d Closest(Line line, Point3d point)
    {
        SegmentTree.Distance(point, line.From, line.To, out double along);
        return At(line, along);
    }

    private static double AtLength(CurvePath curve, double length)
    {
        double total = curve.Length;
        // A length that was calculated from the total can miss it by rounding.
        return length >= -1e-9 * total && length <= total * (1 + 1e-9) ? curve.AtLength(length)
            : throw new ArgumentException($"length must be between 0 and the length of the curve, {CurveKit.Shown(total)}.");
    }

    private static double[] Divide(CurvePath curve, int count)
    {
        if (count is < 1 or > Most) throw new ArgumentException($"count must be from 1 to {Most}.");
        return Positions(curve, curve.Length / count, count);
    }

    private static Point3d[] DivideLength(CurvePath curve, double length)
    {
        CurveKit.Positive(length, "length");
        double parts = curve.Length / length;
        // Ignore rounding at an exact multiple, which would add a point next to the last one.
        double whole = Math.Ceiling(parts - 1e-12 * parts);
        if (whole > Most) throw new ArgumentException($"divide_length makes up to {Most} parts. Use a greater length.");
        return Array.ConvertAll(Positions(curve, length, Math.Max(1, (int)whole)), curve.At);
    }

    // Positions at every step. An open curve also has its end.
    private static double[] Positions(CurvePath curve, double step, int count)
    {
        var lengths = new double[curve.IsClosed ? count : count + 1];
        for (int i = 0; i < lengths.Length; i++) lengths[i] = i == count ? curve.Length : i * step;
        return curve.AtLengths(lengths);
    }

    private static double Curvature(CurvePath curve, double t)
    {
        curve.Derive(t, out var first, out var second);
        double speed = first.Length;
        return Vector3d.CrossProduct(first, second).Length / (speed * speed * speed);
    }

    /// <summary>A plane with this normal whose y axis points up as far as it can.</summary>
    private static Plane Upright(Point3d origin, Vector3d normal)
    {
        // Seen along a vertical curve, up is the world y axis, as on the world XY plane.
        var up = Math.Abs(normal.Z) > 1 - 1e-9 ? Vector3d.YAxis : Vector3d.ZAxis;
        var x = VectorMath.Unit(Vector3d.CrossProduct(up, normal));
        return VectorMath.Of(origin, x, Vector3d.CrossProduct(normal, x), normal);
    }

    private static Plane[] Frames(CurvePath curve, int count)
    {
        var positions = Divide(curve, count);
        bool closed = curve.IsClosed;
        var ups = new Vector3d[positions.Length];
        var place = curve.At(0);
        var ahead = curve.Tangent(0);
        var up = ups[0] = Upright(place, ahead).YAxis;
        // Carry the frame in small steps, because its turn between two planes depends on the way there.
        int steps = Math.Max(1, 512 / count);
        for (int i = 1; i <= count; i++)
        {
            double from = positions[i - 1], to = i < positions.Length ? positions[i] : 1;
            if (curve is PolyPath path)
            {
                // Between corners nothing turns. Visit the sides in between one by one.
                int first = path.Side(from) + 1, last = i < positions.Length ? path.Side(to) : path.SegmentCount - 1;
                for (int side = first; side <= last; side++) Carry(path.Points[side], path.Points[side + 1] - path.Points[side]);
            }
            else for (int k = 1; k <= steps; k++)
            {
                double t = k == steps ? to : from + (to - from) * k / steps;
                Carry(curve.At(t), curve.Tangent(t));
            }
            if (i < positions.Length) ups[i] = up;
        }
        double twist = 0;
        if (closed)
        {
            // The frame can come back turned. Spread the difference over the whole curve.
            Carry(curve.At(0), curve.Tangent(0));
            twist = Math.Atan2(Vector3d.CrossProduct(up, ups[0]) * ahead, up * ups[0]);
        }
        var frames = new Plane[positions.Length];
        for (int i = 0; i < frames.Length; i++)
        {
            var normal = curve.Tangent(positions[i]);
            var y = VectorMath.Turn(ups[i], normal, twist * i / count);
            // Remove what rounding has added along the normal.
            y = VectorMath.Unit(y - normal * (y * normal));
            frames[i] = VectorMath.Of(curve.At(positions[i]), Vector3d.CrossProduct(y, normal), y, normal);
        }
        return frames;

        // The double reflection method of Wang, Jüttler, Zheng and Liu. At a corner the place stays the same,
        // and the direction halfway between both sides takes the part of the chord.
        void Carry(Point3d next, Vector3d direction)
        {
            var target = VectorMath.Unit(direction);
            var chord = next - place;
            if (curve is PolyPath || chord.Length <= 1e-9 * curve.Length) chord = ahead + target;
            if (chord.Length > 1e-12)
            {
                var half = ahead - chord * (2 * (ahead * chord) / (chord * chord));
                up -= chord * (2 * (up * chord) / (chord * chord));
                var rest = target - half;
                if (rest * rest > 0) up -= rest * (2 * (up * rest) / (rest * rest));
            }
            (place, ahead) = (next, target);
        }
    }
}
