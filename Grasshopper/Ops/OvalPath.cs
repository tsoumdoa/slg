using Rhino.Geometry;

namespace Slg;

/// <summary>A circle, an arc or a whole ellipse. It returns to the language as that shape.</summary>
internal sealed class OvalPath : CurvePath
{
    internal Plane Plane { get; }
    internal double RadiusX { get; }
    internal double RadiusY { get; }
    internal double Start { get; }
    /// <summary>The angle the curve covers.</summary>
    internal double Sweep { get; }
    internal override object Value { get; }
    internal bool IsRound => Value is not Ellipse;

    private OvalPath(Plane plane, double radiusX, double radiusY, double start, double sweep, object value)
    {
        if (!(radiusX > 0 && radiusY > 0) || !plane.Origin.IsValid || !plane.ZAxis.IsValid || sweep == 0)
            throw new ArgumentException($"The {Geometry.TypeName(value.GetType())!.ToLowerInvariant()} is not valid.");
        Plane = plane;
        RadiusX = radiusX;
        RadiusY = radiusY;
        Start = start;
        Sweep = sweep;
        Value = value;
    }

    internal OvalPath(Circle c) : this(c.Plane, c.Radius, c.Radius, 0, Math.Tau, c) { }
    internal OvalPath(Arc a) : this(a.Plane, a.Radius, a.Radius, a.AngleDomain.T0, a.AngleDomain.T1 - a.AngleDomain.T0, a) { }
    internal OvalPath(Ellipse e) : this(e.Plane, e.Radius1, e.Radius2, 0, Math.Tau, e) { }

    internal static Arc Arc(Plane plane, double radius, double start, double end) =>
        new() { Plane = plane, Radius = radius, AngleDomain = new Interval(start, end) };

    public override bool IsClosed => Math.Abs(Sweep) >= Math.Tau - 1e-12;
    private protected override double[] Breaks => [0, 0.25, 0.5, 0.75, 1];

    public override double Length => length ??= IsRound ? RadiusX * Math.Abs(Sweep) : Perimeter(RadiusX, RadiusY);
    private double? length;

    public override Point3d At(double t) => At(Plane, RadiusX, RadiusY, Start + t * Sweep);

    internal static Point3d At(in Plane plane, double radiusX, double radiusY, double angle)
    {
        var (sin, cos) = Math.SinCos(angle);
        return plane.Origin + plane.XAxis * (radiusX * cos) + plane.YAxis * (radiusY * sin);
    }

    internal override void Derive(double t, out Vector3d first, out Vector3d second)
    {
        var (sin, cos) = Math.SinCos(Start + t * Sweep);
        first = (Plane.YAxis * (RadiusY * cos) - Plane.XAxis * (RadiusX * sin)) * Sweep;
        second = (Plane.XAxis * (RadiusX * cos) + Plane.YAxis * (RadiusY * sin)) * (-Sweep * Sweep);
    }

    internal override double AtLength(double distance) => IsRound ? Math.Clamp(distance / Length, 0, 1) : base.AtLength(distance);

    internal override double Closest(Point3d point)
    {
        if (!IsRound) return base.Closest(point);
        var offset = point - Plane.Origin;
        double x = offset * Plane.XAxis, y = offset * Plane.YAxis;
        // From the center every point is equally close.
        if (x == 0 && y == 0) return 0;
        double t = Turn(Math.Atan2(y, x) - Start) / Math.Abs(Sweep);
        return t <= 1 ? t : point.DistanceTo(At(0)) <= point.DistanceTo(At(1)) ? 0 : 1;
    }

    /// <summary>The closest point on a circle or an arc.</summary>
    internal static Point3d Closest(in Plane plane, double radius, double start, double sweep, Point3d point)
    {
        var offset = point - plane.Origin;
        double x = offset * plane.XAxis, y = offset * plane.YAxis;
        // From the center every point is equally close.
        if (x == 0 && y == 0) return At(plane, radius, radius, start);
        if (Math.Abs(sweep) < Math.Tau - 1e-12 && Turn(Math.Atan2(y, x) - start, sweep) > Math.Abs(sweep))
        {
            Point3d first = At(plane, radius, radius, start), last = At(plane, radius, radius, start + sweep);
            return point.DistanceTo(first) <= point.DistanceTo(last) ? first : last;
        }
        double scale = radius / Math.Sqrt(x * x + y * y);
        return plane.Origin + plane.XAxis * (x * scale) + plane.YAxis * (y * scale);
    }

