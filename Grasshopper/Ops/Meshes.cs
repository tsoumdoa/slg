using Rhino.Geometry;

namespace Slg;

/// <summary>Meshes: construction, smoothing, subdivision and queries. Everything runs on <see cref="PolyMesh"/>.</summary>
internal static class MeshKit
{
    internal static readonly Op[] All =
    [
        new("mesh", "Make a mesh from vertices and the vertex indices of each face, three or four per face.",
            "mesh(rec(3m, 2m).corners, [[0, 1, 2, 3]])", (Raw)MeshInput.Create)
            { Shows = ["(vertices: Point[], faces: Number[][]) → Mesh"] },
        new("mesh_grid", "Make a mesh of quads from rows of points.", "grid(5, 8, (r, c) -> point(c, r, sin(c)))\n  |> mesh_grid()",
            // Without its own overload, a list of grids would convert to a tree and join into one mesh.
            Grid, (Point3d[][][] grids) => Array.ConvertAll(grids, Grid), (Tree rows) => Grid(Rows(rows))),
        new("icosphere", "A sphere of nearly equal triangles. Each level has four times as many.", "icosphere(2m)",
            (double radius, int level = 2) => Icosphere(Plane.WorldXY, radius, level),
            (Plane plane, double radius, int level = 2) => Icosphere(plane, radius, level)),
        new("mesh_hull", "Wrap points in the smallest convex mesh.", "mesh_hull([origin, point(3, 0), point(0, 3), point(1, 1, 2)])",
            MeshHull.Of),

        new("join_mesh", "Combine meshes into one. Use weld to connect vertices that touch.", "[icosphere(1), icosphere(point(3, 0), 1)]\n  |> join_mesh()",
            MeshShaping.Join),
        new("weld", "Merge mesh vertices within a tolerance, and drop faces and vertices this leaves without use.",
            "[mesh_hull([origin, :X, :Y, :Z]), mesh_hull([origin, :X, :Y, -:Z])]\n  |> join_mesh()\n  |> weld()",
            (PolyMesh mesh, Units units) => MeshShaping.Weld(mesh, units.Tolerance),
            (PolyMesh mesh, double tolerance) => MeshShaping.Weld(mesh, tolerance)),
        new("set_vertex", "Move one vertex of a mesh, counted from zero.", "mesh_grid(grid(3, 3, (r, c) -> point(c, r)))\n  |> set_vertex(4, point(1, 1, 1))",
            SetVertex),
        new("triangulate", "Divide the quads of a mesh into triangles, or fill closed planar outlines. An outline inside another is a hole.",
            "triangulate([circle(3), circle(1)])",
            (PlanarRegion[] outlines, Units units) => PolygonFill.Of(outlines, units.Tolerance), Triangulate),
        new("flip_mesh", "Turn all faces of a mesh to the other side.", "icosphere(1)\n  |> flip_mesh()", Flip),
        new("explode", "Separate a mesh into one mesh per face.", "mesh_grid(grid(3, 3, (r, c) -> point(c, r)))\n  |> explode()", Explode),
        new("color_mesh", "Give a mesh one color per vertex, or a single color.",
            "color_mesh(icosphere(1), rgb(200, 80, 40))", Paint),

        new("smooth_mesh", "Move each vertex toward the middle of its neighbors. Open borders stay.", "icosphere(1)\n  |> smooth_mesh(3)",
            (PolyMesh mesh, int count = 1, double strength = 0.5) => MeshShaping.Smooth(mesh, count, strength)),
        new("subdivide_mesh", "Divide each face into quads and round the shape (Catmull-Clark). Open borders become smooth curves.",
            "mesh_hull([origin, point(3, 0), point(0, 3), point(1, 1, 2)])\n  |> subdivide_mesh(2)",
            (PolyMesh mesh, int count = 1) => MeshShaping.Subdivide(mesh, count)),
        new("decimate", "Simplify a mesh to about this many triangles and keep its shape.", "icosphere(1, 4)\n  |> decimate(200)", MeshDecimation.Run),
        new("thicken", "Give a mesh a thickness on the side its normals point to, and close it. A negative distance uses the other side.",
            "mesh_grid(grid(5, 5, (r, c) -> point(c, r, sin(c))))\n  |> thicken(0.2)", MeshShaping.Thicken),
        new("relax_mesh", "Hang a mesh from anchor points, or inflate it with an upward load. Edges pull like springs, and the load acts per area.",
            "mesh_grid(grid(5, 5, (r, c) -> point(c, r)))\n  |> relax_mesh([origin, point(4, 0), point(4, 4), point(0, 4)], vector(0, 0, -0.1))",
            (PolyMesh mesh, Point3d[] anchors, Vector3d load, double stiffness = 1) => MeshRelaxation.Relax(mesh, anchors, load, stiffness)),

        new("dual_mesh", "Draw a closed outline around each vertex of a mesh, through the centers of its faces.", "icosphere(1)\n  |> dual_mesh()", MeshSections.Dual),
        new("section", "Cut a mesh with a plane. Returns the curves of the cut.", "icosphere(2)\n  |> section(world_xy)", MeshSections.Cut),
        new("contours", "Cut a mesh into level curves at every multiple of the spacing, upward or along a direction.", "icosphere(2)\n  |> contours(0.5)",
            (PolyMesh mesh, double spacing) => MeshSections.Contours(mesh, spacing, Vector3d.ZAxis),
            MeshSections.Contours),

        new("closest_point", "The nearest point on a mesh.", "icosphere(2)\n  |> closest_point(point(5, 0))",
            (PolyMesh mesh, Point3d point) => mesh.Tree.Closest(point, out _)),
        new("distance", "The distance from a point to a mesh.", "distance(point(5, 0), icosphere(2))",
            (Point3d point, PolyMesh mesh) => { mesh.Tree.Closest(point, out double distance); return distance; }),
        new("raycast", "The points where a ray meets a mesh, nearest first. A surface it starts on does not count.",
            "icosphere(2)\n  |> raycast(point(-5, 0), :X)",
            (PolyMesh mesh, Point3d origin, Vector3d direction, Units units) => mesh.Tree.Hits(origin, direction, units.Tolerance)),
        new("contains", "Whether a closed mesh contains a point. Points on its surface count.", "icosphere(2)\n  |> contains(origin)", Contains),

        new(".vertices", "The vertices of a mesh.", "icosphere(1).vertices", (PolyMesh mesh) => (Point3d[])mesh.Vertices.Clone()),
        new(".faces", "The vertex indices of each face of a mesh.", "icosphere(1).faces", FaceIndices),
        new(".edges", "The edges of a mesh. Each is listed once.", "icosphere(1).edges", (PolyMesh mesh) => Edges(mesh.Topology)),
        new(".boundary", "The open borders of a mesh as curves. A closed mesh has none.", "mesh_grid(grid(3, 3, (r, c) -> point(c, r))).boundary",
            MeshSections.Boundary),
        new(".colors", "One color per vertex of a mesh, or an empty list.", "color_mesh(icosphere(1), rgb(200, 80, 40)).colors",
            (PolyMesh mesh) => mesh.Colors == null ? [] : Array.ConvertAll(mesh.Colors, Color.FromArgb)),
        new(".normals", "The normal at each vertex of a mesh.", "icosphere(1).normals", (PolyMesh mesh) => (Vector3d[])mesh.Normals.Clone()),
        new(".face_normals", "The normal of each face of a mesh.", "icosphere(1).face_normals", (PolyMesh mesh) => mesh.FaceNormals()),
        new(".normal", "The normal of a mesh with a single face.", "mesh(rec(3, 2).corners, [[0, 1, 2, 3]]).normal", Normal),
        new(".closed", "Whether a mesh has no open borders.", "icosphere(1).closed", (PolyMesh mesh) => mesh.Topology.IsClosed),
        new(".solid", "Whether a mesh is closed and all its faces point to the same side.", "icosphere(1).solid",
            (PolyMesh mesh) => mesh.Topology is { IsClosed: true, CrowdedEdges: 0, FlippedEdges: 0 }),
        new(".area", "The area of a mesh.", "icosphere(1).area", (PolyMesh mesh) => Measure(mesh).Area),
        new(".center", "The middle of a mesh's surface, with every face weighed by its area.", "icosphere(1).center", Center),
        new(".volume", "The volume that a closed mesh encloses.", "icosphere(1).volume", Volume),
    ];

