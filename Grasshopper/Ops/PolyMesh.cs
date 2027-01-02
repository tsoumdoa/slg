using Rhino.Geometry;

namespace Slg;

/// <summary>An immutable triangle and quad mesh in plain arrays, so kernels can read it directly and
/// in parallel. It becomes a Rhino mesh only on a wire or in a kernel operation. Its SLG type is Mesh.</summary>
internal sealed class PolyMesh : IImmutable
{
    private readonly object gate = new();
    private Mesh? rhino;
    // Set when this mesh came from a wire, whose own normals win over calculated ones.
    private Mesh? source;
    private Vector3d[]? normals;
    private MeshTopology? topology;
    private MeshTree? tree;
    private PolyMesh? oriented;

    /// <summary>Never change these arrays.</summary>
    public Point3d[] Vertices { get; }
    /// <summary>Four vertex indices per face. A triangle repeats its third index.</summary>
    public int[] Faces { get; }
    /// <summary>One packed ARGB color per vertex, or null.</summary>
    public int[]? Colors { get; }
    /// <summary>One texture coordinate per vertex, or null. Operations that keep the vertices keep these.</summary>
    public Point2f[]? Texture { get; private init; }
    public int FaceCount => Faces.Length / 4;

    public PolyMesh(Point3d[] vertices, int[] faces, int[]? colors = null)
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

    /// <summary>This mesh with some arrays replaced. Each vertex keeps its color and texture.</summary>
    internal PolyMesh With(Point3d[]? vertices = null, int[]? faces = null, int[]? colors = null) =>
        new(vertices ?? Vertices, faces ?? Faces, colors ?? Colors) { Texture = Texture };

    public static PolyMesh From(Mesh mesh)
    {
        var points = mesh.Vertices.ToPoint3dArray();
        var faces = mesh.Faces.ToIntArray(false);
        int[]? colors = null;
        Point2f[]? texture = null;
        if (points.Length > 0 && mesh.VertexColors.Count == points.Length)
            colors = mesh.VertexColors.ToARGBArray();
        if (points.Length > 0 && mesh.TextureCoordinates.Count == points.Length)
        {
            texture = new Point2f[points.Length];
            for (int i = 0; i < texture.Length; i++) texture[i] = mesh.TextureCoordinates[i];
        }
        return new PolyMesh(points, faces, colors) { Texture = texture, rhino = mesh, source = mesh };
    }

    /// <summary>The same mesh for Rhino, made once. It is shared: duplicate it before any change.</summary>
    public Mesh ToMesh() => Once(ref rhino, static m => m.Build());

    private Mesh Build()
    {
        var mesh = new Mesh();
        mesh.Vertices.UseDoublePrecisionVertices = true;
        mesh.Vertices.AddVertices(Vertices);
        var faces = new MeshFace[FaceCount];
        for (int i = 0; i < faces.Length; i++)
            faces[i] = new MeshFace(Faces[4 * i], Faces[4 * i + 1], Faces[4 * i + 2], Faces[4 * i + 3]);
        mesh.Faces.AddFaces(faces);
        if (Colors != null) mesh.VertexColors.SetColors(Array.ConvertAll(Colors, Color.FromArgb));
        if (Texture != null) mesh.TextureCoordinates.SetTextureCoordinates(Texture);
        mesh.RebuildNormals();
        return mesh;
    }

    /// <summary>Edges and neighbors, made on first use.</summary>
    internal MeshTopology Topology => Once(ref topology, static m => new MeshTopology(m.Vertices, m.Faces));

    /// <summary>The search tree over all triangles, made on first use.</summary>
    internal MeshTree Tree => Once(ref tree, static m => new MeshTree(m));

    /// <summary>This mesh with neighboring faces turned to the same side.</summary>
    internal PolyMesh Oriented => Once(ref oriented, static m => m.Topology.FlippedEdges == 0 ? m : m.With(faces: m.Topology.Orient(m.Faces)));

    /// <summary>A unit normal per vertex, or a zero vector where no face has an area.</summary>
    internal Vector3d[] Normals => Once(ref normals, static m => m.source?.Normals.Count == m.Vertices.Length
        ? Array.ConvertAll(m.source.Normals.ToArray(), n => (Vector3d)n) : m.VertexNormals());

    // Several threads can ask at once. The builders read arrays only, never another lazy property from a worker.
    private T Once<T>(ref T? field, Func<PolyMesh, T> make) where T : class
    {
        if (Volatile.Read(ref field) is { } known) return known;
        lock (gate)
        {
            if (field is { } made) return made;
            var value = make(this);
            Volatile.Write(ref field, value);
            return value;
        }
    }

