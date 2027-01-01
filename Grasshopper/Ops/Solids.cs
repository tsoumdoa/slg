using Rhino.Geometry;
using Rhino.Geometry.Intersect;
using static Slg.Kernel;

namespace Slg;

/// <summary>Solids and Breps: shapes, Booleans, sections and measurements.</summary>
internal static class SolidKit
{
    private const int MaximumLevels = 10_000;

    internal static readonly Op[] All =
    [
        new("box", "Draw a box from its sizes or three intervals, starting at a point or plane.", "box(4m, 2m, 3m)",
            (double width, double depth, double height) => Box(Plane.WorldXY, width, depth, height),
            (Plane @base, double width, double depth, double height) => Box(@base, width, depth, height),
            (Interval x, Interval y, Interval z) => Box(Plane.WorldXY, x, y, z),
            (Plane @base, Interval x, Interval y, Interval z) => Box(@base, x, y, z)),
        new("sphere", "Draw a sphere around a point.", "sphere(2m)",
            (double radius) => new Sphere(Plane.WorldXY, Positive(radius, "radius")),
            (Plane @base, double radius) => new Sphere(@base, Positive(radius, "radius"))),
        new("cylinder", "Draw a cylinder that stands on a point, plane or circle.", "cylinder(1m, 3m)",
            (double radius, double height) => Cylinder(Plane.WorldXY, radius, height),
            (Plane @base, double radius, double height) => Cylinder(@base, radius, height),
            (Circle circle, double height) => new Cylinder(circle, Positive(height, "height"))),
        new("cone", "Draw a closed cone that stands on a point or plane.", "cone(1m, 3m)",
            (double radius, double height) => Cone(Plane.WorldXY, radius, height),
            (Plane @base, double radius, double height) => Cone(@base, radius, height)) { NeedsRhino = true },
        new("torus", "Draw a ring. radius reaches the middle of its tube.", "torus(3m, 50cm)",
            (double radius, double tubeRadius) => Torus(Plane.WorldXY, radius, tubeRadius),
            (Plane @base, double radius, double tubeRadius) => Torus(@base, radius, tubeRadius)) { NeedsRhino = true },
        new("pipe", "Draw a round pipe with flat ends along a curve. Along a line it is a cylinder.", "pipe(arc(3m, 180deg), 20cm)",
            Pipe, (Line line, double radius) => Cylinder(VectorMath.Frame(line.From, line.Direction), radius, line.Length)) { NeedsRhino = true },

        new("solid_extrude", "Extrude a closed planar curve into a closed solid.", "solid_extrude(rec(4m, 3m), :Z * 2m)", SolidExtrude) { NeedsRhino = true },
        new("cap", "Close the planar openings of a surface or Brep, which makes it a solid.", "cap(extrude(circle(2m), :Z * 1m))",
            (Body surface, Units units, double? tolerance = null) => { double within = Tolerance(tolerance, units); return Capped(surface.Brep, within); })
            { NeedsRhino = true },
        new("thicken", "Give a surface a thickness, which makes it a solid. A negative distance goes to the other side.",
            "thicken(extrude(line(origin, point(3m, 0)), :Z * 2m), 20cm)", Thicken) { NeedsRhino = true },
        new("fillet_edges", "Round all sharp edges of a solid.", "fillet_edges(box(4m, 2m, 3m), 20cm)", FilletEdges) { NeedsRhino = true },

        new("union", "Join solids into as few as possible. A whole list at once is fastest.", "union(sphere(2m), sphere(point(1m, 0), 2m))",
            (Body a, Body b, Units units, double? tolerance = null) => Union([a, b], units, tolerance), Union) { NeedsRhino = true },
        new("difference", "Cut the second solid out of the first.", "difference(sphere(2m), sphere(point(1m, 0), 2m))", Difference) { NeedsRhino = true },
        new("intersection", "Keep what two solids have in common.", "intersection(sphere(2m), sphere(point(1m, 0), 2m))", Intersect) { NeedsRhino = true },
        new("split_brep", "Cut a surface or solid into open pieces with another or with a plane. Use cap to close the pieces.",
            "split_brep(box(4m, 2m, 3m), plane(point(1m, 0), :X))",
            (Body brep, Plane cutter, Units units) => { using var cut = Across(brep, cutter); return Split(brep, cut, units.Tolerance); },
            (Body brep, Body cutter, Units units) => Split(brep, cutter.Brep, units.Tolerance)) { NeedsRhino = true },
        new("section", "The curves where a plane cuts a surface or solid.", "section(sphere(2m), world_xy)", Section) { NeedsRhino = true },
        new("contours", "Cut with parallel planes. They lie at whole multiples of the spacing from the world origin, along z unless a direction is given.",
            "contours(sphere(2m), 50cm)", Contours) { NeedsRhino = true },

        new("explode", "Split a Brep into its faces, keeping their trims. A box becomes six rectangles that face outward.",
            "explode(solid_extrude(rec(4m, 3m), :Z * 2m))", Faces, SolidMath.Faces) { NeedsRhino = true },
        new("contains", "Whether a closed solid contains a point. Its surface counts as inside.", "contains(box(4m, 2m, 3m), point(1m, 1m, 1m))",
            (Box solid, Point3d point, Units units) => SolidMath.Contains(solid, point, units.Tolerance),
            (Sphere solid, Point3d point, Units units) => SolidMath.Contains(solid, point, units.Tolerance),
            (Cylinder solid, Point3d point, Units units) => SolidMath.Contains(solid, point, units.Tolerance),
            (Body solid, Point3d point, Units units) => Contains(solid, point, units.Tolerance))
            { Shows = ["(solid: Brep, point: Point) → Boolean"] },
        new("closest_point", "The nearest point on the surface of a solid, surface or Brep.", "closest_point(sphere(2m), point(3m, 0))",
            (Box geometry, Point3d point) => SolidMath.Closest(geometry, point),
            (Sphere geometry, Point3d point) => SolidMath.Closest(geometry, point),
            (Cylinder geometry, Point3d point) => SolidMath.Closest(geometry, point),
            (Body geometry, Point3d point) => Closest(geometry, point)) { Shows = ["(geometry: Brep, point: Point) → Point"] },
        new("distance", "The shortest distance from a point to another or to the surface of a solid, surface or Brep.", "distance(origin, point(3m, 4m))",
            (Point3d a, Point3d b) => a.DistanceTo(b),
            (Point3d point, Box geometry) => point.DistanceTo(SolidMath.Closest(geometry, point)),
            (Point3d point, Sphere geometry) => Math.Abs(point.DistanceTo(geometry.Center) - geometry.Radius),
            (Point3d point, Cylinder geometry) => point.DistanceTo(SolidMath.Closest(geometry, point)),
            (Point3d point, Body geometry) => point.DistanceTo(Closest(geometry, point)))
            { Shows = ["(a: Point, b: Point) → Number", "(point: Point, geometry: Brep) → Number"] },

        new("to_mesh", "Turn a solid or surface into a mesh. size is the longest edge. Boxes, spheres and cylinders become closed meshes of quads.",
            "to_mesh(sphere(2m), 50cm)",
            (Box geometry, double? size = null) => SolidMesh.Box(geometry, Size(size)),
            (Sphere geometry, double? size = null) => SolidMesh.Sphere(geometry, Size(size)),
            (Cylinder geometry, double? size = null) => SolidMesh.Cylinder(geometry, Size(size)),
            (Body geometry, double? size = null) => Mesh(geometry, Size(size))) { Shows = ["(geometry: Brep, [size]) → Mesh"] },
        new("to_brep", "Turn a surface, box, sphere, cylinder or mesh into a Brep.", "to_brep(box(4m, 2m, 3m))",
            (Body geometry) => geometry.Brep.DuplicateBrep(),
            (Mesh mesh) => Valid(Brep.CreateFromMesh(mesh, true), "This mesh could not be turned into a Brep.")) { NeedsRhino = true },
        new("to_curve", "Turn a line, circle, arc, ellipse or rectangle into a curve.", "to_curve(rec(3m, 2m))",
            (PolyPath geometry) => geometry,
            (Profile geometry) => geometry.Curve.DuplicateCurve()),

        new(".plane", "The plane that a shape stands on. A sphere has one through its center.", "box(4m, 2m, 3m).plane",
            (Box box) => box.Plane, (Sphere sphere) => sphere.EquatorialPlane, (Cylinder cylinder) => cylinder.BasePlane),
        new(".center", "The middle of a shape. For a Brep it is the center of its volume, or of its area when it is open.", "box(4m, 2m, 3m).center",
            (Box box) => SolidMath.At(box, box.X.Mid, box.Y.Mid, box.Z.Mid), (Sphere sphere) => sphere.Center,
            (Cylinder cylinder) => SolidMath.Center(cylinder), (Body brep) => Center(brep)),
        new(".area", "The area of the whole surface.", "box(4m, 2m, 3m).area",
            (Box box) => box.Area, (Sphere sphere) => 4 * Math.PI * sphere.Radius * sphere.Radius,
            (Cylinder cylinder) => 2 * Math.PI * cylinder.Radius * (cylinder.Radius + SolidMath.Finite(cylinder).TotalHeight),
            (Body brep) => GeometrySolveCache.Area(brep.Brep, Area)),
        new(".volume", "The volume of a closed solid.", "box(4m, 2m, 3m).volume",
            (Box box) => box.Volume, (Sphere sphere) => 4 * Math.PI / 3 * sphere.Radius * sphere.Radius * sphere.Radius,
            (Cylinder cylinder) => Math.PI * cylinder.Radius * cylinder.Radius * SolidMath.Finite(cylinder).TotalHeight,
            (Body brep) => GeometrySolveCache.Volume(brep.Solid, Volume)),
        new(".solid", "Whether a Brep is closed.", "solid_extrude(rec(4m, 3m), :Z * 2m).solid",
            (Body brep) => GeometrySolveCache.IsSolid(brep.Brep, static b => b.IsSolid)) { NeedsRhino = true },
        new(".faces", "The faces of a Brep with their trims, or six rectangles for a box.", "solid_extrude(rec(4m, 3m), :Z * 2m).faces",
            Faces, SolidMath.Faces) { NeedsRhino = true },
        new(".edges", "The edges of a Brep as curves, or twelve lines for a box.", "solid_extrude(rec(4m, 3m), :Z * 2m).edges",
            (Body brep) => Each(brep.Brep.Edges.Count, i => brep.Brep.Edges[i].DuplicateCurve(), "An edge could not be copied."),
            (Box box) => SolidMath.Edges(box)) { NeedsRhino = true },
        new(".vertices", "The points where edges meet.", "solid_extrude(rec(4m, 3m), :Z * 2m).vertices",
            (Body brep) => Vertices(brep.Brep), (Box box) => SolidMath.Corners(box)) { NeedsRhino = true },
        new(".corners", "The corners of a box, first four below and then four above.", "box(4m, 2m, 3m).corners", (Box box) => SolidMath.Corners(box)),
        new(".width", "The size of a box along its x axis.", "box(4m, 2m, 3m).width", (Box box) => box.X.Length),
        new(".depth", "The size of a box along its y axis.", "box(4m, 2m, 3m).depth", (Box box) => box.Y.Length),
        new(".height", "The size of a box or cylinder along its z axis.", "box(4m, 2m, 3m).height",
            (Box box) => box.Z.Length, (Cylinder cylinder) => SolidMath.Finite(cylinder).TotalHeight),
        new(".axis", "The direction of a cylinder.", "cylinder(1m, 3m).axis", (Cylinder cylinder) => cylinder.Axis),
        new(".radius", "The distance from the center or axis to the surface.", "sphere(2m).radius",
            (Sphere sphere) => sphere.Radius, (Cylinder cylinder) => cylinder.Radius),
        new(".diameter", "Twice the radius.", "sphere(2m).diameter",
            (Sphere sphere) => 2 * sphere.Radius, (Cylinder cylinder) => 2 * cylinder.Radius),
    ];

