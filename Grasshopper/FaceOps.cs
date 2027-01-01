using Rhino.Geometry;

namespace Slg;

internal static class FaceOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        lib["explode"] = (Native)(args => args switch
        {
            [Mesh mesh] => Explode(mesh),
            _ => throw new ArgumentException("Expected explode(brep), explode(mesh) or explode(box). Use solid_extrude for a capped profile.")
        });
        lib[".normal"] = (Native)(args => args switch
        {
            [Rectangle3d r] => r.Plane.ZAxis,
            [Mesh m] when m.Faces.Count == 1 => GeometrySolveCache.Normal(m, static mesh => MeshNormal(mesh, mesh.Faces[0])),
            [Mesh] => throw new ArgumentException("Use .face_normals or explode(mesh) for meshes with multiple faces."),
            _ => throw new ArgumentException("Use .normal on a surface or single-face Brep or mesh, or a rectangle.")
        });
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
        return VectorOps.Unit(n);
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
}
