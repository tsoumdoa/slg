using Rhino.Geometry;

namespace Slg;

/// <summary>Fields: signed distances, the surfaces and lines drawn from them, and flow lines.</summary>
/// <remarks>A signed distance is negative inside and positive outside. Shapes are centered on the origin, as in
/// shader code, and a script moves the point to move the shape.</remarks>
internal static class FieldKit
{
    internal static readonly Op[] All =
    [
        new("sd_sphere", "Signed distance to a sphere around the origin. Distances are negative inside. Subtract a center from the point to move the shape.",
            "sd_sphere(point(3m, 0), 1m)",
            (Point3d point, double radius) => Length(point.X, point.Y, point.Z) - Positive(radius, "radius")),
        new("sd_box", "Signed distance to a box centered on the origin. box(w, d, h) starts at its corner instead, so move the point by half of each size to match it.",
            "sd_box(point(3m, 0), 2m, 2m, 1m)", Box),
        new("sd_capsule", "Signed distance to a line with round ends.", "sd_capsule(point(1m, 1m), origin, point(2m, 0), 20cm)", Capsule),
        new("sd_cylinder", "Signed distance to an upright cylinder centered on the origin.", "sd_cylinder(point(3m, 0), 1m, 2m)",
            (Point3d point, double radius, double height) => Outside(
                Length(point.X, point.Y) - Positive(radius, "radius"), Math.Abs(point.Z) - Positive(height, "height") / 2)),
        new("sd_cone", "Signed distance to an upright cone. The origin is halfway between its base and its tip.", "sd_cone(point(3m, 0), 1m, 2m)", Cone),
        new("sd_torus", "Signed distance to a ring around the z axis.", "sd_torus(point(3m, 0), 2m, 50cm)",
            (Point3d point, double radius, double tubeRadius) =>
                Length(Length(point.X, point.Y) - Positive(radius, "radius"), point.Z) - Positive(tubeRadius, "tube_radius")),
        new("sd_plane", "Signed distance to a plane, positive on the side of its normal. Combine it with max to cut a shape.",
            "sd_plane(point(0, 0, 2m), world_xy)",
            (Point3d point, Plane plane) => (point - plane.Origin) * plane.ZAxis),
        new("sd_circle", "Signed distance to a circle around the origin, seen from above. In space it is an endless cylinder.",
            "sd_circle(point(3m, 0), 1m)",
            (Point3d point, double radius) => Length(point.X, point.Y) - Positive(radius, "radius")),
        new("sd_rectangle", "Signed distance to a rectangle centered on the origin, seen from above. rec(w, h) starts at its corner instead.",
            "sd_rectangle(point(3m, 0), 2m, 1m)", Rectangle),
        new("sd_polygon", "Signed distance to a closed planar outline, measured in its plane. In space it is an endless prism.",
            "sd_polygon(point(3m, 0), rec(2m, 1m))", Polygon),

        new("smooth_min", "Join two distances with a rounded transition. Surfaces at a right angle get a fillet of this radius. Use min for a sharp union.",
            "smooth_min(3, 2, 2)", SmoothMin),
        new("smooth_max", "Intersect two distances with a rounded transition. Use smooth_max(a, -b, radius) to cut b out of a, and max for sharp edges.",
            "smooth_max(3, 2, 2)", (double a, double b, double radius) => -SmoothMin(-a, -b, radius)),

        new("gyroid", "A wavy surface that repeats every 1 unit along each axis. Use gyroid(p / size) * size for larger cells and abs(d) - thickness / 2 for a wall.",
            "gyroid(point(0.1, 0.2, 0.3))", Gyroid),
        new("schwarz_p", "A surface of connected spheres that repeats every 1 unit along each axis. Use schwarz_p(p / size) * size for larger cells.",
            "schwarz_p(point(0.1, 0.2, 0.3))", SchwarzP),
        new("diamond", "A surface that branches like a diamond crystal and repeats every 1 unit along each axis. Use diamond(p / size) * size for larger cells.",
            "diamond(point(0.1, 0.2, 0.3))", Diamond),

        new("gradient", "The direction in which a field grows fastest. Its length is the slope, which is 1 for a distance.",
            "gradient(p -> sd_sphere(p, 1m), point(2m, 0))", Gradient),
        new("isosurface", "Build a closed mesh around everything below a level, with sharp edges kept and the ends at the bounds capped. size is the cell size. "
            + "sd_ shapes are centered on the origin, while box(w, d, h) starts at its corner, so start the bounds at a negative point.",
            "isosurface(p -> sd_sphere(p, 1m), box(point(-2m, -2m, -2m), 4m, 4m, 4m), 50cm)",
            (Func<Point3d, double> field, Box bounds, double size, double level = 0) =>
                (object?)Isosurface.Extract(field, bounds, size, level, field) ?? Array.Empty<object>())
            { Shows = ["(field: Point -> Number, bounds: Box, size, [level = 0]) → Mesh"] },
        new("isolines", "Draw curves through equal values of a field. size is the cell size. Several levels give one list of curves each.",
            "isolines(p -> sd_circle(p, 1m), rec(point(-2m, -2m), 4m, 4m), 50cm, 0)",
            (Func<Point3d, double> field, Rectangle3d rectangle, double size, double levels) =>
                new Isolines(field, rectangle, size, field).Draw(levels),
            (Func<Point3d, double> field, Rectangle3d rectangle, double size, double[] levels) =>
            {
                if (levels.Length == 0) return [];
                var lines = new Isolines(field, rectangle, size, field);
                return Array.ConvertAll(levels, lines.Draw);
            }),
        new("streamline", "Follow the directions of a field from a start, with points a step apart. It ends after count steps or where the field vanishes. A negative step goes backwards.",
            "streamline(p -> vector(-p.y, p.x), point(2m, 0), 20cm, 50)",
            (Func<Point3d, Vector3d> field, Point3d start, double step, int count) =>
                (object?)Streamline(field, start, step, count) ?? Array.Empty<object>())
            { Shows = ["(field: Point -> Vector, start: Point, step, count) → Curve"] },
    ];