    // A grid of points usually arrives on a wire with one row per branch.
    private static Point3d[][] Rows(Tree tree) => [.. tree.Branches.Select(branch => Array.ConvertAll(branch.Value, item => item is Point3d p ? p
        : throw new ArgumentException($"Each branch of rows needs one row of points. Branch {{{branch.Key}}} holds something else.")))];

    private static PolyMesh Grid(Point3d[][] rows)
    {
        if (rows.Length < 2 || rows[0].Length < 2) throw new ArgumentException("mesh_grid needs at least two rows of two points.");
        int width = rows[0].Length;
        for (int i = 1; i < rows.Length; i++)
            if (rows[i].Length != width) throw new ArgumentException($"Every row needs the same number of points. Row 0 has {width} and row {i} has {rows[i].Length}.");
        var vertices = new Point3d[rows.Length * width];
        for (int i = 0; i < rows.Length; i++) rows[i].CopyTo(vertices, i * width);
        var faces = new List<int>(4 * vertices.Length);
        Span<int> face = stackalloc int[4];
        for (int r = 0; r < rows.Length - 1; r++)
            for (int c = 0; c < width - 1; c++)
            {
                // A row can shrink to a point, as at the poles of a sphere.
                int count = 0;
                foreach (int v in (ReadOnlySpan<int>)[r * width + c, r * width + c + 1, (r + 1) * width + c + 1, (r + 1) * width + c])
                    if (count == 0 || vertices[v] != vertices[face[count - 1]] && vertices[v] != vertices[face[0]]) face[count++] = v;
                if (count < 3) continue;
                if (count == 3) face[3] = face[2];
                faces.AddRange(face);
            }
        if (faces.Count == 0) throw new ArgumentException("The rows need different points.");
        return new PolyMesh(vertices, [.. faces]);
    }

