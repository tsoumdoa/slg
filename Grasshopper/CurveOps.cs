using Rhino.Geometry;

namespace Slg;

internal static class CurveOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        Extend(lib, ".mid", item => item switch
        {
            Line line => line.PointAt(0.5),
            Arc arc => arc.MidPoint,
            Circle circle => circle.PointAt(Math.PI),
            Ellipse ellipse => EllipseAt(ellipse, 0.5),
            Rectangle3d rectangle => rectangle.Corner(2),
            Curve curve => curve.NormalizedLengthParameter(0.5, out double t) && curve.PointAt(t) is { IsValid: true } point
                ? point : throw new ArgumentException("Could not find the curve's half-length point."),
            _ => null
        });
        Extend(lib, ".start", item => item switch
        {
            Arc a => a.StartPoint, Ellipse e => EllipseAt(e, 0),
            Circle c => c.PointAt(0), Rectangle3d r => r.Corner(0), _ => null
        });
        Extend(lib, ".end", item => item switch
        {
            Arc a => a.EndPoint, Ellipse e => EllipseAt(e, 0),
            Circle c => c.PointAt(0), Rectangle3d r => r.Corner(0), _ => null
        });
        Extend(lib, ".closed", item => item switch
        {
            Arc a => a.IsCircle, Ellipse or Circle or Rectangle3d => true,
            Line => false, Mesh mesh => GeometrySolveCache.IsClosed(mesh, static m => m.IsClosed), _ => null
        });
        Extend(lib, ".solid", item => item switch
        {
            Brep brep => GeometrySolveCache.IsSolid(brep, static b => b.IsSolid),
            Mesh mesh => GeometrySolveCache.IsSolid(mesh, static m => m.IsSolid), _ => null
        });
        Extend(lib, ".area", item => item switch
        {
            Brep b => GeometrySolveCache.Area(b, static brep => Area(AreaMassProperties.Compute(brep))),
            BrepFace face => GeometrySolveCache.Area(face, FaceArea),
            Surface s => GeometrySolveCache.Area(s, SurfaceArea),
            Mesh m => GeometrySolveCache.Area(m, static mesh => Area(AreaMassProperties.Compute(mesh))), _ => null
        });
        Extend(lib, ".vertices", item => item switch
        {
            Mesh m => GeometrySolveCache.Vertices(m, MeshVertices),
            Brep b => GeometrySolveCache.Vertices(b, BrepVertices), _ => null
        });
        Extend(lib, ".faces", item => item is Mesh mesh ? MeshFaces(mesh) : null);

        var sample = (Native)lib["point_at"];
        lib["point_at"] = (Native)(args => args switch
        {
            [Arc a, double t] when t is >= 0 and <= 1 => a.PointAt(a.AngleDomain.ParameterAt(t)),
            [Ellipse e, double t] when t is >= 0 and <= 1 => EllipseAt(e, t),
            _ => sample(args)
        });
        foreach (string name in new[] { "trim", "divide", "extrude" })
        {
            var original = (Native)lib[name];
            lib[name] = (Native)(args =>
            {
                if (args.Length == 0 || args[0] is not (Arc or Ellipse)) return original(args);
                using Curve curve = args[0] is Arc arc ? new ArcCurve(arc) :
                    ((Ellipse)args[0]).ToNurbsCurve() ?? throw new ArgumentException("Invalid ellipse.");
                var converted = (object[])args.Clone();
                converted[0] = curve;
                if (name == "trim" && args is [Ellipse e, double a, double b] && a >= 0 && a < b && b <= 1)
                {
                    converted[1] = EllipseParameter(curve, e, a);
                    converted[2] = EllipseParameter(curve, e, b);
                }
                return original(converted);
            });
        }

        lib["reverse_curve"] = (Native)(args => args switch
        {
            [Line line] => new Line(line.To, line.From),
            [Curve curve] => Reverse(curve),
            _ => throw new ArgumentException("Expected reverse_curve(line or curve).")
        });
        lib["bounds"] = (Native)(args =>
        {
            var plane = Frame(args, "bounds");
            return new Box(plane, Extents(args[0], plane));
        });
        lib["bounds_all"] = (Raw)(args =>
        {
            var plane = Frame(args, "bounds_all");
            if (args[0] is Tree tree)
                return new Tree(tree.Branches.Select(pair =>
                {
                    var value = Combine(pair.Value, plane);
                    return KeyValuePair.Create(pair.Key, value as object[] ?? [value]);
                }));
            return Combine(args[0], plane);
        });
        lib["surface_at"] = (Native)(args => Evaluate(args, false));
        lib["normal_at"] = (Native)(args => Evaluate(args, true));
    }

    private static void Extend(Dictionary<string, object> lib, string name, Func<object, object?> read)
    {
        var prior = lib.GetValueOrDefault(name) as Native;
        lib[name] = (Native)(args => (args is [var item] ? read(item) : null) ?? prior?.Invoke(args)
            ?? throw new ArgumentException($"Unsupported geometry for {name}."));
    }

    private static object[] MeshVertices(Mesh mesh)
    {
        var points = mesh.Vertices.ToPoint3dArray();
        var result = new object[points.Length];
        for (int i = 0; i < points.Length; i++) result[i] = points[i];
        return result;
    }

    private static object[] BrepVertices(Brep brep)
    {
        var vertices = brep.Vertices;
        var result = new object[vertices.Count];
        for (int i = 0; i < result.Length; i++) result[i] = vertices[i].Location;
        return result;
    }

    private static object[] MeshFaces(Mesh mesh)
    {
        var faces = mesh.Faces;
        var result = new object[faces.Count];
        for (int i = 0; i < result.Length; i++)
        {
            var f = faces[i];
            result[i] = f.IsTriangle
                ? new object[] { (double)f.A, (double)f.B, (double)f.C }
                : new object[] { (double)f.A, (double)f.B, (double)f.C, (double)f.D };
        }
        return result;
    }

    private static double FaceArea(BrepFace face)
    {
        // Untrimmed faces match their underlying surface domain directly.
        if (face.IsSurface) return SurfaceArea(face);
        // Reuse a solve-cached trimmed patch if closest_point already built one.
        if (GeometrySolveCache.TryGetTrimmedFacePatch(face) is { } cachedPatch)
            return Area(AreaMassProperties.Compute(cachedPatch));
        // The underlying surface includes material removed by trimming.
        using var part = face.DuplicateFace(false) ?? throw new ArgumentException("Invalid face.");
        return Area(AreaMassProperties.Compute(part));
    }

    private static double SurfaceArea(Surface surface)
    {
        // Rhino can return null for valid multi-span extrusions, including
        // rectangular walls. The Brep overload integrates those spans.
        if (AreaMassProperties.Compute(surface) is { } properties) return Area(properties);
        using var brep = Brep.CreateFromSurface(surface);
        return Area(brep == null ? null : AreaMassProperties.Compute(brep));
    }

    private static double Area(AreaMassProperties? properties)
    {
        using (properties)
            return properties?.Area ?? throw new ArgumentException("Could not compute surface area.");
    }

    private static Curve Reverse(Curve curve)
    {
        var copy = curve.DuplicateCurve();
        if (copy != null && copy.Reverse()) return copy;
        copy?.Dispose();
        throw new ArgumentException("Could not reverse curve.");
    }

    private static Point3d EllipseAt(Ellipse e, double t) =>
        e.Plane.PointAt(e.Radius1 * Math.Cos(t * Math.Tau), e.Radius2 * Math.Sin(t * Math.Tau));

    // NURBS knots do not generally advance at constant angle. Recover the
    // parameter of the sampled point and disambiguate the two seam ends.
    private static double EllipseParameter(Curve curve, Ellipse ellipse, double t)
    {
        if (t is 0 or 1) return t;
        if (curve.ClosestPoint(EllipseAt(ellipse, t), out double u))
            return curve.Domain.NormalizedParameterAt(u);
        throw new ArgumentException("Could not locate the requested trim on the ellipse.");
    }

    private static object Evaluate(object[] args, bool normal)
    {
        if (args is not [var shape, double u, double v] || !(u >= 0 && u <= 1 && v >= 0 && v <= 1))
            throw new ArgumentException("Expected (surface, u, v) with u and v between 0 and 1.");
        var surface = shape switch
        {
            Surface s => s,
            Brep b when b.Faces.Count == 1 => b.Faces[0],
            _ => throw new ArgumentException("Expected a surface or a single-face Brep.")
        };
        u = surface.Domain(0).ParameterAt(u);
        v = surface.Domain(1).ParameterAt(v);
        if (surface is BrepFace face && face.IsPointOnFace(u, v) == PointFaceRelation.Exterior)
            throw new ArgumentException("UV location falls outside the trimmed face.");
        if (!normal)
        {
            var p = surface.PointAt(u, v);
            return p.IsValid ? p : throw new ArgumentException("Invalid surface point.");
        }
        return FaceOps.OrientedNormal(surface, u, v);
    }

    private static Plane Frame(object[] args, string name) => args switch
    {
        [_] => Plane.WorldXY,
        [_, Plane p] when p.Origin.IsValid && p.XAxis.IsUnitVector && p.YAxis.IsUnitVector && p.ZAxis.IsUnitVector => p,
        _ => throw new ArgumentException($"Expected {name}(geometry[, plane]).")
    };

    private static object Combine(object items, Plane plane)
    {
        BoundingBox? result = null;
        int budget = 1_000_000;
        void Visit(object item, int depth)
        {
            if (--budget < 0 || depth > 128)
                throw new InvalidOperationException("Collection too large or deeply nested for bounds_all.");
            if (item is object[] children)
            {
                foreach (var child in children) Visit(child, depth + 1);
                return;
            }
            var local = Extents(item, plane);
            result = result is BoundingBox prior ? BoundingBox.Union(prior, local) : local;
        }

        Visit(items, 0);
        return result is BoundingBox box ? new Box(plane, box) : Array.Empty<object>();
    }

    // Project the geometry itself into frame coordinates. Rotating a precomputed
    // world bounding box would overestimate extents in a rotated frame.
    private static BoundingBox Extents(object item, Plane frame)
    {
        Vector3d Direction(Vector3d v) => new(v * frame.XAxis, v * frame.YAxis, v * frame.ZAxis);
        Point3d Project(Point3d p) => new(Direction(p - frame.Origin));
        BoundingBox Oval(Point3d center, Plane plane, double a, double b)
        {
            var x = Direction(a * plane.XAxis);
            var y = Direction(b * plane.YAxis);
            double Extent(int i) => double.Hypot(x[i], y[i]);
            var d = new Vector3d(Extent(0), Extent(1), Extent(2));
            var local = Project(center);
            return new BoundingBox(local - d, local + d);
        }

        BoundingBox box;
        switch (item)
        {
            case GeometryBase geometry: box = GeometrySolveCache.Bounds(geometry, in frame); break;
            case Point3d p: box = new BoundingBox(Project(p), Project(p)); break;
            case Line line:
                var from = Project(line.From);
                box = new BoundingBox(from, from);
                box.Union(Project(line.To));
                break;
            case Arc arc:
                var start = Project(arc.StartPoint);
                box = new BoundingBox(start, start);
                box.Union(Project(arc.EndPoint));
                var ax = Direction(arc.Plane.XAxis);
                var ay = Direction(arc.Plane.YAxis);
                for (int i = 0; i < 3; i++)
                {
                    double phase = Math.Atan2(ay[i], ax[i]);
                    double first = phase + Math.PI * Math.Ceiling((arc.StartAngle - phase) / Math.PI);
                    for (int j = 0; j < 2 && first + j * Math.PI < arc.EndAngle; j++)
                        box.Union(Project(arc.PointAt(first + j * Math.PI)));
                }
                break;
            case Circle c: box = Oval(c.Center, c.Plane, c.Radius, c.Radius); break;
            case Ellipse e: box = Oval(e.Center, e.Plane, e.Radius1, e.Radius2); break;
            case Box b:
                var corner0 = Project(b.PointAt(0, 0, 0));
                box = new BoundingBox(corner0, corner0);
                for (int i = 1; i < 8; i++)
                    box.Union(Project(b.PointAt(i & 1, (i >> 1) & 1, (i >> 2) & 1)));
                break;
            case Rectangle3d r:
                var rc0 = Project(r.Corner(0));
                box = new BoundingBox(rc0, rc0);
                for (int i = 1; i < 4; i++) box.Union(Project(r.Corner(i)));
                break;
            case Sphere sphere:
                var r3 = new Vector3d(sphere.Radius, sphere.Radius, sphere.Radius);
                var center = Project(sphere.Center);
                box = new BoundingBox(center - r3, center + r3);
                break;
            case Cylinder c when c.IsFinite:
                box = Oval(c.CircleAt(c.Height1).Center, c.BasePlane, c.Radius, c.Radius);
                box.Union(Oval(c.CircleAt(c.Height2).Center, c.BasePlane, c.Radius, c.Radius));
                break;
            default: throw new ArgumentException("Expected a finite geometric object for bounds.");
        }
        return box.IsValid ? box : throw new ArgumentException("Invalid bounding box.");
    }
}