    // Distances ---------------------------------------------------------------------------------------------

    private static double Positive(double value, string name) => value > 0 ? value : throw new ArgumentException($"{name} must be positive.");

    private static double Length(double x, double y) => Math.Sqrt(x * x + y * y);
    private static double Length(double x, double y, double z) => Math.Sqrt(x * x + y * y + z * z);

    // The distance to a corner, from the distances to both of its sides.
    private static double Outside(double x, double y) => Math.Min(Math.Max(x, y), 0) + Length(Math.Max(x, 0), Math.Max(y, 0));

    private static double Rounding(double rounding, double smallest) => rounding >= 0 && rounding <= smallest / 2 ? rounding
        : throw new ArgumentException("rounding must be between 0 and half of the smallest size.");

    private static double Box(Point3d point, double width, double depth, double height, double rounding = 0)
    {
        double smallest = Math.Min(Positive(width, "width"), Math.Min(Positive(depth, "depth"), Positive(height, "height")));
        double inset = Rounding(rounding, smallest);
        double x = Math.Abs(point.X) - width / 2 + inset, y = Math.Abs(point.Y) - depth / 2 + inset, z = Math.Abs(point.Z) - height / 2 + inset;
        return Math.Min(Math.Max(x, Math.Max(y, z)), 0) + Length(Math.Max(x, 0), Math.Max(y, 0), Math.Max(z, 0)) - inset;
    }

    private static double Rectangle(Point3d point, double width, double height, double rounding = 0)
    {
        double inset = Rounding(rounding, Math.Min(Positive(width, "width"), Positive(height, "height")));
        return Outside(Math.Abs(point.X) - width / 2 + inset, Math.Abs(point.Y) - height / 2 + inset) - inset;
    }

    private static double Capsule(Point3d point, Point3d start, Point3d end, double radius)
    {
        Vector3d along = end - start, offset = point - start;
        double square = along * along;
        double t = square > 0 ? Math.Clamp(offset * along / square, 0, 1) : 0;
        return Length(offset.X - along.X * t, offset.Y - along.Y * t, offset.Z - along.Z * t) - Positive(radius, "radius");
    }

    private static double Cone(Point3d point, double radius, double height)
    {
        Positive(radius, "radius");
        Positive(height, "height");
        // Seen from the side: r away from the axis and z above the base.
        double r = Length(point.X, point.Y), z = point.Z + height / 2;
        double t = Math.Clamp(((radius - r) * radius + z * height) / (radius * radius + height * height), 0, 1);
        double side = Length(r - radius * (1 - t), z - height * t);
        double floor = Length(Math.Max(r - radius, 0), z);
        bool inside = z > 0 && r * height < radius * (height - z);
        return inside ? -Math.Min(side, floor) : Math.Min(side, floor);
    }