    private static Box Box(Plane plane, double width, double depth, double height) =>
        new(plane, new(0, Positive(width, "width")), new(0, Positive(depth, "depth")), new(0, Positive(height, "height")));

    private static Box Box(Plane plane, Interval x, Interval y, Interval z) => x.IsIncreasing && y.IsIncreasing && z.IsIncreasing
        ? new(plane, x, y, z) : throw new ArgumentException("Every interval of a box must increase.");

    private static Cylinder Cylinder(Plane plane, double radius, double height) =>
        new(new Circle(plane, Positive(radius, "radius")), Positive(height, "height"));

    private static Brep Cone(Plane plane, double radius, double height)
    {
        Positive(radius, "radius");
        Positive(height, "height");
        // Rhino puts the plane at the tip, with the cone opening along its normal.
        var tip = VectorMath.Of(plane.Origin + plane.ZAxis * height, plane.XAxis, -plane.YAxis, -plane.ZAxis);
        return Body.Outward(new Cone(tip, height, radius).ToBrep(true), "This cone could not be made.");
    }

    private static Brep Torus(Plane plane, double radius, double tubeRadius)
    {
        Positive(tubeRadius, "tube_radius");
        if (!(radius > tubeRadius)) throw new ArgumentException("radius must be larger than tube_radius.");
        return Body.Outward(new Torus(plane, radius, tubeRadius).ToBrep(), "This torus could not be made.");
    }