    private static PolyMesh Icosphere(Plane plane, double radius, int level)
    {
        if (!(radius > 0)) throw new ArgumentException("radius must be positive.");
        if (level is < 0 or > 8) throw new ArgumentException("level must be from 0 to 8.");
        ExpansionBudget.Check(10L << 2 * level);
        // Two poles and two rings of five, so the sphere stands upright on its plane.
        double ring = 1 / Math.Sqrt(5);
        var points = new List<Point3d>(2 + (10 << 2 * level)) { new(0, 0, 1) };
        for (int i = 0; i < 10; i++)
        {
            var (sin, cos) = Math.SinCos(Math.Tau * i / 10);
            points.Add(new(2 * ring * cos, 2 * ring * sin, i % 2 == 0 ? ring : -ring));
        }
        points.Add(new(0, 0, -1));
        var faces = new List<int>();
        for (int i = 0; i < 5; i++)
        {
            int a = 1 + 2 * i, b = a + 1, c = 1 + (2 * i + 2) % 10, d = c + 1;
            faces.AddRange([0, a, c, a, b, c, b, d, c, b, 11, d]);
        }
        for (; level > 0; level--)
        {
            var middles = new Dictionary<(int, int), int>();
            var finer = new List<int>(4 * faces.Count);
            for (int i = 0; i < faces.Count; i += 3)
            {
                int a = faces[i], b = faces[i + 1], c = faces[i + 2], ab = Middle(a, b), bc = Middle(b, c), ca = Middle(c, a);
                finer.AddRange([a, ab, ca, ab, b, bc, ca, bc, c, ab, bc, ca]);
            }
            faces = finer;

            int Middle(int p, int q)
            {
                var key = p < q ? (p, q) : (q, p);
                if (middles.TryGetValue(key, out int known)) return known;
                middles.Add(key, points.Count);
                points.Add(Point3d.Origin + VectorMath.Unit(new Vector3d(points[p]) + new Vector3d(points[q])));
                return points.Count - 1;
            }
        }
        var quads = new int[faces.Count / 3 * 4];
        for (int i = 0, j = 0; i < faces.Count; i += 3, j += 4)
            (quads[j], quads[j + 1], quads[j + 2], quads[j + 3]) = (faces[i], faces[i + 1], faces[i + 2], faces[i + 2]);
        return new PolyMesh([.. points.Select(p => plane.Origin + (plane.XAxis * p.X + plane.YAxis * p.Y + plane.ZAxis * p.Z) * radius)], quads);
    }

    private static PolyMesh SetVertex(PolyMesh mesh, int index, Point3d point)
    {
        if (index < 0 || index >= mesh.Vertices.Length)
            throw new ArgumentException($"index must be a zero-based vertex index up to {mesh.Vertices.Length - 1}.");
        var vertices = (Point3d[])mesh.Vertices.Clone();
        vertices[index] = point;
        var result = mesh.With(vertices);
        for (int i = 0; i < mesh.Faces.Length; i++) if (mesh.Faces[i] == index) MeshInput.RequireArea(result, i / 4);
        return result;
    }