    internal bool IsTriangle(int face) => Faces[4 * face + 3] == Faces[4 * face + 2];

    /// <summary>The corners of a face. For a triangle the last two are equal.</summary>
    internal (Point3d A, Point3d B, Point3d C, Point3d D) Corners(int face) =>
        (Vertices[Faces[4 * face]], Vertices[Faces[4 * face + 1]], Vertices[Faces[4 * face + 2]], Vertices[Faces[4 * face + 3]]);

    /// <summary>The cross product of the diagonals. Its length is twice the area of a flat face.</summary>
    internal Vector3d FaceVector(int face)
    {
        var (a, b, c, d) = Corners(face);
        return Vector3d.CrossProduct(c - a, d - b);
    }

    internal Vector3d[] FaceNormals()
    {
        var result = new Vector3d[FaceCount];
        for (int i = 0; i < result.Length; i++) result[i] = UnitOrZero(FaceVector(i));
        return result;
    }

    // Every face counts the same, as in Rhino.
    private Vector3d[] VertexNormals()
    {
        var sums = new Vector3d[Vertices.Length];
        for (int i = 0; i < FaceCount; i++)
        {
            var normal = UnitOrZero(FaceVector(i));
            for (int k = IsTriangle(i) ? 2 : 3; k >= 0; k--) sums[Faces[4 * i + k]] += normal;
        }
        for (int i = 0; i < sums.Length; i++) sums[i] = UnitOrZero(sums[i]);
        return sums;
    }

    internal static Vector3d UnitOrZero(Vector3d v)
    {
        double length = Math.Sqrt(v * v);
        // Squares of very small or large coordinates leave the range of a double.
        return length is > 1e-150 and < 1e150 ? v / length : v.IsZero ? v : VectorMath.Unit(v);
    }

    /// <summary>A mesh of one face, with the normals, colors and texture of this one.</summary>
    internal PolyMesh Face(int face)
    {
        int count = IsTriangle(face) ? 3 : 4;
        return new PolyMesh(Pick(Vertices)!, count == 3 ? [0, 1, 2, 2] : [0, 1, 2, 3], Pick(Colors)) { Texture = Pick(Texture) };

        T[]? Pick<T>(T[]? values)
        {
            if (values == null) return null;
            var picked = new T[count];
            for (int i = 0; i < count; i++) picked[i] = values[Faces[4 * face + i]];
            return picked;
        }
    }

    /// <summary>Every face as one or two triangles, and the face each came from.</summary>
    internal (int[] Corners, int[] Face) Triangles()
    {
        int count = FaceCount;
        for (int i = 0; i < FaceCount; i++) if (!IsTriangle(i)) count++;
        var corners = new int[3 * count];
        var face = new int[count];
        int next = 0;
        for (int i = 0; i < FaceCount; i++)
        {
            int a = Faces[4 * i], b = Faces[4 * i + 1], c = Faces[4 * i + 2], d = Faces[4 * i + 3];
            if (c == d) Add(a, b, c);
            else if (SplitsAtFirst(Vertices[a], Vertices[b], Vertices[c], Vertices[d])) { Add(a, b, c); Add(a, c, d); }
            else { Add(a, b, d); Add(b, c, d); }

            void Add(int p, int q, int r)
            {
                corners[3 * next] = p;
                corners[3 * next + 1] = q;
                corners[3 * next + 2] = r;
                face[next++] = i;
            }
        }
        return (corners, face);
    }

    /// <summary>Whether a quad divides from its first to its third corner. The shorter diagonal wins,
    /// unless it lies outside of a quad with an inward corner.</summary>
    private static bool SplitsAtFirst(Point3d a, Point3d b, Point3d c, Point3d d)
    {
        bool first = Vector3d.CrossProduct(b - a, c - a) * Vector3d.CrossProduct(c - a, d - a) > 0;
        bool second = Vector3d.CrossProduct(c - b, d - b) * Vector3d.CrossProduct(d - b, a - b) > 0;
        return first != second ? first : (c - a) * (c - a) <= (d - b) * (d - b);
    }

    internal double Size
    {
        get
        {
            if (Vertices.Length == 0) return 0;
            Point3d low = Vertices[0], high = low;
            foreach (var p in Vertices)
            {
                low = new(Math.Min(low.X, p.X), Math.Min(low.Y, p.Y), Math.Min(low.Z, p.Z));
                high = new(Math.Max(high.X, p.X), Math.Max(high.Y, p.Y), Math.Max(high.Z, p.Z));
            }
            return low.DistanceTo(high);
        }
    }
}
