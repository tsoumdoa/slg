using Rhino.Geometry;

namespace Slg;

/// <summary>Orthonormal right-handed frames. All offsets are in model units.</summary>
internal static class PlaneOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        lib[":X"] = Vector3d.XAxis;
        lib[":Y"] = Vector3d.YAxis;
        lib[":Z"] = Vector3d.ZAxis;
        lib["world_xy"] = Plane.WorldXY;
        lib["world_yz"] = Plane.WorldYZ;
        lib["world_zx"] = Plane.WorldZX;
        lib["plane"] = (Native)(args => args switch
        {
            [Point3d o] => Frame(o, Vector3d.XAxis, Vector3d.YAxis),
            [Point3d o, Vector3d n] => FromNormal(o, n),
            [Point3d o, Vector3d x, Vector3d y] => Frame(o, x, y),
            _ => throw new ArgumentException("Expected plane(origin), plane(origin, normal) or plane(origin, xAxis, yAxis).")
        });
        lib[".origin"] = (Native)(args => args is [Plane p] ? p.Origin :
            throw new ArgumentException("Expected a plane for .origin."));
        foreach (var key in new[] { ".x", ".y", ".z" })
        {
            var previous = (Native)lib[key];
            lib[key] = (Native)(args => args is [Plane p]
                ? key switch { ".x" => p.XAxis, ".y" => p.YAxis, _ => p.ZAxis }
                : previous(args));
        }

        lib["decompose_plane"] = (Native)(args => args is [Plane p]
            ? new object[] { p.Origin, p.XAxis, p.YAxis, p.ZAxis }
            : throw new ArgumentException("Expected decompose_plane(plane)."));
        lib["local_point"] = (Native)(args => args switch
        {
            [Plane p, double u, double v] => Valid(p.PointAt(u, v)),
            [Plane p, double u, double v, double w] => Valid(p.PointAt(u, v, w)),
            _ => throw new ArgumentException("Expected local_point(plane, u, v [, w]).")
        });
        lib["rotate"] = (Native)(args => args switch
        {
            [Plane p, double angle] => Rotate(p, angle, p.ZAxis),
            [Plane p, double angle, Vector3d axis] => Rotate(p, angle, axis),
            _ => throw new ArgumentException("Expected rotate(plane, angle [, axis]).")
        });

        var move = (Native)lib["move"];
        lib["move"] = (Native)(args =>
        {
            var offset = Offset(args);
            if (args[0] is not Plane plane) return move([args[0], offset]);
            plane.Origin = Valid(plane.Origin + offset);
            return plane;
        });
    }

    internal static Vector3d Offset(object[] args)
    {
        Vector3d offset = args switch
        {
            [_, Vector3d v] => v,
            [Plane p, double d] => p.ZAxis * d,
            [_, Vector3d axis, double d] => VectorOps.Unit(axis) * d,
            [_, double dx, double dy, double dz] => new Vector3d(dx, dy, dz),
            _ => throw new ArgumentException("Expected move(geometry, vector), move(geometry, axis, distance), " +
                "move(geometry, dx, dy, dz) or move(plane, distance) along local Z.")
        };
        return offset.IsValid ? offset : throw new ArgumentException("Expected a finite move offset.");
    }

    private static Point3d Valid(Point3d point) => point.IsValid ? point :
        throw new ArgumentException("Expected a finite point.");

    // A single normal leaves roll unspecified. Project the next world axis
    // cyclically after the dominant coordinate, so +X, +Y, +Z give YZ, ZX, XY.
    private static Plane FromNormal(Point3d origin, Vector3d normal)
    {
        var z = VectorOps.Unit(normal);
        var seed = Math.Abs(z.X) >= Math.Max(Math.Abs(z.Y), Math.Abs(z.Z)) ? Vector3d.YAxis :
            Math.Abs(z.Y) >= Math.Abs(z.Z) ? Vector3d.ZAxis : Vector3d.XAxis;
        var y = Vector3d.CrossProduct(z, seed);
        return Frame(origin, Vector3d.CrossProduct(y, z), y);
    }

    internal static Plane Frame(Point3d origin, Vector3d xAxis, Vector3d yAxis)
    {
        var x = VectorOps.Unit(xAxis);
        var cross = Vector3d.CrossProduct(x, VectorOps.Unit(yAxis));
        if (cross.Length < 1e-10) throw new ArgumentException("Plane axes must not be parallel.");
        var z = VectorOps.Unit(cross);
        // Set all three axes explicitly so this also works without a running Rhino process.
        var p = Plane.WorldXY;
        p.Origin = Valid(origin);
        p.XAxis = x;
        p.YAxis = VectorOps.Unit(Vector3d.CrossProduct(z, x));
        p.ZAxis = z;
        return p;
    }

    private static Plane Rotate(Plane plane, double angle, Vector3d axis)
    {
        if (!double.IsFinite(angle)) throw new ArgumentException("Expected a finite rotation angle in radians.");
        var n = VectorOps.Unit(axis);
        var (sin, cos) = Math.SinCos(angle);
        // Rodrigues rotation around a line through the plane's own origin.
        Vector3d Turn(Vector3d v) =>
            v * cos + Vector3d.CrossProduct(n, v) * sin + n * ((n * v) * (1 - cos));
        return Frame(plane.Origin, Turn(plane.XAxis), Turn(plane.YAxis));
    }
}
