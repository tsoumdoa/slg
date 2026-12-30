using Rhino.Geometry;

namespace Slg;

internal static class MeshOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        lib["mesh"] = (Raw)(args => args is [var vertices, var faces]
            ? Route(vertices, faces, Create)
            : throw new ArgumentException("Expected mesh(vertices, faces)."));
        lib["set_vertex"] = (Native)(args => args switch
        {
            [Mesh mesh, double i, Point3d p] when p.IsValid && i >= 0 && i == Math.Truncate(i)
                && i < mesh.Vertices.Count => Edit(mesh, copy =>
                {
                    if (!copy.Vertices.SetVertex((int)i, p))
                        throw new ArgumentException($"Could not change vertex {i}.");
                    // Rhino accepts collinear faces as valid. Check the stored
                    // positions, since a single-precision mesh may round p.
                    foreach (int index in copy.Vertices.GetVertexFaces((int)i) ?? [])
                        ValidateFace(copy, index);
                }),
            _ => throw new ArgumentException("Expected set_vertex(mesh, zero-based vertex index, point).")
        });
        lib["triangulate"] = (Native)(args => args is [Mesh mesh] ? Edit(mesh, copy =>
        {
            if (copy.Faces.QuadCount > 0 && !copy.Faces.ConvertQuadsToTriangles())
                throw new ArgumentException("Could not triangulate the mesh.");
            // A nonzero quad normal does not guarantee both triangles have area.
            int count = copy.Faces.Count;
            for (int i = 0; i < count; i++) ValidateFace(copy, i);
        }) : throw new ArgumentException("Expected triangulate(mesh)."));
        lib["flip_mesh"] = (Native)(args => args is [Mesh mesh]
            ? Edit(mesh, copy => copy.Flip(true, true, true))
            : throw new ArgumentException("Expected flip_mesh(mesh)."));
        lib[".normals"] = (Native)(args => Normals(args, false));
        lib[".face_normals"] = (Native)(args => Normals(args, true));
    }

    // A vertex list and a set of triangle/quad index lists are each one operand.
    // Let the normal matcher handle only the surrounding collections and paths.
    private sealed record Group(object[] Items);

    internal static object Route(object vertices, object faces, Func<object[], object[], object> build)
    {
        // GH represents each nested face-index list as a child branch. Restore
        // only that one level. Explicitly paired vertex/face paths take priority.
        if (faces is Tree ft && ft.Branches.Count > 0)
        {
            if (vertices is Tree vt && !vt.Branches.Keys.SequenceEqual(ft.Branches.Keys))
                faces = AlignFaces(vt, ft);
            else if (vertices is object[] && ft.Branches.Values.All(b => b.All(i => i is double)) &&
                (ft.Branches.Keys.All(path => !path.Contains(';')) ||
                ft.Branches.Keys.All(path => path.StartsWith("0;", StringComparison.Ordinal) && path.LastIndexOf(';') == 1)))
                faces = ft.Branches.Values.Cast<object>().ToArray();
        }
        return Shapes.Lift(pair => build(((Group)pair[0]).Items, ((Group)pair[1]).Items),
            [Pack(vertices, false), Pack(faces, true)]);
    }

    private static Tree AlignFaces(Tree vertices, Tree faces)
    {
        // A face row can coincide with a second mesh's vertex path. Resolve
        // descendants first. If that mesh already has child rows, the row at
        // its own path must belong to its parent. Otherwise keep an exact match.
        var aligned = new Dictionary<string, object[]>();
        var children = new Dictionary<string, Stack<object>>();
        foreach (var (path, indices) in faces.Branches.Reverse())
        {
            bool nested = children.ContainsKey(path);
            if (!nested && vertices.Branches.ContainsKey(path))
            {
                aligned.Add(path, indices);
                continue;
            }
            int split = path.LastIndexOf(';');
            if (split < 0 || !vertices.Branches.ContainsKey(path[..split]) || !indices.All(i => i is double))
            {
                if (nested)
                    throw new InvalidOperationException($"Tree path mismatch. Mesh {{{path}}} has both a face branch and nested faces. Use one layout per mesh.");
                throw new InvalidOperationException($"Tree path mismatch. Face branch {{{path}}} needs matching vertices at the same path or its direct parent.");
            }
            string parent = path[..split];
            if (!children.TryGetValue(parent, out var rows)) children.Add(parent, rows = new());
            rows.Push(indices); // ToArray restores numeric face order.
        }
        foreach (var (parent, rows) in children) aligned.Add(parent, rows.ToArray());
        return new Tree(aligned);
    }

    private static object Pack(object data, bool faces)
    {
        if (data is Tree tree)
            return new Tree(tree.Branches.Select(branch =>
            {
                object packed = Pack(branch.Value, faces);
                return KeyValuePair.Create(branch.Key, packed as object[] ?? [packed]);
            }));
        if (faces && data is MeshFace single) data = new object[] { single };
        if (data is not object[] items)
            throw new ArgumentException(faces ? "Expected a list of mesh faces." : "Expected a list of mesh vertices.");
        if (items.Length == 0) return Array.Empty<object>();
        if (faces && items.Any(i => i is MeshFace))
            items = items.Select(i => i is MeshFace f ? (f.IsTriangle
                ? new object[] { (double)f.A, (double)f.B, (double)f.C }
                : new object[] { (double)f.A, (double)f.B, (double)f.C, (double)f.D }) : i).ToArray();
        if (items.All(v => v is object[]) &&
            (!faces || items.Any(v => ((object[])v).Any(x => x is object[]))))
            return items.Select(v => Pack(v, faces)).ToArray();
        return new Group(faces && items[0] is not object[] ? [items] : items);
    }

    private static Mesh Create(object[] vertices, object[] faces)
    {
        if (vertices.Length < 3)
            throw new ArgumentException("Expected at least three valid mesh vertices (points).");
        var points = new Point3d[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            if (vertices[i] is not Point3d { IsValid: true } pt)
                throw new ArgumentException("Expected at least three valid mesh vertices (points).");
            points[i] = pt;
        }
        var indices = new MeshFace[faces.Length];
        Span<int> ids = stackalloc int[4];
        for (int i = 0; i < faces.Length; i++)
        {
            if (faces[i] is not object[] { Length: 3 or 4 } face)
                throw new ArgumentException($"Mesh face {i} needs three or four vertex indices.");
            for (int j = 0; j < face.Length; j++)
            {
                if (face[j] is not double n || !(n >= 0 && n < points.Length && n == Math.Truncate(n)))
                    throw new ArgumentException($"Mesh face {i} needs integer indices from 0 to {points.Length - 1}.");
                if (ids[..j].Contains((int)n))
                    throw new ArgumentException($"Mesh face {i} repeats vertex {n}.");
                ids[j] = (int)n;
            }
            var a = points[ids[0]];
            var b = points[ids[1]];
            var c = points[ids[2]];
            ValidateFace(i, a, b, c, face.Length == 4 ? points[ids[3]] : null);
            indices[i] = face.Length == 3 ? new MeshFace(ids[0], ids[1], ids[2])
                : new MeshFace(ids[0], ids[1], ids[2], ids[3]);
        }
        return Edit(null, copy =>
        {
            copy.Vertices.UseDoublePrecisionVertices = true;
            copy.Vertices.AddVertices(points);
            copy.Faces.AddFaces(indices);
            if (copy.Faces.Count != indices.Length)
                throw new ArgumentException("Could not add all mesh faces.");
        });
    }

    private static void ValidateFace(Mesh mesh, int index)
    {
        var points = mesh.Vertices;
        var face = mesh.Faces[index];
        ValidateFace(index, points.Point3dAt(face.A), points.Point3dAt(face.B),
            points.Point3dAt(face.C), face.IsQuad ? points.Point3dAt(face.D) : null);
    }

    private static void ValidateFace(int i, Point3d a, Point3d b, Point3d c, Point3d? d)
    {
        var normal = Vector3d.CrossProduct(c - a, (d ?? c) - b);
        if (!normal.IsValid || normal.IsZero || (d.HasValue && (a == b || b == c || c == d || d == a)))
            throw new ArgumentException($"Mesh face {i} is degenerate. Check point positions and winding.");
    }

    private static Mesh Edit(Mesh? original, Action<Mesh> change)
    {
        var copy = original == null ? new Mesh() : original.DuplicateMesh();
        try
        {
            change(copy);
            copy.RebuildNormals();
            if (!copy.IsValid)
                throw new ArgumentException("Invalid mesh. Check for degenerate faces and invalid vertices.");
            return copy;
        }
        catch
        {
            copy.Dispose();
            throw;
        }
    }

    private static object[] Normals(object[] args, bool faces)
    {
        if (args is not [Mesh mesh])
            throw new ArgumentException(faces ? "Expected a mesh for .face_normals." : "Expected a mesh for .normals.");
        return GeometrySolveCache.MeshNormals(mesh, faces, ComputeNormals);
    }

    private static object[] ComputeNormals(Mesh mesh, bool faces)
    {
        int count = faces ? mesh.Faces.Count : mesh.Vertices.Count;
        bool missing = (faces ? mesh.FaceNormals.Count : mesh.Normals.Count) != count;
        using var copy = missing ? mesh.DuplicateMesh() : null;
        copy?.RebuildNormals();
        var source = copy ?? mesh;
        if ((faces ? source.FaceNormals.Count : source.Normals.Count) != count)
            throw new ArgumentException("Could not calculate mesh normals.");
        var normals = new object[count];
        for (int i = 0; i < count; i++)
            normals[i] = (Vector3d)(faces ? source.FaceNormals[i] : source.Normals[i]);
        return normals;
    }
}
