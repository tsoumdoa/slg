using Rhino.Geometry;
using static Slg.Kernel;

namespace Slg;

/// <summary>Surfaces: construction from points and curves, and evaluation at u and v from 0 to 1.</summary>
internal static class SurfaceKit
{
    private const int MaximumPanels = 10_000;

    internal static readonly Op[] All =
    [
        new("surface", "Make a surface from three or four corners, or a smooth one through rows of points. u runs from row to row and v along each row.",
            "surface([origin, point(4m, 0), point(4m, 3m, 1m), point(0, 3m)])", Cornered, Through, Branches) { NeedsRhino = true },
        new("extrude", "Sweep an open or closed curve along a vector, without caps.", "extrude(circle(1m), :Z * 3m)",
            (Profile curve, Vector3d direction) => Valid(Surface.CreateExtrusion(Free(curve, direction), direction),
                "This curve could not be extruded.")) { NeedsRhino = true },
        new("ruled", "Connect two curves with straight lines.", "ruled(line(origin, point(4m, 0)), line(point(0, 3m, 2m), point(4m, 3m)))",
            (Profile a, Profile b) => Valid(NurbsSurface.CreateRuledSurface(a.Curve, b.Curve),
                "These curves could not be connected.")) { NeedsRhino = true },
        new("revolve", "Turn a curve around an axis, by a full turn unless an angle is given.",
            "revolve(line(point(2m, 0), point(1m, 0, 3m)), line(origin, point(0, 0, 1m)))", Revolve) { NeedsRhino = true },
        new("loft", "Build Breps through two or more sections in order.", "loft([circle(2m), circle(point(0, 0, 4m), 1m)])", Loft)
            { NeedsRhino = true },
        new("sweep", "Move one or more sections along a rail, or along two rails that guide both sides.",
            "sweep(line(origin, point(0, 0, 5m)), circle(1m))", Sweep, SweepTwo) { NeedsRhino = true },
        new("patch", "Fit one surface to curves that outline or cross it.", "patch([circle(3m), circle(point(0, 0, 1m), 1m)])",
            (Profile[] curves, Units units) => curves.Length == 0 ? throw new ArgumentException("A patch needs at least one curve.")
                : Valid(Brep.CreatePatch(Profile.Curves(curves), 10, 10, units.Tolerance),
                    "No surface fits these curves. Check that they are not all on one line.")) { NeedsRhino = true },
        new("planar", "Fill closed planar curves. Curves inside others become holes.", "planar(circle(4m))",
            (Profile boundary, Units units, double? tolerance = null) => Planar([boundary], units, tolerance), Planar) { NeedsRhino = true },

        new("surface_at", "The point at u and v.", "surface_at(extrude(circle(2m), :Z * 1m), 0.5, 0.5)",
            (Surface surface, double u, double v) => { Locate(surface, ref u, ref v); return surface.PointAt(u, v); }) { NeedsRhino = true },
        new("normal_at", "The direction that the surface faces at u and v.", "normal_at(extrude(circle(2m), :Z * 1m), 0.5, 0.5)",
            (Surface surface, double u, double v) => { Locate(surface, ref u, ref v); return Normal(surface, u, v); }) { NeedsRhino = true },
        new("surface_frame", "The plane that touches the surface at u and v. Its x axis follows u and its normal is the surface normal.",
            "surface_frame(extrude(circle(2m), :Z * 1m), 0.5, 0.5)", Frame) { NeedsRhino = true },
        new("surface_uv", "The [u, v] of the place on the surface nearest to a point. Trims are ignored.",
            "surface_uv(extrude(circle(2m), :Z * 1m), point(3m, 0, 20cm))",
            (Surface surface, Point3d point) => surface.ClosestPoint(point, out double u, out double v)
                ? new[] { surface.Domain(0).NormalizedParameterAt(u), surface.Domain(1).NormalizedParameterAt(v) }
                : throw new ArgumentException("No nearest place was found on this surface.")) { NeedsRhino = true },
        new("isocurve", "The curves on a surface that run along \"u\" or \"v\", at a fixed t from 0 to 1 of the other. Holes split them.",
            "isocurve(extrude(circle(2m), :Z * 1m), \"u\", 0.5)", Isocurve) { NeedsRhino = true },
        new("divide_surface", "Rows of points on a surface, with one more in each direction than the count. Trims are ignored.",
            "divide_surface(extrude(circle(2m), :Z * 1m), 12, 4)", Divide) { NeedsRhino = true },
        new("subdivide_uv", "Divide an untrimmed surface into rows of panels.",
            "subdivide_uv(extrude(line(origin, point(4m, 0)), :Z * 1m), 4, 2)", Subdivide) { NeedsRhino = true },
        new(".normal", "The direction that a surface faces near its middle.", "extrude(line(origin, point(2m, 0)), :Z * 1m).normal",
            (Surface surface) => GeometrySolveCache.Normal(surface, MiddleNormal)) { NeedsRhino = true },
    ];

