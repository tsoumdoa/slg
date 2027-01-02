using Rhino.Geometry;

namespace Slg;

/// <summary>The inside of a closed planar outline, in the coordinates of its own plane. A parameter of this
/// type accepts closed polylines, rectangles, circles and other closed planar curves. Curved outlines are
/// divided finely. Its SLG type is Curve.</summary>
internal sealed class PlanarRegion : IImmutable
{
    /// <summary>Sides of a full circle.</summary>
    internal const int CurvedSides = 256;

    /// <summary>An outline parallel to the world XY plane keeps its world coordinates.</summary>
    public Plane Plane { get; }
    /// <summary>Counterclockwise, without repeating the first. Never change these.</summary>
    public Point2d[] Corners { get; }
    public double Area { get; }
    public Point2d Center { get; }
    public Point2d Min { get; }
    public Point2d Max { get; }

    private PlanarRegion(Plane plane, Point2d[] corners)
    {
        Plane = plane;
        Corners = corners;
        double area = 0, x = 0, y = 0;
        Min = Max = corners[0];
        var o = corners[0];
        for (int i = 0; i < corners.Length; i++)
        {
            Point2d a = corners[i], b = corners[(i + 1) % corners.Length];
            double cross = (a.X - o.X) * (b.Y - o.Y) - (b.X - o.X) * (a.Y - o.Y);
            area += cross;
            x += cross * (a.X + b.X - 2 * o.X);
            y += cross * (a.Y + b.Y - 2 * o.Y);
            Min = new(Math.Min(Min.X, a.X), Math.Min(Min.Y, a.Y));
            Max = new(Math.Max(Max.X, a.X), Math.Max(Max.Y, a.Y));
        }
        Area = area / 2;
        // The halves of a figure eight can cancel out.
        Center = area > 0 ? new(o.X + x / (3 * area), o.Y + y / (3 * area)) : new((Min.X + Max.X) / 2, (Min.Y + Max.Y) / 2);
    }

    public static PlanarRegion? From(object profile) => profile switch
    {
        PlanarRegion region => region,
        Circle circle => Round(circle.Plane, circle.Radius, circle.Radius),
        Ellipse ellipse => Round(ellipse.Plane, ellipse.Radius1, ellipse.Radius2),
        Arc { IsCircle: true } arc => Round(arc.Plane, arc.Radius, arc.Radius),
        Line or Arc => throw Open(),
        _ => Divide(profile) is { } points ? Of(points) : null
    };

    /// <summary>The corners of a polyline, or points that follow a curved profile closely. Null for anything else.</summary>
    internal static Point3d[]? Divide(object profile)
    {
        if (profile is Circle or Ellipse or Arc { IsCircle: true }) return From(profile)!.Outline().Points;
        if (profile is Arc arc)
        {
            var points = new Point3d[(int)Math.Ceiling(CurvedSides * Math.Abs(arc.Angle) / Math.Tau) + 1];
            for (int i = 0; i < points.Length; i++)
            {
                var (sin, cos) = Math.SinCos(arc.StartAngle + arc.Angle * i / (points.Length - 1));
                points[i] = arc.Plane.Origin + (arc.Plane.XAxis * cos + arc.Plane.YAxis * sin) * arc.Radius;
            }
            return points;
        }
        if (Geometry.AsPath(profile) is { } path) return path.Points;
        if (profile is not Curve curve) return null;
        using var divided = curve.ToPolyline(curve.GetLength() * 1e-5, 0.05, 0, 0)
            ?? throw new ArgumentException("The curve could not be divided.");
        return divided.ToPolyline().ToArray();
    }

