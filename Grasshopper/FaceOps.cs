using Rhino.Geometry;

namespace Slg;

internal static class FaceOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        lib[".faces"] = (Native)(args => args switch
        {
            [Brep brep] => Explode(brep),
            _ => throw new ArgumentException("Use .faces on a Brep for trimmed faces or a mesh for vertex indices.")
        });
        lib["explode"] = (Native)(args => args switch
        {
            [Brep brep] => Explode(brep),
            [Box box] => Explode(box),
            _ => throw new ArgumentException("Expected explode(brep), explode(mesh) or explode(box). Use solid_extrude for a capped profile.")
        });
        lib[".normal"] = (Native)(args => args switch
        {
            [Surface surface] => GeometrySolveCache.Normal(surface, RepresentativeNormal),
            [Rectangle3d r] => r.Plane.ZAxis,
            [Brep b] when b.Faces.Count == 1 => GeometrySolveCache.Normal(b, static brep => RepresentativeNormal(brep.Faces[0])),
            [Brep] => throw new ArgumentException("Use .faces.normal for the normals of a multi-face Brep."),
            _ => throw new ArgumentException("Use .normal on a surface or single-face Brep or mesh, or a rectangle.")
        });
    }

    // Keep analytic boxes usable without loading the native mesh/Brep kernel.
    private static object[] Explode(Box box)
    {
        if (!box.X.IsIncreasing || !box.Y.IsIncreasing || !box.Z.IsIncreasing)
            throw new ArgumentException("Exploding a box requires three nonzero dimensions.");
        var p = box.Plane;
        var low = box.PointAt(0, 0, 0);
        var high = box.PointAt(1, 1, 1);
        double x = box.X.Length, y = box.Y.Length, z = box.Z.Length;
        // At opposite corners, reverse the order of the axes to point outward.
        return [
            new Rectangle3d(PlaneOps.Frame(low, p.ZAxis, p.YAxis), z, y),
            new Rectangle3d(PlaneOps.Frame(high, -p.YAxis, -p.ZAxis), y, z),
            new Rectangle3d(PlaneOps.Frame(low, p.XAxis, p.ZAxis), x, z),
            new Rectangle3d(PlaneOps.Frame(high, -p.ZAxis, -p.XAxis), z, x),
            new Rectangle3d(PlaneOps.Frame(low, p.YAxis, p.XAxis), y, x),
            new Rectangle3d(PlaneOps.Frame(high, -p.XAxis, -p.YAxis), x, y)
        ];
    }

    // Keep trims, holes and face orientation, and avoid handing out references
    // into the source Brep that may vanish when the upstream component expires.
    private static object[] Explode(Brep brep)
    {
        var result = new object[brep.Faces.Count];
        try
        {
            for (int i = 0; i < result.Length; i++)
                result[i] = brep.Faces[i].DuplicateFace(false)
                    ?? throw new ArgumentException($"Could not extract Brep face {i}.");
            return result;
        }
        catch
        {
            foreach (var part in result) (part as Brep)?.Dispose();
            throw;
        }
    }

    internal static Vector3d OrientedNormal(Surface surface, double u, double v)
    {
        var normal = surface.NormalAt(u, v);
        if (!normal.IsValid || normal.IsZero) throw new ArgumentException("Undefined surface normal.");
        normal = VectorOps.Unit(normal);
        return surface is BrepFace { OrientationIsReversed: true } ? -normal : normal;
    }

    private static readonly double[] NormalScanFractions = [0.5, 0.25, 0.75];

    private static Vector3d RepresentativeNormal(Surface surface)
    {
        double u = surface.Domain(0).Mid, v = surface.Domain(1).Mid;
        if (surface is not BrepFace face || face.IsPointOnFace(u, v) == PointFaceRelation.Interior)
            return OrientedNormal(surface, u, v);

        // The UV midpoint may lie in a hole or outside an off-center trim.
        // Slice across the active outer loop and prefer the widest valid span.
        using var loop = face.OuterLoop?.To2dCurve();
        if (loop != null)
        {
            var bounds = loop.GetBoundingBox(true);
            foreach (double t in NormalScanFractions)
            {
                v = bounds.Min.Y + (bounds.Max.Y - bounds.Min.Y) * t;
                var spans = face.TrimAwareIsoIntervals(0, v);
                if (spans == null) continue;
                foreach (var span in spans.OrderByDescending(s => Math.Abs(s.Length)))
                    if (face.IsPointOnFace(span.Mid, v) == PointFaceRelation.Interior)
                        return OrientedNormal(face, span.Mid, v);
            }
        }
        throw new ArgumentException("No interior normal sample found. Use normal_at(face, u, v) at a valid normalized UV.");
    }
}