    private static PolyMesh Triangulate(PolyMesh mesh)
    {
        var (corners, _) = mesh.Triangles();
        var faces = new int[corners.Length / 3 * 4];
        for (int i = 0, j = 0; i < corners.Length; i += 3, j += 4)
            (faces[j], faces[j + 1], faces[j + 2], faces[j + 3]) = (corners[i], corners[i + 1], corners[i + 2], corners[i + 2]);
        return mesh.With(faces: faces);
    }

    private static PolyMesh Flip(PolyMesh mesh)
    {
        var faces = (int[])mesh.Faces.Clone();
        for (int i = 0; i < mesh.FaceCount; i++) MeshTopology.Turn(faces, i);
        return mesh.With(faces: faces);
    }

    private static PolyMesh[] Explode(PolyMesh mesh)
    {
        ExpansionBudget.Check(mesh.FaceCount);
        var parts = new PolyMesh[mesh.FaceCount];
        for (int i = 0; i < parts.Length; i++) parts[i] = mesh.Face(i);
        return parts;
    }

    private static PolyMesh Paint(PolyMesh mesh, Color[] colors)
    {
        int count = mesh.Vertices.Length;
        if (colors.Length != count && colors.Length != 1) throw new ArgumentException($"This mesh has {count} vertices, so it needs {count} colors or a single one. Received {colors.Length}.");
        var packed = Array.ConvertAll(colors, c => c.ToArgb());
        if (packed.Length != count) { int one = packed[0]; packed = new int[count]; Array.Fill(packed, one); }
        return mesh.With(colors: packed);
    }

    private static bool Contains(PolyMesh mesh, Point3d point, Units units)
    {
        mesh.Topology.RequireClosed();
        return mesh.Oriented.Tree.Contains(point, units.Tolerance);
    }

    private static double[][] FaceIndices(PolyMesh mesh)
    {
        var result = new double[mesh.FaceCount][];
        for (int i = 0; i < result.Length; i++)
        {
            var face = result[i] = new double[mesh.IsTriangle(i) ? 3 : 4];
            for (int k = 0; k < face.Length; k++) face[k] = mesh.Faces[4 * i + k];
        }
        return result;
    }

    private static Line[] Edges(MeshTopology mt)
    {
        var lines = new Line[mt.EdgeCount];
        for (int e = 0; e < lines.Length; e++) lines[e] = new Line(mt.Points[mt.From[e]], mt.Points[mt.To[e]]);
        return lines;
    }

    private static Vector3d Normal(PolyMesh mesh)
    {
        if (mesh.FaceCount != 1) throw new ArgumentException("Use .face_normals or explode(mesh) for meshes with multiple faces.");
        var normal = mesh.FaceVector(0);
        return normal.IsZero ? throw new ArgumentException("Undefined normal on a degenerate mesh face.") : VectorMath.Unit(normal);
    }

    // Measured from a vertex, which keeps its precision far away from the world origin.
    private static (double Area, Point3d Center, double Volume) Measure(PolyMesh mesh)
    {
        var (corners, _) = mesh.Triangles();
        if (corners.Length == 0) return default;
        var origin = mesh.Vertices[corners[0]];
        double area = 0, volume = 0;
        var moment = Vector3d.Zero;
        for (int i = 0; i < corners.Length; i += 3)
        {
            Vector3d a = mesh.Vertices[corners[i]] - origin, b = mesh.Vertices[corners[i + 1]] - origin, c = mesh.Vertices[corners[i + 2]] - origin;
            var cross = Vector3d.CrossProduct(b - a, c - a);
            double part = Math.Sqrt(cross * cross) / 2;
            area += part;
            moment += (a + b + c) * part;
            volume += a * cross / 6;
        }
        return (area, origin + moment / (3 * area), Math.Abs(volume));
    }

    private static Point3d Center(PolyMesh mesh)
    {
        var (area, center, _) = Measure(mesh);
        return area > 0 ? center : throw new ArgumentException("The mesh has no area.");
    }

    private static double Volume(PolyMesh mesh)
    {
        mesh.Topology.RequireClosed();
        return Measure(mesh.Oriented).Volume;
    }
}
