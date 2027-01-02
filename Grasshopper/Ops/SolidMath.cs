using Rhino.Geometry;

namespace Slg;

/// <summary>Boxes, spheres and cylinders by formula, without the kernel.</summary>
internal static class SolidMath
{
    internal static Cylinder Finite(Cylinder cylinder) => cylinder.IsFinite ? cylinder : throw Body.Infinite();

    internal static Point3d At(Box box, double x, double y, double z) => At(box.Plane, x, y, z);

    private static Point3d At(Plane plane, double x, double y, double z) =>
        plane.Origin + plane.XAxis * x + plane.YAxis * y + plane.ZAxis * z;

    private static Vector3d Local(Plane plane, Point3d point)
    {
        var offset = point - plane.Origin;
        return new(offset * plane.XAxis, offset * plane.YAxis, offset * plane.ZAxis);
    }

    internal static Point3d Center(Cylinder cylinder)
    {
        cylinder = Finite(cylinder);
        return At(cylinder.BasePlane, 0, 0, (cylinder.Height1 + cylinder.Height2) / 2);
    }

    internal static Point3d[] Corners(Box box)
    {
        var corners = new Point3d[8];
        for (int i = 0; i < 8; i++)
            corners[i] = At(box, (i & 3) is 1 or 2 ? box.X.T1 : box.X.T0, (i & 2) != 0 ? box.Y.T1 : box.Y.T0, i > 3 ? box.Z.T1 : box.Z.T0);
        return corners;
    }

    internal static Line[] Edges(Box box)
    {
        var c = Corners(Solid(box));
        var edges = new Line[12];
        for (int i = 0; i < 4; i++)
        {
            edges[i] = new(c[i], c[(i + 1) % 4]);
            edges[i + 4] = new(c[i], c[i + 4]);
            edges[i + 8] = new(c[i + 4], c[(i + 1) % 4 + 4]);
        }
        return edges;
    }

    internal static Box Solid(Box box) => box.X.IsIncreasing && box.Y.IsIncreasing && box.Z.IsIncreasing
        ? box : throw new ArgumentException("This box is flat. It needs three sizes above zero.");

    /// <summary>Six rectangles whose normals point outward.</summary>
    internal static Rectangle3d[] Faces(Box box)
    {
        var p = Solid(box).Plane;
        Point3d low = At(box, box.X.T0, box.Y.T0, box.Z.T0), high = At(box, box.X.T1, box.Y.T1, box.Z.T1);
        double x = box.X.Length, y = box.Y.Length, z = box.Z.Length;
        // At opposite corners, reverse the order of the axes to point outward.
        return [
            new(VectorMath.Frame(low, p.ZAxis, p.YAxis), z, y),
            new(VectorMath.Frame(high, -p.YAxis, -p.ZAxis), y, z),
            new(VectorMath.Frame(low, p.XAxis, p.ZAxis), x, z),
            new(VectorMath.Frame(high, -p.ZAxis, -p.XAxis), z, x),
            new(VectorMath.Frame(low, p.YAxis, p.XAxis), y, x),
            new(VectorMath.Frame(high, -p.XAxis, -p.YAxis), x, y)
        ];
    }

    internal static bool Contains(Box box, Point3d point, double tolerance)
    {
        var p = Local(box.Plane, point);
        return Within(box.X, p.X) && Within(box.Y, p.Y) && Within(box.Z, p.Z);
        bool Within(Interval span, double t) => t >= span.Min - tolerance && t <= span.Max + tolerance;
    }

    internal static bool Contains(Sphere sphere, Point3d point, double tolerance) =>
        point.DistanceTo(sphere.Center) <= sphere.Radius + tolerance;

    internal static bool Contains(Cylinder cylinder, Point3d point, double tolerance)
    {
        var p = Local(Finite(cylinder).BasePlane, point);
        return p.Z >= Math.Min(cylinder.Height1, cylinder.Height2) - tolerance && p.Z <= Math.Max(cylinder.Height1, cylinder.Height2) + tolerance
            && Math.Sqrt(p.X * p.X + p.Y * p.Y) <= cylinder.Radius + tolerance;
    }

    internal static Point3d Closest(Box box, Point3d point)
    {
        var p = Local(box.Plane, point);
        double x = Math.Clamp(p.X, box.X.Min, box.X.Max), y = Math.Clamp(p.Y, box.Y.Min, box.Y.Max), z = Math.Clamp(p.Z, box.Z.Min, box.Z.Max);
        if (x == p.X && y == p.Y && z == p.Z)
        {
            // From inside, go straight to the nearest face.
            double sideX = Nearer(box.X, x), sideY = Nearer(box.Y, y), sideZ = Nearer(box.Z, z);
            double dx = Math.Abs(sideX - x), dy = Math.Abs(sideY - y), dz = Math.Abs(sideZ - z);
            if (dx <= dy && dx <= dz) x = sideX;
            else if (dy <= dz) y = sideY;
            else z = sideZ;
        }
        return At(box, x, y, z);

        static double Nearer(Interval span, double t) => t - span.Min <= span.Max - t ? span.Min : span.Max;
    }

    internal static Point3d Closest(Sphere sphere, Point3d point) => sphere.Center + sphere.Radius
        * (point == sphere.Center ? sphere.EquatorialPlane.XAxis : VectorMath.Unit(point - sphere.Center));

    internal static Point3d Closest(Cylinder cylinder, Point3d point)
    {
        var p = Local(Finite(cylinder).BasePlane, point);
        double low = Math.Min(cylinder.Height1, cylinder.Height2), high = Math.Max(cylinder.Height1, cylinder.Height2);
        double away = Math.Sqrt(p.X * p.X + p.Y * p.Y), radius = cylinder.Radius;
        double x = away > 0 ? p.X / away : 1, y = away > 0 ? p.Y / away : 0;
        // The nearest point is on the side or on the nearer end.
        double sideZ = Math.Clamp(p.Z, low, high), side = double.Hypot(away - radius, p.Z - sideZ);
        double endZ = p.Z - low <= high - p.Z ? low : high, endOut = Math.Min(away, radius), end = double.Hypot(away - endOut, p.Z - endZ);
        return side <= end ? At(cylinder.BasePlane, x * radius, y * radius, sideZ) : At(cylinder.BasePlane, x * endOut, y * endOut, endZ);
    }
}
