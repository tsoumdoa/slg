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
            [Surface surface] => GeometrySolveCache.Normal(surface, RepresentativeNormal),
            [Rectangle3d r] => r.Plane.ZAxis,
            [Brep b] when b.Faces.Count == 1 => GeometrySolveCache.Normal(b, static brep => RepresentativeNormal(brep.Faces[0])),
            [Brep] => throw new ArgumentException("Use .faces.normal for the normals of a multi-face Brep."),
            [Mesh m] when m.Faces.Count == 1 => GeometrySolveCache.Normal(m, static mesh => MeshNormal(mesh, mesh.Faces[0])),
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
            new Rectangle3d(VectorMath.Frame(low, p.ZAxis, p.YAxis), z, y),
            new Rectangle3d(VectorMath.Frame(high, -p.YAxis, -p.ZAxis), y, z),
            new Rectangle3d(VectorMath.Frame(low, p.XAxis, p.ZAxis), x, z),
            new Rectangle3d(VectorMath.Frame(high, -p.ZAxis, -p.XAxis), z, x),
            new Rectangle3d(VectorMath.Frame(low, p.YAxis, p.XAxis), y, x),
            new Rectangle3d(VectorMath.Frame(high, -p.XAxis, -p.YAxis), x, y)
        ];
    }

    // Cross the diagonals in face order. For a triangle C == D. This gives the
    // geometric normal even when the source has smoothed or stale vertex normals.
    private static Vector3d MeshNormal(Mesh mesh, MeshFace face)
    {
        var vertices = mesh.Vertices;
        return FaceNormal(vertices.Point3dAt(face.A), vertices.Point3dAt(face.B),
            vertices.Point3dAt(face.C), face.IsTriangle ? vertices.Point3dAt(face.C) : vertices.Point3dAt(face.D));
    }

    private static Vector3d FaceNormal(Point3d a, Point3d b, Point3d c, Point3d d)
    {
        var n = Vector3d.CrossProduct(c - a, d - b);
        if (!n.IsValid || n.IsZero) throw new ArgumentException("Undefined normal on a degenerate mesh face.");
        return VectorMath.Unit(n);
    }

    // Copy just three or four corners per face, never a full mesh per output.
    private static object[] Explode(Mesh source)
    {
        var srcVertices = source.Vertices;
        var srcFaces = source.Faces;
        int count = srcVertices.Count;
        int faceCount = srcFaces.Count;
        bool doublePrecision = srcVertices.UseDoublePrecisionVertices;
        var srcColors = count == source.VertexColors.Count ? source.VertexColors : null;
        var srcUv = count == source.TextureCoordinates.Count ? source.TextureCoordinates : null;
        var srcNormals = count == source.Normals.Count ? source.Normals : null;
        Point3d[]? vertexPoints = faceCount > 2 ? srcVertices.ToPoint3dArray() : null;
        var result = new object[faceCount];
        try
        {
            for (int i = 0; i < faceCount; i++)
            {
                var f = srcFaces[i];
                if (!f.IsValid(count)) throw new ArgumentException($"Invalid mesh face {i}.");
                var part = new Mesh();
                result[i] = part;
                part.Vertices.UseDoublePrecisionVertices = doublePrecision;
                bool tri = f.IsTriangle;
                Point3d p0 = vertexPoints != null ? vertexPoints[f.A] : srcVertices.Point3dAt(f.A);
                Point3d p1 = vertexPoints != null ? vertexPoints[f.B] : srcVertices.Point3dAt(f.B);
                Point3d p2 = vertexPoints != null ? vertexPoints[f.C] : srcVertices.Point3dAt(f.C);
                Point3d p3 = tri ? p2 : (vertexPoints != null ? vertexPoints[f.D] : srcVertices.Point3dAt(f.D));
                part.Vertices.Add(p0);
                part.Vertices.Add(p1);
                part.Vertices.Add(p2);
                if (!tri) part.Vertices.Add(p3);
                if (srcColors != null)
                {
                    part.VertexColors.Add(srcColors[f.A]);
                    part.VertexColors.Add(srcColors[f.B]);
                    part.VertexColors.Add(srcColors[f.C]);
                    if (!tri) part.VertexColors.Add(srcColors[f.D]);
                }
                if (srcUv != null)
                {
                    part.TextureCoordinates.Add(srcUv[f.A]);
                    part.TextureCoordinates.Add(srcUv[f.B]);
                    part.TextureCoordinates.Add(srcUv[f.C]);
                    if (!tri) part.TextureCoordinates.Add(srcUv[f.D]);
                }
                if (srcNormals != null)
                {
                    part.Normals.Add(srcNormals[f.A]);
                    part.Normals.Add(srcNormals[f.B]);
                    part.Normals.Add(srcNormals[f.C]);
                    if (!tri) part.Normals.Add(srcNormals[f.D]);
                }
                part.Faces.AddFace(tri ? new MeshFace(0, 1, 2) : new MeshFace(0, 1, 2, 3));
                part.FaceNormals.AddFaceNormal(FaceNormal(p0, p1, p2, p3));
                if (srcNormals == null) part.Normals.ComputeNormals();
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
        normal = VectorMath.Unit(normal);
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
