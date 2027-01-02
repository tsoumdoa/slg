using System.Globalization;
using Rhino.Geometry;

namespace Slg;

/// <summary>Curves: shapes, freeform curves and their properties.</summary>
internal static class CurveKit
{
    internal static readonly Op[] All =
    [
        new("line", "A straight line between two points, or from a point in a direction.", "line(origin, point(3m, 2m))",
            (Point3d start, Point3d end) => start != end ? new Line(start, end) : throw new ArgumentException("start and end must be different points."),
            (Point3d start, Vector3d direction, double length) => Ray(start, direction, length)),
        new("rec", "A rectangle from its lower left corner.", "rec(3m, 2m)",
            (double width, double height) => Rectangle(Plane.WorldXY, width, height),
            (Plane corner, double width, double height) => Rectangle(corner, width, height)),
        new("circle", "A circle around the origin or a center. A plane sets its tilt.", "circle(2m)",
            (double radius) => new Circle(Plane.WorldXY, Positive(radius)),
            (Point3d center, double radius) => new Circle(center, Positive(radius)),
            (Plane center, double radius) => new Circle(center, Positive(radius))),
        new("arc", "Part of a circle, counterclockwise from the x axis or through three points.", "arc(2m, 90deg)",
            (double radius, double sweep) => Arc(Plane.WorldXY, radius, sweep),
            (Plane @base, double radius, double sweep) => Arc(@base, radius, sweep),
            (Point3d start, Point3d via, Point3d end) => Arc(start, via, end)),
        new("ellipse", "An ellipse with a radius along each axis.", "ellipse(4m, 2m)",
            (double radiusX, double radiusY) => new Ellipse(Plane.WorldXY, Positive(radiusX, "radius_x"), Positive(radiusY, "radius_y")),
            (Plane @base, double radiusX, double radiusY) => new Ellipse(@base, Positive(radiusX, "radius_x"), Positive(radiusY, "radius_y"))),
        new("interval", "A range of numbers between two limits.", "interval(0, 10)",
            (double start, double end) => new Interval(start, end)),
        new("polygon", "A regular polygon inside a circle of the given radius.", "polygon(2m, 6)",
            (double radius, int sides) => Polygon(Plane.WorldXY, radius, sides),
            (Plane plane, double radius, int sides) => Polygon(plane, radius, sides)),
        new("star", "A star with this many tips, between an outer and an inner radius.", "star(2m, 1m, 5)",
            (double outer, double inner, int count) => Star(Plane.WorldXY, outer, inner, count),
            (Plane plane, double outer, double inner, int count) => Star(plane, outer, inner, count)),

        new("polyline", "Straight lines through points in order. Points that repeat the one before are left out.",
            "polyline([origin, point(3m, 0), point(3m, 2m)])", Polyline)
            { Shows = ["(points: Point[], [closed: Boolean = false]) → Curve"] },
        new("bezier", "A Bezier curve. It starts at the first point, ends at the last and is pulled by those between.",
            "bezier([origin, point(1m, 2m), point(3m, 0)])", Bezier),
        new("nurbs", "A smooth curve pulled towards its points. With few points the degree is lower.",
            "nurbs([origin, point(1m, 2m), point(3m, 2m), point(4m, 0)])", Nurbs),
        new("interpolate", "A smooth curve through all points.", "interpolate([origin, point(1m, 2m), point(3m, 0)])", Interpolate),
        new("helix", "A spiral that climbs by the pitch with every turn. A negative pitch goes down.", "helix(1m, 500mm, 4)",
            (double radius, double pitch, double turns) => Helix(Plane.WorldXY, radius, pitch, turns),
            (Plane @base, double radius, double pitch, double turns) => Helix(@base, radius, pitch, turns)),
        new("catenary", "A chain of this length that hangs between two points.", "catenary(origin, point(4m, 0), 5m)", Catenary),
        new("turtle", "Draw with text commands. F draws a step and f skips one. + and - turn left and right, & and ^ pitch down and up, "
            + "\\ and / roll, | turns around, [ and ] save and restore the place. The turtle starts at the origin and looks along y.",
            "turtle(\"F[+F]F[-F]F\", 30deg, 1m)", Turtle.Draw),

        new(".start", "The first point of a curve, or the first limit of an interval.", "arc(2m, 90deg).start",
            (Interval interval) => interval.T0, (Line line) => line.From, (Circle circle) => circle.Plane.Origin + circle.Plane.XAxis * circle.Radius,
            (CurvePath curve) => curve.At(0)) { Shows = ["(interval: Interval) → Number", .. Enumerable.Repeat("(curve: Curve) → Point", 3)] },
        new(".end", "The last point of a curve, or the last limit of an interval.", "arc(2m, 90deg).end",
            (Interval interval) => interval.T1, (Line line) => line.To, (Circle circle) => circle.Plane.Origin + circle.Plane.XAxis * circle.Radius,
            (CurvePath curve) => curve.At(1)) { Shows = ["(interval: Interval) → Number", .. Enumerable.Repeat("(curve: Curve) → Point", 3)] },
        new(".mid", "The point halfway along a curve, or the middle of an interval.", "arc(2m, 90deg).mid",
            (Line line) => Middle(line), (CurvePath curve) => curve.At(curve.AtLength(curve.Length / 2)), (Interval interval) => (interval.T0 + interval.T1) / 2),
        new(".length", "The length of a curve or an interval.", "circle(2m).length",
            (Interval interval) => interval.T1 - interval.T0, (Line line) => line.From.DistanceTo(line.To), (Circle circle) => Math.Tau * circle.Radius,
            (CurvePath curve) => curve.Length) { Shows = ["(interval: Interval) → Number", .. Enumerable.Repeat("(curve: Curve) → Number", 3)] },
        new(".closed", "Whether a curve ends where it starts.", "circle(2m).closed",
            (Circle circle) => true, (CurvePath curve) => curve.IsClosed) { Shows = [.. Enumerable.Repeat("(curve: Curve) → Boolean", 2)] },
        new(".vertices", "The corners of a polyline or the control points of a smooth curve. A closed curve lists each one once.",
            "polygon(2m, 6).vertices", (CurvePath curve) => Vertices(curve)),
        new(".direction", "The vector from the start of a line to its end.", "line(origin, point(3m, 2m)).direction", (Line line) => line.To - line.From),
        new(".corners", "The four corners of a rectangle.", "rec(3m, 2m).corners",
            (Rectangle3d rectangle) => new[] { rectangle.Corner(0), rectangle.Corner(1), rectangle.Corner(2), rectangle.Corner(3) }),
        new(".plane", "The plane a shape was drawn on.", "circle(2m).plane",
            (Circle circle) => circle.Plane, (Arc arc) => arc.Plane, (Ellipse ellipse) => ellipse.Plane, (Rectangle3d rectangle) => rectangle.Plane),
        new(".radius", "The radius of a circle or an arc.", "circle(2m).radius", (Circle circle) => circle.Radius, (Arc arc) => arc.Radius),
        new(".diameter", "Twice the radius.", "circle(2m).diameter", (Circle circle) => 2 * circle.Radius, (Arc arc) => 2 * arc.Radius),
        new(".angle", "The angle an arc covers, in radians.", "arc(2m, 90deg).angle", (Arc arc) => arc.Angle),
        new(".radius_x", "The radius along the x axis.", "ellipse(4m, 2m).radius_x", (Ellipse ellipse) => ellipse.Radius1),
        new(".radius_y", "The radius along the y axis.", "ellipse(4m, 2m).radius_y", (Ellipse ellipse) => ellipse.Radius2),
        new(".width", "The size of a rectangle along its x axis.", "rec(3m, 2m).width", (Rectangle3d rectangle) => rectangle.Width),
        new(".height", "The size of a rectangle along its y axis.", "rec(3m, 2m).height", (Rectangle3d rectangle) => rectangle.Height),
        new(".normal", "The direction a rectangle faces.", "rec(3m, 2m).normal", (Rectangle3d rectangle) => rectangle.Plane.ZAxis),
        new(".min", "The lower limit of an interval.", "interval(4, 2).min", (Interval interval) => Math.Min(interval.T0, interval.T1)),
        new(".max", "The upper limit of an interval.", "interval(4, 2).max", (Interval interval) => Math.Max(interval.T0, interval.T1)),

        .. CurveQueries.All, .. CurveEdits.All, .. BoundsKit.All
    ];