    private static Surface Cornered(Point3d[] corners)
    {
        if (corners.Length is not (3 or 4))
            throw new ArgumentException($"A surface needs three or four corners, or rows of points. Received {corners.Length} points.");
        for (int i = 0; i < corners.Length; i++)
            if (corners[i] == corners[(i + 1) % corners.Length]) throw new ArgumentException("Two corners are the same point.");
        if (corners.Length == 3 && VectorMath.AreaVector(corners).IsZero) throw new ArgumentException("The corners lie on one line.");
        return Valid<Surface>(corners.Length == 3 ? NurbsSurface.CreateFromCorners(corners[0], corners[1], corners[2])
            : NurbsSurface.CreateFromCorners(corners[0], corners[1], corners[2], corners[3]), "These corners make no surface.");
    }

    private static Surface Through(Point3d[][] rows)
    {
        int rowCount = rows.Length, length = rows.Length > 0 ? rows[0].Length : 0;
        if (rowCount < 2 || length < 2) throw new ArgumentException("A surface needs at least two rows with two points each.");
        if (Array.Exists(rows, row => row.Length != length)) throw new ArgumentException("Every row needs the same number of points.");
        return Valid<Surface>(NurbsSurface.CreateThroughPoints(rows.SelectMany(row => row), rowCount, length,
            Math.Min(3, rowCount - 1), Math.Min(3, length - 1), false, false), "No surface goes through these points.");
    }

    // A grid usually arrives on a wire with one row per branch. A single branch is no grid, so it holds the corners.
    private static Surface Branches(Tree rows)
    {
        var points = rows.Branches.Values.Select(row => Array.ConvertAll(row, item => item is Point3d point ? point
            : throw new ArgumentException("surface needs points: three or four corners, or rows of points."))).ToArray();
        if (points is [var corners]) return Cornered(corners);
        // The rows of one grid count up in one place of their paths. Several grids would silently become one surface.
        var paths = rows.Branches.Keys.Select(path => path.Split(';')).ToArray();
        int counting = paths.Length == 0 ? 0 : Enumerable.Range(0, paths.Min(p => p.Length)).Count(k => Array.Exists(paths, p => p[k] != paths[0][k]));
        return counting <= 1 ? Through(points) : throw new ArgumentException("These are several grids. Use map to make a surface from each.");
    }

    // Check the direction before the curve is made.
    private static Curve Free(Profile curve, Vector3d direction) =>
        direction.IsZero ? throw new ArgumentException("direction must not be zero.") : curve.Curve;

    private static Surface Revolve(Profile profile, Line axis, double? angle = null)
    {
        double turn = angle ?? Math.Tau;
        if (turn == 0 || Math.Abs(turn) > Math.Tau + 1e-9) throw new ArgumentException("angle must be between -360deg and 360deg, and not zero.");
        return Valid<Surface>(RevSurface.Create(profile.Curve, axis, Math.Min(turn, 0), Math.Max(turn, 0)),
            "This curve could not be revolved. Check that it does not lie on the axis.");
    }

