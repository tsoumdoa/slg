using Rhino.Geometry;

namespace Slg;

/// <summary>Directions and frames without calls into Rhino, so inner loops stay fast and tests need no kernel.</summary>
internal static class VectorMath
{
    // Scale first so lengths for very large or very small directions remain representable.
    internal static Vector3d Unit(Vector3d v)
    {
        if (!v.IsValid || v.IsZero) throw new ArgumentException("Expected a nonzero finite direction.");
        double scale = Math.Max(Math.Abs(v.X), Math.Max(Math.Abs(v.Y), Math.Abs(v.Z)));
        var scaled = new Vector3d(v.X / scale, v.Y / scale, v.Z / scale);
        return scaled / scaled.Length;
    }

    /// <summary>A frame with this normal. A single normal leaves roll unspecified. Project the next world axis
    /// cyclically after the dominant coordinate, so +X, +Y, +Z give YZ, ZX, XY.</summary>
    internal static Plane Frame(Point3d origin, Vector3d normal)
    {
        var z = Unit(normal);
        var seed = Math.Abs(z.X) >= Math.Max(Math.Abs(z.Y), Math.Abs(z.Z)) ? Vector3d.YAxis :
            Math.Abs(z.Y) >= Math.Abs(z.Z) ? Vector3d.ZAxis : Vector3d.XAxis;
        var y = Vector3d.CrossProduct(z, seed);
        return Frame(origin, Vector3d.CrossProduct(y, z), y);
    }

    /// <summary>A right-handed frame that keeps the x axis and straightens the y axis.</summary>
    internal static Plane Frame(Point3d origin, Vector3d xAxis, Vector3d yAxis)
    {
        if (!origin.IsValid) throw new ArgumentException("Expected a finite point.");
        var x = Unit(xAxis);
        var cross = Vector3d.CrossProduct(x, Unit(yAxis));
        if (cross.Length < 1e-10) throw new ArgumentException("Plane axes must not be parallel.");
        var z = Unit(cross);
        return Of(origin, x, Unit(Vector3d.CrossProduct(z, x)), z);
    }

    /// <summary>A plane from axes that are already perpendicular units.</summary>
    internal static Plane Of(Point3d origin, Vector3d x, Vector3d y, Vector3d z)
    {
        // The constructors of Plane call the kernel. Its properties do not.
        var plane = Plane.WorldXY;
        plane.Origin = origin;
        plane.XAxis = x;
        plane.YAxis = y;
        plane.ZAxis = z;
        return plane;
    }

    /// <summary>Rotate a direction around a unit axis.</summary>
    internal static Vector3d Turn(Vector3d v, Vector3d axis, double angle)
    {
        var (sin, cos) = Math.SinCos(angle);
        return v * cos + Vector3d.CrossProduct(axis, v) * sin + axis * (axis * v * (1 - cos));
    }

    /// <summary>The normal of an outline, as long as twice the area it encloses. Repeating the first point is allowed.</summary>
    internal static Vector3d AreaVector(ReadOnlySpan<Point3d> outline)
    {
        // Measuring from the first point keeps precision far away from the world origin.
        var sum = Vector3d.Zero;
        for (int i = 2; i < outline.Length; i++)
            sum += Vector3d.CrossProduct(outline[i - 1] - outline[0], outline[i] - outline[0]);
        return sum;
    }
}