    private static Brep Pipe(Profile curve, double radius, Units units)
    {
        const string error = "The pipe failed. Try a smaller radius or a smoother curve.";
        Positive(radius, "radius");
        var pieces = Valid(Brep.CreatePipe(curve.Curve, radius, false, curve.IsClosed ? PipeCapMode.None : PipeCapMode.Flat,
            false, units.Tolerance, Math.PI / 180), error);
        if (pieces.Length == 1) return pieces[0];
        var joined = Brep.JoinBreps(pieces, units.Tolerance);
        Dispose(pieces);
        if (joined is [var whole]) return Valid(whole, error);
        Dispose(joined);
        throw new ArgumentException(error);
    }

    private static Brep SolidExtrude(Profile profile, Vector3d direction, Units units, double? tolerance = null)
    {
        double within = Tolerance(tolerance, units);
        if (direction.IsZero) throw new ArgumentException("direction must not be zero.");
        if (!profile.IsClosed || !profile.Curve.TryGetPlane(out var plane, within))
            throw new ArgumentException("solid_extrude needs a closed planar profile.");
        if (Math.Abs(direction * plane.ZAxis) <= within) throw new ArgumentException("direction must lead out of the profile plane.");
        using var wall = Valid(Surface.CreateExtrusion(profile.Curve, direction), "This profile could not be extruded.");
        using var shell = Valid(wall.ToBrep(), "This profile could not be extruded.");
        return Capped(shell, within);
    }