    private static Brep[] Loft(Profile[] sections, bool closed = false)
    {
        if (sections.Length == 0) return [];
        int needed = closed ? 3 : 2;
        if (sections.Length < needed) throw new ArgumentException($"A {(closed ? "closed " : "")}loft needs at least {(closed ? "three" : "two")} sections.");
        return Valid(Brep.CreateFromLoft(Profile.Curves(sections), Point3d.Unset, Point3d.Unset, LoftType.Normal, closed),
            "The loft failed. Check the order, direction and seams of the sections.");
    }

    private const string SweepFailed = "The sweep failed. Check the place and order of the sections along the rail.";

    private static Brep[] Sweep(Profile rail, Profile[] sections, Units units, double? tolerance = null)
    {
        double within = Tolerance(tolerance, units);
        return sections.Length == 0 ? [] : Valid(Brep.CreateFromSweep(rail.Curve, Profile.Curves(sections), false, within), SweepFailed);
    }

    private static Brep[] SweepTwo(Profile railA, Profile railB, Profile[] sections, Units units, double? tolerance = null)
    {
        double within = Tolerance(tolerance, units);
        return sections.Length == 0 ? []
            : Valid(Brep.CreateFromSweep(railA.Curve, railB.Curve, Profile.Curves(sections), false, within), SweepFailed);
    }

    private static Brep[] Planar(Profile[] boundaries, Units units, double? tolerance = null)
    {
        double within = Tolerance(tolerance, units);
        if (boundaries.Length == 0) return [];
        if (!Array.TrueForAll(boundaries, b => b.IsClosed)) throw new ArgumentException("Boundaries must be closed. Join open segments first.");
        var curves = Profile.Curves(boundaries);
        if (!Array.TrueForAll(curves, c => c.IsPlanar(within))) throw new ArgumentException("Boundaries must be planar.");
        return Valid(Brep.CreatePlanarBreps(curves, within), "The boundaries could not be filled. Check that they share a plane and do not cross.");
    }

    /// <summary>The only face of a Brep, for operations that evaluate one surface.</summary>
    internal static object? OneFace(object value) => value is not Brep brep ? null
        : brep.Faces.Count == 1 ? brep.Faces[0]
        : throw new ArgumentException($"This needs a single surface, but the Brep has {brep.Faces.Count} faces. Use .faces to pick one.");

    // From the unit square to the domain of the surface.
    private static void Locate(Surface surface, ref double u, ref double v)
    {
        if (!(u >= 0 && u <= 1 && v >= 0 && v <= 1)) throw new ArgumentException("u and v must be between 0 and 1.");
        u = surface.Domain(0).ParameterAt(u);
        v = surface.Domain(1).ParameterAt(v);
        if (surface is BrepFace { IsSurface: false } face && face.IsPointOnFace(u, v) == PointFaceRelation.Exterior)
            throw new ArgumentException("This u and v is outside the trimmed face.");
    }

    private static Vector3d Normal(Surface surface, double u, double v)
    {
        var normal = surface.NormalAt(u, v);
        if (!normal.IsValid || normal.IsZero) throw new ArgumentException("The surface has no normal here.");
        normal = VectorMath.Unit(normal);
        return surface is BrepFace { OrientationIsReversed: true } ? -normal : normal;
    }

    private static Plane Frame(Surface surface, double u, double v)
    {
        Locate(surface, ref u, ref v);
        if (!surface.FrameAt(u, v, out var frame)) throw new ArgumentException("The surface has no frame here.");
        return surface is BrepFace { OrientationIsReversed: true }
            ? VectorMath.Of(frame.Origin, frame.XAxis, -frame.YAxis, -frame.ZAxis) : frame;
    }

