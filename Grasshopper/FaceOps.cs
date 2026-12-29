using Rhino.Geometry;

namespace Slg;

internal static class FaceOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        var meshFaces = (Native)lib[".faces"];
        lib[".faces"] = (Native)(args => args switch
        {
            [Brep brep] => Explode(brep),
            [Mesh] => meshFaces(args),
            _ => throw new ArgumentException("Use .faces on a Brep for trimmed faces or a mesh for vertex indices.")
        });
        lib["explode"] = (Native)(args => args switch
        {
            [Brep brep] => Explode(brep),
            [Mesh mesh] => Explode(mesh),
            [Box box] => Explode(box),
            _ => throw new ArgumentException("Expected explode(brep), explode(mesh) or explode(box). Use solid_extrude for a capped profile.")
        });
        lib[".normal"] = (Native)(args => args switch
        {
            [Surface surface] => RepresentativeNormal(surface),
            [Rectangle3d r] => r.Plane.ZAxis,
            [Brep b] when b.Faces.Count == 1 => RepresentativeNormal(b.Faces[0]),
            [Brep] => throw new ArgumentException("Use .faces.normal for the normals of a multi-face Brep."),
            [Mesh m] when m.Faces.Count == 1 => MeshNormal(m, m.Faces[0]),
            [Mesh] => throw new ArgumentException("Use .face_normals or explode(mesh) for meshes with multiple faces."),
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

    // Cross the diagonals in face order. For a triangle C == D. This gives the
    // geometric normal even when the source has smoothed or stale vertex normals.
    private static Vector3d MeshNormal(Mesh mesh, MeshFace face)
    {
        Point3d P(int i) => mesh.Vertices.Point3dAt(i);
        var n = Vector3d.CrossProduct(P(face.C) - P(face.A), P(face.D) - P(face.B));
        if (!n.IsValid || n.IsZero) throw new ArgumentException("Undefined normal on a degenerate mesh face.");
        return VectorOps.Unit(n);
    }

    // Copy just three or four corners per face, never a full mesh per output.
    private static object[] Explode(Mesh source)
    {
        int count = source.Vertices.Count;
        bool colors = count == source.VertexColors.Count;
        bool uv = count == source.TextureCoordinates.Count;
        bool normals = count == source.Normals.Count;
        var result = new object[source.Faces.Count];
        try
        {
            for (int i = 0; i < result.Length; i++)
            {
                var f = source.Faces[i];
                if (!f.IsValid(count)) throw new ArgumentException($"Invalid mesh face {i}.");
                var part = new Mesh();
                result[i] = part;
                part.Vertices.UseDoublePrecisionVertices = source.Vertices.UseDoublePrecisionVertices;
                for (int j = 0; j < (f.IsTriangle ? 3 : 4); j++)
                {
                    int k = f[j];
                    part.Vertices.Add(source.Vertices.Point3dAt(k));
                    if (colors) part.VertexColors.Add(source.VertexColors[k]);
                    if (uv) part.TextureCoordinates.Add(source.TextureCoordinates[k]);
                    if (normals) part.Normals.Add(source.Normals[k]);
                }
                part.Faces.AddFace(f.IsTriangle ? new MeshFace(0, 1, 2) : new MeshFace(0, 1, 2, 3));
                part.FaceNormals.AddFaceNormal(MeshNormal(source, f));
                if (!normals) part.Normals.ComputeNormals();
                if (!part.IsValid) throw new ArgumentException($"Could not extract mesh face {i}.");
            }
            return result;
        }
        catch
        {
            foreach (var part in result) (part as Mesh)?.Dispose();
            throw;
        }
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
            foreach (double t in new[] { 0.5, 0.25, 0.75 })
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