    /// <summary>The angle from the start in the direction of the curve, from 0 up to a full turn.</summary>
    internal double Turn(double angle) => Turn(angle, Sweep);

    private static double Turn(double angle, double sweep)
    {
        angle = (sweep < 0 ? -angle : angle) % Math.Tau;
        return angle < 0 ? angle + Math.Tau : angle;
    }

    internal override BoundingBox Bounds(in Plane frame) => Bounds(Plane, RadiusX, RadiusY, Start, Sweep, frame);

    internal static BoundingBox Bounds(in Plane plane, double radiusX, double radiusY, double start, double sweep, in Plane frame)
    {
        if (Math.Abs(sweep) >= Math.Tau - 1e-12)
        {
            var offset = plane.Origin - frame.Origin;
            var center = new Point3d(offset * frame.XAxis, offset * frame.YAxis, offset * frame.ZAxis);
            var reach = new Vector3d(Reach(plane, frame.XAxis), Reach(plane, frame.YAxis), Reach(plane, frame.ZAxis));
            return new(center - reach, center + reach);
        }
        var box = new Extents(frame);
        box.Add(At(plane, radiusX, radiusY, start));
        box.Add(At(plane, radiusX, radiusY, start + sweep));
        for (int axis = 0; axis < 3; axis++)
        {
            var direction = axis == 0 ? frame.XAxis : axis == 1 ? frame.YAxis : frame.ZAxis;
            // The two angles where the outline runs square to this axis.
            double widest = Math.Atan2(radiusY * (plane.YAxis * direction), radiusX * (plane.XAxis * direction));
            for (int side = 0; side < 2; side++)
                if (Turn(widest + side * Math.PI - start, sweep) <= Math.Abs(sweep))
                    box.Add(At(plane, radiusX, radiusY, widest + side * Math.PI));
        }
        return box.Box;

        double Reach(in Plane plane, Vector3d direction)
        {
            double x = radiusX * (plane.XAxis * direction), y = radiusY * (plane.YAxis * direction);
            return Math.Sqrt(x * x + y * y);
        }
    }

    internal override CurvePath Trim(double from, double to)
    {
        double start = Start + from * Sweep, end = Start + to * Sweep;
        return IsRound ? new OvalPath(Arc(Plane, RadiusX, start, end)) : NurbsPath.Arc(Plane, RadiusX, RadiusY, start, end);
    }

    internal override CurvePath Reversed()
    {
        // Look at the same outline from below, and let an arc start where it ended.
        double end = IsClosed ? Start : Start + Sweep;
        var (sin, cos) = Math.SinCos(end);
        var x = IsRound ? Plane.XAxis * cos + Plane.YAxis * sin : Plane.XAxis;
        var y = IsRound ? Plane.XAxis * sin - Plane.YAxis * cos : -Plane.YAxis;
        var below = VectorMath.Of(Plane.Origin, x, y, -Plane.ZAxis);
        return Value switch
        {
            Circle => new OvalPath(new Circle(below, RadiusX)),
            Ellipse => new OvalPath(new Ellipse(below, RadiusX, RadiusY)),
            _ => new OvalPath(Arc(below, RadiusX, 0, Sweep))
        };
    }

    public override Curve ToCurve() => Geometry.CopyCurve(Value);

    // Exact complete elliptic integral of the second kind through Gauss's arithmetic-geometric mean.
    private static double Perimeter(double radiusX, double radiusY)
    {
        double a = Math.Max(radiusX, radiusY), b = Math.Min(radiusX, radiusY);
        double mean = 1, other = b / a, sum = 0.5 * (1 - other * other), power = 1;
        for (int i = 0; i < 20; i++)
        {
            double half = (mean - other) / 2;
            (mean, other) = ((mean + other) / 2, Math.Sqrt(mean * other));
            sum += power * half * half;
            power *= 2;
            if (half <= 1e-16 * mean) break;
        }
        return Math.Tau * a / mean * (1 - sum);
    }
}