    private static Brep Capped(Brep shell, double tolerance)
    {
        const string error = "Not every opening could be closed. Check that each one is planar.";
        if (!shell.IsValid) throw new ArgumentException("This surface is not valid, so it cannot be closed.");
        var solid = Body.Outward(shell.IsSolid ? shell.DuplicateBrep() : shell.CapPlanarHoles(tolerance), error);
        // The wall of an extruded polyline is one folded surface. Give every side its own face.
        solid.Faces.SplitKinkyFaces();
        return Body.Outward(solid, error);
    }

    private static Brep Thicken(Body surface, double distance, Units units)
    {
        const string error = "The surface could not be thickened. Try a smaller distance or the other side.";
        if (distance == 0) throw new ArgumentException("distance must not be zero.");
        var made = Brep.CreateOffsetBrep(surface.Brep, distance, true, true, units.Tolerance, out var blends, out var walls);
        Dispose(blends);
        Dispose(walls);
        if (made is [var solid]) return Body.Outward(solid, error);
        Dispose(made);
        throw new ArgumentException(error);
    }

    private static Brep FilletEdges(Body solid, double radius, Units units)
    {
        Positive(radius, "radius");
        var brep = solid.Solid;
        // Seams and tangent faces are smooth already.
        var sharp = brep.Edges.Where(e => e.Valence == EdgeAdjacency.Interior && !e.IsSmoothManifoldEdge(Math.PI / 180))
            .Select(e => e.EdgeIndex).ToArray();
        if (sharp.Length == 0) throw new ArgumentException("This solid has no sharp edges.");
        var radii = new double[sharp.Length];
        Array.Fill(radii, radius);
        const string error = "The edges could not be rounded. Try a smaller radius.";
        var made = Brep.CreateFilletEdges(brep, sharp, radii, radii, BlendType.Fillet, RailType.RollingBall, units.Tolerance);
        if (made is [var rounded]) return Body.Outward(rounded, error);
        Dispose(made);
        throw new ArgumentException(error);
    }

