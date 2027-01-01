using Rhino.Geometry;

namespace Slg;

/// <summary>The inside of a closed planar outline, in the coordinates of its own plane. A parameter of this
/// type accepts closed polylines, rectangles, circles and other closed planar curves. Curved outlines are
/// divided finely. Its SLG type is Curve.</summary>
public sealed class PlanarRegion : IImmutable
{
    private const int CurvedSides = 256;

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
        Center = new(o.X + x / (3 * area), o.Y + y / (3 * area));
    }

    public static PlanarRegion? From(object profile)
    {
        switch (profile)
        {
            case PlanarRegion region: return region;
            case Circle circle: return Round(circle.Plane, circle.Radius, circle.Radius);
            case Ellipse ellipse: return Round(ellipse.Plane, ellipse.Radius1, ellipse.Radius2);
            case Line or Arc { IsCircle: false }: throw Open();
            case Arc arc: return Round(arc.Plane, arc.Radius, arc.Radius);
        }
        if (Geometry.AsPath(profile) is { } path) return Of(path.Points);
        if (profile is CurvePath curved)
            return curved.IsClosed ? Of(curved.Flatten(curved.Length * 1e-5).Points) : throw Open();
        if (profile is not Curve curve) return null;
        if (!curve.IsClosed) throw Open();
        using var divided = curve.ToPolyline(curve.GetLength() * 1e-5, 0.05, 0, 0)
            ?? throw new ArgumentException("The outline could not be divided.");
        return Of(divided.ToPolyline().ToArray());
    }

    /// <summary>A region from corners in order. The last may repeat the first.</summary>
    public static PlanarRegion Of(ReadOnlySpan<Point3d> outline)
    {
        if (outline.Length < 4 || outline[0].DistanceTo(outline[^1]) > 1e-9 * Size(outline)) throw Open();
        outline = outline[..^1];
        var normal = VectorMath.AreaVector(outline);
        double size = Size(outline);
        if (!(normal.Length > 1e-12 * size * size)) throw new ArgumentException("The outline has no area.");
        // The same side is up for both directions of the same outline.
        bool flipped = Math.Abs(normal.Z) > 1e-9 * normal.Length ? normal.Z < 0
            : Math.Abs(normal.Y) > 1e-9 * normal.Length ? normal.Y < 0 : normal.X < 0;
        var z = VectorMath.Unit(flipped ? -normal : normal);
        var plane = VectorMath.Frame(Point3d.Origin + z * (z * (outline[0] - Point3d.Origin)), z);
        var corners = new Point2d[outline.Length];
        for (int i = 0; i < corners.Length; i++)
        {
            var offset = outline[i] - plane.Origin;
            if (Math.Abs(offset * z) > 1e-6 * size) throw new ArgumentException("The outline must be planar.");
            corners[flipped ? corners.Length - 1 - i : i] = new(offset * plane.XAxis, offset * plane.YAxis);
        }
        return new(plane, corners);
    }

    private static PlanarRegion Round(Plane plane, double radiusX, double radiusY)
    {
        var corners = new Point3d[CurvedSides + 1];
        for (int i = 0; i < CurvedSides; i++)
        {
            var (sin, cos) = Math.SinCos(Math.Tau * i / CurvedSides);
            corners[i] = plane.Origin + plane.XAxis * (radiusX * cos) + plane.YAxis * (radiusY * sin);
        }
        corners[^1] = corners[0];
        return Of(corners);
    }

    private static double Size(ReadOnlySpan<Point3d> points)
    {
        double size = 0;
        foreach (var p in points) size = Math.Max(size, p.DistanceTo(points[0]));
        return size;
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
