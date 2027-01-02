using Rhino.Geometry;

namespace Slg;

/// <summary>Meshes from lists of vertices and face indices, and the grouping of both in lists and trees.</summary>
internal static class MeshInput
{
    internal static object Create(object[] args) => args is [var vertices, var faces]
        ? Route(vertices, faces, Create)
        : throw new ArgumentException("Expected mesh(vertices: Point[], faces: Number[][]).");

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

    private static PolyMesh Create(object[] vertices, object[] faces)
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
        var indices = new int[4 * faces.Length];
        for (int i = 0; i < faces.Length; i++)
        {
            if (faces[i] is not object[] { Length: 3 or 4 } face)
                throw new ArgumentException($"Mesh face {i} needs three or four vertex indices.");
            var ids = indices.AsSpan(4 * i, 4);
            for (int j = 0; j < face.Length; j++)
            {
                if (face[j] is not double n || !(n >= 0 && n < points.Length && n == Math.Truncate(n)))
                    throw new ArgumentException($"Mesh face {i} needs integer indices from 0 to {points.Length - 1}.");
                if (ids[..j].Contains((int)n))
                    throw new ArgumentException($"Mesh face {i} repeats vertex {n}.");
                ids[j] = (int)n;
            }
            if (face.Length == 3) ids[3] = ids[2];
        }
        var mesh = new PolyMesh(points, indices);
        for (int i = 0; i < mesh.FaceCount; i++) RequireArea(mesh, i);
        return mesh;
    }

    internal static void RequireArea(PolyMesh mesh, int face)
    {
        var (a, b, c, d) = mesh.Corners(face);
        var normal = mesh.FaceVector(face);
        if (!normal.IsValid || normal.IsZero || !mesh.IsTriangle(face) && (a == b || b == c || c == d || d == a))
            throw new ArgumentException($"Mesh face {face} is degenerate. Check point positions and winding.");
    }
}