    private static Brep[] Union(Body[] solids, Units units, double? tolerance = null)
    {
        double within = Tolerance(tolerance, units);
        // Rhino rejects a solid that is joined with itself.
        solids = solids.DistinctBy(s => s.Source, ReferenceEqualityComparer.Instance).ToArray();
        return solids.Length switch
        {
            0 => [],
            1 => [solids[0].Solid.DuplicateBrep()],
            _ => Pieces(Brep.CreateBooleanUnion(solids.Select(s => s.Solid), within), "union", false)
        };
    }

    private static Brep[] Difference(Body a, Body b, Units units, double? tolerance = null)
    {
        double within = Tolerance(tolerance, units);
        if (ReferenceEquals(a.Source, b.Source)) return [];
        Brep solid = a.Solid, cutter = b.Solid;
        return Apart(a, b, within) ? [solid.DuplicateBrep()]
            : Pieces(Brep.CreateBooleanDifference(solid, cutter, within), "difference", true);
    }

    private static Brep[] Intersect(Body a, Body b, Units units, double? tolerance = null)
    {
        double within = Tolerance(tolerance, units);
        if (ReferenceEquals(a.Source, b.Source)) return [a.Solid.DuplicateBrep()];
        Brep solid = a.Solid, other = b.Solid;
        return Apart(a, b, within) ? [] : Pieces(Brep.CreateBooleanIntersection(solid, other, within), "intersection", true);
    }

    // Solids far apart need no kernel, which matters for one cutter in a long list.
    private static bool Apart(Body a, Body b, double tolerance)
    {
        BoundingBox p = a.Bounds, q = b.Bounds;
        return p.Min.X > q.Max.X + tolerance || q.Min.X > p.Max.X + tolerance || p.Min.Y > q.Max.Y + tolerance
            || q.Min.Y > p.Max.Y + tolerance || p.Min.Z > q.Max.Z + tolerance || q.Min.Z > p.Max.Z + tolerance;
    }

    private static Brep[] Pieces(Brep[]? made, string name, bool mayBeEmpty)
    {
        if (made != null && (made.Length > 0 || mayBeEmpty) && Array.TrueForAll(made, p => p is { IsValid: true, IsSolid: true })) return made;
        Dispose(made);
        throw new ArgumentException($"The {name} failed. Check for faces that touch exactly, or try another tolerance.");
    }

    private static Brep Across(Body brep, Plane plane)
    {
        using var surface = PlaneSurface.CreateThroughBox(plane, brep.Brep.GetBoundingBox(true));
        return Valid(surface?.ToBrep(), "The plane does not reach this Brep.");
    }

    private static Brep[] Split(Body brep, Brep cutter, double tolerance)
    {
        var pieces = brep.Brep.Split(cutter, tolerance);
        // Without a cut everything stays in one piece.
        return pieces is { Length: > 0 } ? Valid(pieces, "The Brep could not be split.") : [brep.Brep.DuplicateBrep()];
    }

    private static Curve[] Section(Body geometry, Plane plane, Units units)
    {
        if (!Intersection.BrepPlane(geometry.Brep, plane, units.Tolerance, out var curves, out _))
            throw new ArgumentException("The section failed. Move the plane a little.");
        if (curves is not { Length: > 1 }) return curves ?? [];
        var joined = Curve.JoinCurves(curves, units.Tolerance);
        Dispose(curves);
        return Valid(joined, "The section curves could not be joined.");
    }