    private static double Polygon(Point3d point, PlanarRegion outline)
    {
        var p = outline.Coordinates(point);
        var corners = outline.Corners;
        double nearest = double.MaxValue;
        bool inside = false;
        var a = corners[^1];
        foreach (var b in corners)
        {
            double ex = b.X - a.X, ey = b.Y - a.Y, x = p.X - a.X, y = p.Y - a.Y;
            double square = ex * ex + ey * ey;
            double t = square > 0 ? Math.Clamp((x * ex + y * ey) / square, 0, 1) : 0;
            double dx = x - ex * t, dy = y - ey * t;
            nearest = Math.Min(nearest, dx * dx + dy * dy);
            // The same even-odd rule as PlanarRegion.Contains, in the same pass.
            if (a.Y > p.Y != b.Y > p.Y && x < ex * y / ey) inside = !inside;
            a = b;
        }
        return inside ? -Math.Sqrt(nearest) : Math.Sqrt(nearest);
    }

    /// <summary>The smaller value, lowered where both are close. The transition is an arc, not the usual parabola,
    /// so that the radius is the one a designer measures. It only depends on the difference, so every level has
    /// the same transition.</summary>
    private static double SmoothMin(double a, double b, double radius)
    {
        if (!(radius >= 0)) throw new ArgumentException("radius must not be negative.");
        double difference = Math.Abs(a - b);
        return difference >= radius ? Math.Min(a, b)
            : (a + b + Math.Sqrt(2 * radius * radius - difference * difference)) / 2 - radius;
    }

    // Periodic surfaces. Each is divided by its average slope where it is zero, so it reads as a distance there.

    private static double Gyroid(Point3d point)
    {
        var ((sx, cx), (sy, cy), (sz, cz)) = (Math.SinCos(Math.Tau * point.X), Math.SinCos(Math.Tau * point.Y), Math.SinCos(Math.Tau * point.Z));
        return (sx * cy + sy * cz + sz * cx) / (Math.Tau * 1.534);
    }

    private static double SchwarzP(Point3d point) =>
        (Math.Cos(Math.Tau * point.X) + Math.Cos(Math.Tau * point.Y) + Math.Cos(Math.Tau * point.Z)) / (Math.Tau * 1.339);

    private static double Diamond(Point3d point)
    {
        var ((sx, cx), (sy, cy), (sz, cz)) = (Math.SinCos(Math.Tau * point.X), Math.SinCos(Math.Tau * point.Y), Math.SinCos(Math.Tau * point.Z));
        return (sx * (sy * sz + cy * cz) + cx * (sy * cz + cy * sz)) / (Math.Tau * 1.498);
    }

    // Slopes and flow ---------------------------------------------------------------------------------------

    private static Vector3d Gradient(Func<Point3d, double> field, Point3d point, Units units, double? step = null)
    {
        // Small enough for a field that repeats every unit, and large enough to keep nine digits.
        double h = Positive(step ?? units.Meter * 1e-6, "step");
        return new Vector3d(Along(Vector3d.XAxis), Along(Vector3d.YAxis), Along(Vector3d.ZAxis));
        double Along(Vector3d axis) => (field(point + axis * h) - field(point - axis * h)) / (2 * h);
    }

    /// <summary>Runge-Kutta steps of equal length. The size of the vectors does not matter, only their direction.</summary>
    /// <returns>Null when the field vanishes at the start.</returns>
    private static PolyPath? Streamline(Func<Point3d, Vector3d> field, Point3d start, double step, int count)
    {
        if (step == 0) throw new ArgumentException("step must not be zero.");
        if (count < 1) throw new ArgumentException("count must be at least 1.");
        ExpansionBudget.Reserve(count + 1L);
        var points = new List<Point3d> { start };
        var at = start;
        if (!Direction(at, out var a)) return null;
        while (points.Count <= count && Direction(at + a * (step / 2), out var b)
            && Direction(at + b * (step / 2), out var c) && Direction(at + c * step, out var d))
        {
            at += (a + b * 2 + c * 2 + d) * (step / 6);
            // The line would turn back: it reached a point that the field flows into from all sides.
            if (!Direction(at, out var ahead) || ahead * a <= 0) break;
            points.Add(at);
            a = ahead;
        }
        return points.Count > 1 ? new PolyPath([.. points]) : null;

        bool Direction(Point3d point, out Vector3d direction)
        {
            direction = field(point);
            double length = Math.Sqrt(direction * direction);
            if (!(length > 1e-100 && double.IsFinite(length))) return false;
            direction /= length;
            return true;
        }
    }
}