    private static Curve[] Isocurve(Surface surface, string direction, double t)
    {
        int along = direction switch { "u" => 0, "v" => 1, _ => throw new ArgumentException("direction must be \"u\" or \"v\".") };
        if (!(t >= 0 && t <= 1)) throw new ArgumentException("t must be between 0 and 1.");
        const string error = "No curve was found here.";
        double at = surface.Domain(1 - along).ParameterAt(t);
        var whole = Valid(surface.IsoCurve(along, at), error);
        if (surface is not BrepFace { IsSurface: false } face) return [whole];
        // The curve keeps the parameters of the surface, so the trimmed intervals cut it directly.
        using (whole)
        {
            var spans = (face.TrimAwareIsoIntervals(along, at) ?? []).Where(span => Math.Abs(span.Length) > 1e-9).ToArray();
            return Each(spans.Length, i => whole.Trim(spans[i].Min, spans[i].Max), error);
        }
    }

    private static Point3d[][] Divide(Surface surface, int uCount, int vCount)
    {
        if (uCount < 1 || vCount < 1) throw new ArgumentException("u_count and v_count must be at least 1.");
        ExpansionBudget.Check((uCount + 1L) * (vCount + 1L));
        Interval du = surface.Domain(0), dv = surface.Domain(1);
        var rows = new Point3d[uCount + 1][];
        for (int i = 0; i <= uCount; i++)
        {
            double u = du.ParameterAt((double)i / uCount);
            rows[i] = new Point3d[vCount + 1];
            for (int j = 0; j <= vCount; j++) rows[i][j] = surface.PointAt(u, dv.ParameterAt((double)j / vCount));
        }
        return rows;
    }

    private static Surface[][] Subdivide(Surface surface, int uCount, int vCount)
    {
        if (uCount < 1 || vCount < 1) throw new ArgumentException("u_count and v_count must be at least 1.");
        if ((long)uCount * vCount > MaximumPanels) throw new ArgumentException($"A surface can have at most {MaximumPanels} panels.");
        // Trimming the surface under a trimmed face would fill its holes again.
        if (surface is BrepFace { IsSurface: false }) throw new ArgumentException("subdivide_uv needs an untrimmed surface.");
        Interval du = surface.Domain(0), dv = surface.Domain(1);
        static Interval Span(Interval domain, int i, int count) => new(domain.ParameterAt((double)i / count), domain.ParameterAt((i + 1d) / count));
        var panels = Each(uCount * vCount, n => surface.Trim(Span(du, n / vCount, uCount), Span(dv, n % vCount, vCount)),
            "A panel could not be cut from this surface.");
        return panels.Chunk(vCount).ToArray();
    }

    private static Vector3d MiddleNormal(Surface surface)
    {
        double u = surface.Domain(0).Mid, v = surface.Domain(1).Mid;
        if (surface is not BrepFace { IsSurface: false } face || face.IsPointOnFace(u, v) == PointFaceRelation.Interior)
            return Normal(surface, u, v);

        // The middle of the domain can lie in a hole or beside an off-center trim. Look across
        // the outer loop instead, along the widest part of the face first.
        using var loop = face.OuterLoop?.To2dCurve();
        if (loop != null)
        {
            var bounds = loop.GetBoundingBox(true);
            foreach (double t in (ReadOnlySpan<double>)[0.5, 0.25, 0.75])
            {
                v = bounds.Min.Y + (bounds.Max.Y - bounds.Min.Y) * t;
                foreach (var span in (face.TrimAwareIsoIntervals(0, v) ?? []).OrderByDescending(s => Math.Abs(s.Length)))
                    if (face.IsPointOnFace(span.Mid, v) == PointFaceRelation.Interior) return Normal(face, span.Mid, v);
            }
        }
        throw new ArgumentException("No point inside this face was found. Use normal_at with a u and v on the face.");
    }
}
