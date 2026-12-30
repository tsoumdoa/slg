using Rhino.Geometry;

namespace Slg;

internal static class SolidOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        double meter = (double)lib["meter"];
        double Tolerance(object[] args, int n) => Geometry.Tolerance(args.Length == n ? null : args[n], meter);

        lib["solid_extrude"] = (Native)(args =>
        {
            if (args.Length is not (2 or 3) || args[1] is not Vector3d v || !v.IsValid || v.IsZero)
                throw new ArgumentException("Expected solid_extrude(closed planar profile, nonzero vector[, tolerance]).");
            double tolerance = Tolerance(args, 2);
            if (args[0] is Line || args[0] is Arc { IsCircle: false })
                throw new ArgumentException("solid_extrude requires a closed planar profile.");
            return Geometry.WithCurve(args[0], profile =>
            {
                if (!GeometrySolveCache.IsClosed(profile, static c => c.IsClosed) || !profile.TryGetPlane(out var plane, tolerance))
                    throw new ArgumentException("solid_extrude requires a closed planar profile.");
                if (Math.Abs(v * plane.ZAxis) <= tolerance)
                    throw new ArgumentException("The extrusion must rise out of the profile plane by more than the tolerance.");
                using var wall = Surface.CreateExtrusion(profile, v)
                    ?? throw new ArgumentException("Could not extrude this profile.");
                var result = Cap(wall, tolerance);
                // A polyline extrusion can have a single folded side surface.
                // Materialize its hard corners as separate faces for downstream queries.
                try
                {
                    result.Faces.SplitKinkyFaces();
                    if (!Closed(result)) throw new ArgumentException("Could not separate the extrusion walls.");
                    return result;
                }
                catch { result.Dispose(); throw; }
            });
        });

        lib["cap"] = (Native)(args => args.Length is 1 or 2 ? Cap(args[0], Tolerance(args, 1))
            : throw new ArgumentException("Expected cap(surface or Brep[, tolerance])."));

        foreach (var op in new[] { "union", "intersection", "difference" })
            lib[op] = (Native)(args =>
            {
                if (args.Length is not (2 or 3) || !SolidType(args[0]) || !SolidType(args[1]))
                    throw new ArgumentException($"Expected {op}(solid, solid[, tolerance]) using closed Breps, boxes, cylinders or spheres.");
                double tolerance = Tolerance(args, 2);
                var (a, ownsA) = BorrowOrCopyOutward(args[0]);
                Brep? b = null;
                bool ownsB = false;
                try
                {
                    // Rhino's Boolean kernel can reject coincident faces. For
                    // identical operands return independent geometry or the empty set.
                    if (ReferenceEquals(args[0], args[1]))
                        return op == "difference" ? Array.Empty<object>() : new object[] { a.DuplicateBrep() };
                    (b, ownsB) = BorrowOrCopyOutward(args[1]);
                    var pieces = op switch
                    {
                        "union" => Brep.CreateBooleanUnion([a, b], tolerance),
                        "difference" => Brep.CreateBooleanDifference(a, b, tolerance),
                        _ => Brep.CreateBooleanIntersection(a, b, tolerance)
                    };
                    // Empty results are legal for intersection and subtraction.
                    if (pieces == null || op == "union" && pieces.Length == 0 || pieces.Any(p => !Closed(p)))
                    {
                        if (pieces != null) foreach (var p in pieces) p?.Dispose();
                        throw new ArgumentException($"{op} failed to produce valid solids. Check for coincident faces and review tolerance.");
                    }
                    var boxed = new object[pieces.Length];
                    for (int i = 0; i < pieces.Length; i++) boxed[i] = pieces[i];
                    return boxed;
                }
                finally
                {
                    if (ownsB) b?.Dispose();
                    if (ownsA) a.Dispose();
                }
            });

        var volume = (Native)lib[".volume"];
        lib[".volume"] = (Native)(args =>
        {
            if (args is not [Brep brep]) return volume(args);
            if (!Closed(brep)) throw new ArgumentException("Brep volume requires a closed solid.");
            return GeometrySolveCache.Volume(brep, ComputeVolume);
        });
    }

    private static double ComputeVolume(Brep brep)
    {
        using var properties = VolumeMassProperties.Compute(brep)
            ?? throw new ArgumentException("Could not compute Brep volume.");
        return Math.Abs(properties.Volume);
    }

    private static bool SolidType(object value) => value is Brep or Box or Cylinder or Sphere;
    private static bool Closed(Brep? b) =>
        b != null && GeometrySolveCache.IsValid(b) && GeometrySolveCache.IsSolid(b, static brep => brep.IsSolid);

    // Boolean orientation matters. Never flip an upstream Brep in place.
    private static Brep Outward(Brep? b, string error)
    {
        if (b != null && b.IsValid && b.IsSolid)
        {
            if (b.SolidOrientation == BrepSolidOrientation.Inward) b.Flip();
            if (b.SolidOrientation == BrepSolidOrientation.Outward) return b;
        }
        b?.Dispose();
        throw new ArgumentException(error);
    }

    // Borrow valid outward Breps directly without duplicating. Inward Breps and
    // analytic solids materialize owned temporary Breps that the caller disposes.
    private static (Brep Solid, bool Owned) BorrowOrCopyOutward(object value)
    {
        const string error = "Expected a valid closed solid. Try cap on a Brep with planar openings.";
        if (value is Brep b)
        {
            if (!Closed(b)) throw new ArgumentException(error);
            if (GeometrySolveCache.SolidOrientation(b) == BrepSolidOrientation.Outward)
                return (b, false);
            return (Outward(b.DuplicateBrep(), error), true);
        }

        Brep? created = value switch
        {
            Box box => Brep.CreateFromBox(box),
            Sphere sphere => Brep.CreateFromSphere(sphere),
            Cylinder c when c.IsFinite => Brep.CreateFromCylinder(c, true, true),
            _ => null
        };
        return (Outward(created, error), true);
    }

    private static Brep Cap(object value, double tolerance)
    {
        const string error = "Could not cap all openings. Check that the boundary loops are closed and planar.";
        if (value is Brep brep)
        {
            if (!GeometrySolveCache.IsValid(brep)) throw new ArgumentException("Cannot cap invalid geometry.");
            var result = GeometrySolveCache.IsSolid(brep, static b => b.IsSolid)
                ? brep.DuplicateBrep()
                : brep.CapPlanarHoles(tolerance);
            return Outward(result, error);
        }

        var owned = value switch
        {
            BrepFace face => face.DuplicateFace(false),
            Surface s => s.ToBrep(),
            _ => throw new ArgumentException("Expected cap(surface or Brep[, tolerance]).")
        };
        if (owned == null || !owned.IsValid)
        {
            owned?.Dispose();
            throw new ArgumentException("Cannot cap invalid geometry.");
        }
        if (owned.IsSolid) return Outward(owned, error);
        using (owned) return Outward(owned.CapPlanarHoles(tolerance), error);
    }
}
