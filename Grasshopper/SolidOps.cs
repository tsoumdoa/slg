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
            using var profile = Geometry.CopyCurve(args[0]);
            if (!profile.IsClosed || !profile.TryGetPlane(out var plane, tolerance))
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

        lib["cap"] = (Native)(args => args.Length is 1 or 2 ? Cap(args[0], Tolerance(args, 1))
            : throw new ArgumentException("Expected cap(surface or Brep[, tolerance])."));

        foreach (var op in new[] { "union", "intersection", "difference" })
            lib[op] = (Native)(args =>
            {
                if (args.Length is not (2 or 3) || !SolidType(args[0]) || !SolidType(args[1]))
                    throw new ArgumentException($"Expected {op}(solid, solid[, tolerance]) using closed Breps, boxes, cylinders or spheres.");
                double tolerance = Tolerance(args, 2);
                using var a = SolidCopy(args[0]);
                using var b = SolidCopy(args[1]);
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
                return pieces.Cast<object>().ToArray();
            });

        var volume = (Native)lib[".volume"];
        lib[".volume"] = (Native)(args =>
        {
            if (args is not [Brep brep]) return volume(args);
            if (!Closed(brep)) throw new ArgumentException("Brep volume requires a closed solid.");
            using var properties = VolumeMassProperties.Compute(brep)
                ?? throw new ArgumentException("Could not compute Brep volume.");
            return Math.Abs(properties.Volume);
        });
    }

    private static bool SolidType(object value) => value is Brep or Box or Cylinder or Sphere;
    private static bool Closed(Brep? b) => b is { IsValid: true, IsSolid: true };

    // Boolean orientation matters. Never flip an upstream Brep in place.
    private static Brep Outward(Brep? b, string error)
    {
        if (b != null && Closed(b))
        {
            if (b.SolidOrientation == BrepSolidOrientation.Inward) b.Flip();
            if (b.SolidOrientation == BrepSolidOrientation.Outward) return b;
        }
        b?.Dispose();
        throw new ArgumentException(error);
    }

    private static Brep SolidCopy(object value) => Outward(value switch
    {
        Brep b => b.DuplicateBrep(),
        Box box => Brep.CreateFromBox(box),
        Sphere sphere => Brep.CreateFromSphere(sphere),
        Cylinder c when c.IsFinite => Brep.CreateFromCylinder(c, true, true),
        _ => null
    }, "Expected a valid closed solid. Try cap on a Brep with planar openings.");

    private static Brep Cap(object value, double tolerance)
    {
        using var source = value switch
        {
            Brep b => b.DuplicateBrep(),
            BrepFace face => face.DuplicateFace(false),
            Surface s => s.ToBrep(),
            _ => throw new ArgumentException("Expected cap(surface or Brep[, tolerance]).")
        };
        if (source == null || !source.IsValid) throw new ArgumentException("Cannot cap invalid geometry.");
        var result = source.IsSolid ? source.DuplicateBrep() : source.CapPlanarHoles(tolerance);
        return Outward(result, "Could not cap all openings. Check that the boundary loops are closed and planar.");
    }
}
