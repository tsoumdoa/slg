using Rhino.Geometry;

namespace Slg;

/// <summary>A transform that applies to every shape. A shape keeps its type where that is exact. Otherwise it
/// becomes the closest general one: a circle turns into an ellipse, a rectangle into a polyline, a solid into
/// a Brep. Only curved leftovers and Rhino's own geometry need the kernel.</summary>
internal readonly struct Affine
{
    // Relative size below which a length or an angle is rounding noise.
    private const double Noise = 1e-9;

    private readonly double xx, xy, xz, x, yx, yy, yz, y, zx, zy, zz, z;

    internal Affine(Transform t)
    {
        if (!t.IsValid) throw new ArgumentException("The transform contains invalid numbers.");
        if (t.M30 != 0 || t.M31 != 0 || t.M32 != 0 || t.M33 != 1)
            throw new ArgumentException("The transform has perspective, which shapes cannot follow.");
        (xx, xy, xz, x) = (t.M00, t.M01, t.M02, t.M03);
        (yx, yy, yz, y) = (t.M10, t.M11, t.M12, t.M13);
        (zx, zy, zz, z) = (t.M20, t.M21, t.M22, t.M23);
    }

    /// <summary>From what the three world axes and the world origin become.</summary>
    internal Affine(Vector3d xAxis, Vector3d yAxis, Vector3d zAxis, Vector3d origin)
    {
        (xx, yx, zx) = (xAxis.X, xAxis.Y, xAxis.Z);
        (xy, yy, zy) = (yAxis.X, yAxis.Y, yAxis.Z);
        (xz, yz, zz) = (zAxis.X, zAxis.Y, zAxis.Z);
        (x, y, z) = (origin.X, origin.Y, origin.Z);
    }

    internal Point3d Of(Point3d p)
    {
        double a = p.X, b = p.Y, c = p.Z;
        return new(xx * a + xy * b + xz * c + x, yx * a + yy * b + yz * c + y, zx * a + zy * b + zz * c + z);
    }

    internal Vector3d Of(Vector3d v)
    {
        double a = v.X, b = v.Y, c = v.Z;
        return new(xx * a + xy * b + xz * c, yx * a + yy * b + yz * c, zx * a + zy * b + zz * c);
    }

    /// <summary>Negative when the transform turns a shape inside out.</summary>
    private double Determinant => xx * (yy * zz - yz * zy) - xy * (yx * zz - yz * zx) + xz * (yx * zy - yy * zx);

    /// <summary>The transform squeezes space into a plane, a line or a point.</summary>
    private bool IsFlat => Math.Abs(Determinant) <=
        1e-12 * Of(Vector3d.XAxis).Length * Of(Vector3d.YAxis).Length * Of(Vector3d.ZAxis).Length;

    /// <summary>A move with a positive scale leaves every direction exactly as it was.</summary>
    private bool KeepsDirections => xx > 0 && xx == yy && xx == zz
        && xy == 0 && xz == 0 && yx == 0 && yz == 0 && zx == 0 && zy == 0;

    internal Affine Inverse()
    {
        if (IsFlat) throw new ArgumentException("The transform flattens shapes, so it has no inverse.");
        double d = 1 / Determinant;
        var back = new Affine(
            new Vector3d(yy * zz - yz * zy, yz * zx - yx * zz, yx * zy - yy * zx) * d,
            new Vector3d(xz * zy - xy * zz, xx * zz - xz * zx, xy * zx - xx * zy) * d,
            new Vector3d(xy * yz - xz * yy, xz * yx - xx * yz, xx * yy - xy * yx) * d, Vector3d.Zero);
        return new(back.Of(Vector3d.XAxis), back.Of(Vector3d.YAxis), back.Of(Vector3d.ZAxis), -back.Of(new Vector3d(x, y, z)));
    }

    internal object Of(object shape) => shape switch
    {
        Point3d p => Of(p) is { IsValid: true } moved ? moved : throw Invalid(),
        Vector3d v => Of(v) is { IsValid: true } turned ? turned : throw Invalid(),
        Plane p => Of(p),
        Line l => Between(Of(l.From), Of(l.To)),
        Circle c => Of(c),
        Arc a => Of(a),
        Ellipse e => Oval(new Axes(this, e.Plane), e.Radius1, e.Radius2),
        Rectangle3d r => Of(r),
        Box b => Of(b),
        Sphere s => Of(s),
        Cylinder c => Of(c),
        CurvePath path => Of(path).Value,
        PolyMesh mesh => Of(mesh),
        GeometryBase geometry => Kernel(geometry),
        _ => throw new ArgumentException($"A transform cannot apply to {Name(shape)}.")
    };

    private static string Name(object shape) => Geometry.TypeName(shape.GetType()) ?? "value";
    private static ArgumentException Invalid() => new("The result is not valid. Check the values.");

    /// <summary>The axes of a plane after the transform, and how much each of them stretched.</summary>
    private readonly struct Axes
    {
        internal readonly Point3d Origin;
        internal readonly Vector3d X, Y;
        /// <summary>Right-handed. Only meaningful when IsSquare.</summary>
        internal readonly Plane Plane;
        /// <summary>Z is negative when the third axis ends up on the other side.</summary>
        internal readonly double ScaleX, ScaleY, ScaleZ;
        /// <summary>The first two axes are still perpendicular.</summary>
        internal readonly bool IsSquare;
        /// <summary>All three axes are.</summary>
        internal readonly bool IsUpright;

        internal Axes(in Affine t, Plane plane)
        {
            Origin = t.Of(plane.Origin);
            if (!Origin.IsValid) throw Invalid();
            (X, Y) = (t.Of(plane.XAxis), t.Of(plane.YAxis));
            if (t.KeepsDirections)
            {
                plane.Origin = Origin;
                Plane = plane;
                ScaleX = ScaleY = ScaleZ = t.xx;
                IsSquare = IsUpright = true;
                return;
            }
            var z = t.Of(plane.ZAxis);
            double length = z.Length, size = Math.Max(length, Math.Max(X.Length, Y.Length));
            (ScaleX, ScaleY) = (X.Length, Y.Length);
            IsSquare = Math.Min(ScaleX, ScaleY) > Noise * size && Math.Abs(X * Y) <= Noise * ScaleX * ScaleY;
            if (!IsSquare) return;
            var (x, y) = (X / ScaleX, Y / ScaleY);
            var normal = VectorMath.Unit(Vector3d.CrossProduct(x, y));
            Plane = VectorMath.Of(Origin, x, y, normal);
            ScaleZ = z * normal;
            IsUpright = length > Noise * size && (z - normal * ScaleZ).Length <= Noise * length;
        }

        internal bool IsRound => IsSquare && Same(ScaleX, ScaleY);
        internal static bool Same(double a, double b) => Math.Abs(a - b) <= Noise * a;
    }

    private Plane Of(Plane plane)
    {
        var to = new Axes(this, plane);
        if (to.IsSquare) return to.Plane;
        if (Vector3d.CrossProduct(to.X, to.Y).Length <= Noise * to.X.Length * to.Y.Length)
            throw new ArgumentException("The transform squeezes this plane into a line.");
        return VectorMath.Frame(to.Origin, to.X, to.Y);
    }

    private Line Between(Point3d from, Point3d to)
    {
        double rounding = IsFlat ? 1e-14 * from.DistanceTo(Point3d.Origin) : 0;
        return from.DistanceTo(to) > rounding ? new(from, to)
            : throw new ArgumentException("The transform squeezes this curve into a point.");
    }

    private object Of(Circle circle)
    {
        var to = new Axes(this, circle.Plane);
        return to.IsRound ? new Circle(to.Plane, circle.Radius * to.ScaleX) : Oval(to, circle.Radius, circle.Radius);
    }

    // The images of two perpendicular radii are conjugate radii of the new ellipse. Turn them until they are
    // perpendicular again. An ellipse seen from its edge is a line.
    private object Oval(in Axes to, double radiusX, double radiusY)
    {
        if (to.IsSquare) return new Ellipse(to.Plane, radiusX * to.ScaleX, radiusY * to.ScaleY);
        Vector3d a = to.X * radiusX, b = to.Y * radiusY;
        var (sin, cos) = Math.SinCos(Math.Atan2(2 * (a * b), a * a - b * b) / 2);
        Vector3d major = a * cos + b * sin, minor = b * cos - a * sin;
        double longer = major.Length, shorter = minor.Length;
        if (shorter <= Noise * longer) return Between(to.Origin - major, to.Origin + major);
        var x = major / longer;
        var normal = VectorMath.Unit(Vector3d.CrossProduct(x, minor / shorter));
        return new Ellipse(VectorMath.Of(to.Origin, x, Vector3d.CrossProduct(normal, x), normal), longer, shorter);
    }

    private object Of(Arc arc)
    {
        var to = new Axes(this, arc.Plane);
        if (to.IsRound) return new Arc { Plane = to.Plane, Radius = arc.Radius * to.ScaleX, AngleDomain = arc.AngleDomain };
        return arc.IsCircle ? Oval(to, arc.Radius, arc.Radius)
            : NurbsPath.Arc(arc.Plane, arc.Radius, arc.Radius, arc.AngleDomain.T0, arc.AngleDomain.T1).Mapped(this);
    }

    private object Of(Rectangle3d rectangle)
    {
        var to = new Axes(this, rectangle.Plane);
        if (to.IsSquare) return new Rectangle3d(to.Plane, Times(rectangle.X, to.ScaleX), Times(rectangle.Y, to.ScaleY));
        Point3d a = Of(rectangle.Corner(0)), b = Of(rectangle.Corner(1)), c = Of(rectangle.Corner(2)), d = Of(rectangle.Corner(3));
        // Seen from its edge, a rectangle is as long as its longer diagonal.
        if (Vector3d.CrossProduct(to.X, to.Y).Length <= Noise * (to.X.SquareLength + to.Y.SquareLength))
            return a.DistanceTo(c) >= b.DistanceTo(d) ? Between(a, c) : Between(b, d);
        return new PolyPath([a, b, c, d, a]);
    }

    private object Of(Box box)
    {
        var to = new Axes(this, box.Plane);
        if (to.IsUpright) return new Box(to.Plane, Times(box.X, to.ScaleX), Times(box.Y, to.ScaleY), Times(box.Z, to.ScaleZ));
        if (!IsFlat) return Solid(box);
        // No solid is flat, but a mesh can be.
        var corners = new Point3d[8];
        for (int i = 0; i < 8; i++)
            corners[i] = box.Plane.PointAt(box.X[i % 4 is 1 or 2 ? 1 : 0], box.Y[i % 4 > 1 ? 1 : 0], box.Z[i / 4]);
        return Of(new PolyMesh(corners, [0, 3, 2, 1, 4, 5, 6, 7, 0, 1, 5, 4, 1, 2, 6, 5, 2, 3, 7, 6, 3, 0, 4, 7]));
    }

    private object Of(Sphere sphere)
    {
        var to = new Axes(this, sphere.EquatorialPlane);
        return to.IsRound && to.IsUpright && Axes.Same(to.ScaleX, Math.Abs(to.ScaleZ))
            ? new Sphere(to.Plane, sphere.Radius * to.ScaleX) : Solid(sphere);
    }

    private object Of(Cylinder cylinder)
    {
        var to = new Axes(this, cylinder.BasePlane);
        if (!to.IsRound || !to.IsUpright) return Solid(cylinder);
        var heights = Times(new(cylinder.Height1, cylinder.Height2), to.ScaleZ);
        return new Cylinder(new Circle(to.Plane, cylinder.Radius * to.ScaleX)) { Height1 = heights.T0, Height2 = heights.T1 };
    }

    private static Interval Times(Interval range, double scale) =>
        scale < 0 ? new(range.T1 * scale, range.T0 * scale) : new(range.T0 * scale, range.T1 * scale);

    private CurvePath Of(CurvePath path)
    {
        switch (path)
        {
            case PolyPath points: return Of(points);
            case NurbsPath nurbs: return nurbs.Mapped(this);
            case JoinedPath chain:
                var t = this;
                if (!IsFlat) return chain.Mapped(part => t.Of(part));
                // A line that stands on the plane becomes a point, which the curve does not need.
                var kept = Array.FindAll(chain.Pieces(), part => !(part is PolyPath && t.Collapses(part.At(0), part.At(1))));
                return kept.Length > 0 ? JoinedPath.Of(Array.ConvertAll(kept, part => t.Of(part)), chain.IsClosed)
                    : throw new ArgumentException("The transform squeezes this curve into a point.");
            // A circle, an arc, an ellipse or a curve of Rhino's.
            default: return CurvePath.Of(Of(path.Value))!;
        }
    }

    private bool Collapses(Point3d from, Point3d to) => Of(from) is var a && a.DistanceTo(Of(to)) <= 1e-12 * (a.DistanceTo(Point3d.Origin) + from.DistanceTo(to));

    private PolyPath Of(PolyPath path)
    {
        var points = Of(path.Points);
        return new PolyPath(IsFlat ? Distinct(points) : points);
    }

    // Corners above each other land on the same spot. A closed path stays closed.
    private static Point3d[] Distinct(Point3d[] points)
    {
        double size = 0;
        foreach (var p in points) size = Math.Max(size, Math.Max(p.DistanceTo(Point3d.Origin), p.DistanceTo(points[0])));
        var kept = new List<Point3d>(points.Length) { points[0] };
        for (int i = 1; i < points.Length; i++)
            if (points[i].DistanceTo(kept[^1]) > 1e-12 * size) kept.Add(points[i]);
        if (kept.Count < 2) throw new ArgumentException("The transform squeezes this curve into a point.");
        kept[^1] = points[^1];
        return [.. kept];
    }

    private PolyMesh Of(PolyMesh mesh)
    {
        var faces = mesh.Faces;
        if (Determinant < 0)
        {
            // Turn every face around, or the mesh would be inside out. A triangle repeats its third index.
            faces = new int[faces.Length];
            for (int i = 0; i < faces.Length; i += 4)
            {
                int a = mesh.Faces[i], b = mesh.Faces[i + 1], c = mesh.Faces[i + 2], d = mesh.Faces[i + 3];
                (faces[i], faces[i + 1], faces[i + 2], faces[i + 3]) = c == d ? (a, c, b, b) : (a, d, c, b);
            }
        }
        return new(Of(mesh.Vertices), faces, mesh.Colors);
    }

    internal Point3d[] Of(Point3d[] points)
    {
        var output = new Point3d[points.Length];
        var t = this;
        Work.For(points.Length, 5, (from, to) =>
        {
            var local = t;
            for (int i = from; i < to; i++) output[i] = local.Of(points[i]);
        });
        return output;
    }

    /// <summary>A whole list at once.</summary>
    internal object[] Of(ShapeRow row)
    {
        var items = row.Items;
        ExpansionBudget.Check(items.Length);
        var output = new object[items.Length];
        var t = this;
        Work.For(items.Length, 20, (from, to) =>
        {
            var local = t;
            for (int i = from; i < to; i++) output[i] = local.Of(items[i]);
        });
        return output;
    }

    private object Solid(object shape)
    {
        using var brep = Geometry.AsBrep(shape) ?? throw new ArgumentException("This transform needs a finite shape.");
        return Kernel(brep);
    }

    private GeometryBase Kernel(GeometryBase source)
    {
        // An arc or a plane cannot follow an uneven scale. Its NURBS form can.
        var copy = IsSimilar ? source.Duplicate() : Deformable(source);
        bool flat = IsFlat;
        if (copy != null && copy.Transform(ToTransform()) && (!flat || copy.IsValid)) return copy;
        copy?.Dispose();
        throw new ArgumentException(flat ? $"This {Name(source)} cannot be flattened. Use its edges or a mesh."
            : $"Rhino could not transform this {Name(source)}.");
    }

    private static GeometryBase? Deformable(GeometryBase source)
    {
        var copy = source.Duplicate();
        if (copy == null || copy.IsDeformable || copy.MakeDeformable()) return copy;
        copy.Dispose();
        return source switch { Curve c => c.ToNurbsCurve(), Extrusion e => e.ToBrep(), Surface s => s.ToNurbsSurface(), _ => null };
    }

    /// <summary>The transform only moves, turns, mirrors or scales evenly.</summary>
    private bool IsSimilar
    {
        get
        {
            var to = new Axes(this, Plane.WorldXY);
            return to.IsRound && to.IsUpright && Axes.Same(to.ScaleX, Math.Abs(to.ScaleZ));
        }
    }

    internal Transform ToTransform()
    {
        var t = Transform.Identity;
        (t.M00, t.M01, t.M02, t.M03) = (xx, xy, xz, x);
        (t.M10, t.M11, t.M12, t.M13) = (yx, yy, yz, y);
        (t.M20, t.M21, t.M22, t.M23) = (zx, zy, zz, z);
        return t;
    }
}

/// <summary>A list of shapes that never need the kernel, so threads can share the work. A plane is not among
/// them because it turns around itself.</summary>
internal sealed record ShapeRow(object[] Items)
{
    internal static ShapeRow? From(object value) =>
        value is object[] items && Array.TrueForAll(items, item =>
            item is Point3d or Vector3d or Line or Circle or Ellipse or Rectangle3d or PolyPath or NurbsPath or PolyMesh) ? new(items) : null;
}
