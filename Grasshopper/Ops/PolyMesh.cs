using Rhino.Geometry;

namespace Slg;

/// <summary>An immutable triangle and quad mesh in plain arrays, so kernels can read it directly and
/// in parallel. It becomes a Rhino mesh only on a wire or in a kernel operation. Its SLG type is Mesh.</summary>
internal sealed class PolyMesh : IImmutable
{
    private Mesh? rhino;

    /// <summary>Never change these arrays.</summary>
    public Point3d[] Vertices { get; }
    /// <summary>Four vertex indices per face. A triangle repeats its third index.</summary>
    public int[] Faces { get; }
    /// <summary>One color per vertex, or null.</summary>
    public Color[]? Colors { get; }
    public int FaceCount => Faces.Length / 4;

    public PolyMesh(Point3d[] vertices, int[] faces, Color[]? colors = null)
    {
        if (faces.Length % 4 != 0) throw new ArgumentException("Mesh faces need four indices each.");
        if (colors != null && colors.Length != vertices.Length) throw new ArgumentException("A mesh needs one color per vertex.");
        for (int i = 0; i < vertices.Length; i++)
            if (!vertices[i].IsValid) throw new ArgumentException($"Mesh vertex {i} is not valid.");
        foreach (int index in faces)
            if ((uint)index >= (uint)vertices.Length) throw new ArgumentException($"A mesh face uses vertex {index} of {vertices.Length}.");
        Vertices = vertices;
        Faces = faces;
        Colors = colors;
    }

    public static PolyMesh From(Mesh mesh)
    {
        var points = mesh.Vertices.ToPoint3dArray();
        var faces = mesh.Faces.ToIntArray(false);
        int count = mesh.VertexColors.Count;
        var colors = count == points.Length && count > 0 ? new Color[count] : null;
        for (int i = 0; colors != null && i < count; i++) colors[i] = mesh.VertexColors[i];
        return new PolyMesh(points, faces, colors) { rhino = mesh };
    }

    /// <summary>The same mesh for Rhino, made once. It is shared: duplicate it before any change.</summary>
    public Mesh ToMesh() => rhino ??= Build();

    private Mesh Build()
    {
        var mesh = new Mesh();
        mesh.Vertices.UseDoublePrecisionVertices = true;
        mesh.Vertices.AddVertices(Vertices);
        var faces = new MeshFace[FaceCount];
        for (int i = 0; i < faces.Length; i++)
            faces[i] = new MeshFace(Faces[4 * i], Faces[4 * i + 1], Faces[4 * i + 2], Faces[4 * i + 3]);
        mesh.Faces.AddFaces(faces);
        if (Colors != null) mesh.VertexColors.SetColors(Colors);
        mesh.RebuildNormals();
        return mesh;
    }
}