    private static Curve[] Contours(Body geometry, double spacing, Vector3d? direction = null)
    {
        Positive(spacing, "spacing");
        var normal = direction is not { } given ? Vector3d.ZAxis
            : given.IsZero ? throw new ArgumentException("direction must not be zero.") : VectorMath.Unit(given);
        var brep = geometry.Brep;
        var extent = brep.GetBoundingBox(VectorMath.Frame(Point3d.Origin, normal));
        if (!extent.IsValid) throw new ArgumentException("This shape has no size.");
        double first = Math.Ceiling(extent.Min.Z / spacing - 1e-9), last = Math.Floor(extent.Max.Z / spacing + 1e-9);
        if (last < first) return [];
        if (last - first >= MaximumLevels) throw new ArgumentException($"spacing is too small. It gives more than {MaximumLevels} levels.");
        // End between two levels, so rounding cannot drop the last one.
        var curves = Brep.CreateContourCurves(brep, Point3d.Origin + normal * (first * spacing),
            Point3d.Origin + normal * ((last + 0.25) * spacing), spacing);
        return curves is { Length: > 0 } ? Valid(curves, "The contours failed.") : [];
    }

    private static Brep[] Faces(Body brep) =>
        Each(brep.Brep.Faces.Count, i => brep.Brep.Faces[i].DuplicateFace(false), "A face could not be copied.");

    private static Point3d[] Vertices(Brep brep)
    {
        var points = new Point3d[brep.Vertices.Count];
        for (int i = 0; i < points.Length; i++) points[i] = brep.Vertices[i].Location;
        return points;
    }

    private static bool Contains(Body solid, Point3d point, double tolerance)
    {
        var brep = solid.Solid;
        var (min, max) = (solid.Bounds.Min, solid.Bounds.Max);
        return point.X >= min.X - tolerance && point.X <= max.X + tolerance && point.Y >= min.Y - tolerance && point.Y <= max.Y + tolerance
            && point.Z >= min.Z - tolerance && point.Z <= max.Z + tolerance && brep.IsPointInside(point, tolerance, false);
    }

    private static Point3d Closest(Body geometry, Point3d point) => geometry.Brep.ClosestPoint(point) is { IsValid: true } found
        ? found : throw new ArgumentException("No closest point was found.");

    private static Point3d Center(Body geometry)
    {
        var brep = geometry.Brep;
        if (brep.IsSolid)
        {
            using var volume = VolumeMassProperties.Compute(geometry.Solid, true, true, false, false);
            return volume?.Centroid ?? throw new ArgumentException("The center of this solid could not be found.");
        }
        using var area = AreaMassProperties.Compute(brep, true, true, false, false);
        return area?.Centroid ?? throw new ArgumentException("The center of this surface could not be found.");
    }

    private static double Area(Brep brep)
    {
        using var area = AreaMassProperties.Compute(brep, true, false, false, false);
        return area?.Area ?? throw new ArgumentException("The area could not be measured.");
    }

    private static double Volume(Brep brep)
    {
        using var volume = VolumeMassProperties.Compute(brep, true, false, false, false);
        return volume?.Volume ?? throw new ArgumentException("The volume could not be measured.");
    }

    private static double? Size(double? size) => size is double given ? Positive(given, "size") : null;

    private static PolyMesh Mesh(Body geometry, double? size)
    {
        using var settings = new MeshingParameters { JaggedSeams = false, SimplePlanes = size == null };
        if (size is double longest) settings.MaximumEdgeLength = longest;
        var parts = Rhino.Geometry.Mesh.CreateFromBrep(geometry.Brep, settings);
        if (parts is not { Length: > 0 }) throw new ArgumentException("This shape could not be meshed.");
        var mesh = new Mesh();
        mesh.Append(parts);
        Dispose(parts);
        // Each face is meshed alone. Share the vertices along the edges between them.
        mesh.Vertices.CombineIdentical(true, true);
        mesh.RebuildNormals();
        return PolyMesh.From(Valid(mesh, "This shape could not be meshed."));
    }
}