    internal static double Positive(double value, string name = "radius") => value > 0 ? value
        : throw new ArgumentException($"{name} must be positive.");

    /// <summary>A number in an error message, rounded for reading.</summary>
    internal static string Shown(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static Point3d Middle(Line line) => line.From + (line.To - line.From) / 2;

    private static Line Ray(Point3d start, Vector3d direction, double length)
    {
        var tip = start + VectorMath.Unit(direction) * length;
        return tip != start ? new(start, tip) : throw new ArgumentException("length must not be zero.");
    }

    private static Rectangle3d Rectangle(Plane plane, double width, double height) =>
        new(plane, Positive(width, "width"), Positive(height, "height"));

    private static Arc Arc(Plane plane, double radius, double sweep) => sweep > 0 && sweep <= Math.Tau + 1e-12
        ? OvalPath.Arc(plane, Positive(radius), 0, Math.Min(sweep, Math.Tau))
        : throw new ArgumentException("sweep must be more than 0 and at most 360deg.");

    private static Arc Arc(Point3d start, Point3d via, Point3d end)
    {
        Vector3d a = via - start, b = end - start, normal = Vector3d.CrossProduct(a, b);
        if (!(normal.Length > 1e-10 * a.Length * b.Length)) throw new ArgumentException("An arc needs three different points that are not on one line.");
        // The center is equally far from all three points.
        var center = start + Vector3d.CrossProduct(b * b * a - a * a * b, normal) / (-2 * (normal * normal));
        var plane = VectorMath.Frame(center, start - center, Vector3d.CrossProduct(normal, start - center));
        var tip = end - center;
        double sweep = Math.Atan2(tip * plane.YAxis, tip * plane.XAxis);
        return OvalPath.Arc(plane, start.DistanceTo(center), 0, sweep > 0 ? sweep : sweep + Math.Tau);
    }

    private static PolyPath Polygon(Plane plane, double radius, int sides)
    {
        Positive(radius);
        if (sides < 3) throw new ArgumentException("A polygon needs at least 3 sides.");
        return Ring(plane, sides, radius, radius);
    }

    private static PolyPath Star(Plane plane, double outer, double inner, int count)
    {
        Positive(outer, "outer");
        Positive(inner, "inner");
        if (count < 2) throw new ArgumentException("A star needs at least 2 tips.");
        return Ring(plane, 2 * (long)count, outer, inner);
    }

    // Corners on two radii in turn.
    private static PolyPath Ring(Plane plane, long count, double even, double odd)
    {
        ExpansionBudget.Check(count);
        var points = new Point3d[count + 1];
        for (int i = 0; i < count; i++)
        {
            var (sin, cos) = Math.SinCos(Math.Tau * i / count);
            double radius = i % 2 == 0 ? even : odd;
            points[i] = plane.Origin + plane.XAxis * (radius * cos) + plane.YAxis * (radius * sin);
        }
        points[count] = points[0];
        return new PolyPath(points);
    }

    // An empty branch of a tree draws nothing.
    private static object Polyline(Point3d[] points, bool closed = false)
    {
        if (points.Length == 0) return Array.Empty<object>();
        int different = Distinct(points, closed).Length;
        if (different < 2) throw new ArgumentException("A polyline needs at least 2 different points.");
        if (closed && different < 3) throw new ArgumentException("A closed polyline needs at least 3 different points.");
        ExpansionBudget.Reserve(different);
        return PolyPath.Through(points, closed);
    }

    /// <summary>The points without those that repeat the one before, around the end too for a closed curve.</summary>
    internal static Point3d[] Distinct(Point3d[] points, bool closed)
    {
        var kept = new List<Point3d>(points.Length);
        foreach (var p in points)
            if (kept.Count == 0 || p != kept[^1]) kept.Add(p);
        while (closed && kept.Count > 1 && PolyPath.Meets(kept[0], kept[^1])) kept.RemoveAt(kept.Count - 1);
        return [.. kept];
    }

    private static NurbsPath Bezier(Point3d[] points)
    {
        // The cost of each position grows with the square of the degree.
        if (points.Length is < 2 or > 100) throw new ArgumentException("A bezier needs 2 to 100 points. Use nurbs for more.");
        return NurbsPath.Even(points, points.Length - 1, false);
    }

    private static NurbsPath Nurbs(Point3d[] points, int degree = 3, bool closed = false)
    {
        points = Enough(points, closed);
        return NurbsPath.Even(points, Degree(degree, points.Length), closed);
    }

    /// <summary>The degree, or the highest one this many points allow.</summary>
    internal static int Degree(int degree, int count) => degree is >= 1 and <= 11 ? Math.Min(degree, count - 1)
        : throw new ArgumentException("degree must be from 1 to 11.");

    private static NurbsPath Interpolate(Point3d[] points, bool closed = false) => NurbsPath.Through(Enough(points, closed), closed);

    private static Point3d[] Enough(Point3d[] points, bool closed)
    {
        points = Distinct(points, closed);
        int least = closed ? 3 : 2;
        return points.Length >= least ? points
            : throw new ArgumentException($"A {(closed ? "closed " : "")}curve needs at least {least} different points.");
    }

    private static NurbsPath Helix(Plane plane, double radius, double pitch, double turns)
    {
        Positive(radius);
        Positive(turns, "turns");
        // With 24 cubics per turn the curve stays within a hundred millionth of the radius.
        double pieces = Math.Ceiling(24 * turns);
        ExpansionBudget.Check((long)Math.Min(pieces, int.MaxValue));
        int count = (int)pieces;
        double angle = Math.Tau * turns / count, rise = pitch * turns / count, pull = 4 * Math.Tan(angle / 4) * radius;
        var points = new Point3d[count + 1];
        var slopes = new Vector3d[count + 1];
        for (int i = 0; i <= count; i++)
        {
            var (sin, cos) = Math.SinCos(i * angle);
            points[i] = plane.Origin + plane.XAxis * (radius * cos) + plane.YAxis * (radius * sin) + plane.ZAxis * (rise * i);
            slopes[i] = plane.YAxis * (pull * cos) - plane.XAxis * (pull * sin) + plane.ZAxis * rise;
        }
        return NurbsPath.Chain(points, slopes);
    }

    private static CurvePath Catenary(Point3d start, Point3d end, double length)
    {
        var across = new Vector3d(end.X - start.X, end.Y - start.Y, 0);
        double width = across.Length, height = end.Z - start.Z, straight = start.DistanceTo(end);
        if (!(length >= straight * (1 - 1e-12)) || !(length > 0))
            throw new ArgumentException($"length must be at least the distance between the points, {Shown(Math.Ceiling(straight * 1e4) / 1e4)}.");
        // How much longer the chain is than it needs to be, seen from the side.
        double slack = (length - straight) * (length + straight) / (width * width);
        if (slack <= 1e-12) return new PolyPath([start, end]);
        if (!(slack < 1e24))
        {
            // The ends are above each other, so the chain hangs straight down and comes back up.
            var bottom = new Point3d(start.X, start.Y, (start.Z + end.Z - length) / 2);
            return PolyPath.Through([start, bottom, end], false);
        }
        // Solve sinh(x) / x = sqrt(1 + slack) in logarithms, which neither overflow nor lose digits. The first
        // guess is too large and the function bends upwards, so Newton's method only ever steps down to the root.
        double goal = Math.Log(1 + slack) / 2;
        if (slack < 1e-4) goal = (slack - slack * slack / 2 + slack * slack * slack / 3) / 2;
        double x = Math.Sqrt(6 * slack / (1 + Math.Sqrt(1 + slack)));
        for (int step = 0; step < 100; step++)
        {
            double square = x * x;
            double value = x < 0.05 ? square / 6 - square * square / 180 + square * square * square / 2835
                : x + Math.Log((1 - Math.Exp(-2 * x)) / (2 * x));
            double rate = x < 0.05 ? x / 3 - x * square / 45 + 2 * x * square * square / 945 : 1 / Math.Tanh(x) - 1 / x;
            double next = x - (value - goal) / rate;
            if (!(next < x)) break;
            x = next;
        }
        // Even steps across put more of them where the chain bends. There, height is scale * cosh(q).
        double scale = width / (2 * x), first = Math.Atanh(height / length) - x;
        int pieces = Math.Max(16, (int)Math.Ceiling(20 * x));
        double part = 2 * x / pieces;
        across *= scale / width;
        var points = new Point3d[pieces + 1];
        var slopes = new Vector3d[pieces + 1];
        for (int i = 0; i <= pieces; i++)
        {
            double q = first + part * i;
            // The difference of two cosh as a product keeps its digits when the chain is almost straight.
            double rise = 2 * scale * Math.Sinh((q + first) / 2) * Math.Sinh((q - first) / 2);
            points[i] = start + across * (part * i) + Vector3d.ZAxis * rise;
            slopes[i] = (across + Vector3d.ZAxis * (scale * Math.Sinh(q))) * part;
        }
        points[pieces] = end;
        return NurbsPath.Chain(points, slopes);
    }

    private static Point3d[] Vertices(CurvePath curve) => curve switch
    {
        PolyPath path => path.IsClosed ? path.Points[..^1] : [.. path.Points],
        NurbsPath nurbs => nurbs.Vertices(),
        _ => throw new ArgumentException("This curve has no vertices. Use divide for points on it.")
    };
}