    /// <summary>A region from corners in order. The last repeats the first.</summary>
    public static PlanarRegion Of(ReadOnlySpan<Point3d> outline)
    {
        double size = Size(outline);
        if (outline.Length < 4 || outline[0].DistanceTo(outline[^1]) > 1e-9 * size) throw Open();
        outline = outline[..^1];
        var normal = VectorMath.AreaVector(outline);
        // The halves of a figure eight can cancel out. Its widest corner still has a normal.
        if (!(normal.Length > 1e-9 * size * size)) normal = WidestCorner(outline);
        if (!(normal.Length > 1e-12 * size * size)) throw new ArgumentException("The outline has no area.");
        var plane = Upright(outline[0], normal, out bool flipped);
        var z = plane.ZAxis;
        var corners = new Point2d[outline.Length];
        for (int i = 0; i < corners.Length; i++)
        {
            var offset = outline[i] - plane.Origin;
            if (Math.Abs(offset * z) > 1e-6 * size) throw new ArgumentException("The outline must be planar.");
            corners[flipped ? corners.Length - 1 - i : i] = new(offset * plane.XAxis, offset * plane.YAxis);
        }
        return new(plane, corners);
    }

    /// <summary>A plane through a point, with the same side up for a normal and its opposite. It has the origin
    /// closest to the world origin, so all outlines in one plane share their coordinates.</summary>
    internal static Plane Upright(Point3d point, Vector3d normal, out bool flipped)
    {
        flipped = Math.Abs(normal.Z) > 1e-9 * normal.Length ? normal.Z < 0
            : Math.Abs(normal.Y) > 1e-9 * normal.Length ? normal.Y < 0 : normal.X < 0;
        var z = VectorMath.Unit(flipped ? -normal : normal);
        return VectorMath.Frame(Point3d.Origin + z * (z * (point - Point3d.Origin)), z);
    }

    private static Vector3d WidestCorner(ReadOnlySpan<Point3d> outline)
    {
        var far = Vector3d.Zero;
        foreach (var p in outline)
            if (p - outline[0] is var v && v.SquareLength > far.SquareLength) far = v;
        var widest = Vector3d.Zero;
        foreach (var p in outline)
            if (Vector3d.CrossProduct(far, p - outline[0]) is var v && v.SquareLength > widest.SquareLength) widest = v;
        return widest;
    }

    private static PlanarRegion Round(Plane own, double radiusX, double radiusY)
    {
        if (!(radiusX > 0 && radiusY > 0)) throw new ArgumentException("The outline has no area.");
        var plane = Upright(own.Origin, own.ZAxis, out bool flipped);
        var middle = own.Origin - plane.Origin;
        double x = middle * plane.XAxis, y = middle * plane.YAxis;
        Vector3d a = own.XAxis * radiusX, b = own.YAxis * (flipped ? -radiusY : radiusY);
        double ax = a * plane.XAxis, ay = a * plane.YAxis, bx = b * plane.XAxis, by = b * plane.YAxis;
        var corners = new Point2d[CurvedSides];
        for (int i = 0; i < corners.Length; i++)
        {
            var (sin, cos) = Math.SinCos(Math.Tau * i / CurvedSides);
            corners[i] = new(x + ax * cos + bx * sin, y + ay * cos + by * sin);
        }
        return new(plane, corners);
    }

    internal static double Size(ReadOnlySpan<Point3d> points)
    {
        double size = 0;
        foreach (var p in points) size = Math.Max(size, (p - points[0]).SquareLength);
        return Math.Sqrt(size);
    }

    private static ArgumentException Open() => new("The outline must be a closed curve.");

    /// <summary>The coordinates of a point after dropping it onto the plane.</summary>
    public Point2d Coordinates(Point3d point)
    {
        var offset = point - Plane.Origin;
        return new(offset * Plane.XAxis, offset * Plane.YAxis);
    }

    public Point3d At(double x, double y) => Plane.Origin + Plane.XAxis * x + Plane.YAxis * y;

    /// <summary>Whether the outline encloses these coordinates. Overlapping parts follow the even-odd rule.</summary>
    public bool Contains(double x, double y)
    {
        if (x < Min.X || x > Max.X || y < Min.Y || y > Max.Y) return false;
        bool inside = false;
        for (int i = 0, j = Corners.Length - 1; i < Corners.Length; j = i++)
        {
            Point2d a = Corners[i], b = Corners[j];
            if (a.Y > y != b.Y > y && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    public PolyPath Outline()
    {
        var points = new Point3d[Corners.Length + 1];
        for (int i = 0; i < Corners.Length; i++) points[i] = At(Corners[i].X, Corners[i].Y);
        points[^1] = points[0];
        return new(points);
    }
}
