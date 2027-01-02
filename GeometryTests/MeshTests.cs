using Rhino.Geometry;
using Xunit;

namespace Slg;

/// <summary>Mesh algorithms against brute force, closed formulas and deliberately awkward input.</summary>
public class MeshTests
{
    private static T Run<T>(string source, params (string Name, object Value)[] inputs) =>
        (T)Script.Compile(source).Run(inputs.ToDictionary(i => i.Name, i => i.Value), GeometryIdiomTests.Library);

    private static PolyMesh Mesh(string source) => Run<PolyMesh>(source);

    // Every face has its own corners, as in a mesh that Rhino makes from a box.
    internal static PolyMesh Box(double x = 0, double y = 0, double z = 0, double size = 1, bool shared = false)
    {
        var corners = new Point3d[8];
        for (int i = 0; i < 8; i++) corners[i] = new(x + size * (i & 1), y + size * (i >> 1 & 1), z + size * (i >> 2));
        int[] faces = [0, 2, 3, 1, 4, 5, 7, 6, 0, 1, 5, 4, 2, 6, 7, 3, 0, 4, 6, 2, 1, 3, 7, 5];
        return shared ? new(corners, faces) : new([.. faces.Select(i => corners[i])], [.. Enumerable.Range(0, 24)]);
    }

    private static PolyMesh Bumpy(int seed, int level = 3)
    {
        var random = new Random(seed);
        var sphere = Mesh($"icosphere(1, {level})");
        return sphere.With([.. sphere.Vertices.Select(p => p * (0.7 + 0.3 * random.NextDouble()))]);
    }

    private static Point3d RandomPoint(Random random, double size) =>
        new(size * (2 * random.NextDouble() - 1), size * (2 * random.NextDouble() - 1), size * (2 * random.NextDouble() - 1));

    private static double Volume(PolyMesh mesh) => Run<double>("m.volume", ("m", mesh));
    private static double Area(PolyMesh mesh) => Run<double>("m.area", ("m", mesh));

    private static void AssertSolid(PolyMesh mesh)
    {
        var mt = mesh.Topology;
        Assert.Equal((0, 0, 0), (mt.OpenEdges, mt.CrowdedEdges, mt.FlippedEdges));
    }

    // ---- Edges -------------------------------------------------------------------------------

    [Fact]
    public void RepeatedVerticesDoNotOpenABox()
    {
        var box = Box();
        AssertSolid(box);
        Assert.Equal((8, 12), (box.Topology.Points.Length, box.Topology.EdgeCount));
        Assert.Equal(1, Volume(box), 12);
        Assert.Equal(6, Area(box), 12);
        // Their normals stay sharp.
        Assert.All(box.Normals, n => Assert.Equal(1, Math.Max(Math.Abs(n.X), Math.Max(Math.Abs(n.Y), Math.Abs(n.Z))), 12));
    }

    [Fact]
    public void AFlippedFaceIsNotSolidButStillClosed()
    {
        var box = Box(shared: true);
        var faces = (int[])box.Faces.Clone();
        MeshTopology.Turn(faces, 2);
        var flipped = box.With(faces: faces);
        Assert.Equal(4, flipped.Topology.FlippedEdges);
        Assert.True(Run<bool>("m.closed", ("m", flipped)));
        Assert.False(Run<bool>("m.solid", ("m", flipped)));
        // Queries and thickness turn neighbors to one side first.
        Assert.Equal(1, Volume(flipped), 12);
        Assert.True(Run<bool>("contains(m, point(0.5, 0.5, 0.5))", ("m", flipped)));
        AssertSolid(Run<PolyMesh>("thicken(m, 0.1)", ("m", flipped)));
    }

    [Fact]
    public void ThreeFacesCanShareAnEdge()
    {
        var fin = new PolyMesh([new(0, 0, 0), new(0, 0, 1), new(1, 0, 0), new(-1, 1, 0), new(-1, -1, 0), new(9, 9, 9)],
            [0, 1, 2, 2, 0, 1, 3, 3, 0, 1, 4, 4]);
        Assert.Equal((1, 6), (fin.Topology.CrowdedEdges, fin.Topology.OpenEdges));
        Assert.Equal(7, Run<object[]>("m.edges", ("m", fin)).Length);
        foreach (string source in new[] { "thicken(m, 1)", "dual_mesh(m)" })
            Assert.Contains("More than two faces meet at 1 edge of the mesh.", Assert.ThrowsAny<Exception>(() => Run<object>(source, ("m", fin))).Message);
        // The others cope. The vertex that no face uses stays where it is or disappears.
        Assert.Equal(new Point3d(9, 9, 9), Run<PolyMesh>("smooth_mesh(m, 3)", ("m", fin)).Vertices[5]);
        Assert.Equal(5 + 7 + 3, Run<PolyMesh>("subdivide_mesh(m)", ("m", fin)).Vertices.Length);
        Assert.Equal(3, Run<PolyMesh>("decimate(m, 1)", ("m", fin)).FaceCount);
        Assert.Equal(3, Run<object[]>("section(m, move(world_xy, :Z * 0.5))", ("m", fin)).Length);
        Assert.Equal(Vector3d.Zero, Run<object[]>("m.normals", ("m", fin))[5]);
    }

    [Fact]
    public void AMoebiusStripHasNoInside()
    {
        var strip = Mesh("grid(25, 3, (r, c) -> point((5 + (c - 1) * cos(r * 7.5deg)) * cos(r * 15deg), (5 + (c - 1) * cos(r * 7.5deg)) * sin(r * 15deg), (c - 1) * sin(r * 7.5deg))) |> mesh_grid() |> weld(0.001)");
        Assert.Single(MeshSections.Boundary(strip));
        Assert.Contains("Möbius", Assert.ThrowsAny<Exception>(() => Run<object>("thicken(m, 0.1)", ("m", strip))).Message);
    }

    [Fact]
    public void CollapsedFacesAreIgnored()
    {
        // Rows that shrink to the poles of a sphere, and a seam where the last column repeats the first.
        var sphere = Mesh("grid(13, 25, (r, c) -> point(sin(r * 15deg) * cos(c * 15deg), sin(r * 15deg) * sin(c * 15deg), cos(r * 15deg))) |> mesh_grid() |> weld()");
        AssertSolid(sphere);
        Assert.Equal(2 + 11 * 24, sphere.Vertices.Length);
        Assert.Equal(12 * 24, sphere.FaceCount);
        Assert.InRange(Volume(sphere), 4.0, Math.PI * 4 / 3);
        var flat = new PolyMesh([Point3d.Origin, Point3d.Origin, new(1, 0, 0)], [0, 1, 2, 2]);
        Assert.Equal(0, flat.Topology.EdgeCount);
        Assert.Contains("has no faces", Assert.ThrowsAny<Exception>(() => Volume(flat)).Message);
    }

    [Fact]
    public void QuadsDivideAlongTheDiagonalInside()
    {
        // An arrowhead. The shorter diagonal lies inside only from its inward corner.
        var arrow = new PolyMesh([new(0, 0, 0), new(5, 5, 0), new(0, 4, 0), new(-5, 5, 0)], [1, 2, 3, 0]);
        Assert.Equal(20, Area(arrow), 12);
        var corner = new PolyMesh([new(0, 0, 0), new(4, 0, 0), new(5, 0, 0), new(0, 3, 0)], [0, 1, 2, 3]);
        Assert.All(Run<object[]>("triangulate(m) |> explode() |> map(f -> f.area)", ("m", corner)), a => Assert.True((double)a > 1));
    }

    [Fact]
    public void ColorsAndTextureFollowTheVertices()
    {
        var box = Box(shared: true);
        var colors = Enumerable.Range(0, 8).Select(i => Color.FromArgb(10 * i, 0, 0)).ToArray();
        var painted = Run<PolyMesh>("color_mesh(m, c)", ("m", box), ("c", colors.Select(c => (object)c).ToArray()));
        Assert.Equal(colors, Run<object[]>("m.colors", ("m", painted)).Cast<Color>());
        var packed = Array.ConvertAll(colors, c => c.ToArgb());
        Assert.Equal(packed, painted.Colors);
        Assert.Equal(packed, Run<PolyMesh>("m |> flip_mesh() |> triangulate() |> smooth_mesh()", ("m", painted)).Colors);
        Assert.Equal(packed[5], Run<PolyMesh>("m |> explode() |> last()", ("m", painted)).Colors![3]);
        Assert.Equal(packed[7], Run<PolyMesh>("m |> subdivide_mesh()", ("m", painted)).Colors![painted.Topology.PointOf[7]]);
        Assert.Equal(Color.White.ToArgb(), Run<PolyMesh>("join_mesh([m, n])", ("m", painted), ("n", box)).Colors![8]);
        Assert.Equal(8, Run<PolyMesh>("m |> join_mesh() |> weld()", ("m", painted)).Colors!.Distinct().Count());
    }

    [Fact]
    public void ManyThreadsShareOneTree()
    {
        for (int round = 0; round < 20; round++)
        {
            var mesh = Bumpy(round, 2);
            var trees = new MeshTree[16];
            Parallel.For(0, trees.Length, i => trees[i] = mesh.Tree);
            Assert.All(trees, t => Assert.Same(trees[0], t));
        }
    }

    // ---- Queries -----------------------------------------------------------------------------

    private static IEnumerable<(Point3d A, Point3d B, Point3d C)> Triangles(PolyMesh mesh)
    {
        var (corners, _) = mesh.Triangles();
        for (int i = 0; i < corners.Length; i += 3)
            yield return (mesh.Vertices[corners[i]], mesh.Vertices[corners[i + 1]], mesh.Vertices[corners[i + 2]]);
    }

    private static double Distance(Point3d p, Point3d a, Point3d b, Point3d c)
    {
        var n = Vector3d.CrossProduct(b - a, c - a);
        bool inside = true;
        double best = double.MaxValue;
        foreach (var (u, v) in new[] { (a, b), (b, c), (c, a) })
        {
            inside &= Vector3d.CrossProduct(v - u, p - u) * n >= 0;
            double t = Math.Clamp((p - u) * (v - u) / ((v - u) * (v - u)), 0, 1);
            best = Math.Min(best, p.DistanceTo(u + (v - u) * t));
        }
        return inside ? Math.Abs((p - a) * n) / n.Length : best;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1e6)]
    public void ClosestPointsMatchBruteForce(double away)
    {
        var random = new Random(1);
        var shift = new Vector3d(away, -away, away);
        var mesh = Bumpy(1);
        mesh = mesh.With([.. mesh.Vertices.Select(p => p + shift)]);
        for (int i = 0; i < 300; i++)
        {
            var p = RandomPoint(random, i % 2 == 0 ? 1 : 4) + shift;
            var found = mesh.Tree.Closest(p, out double distance);
            Assert.Equal(Triangles(mesh).Min(t => Distance(p, t.A, t.B, t.C)), distance, away == 0 ? 10 : 6);
            Assert.Equal(distance, p.DistanceTo(found), 6);
        }
    }

    [Fact]
    public void ClosestPointsOnNeedlesMatchBruteForce()
    {
        var random = new Random(3);
        for (int round = 0; round < 200; round++)
        {
            // Corners on one line, or off it by little more than rounding.
            var points = new List<Point3d>();
            for (int i = 0; i < 20; i++)
            {
                Point3d a = RandomPoint(random, 1), b = RandomPoint(random, 1);
                points.AddRange([a, b, a + (b - a) * (random.NextDouble() * 2 - 0.5) + new Vector3d(RandomPoint(random, Math.Pow(10, -17 + round % 12)))]);
            }
            var mesh = new PolyMesh([.. points], [.. Enumerable.Range(0, 20).SelectMany(i => new[] { 3 * i, 3 * i + 1, 3 * i + 2, 3 * i + 2 })]);
            var p = RandomPoint(random, 1);
            double expected = double.MaxValue;
            for (int i = 0; i < 60; i += 3)
                for (int k = 0; k < 3; k++)
                {
                    Point3d a = points[i + k], b = points[i + (k + 1) % 3];
                    double t = Math.Clamp((p - a) * (b - a) / ((b - a) * (b - a)), 0, 1);
                    expected = Math.Min(expected, p.DistanceTo(a + (b - a) * t));
                }
            var found = mesh.Tree.Closest(p, out double distance);
            Assert.Equal(expected, distance, 5);
            Assert.Equal(distance, p.DistanceTo(found), 9);
        }
    }

    [Fact]
    public void RaysMatchBruteForceAndNeverSlipThroughEdges()
    {
        var random = new Random(2);
        var mesh = Bumpy(2);
        for (int i = 0; i < 300; i++)
        {
            Point3d from = RandomPoint(random, 3), to = RandomPoint(random, 0.5);
            var d = VectorMath.Unit(to - from);
            var expected = new List<double>();
            foreach (var (a, b, c) in Triangles(mesh))
            {
                var n = Vector3d.CrossProduct(b - a, c - a);
                double t = (a - from) * n / (d * n);
                var q = from + d * t;
                if (t > 1e-9 && Distance(q, a, b, c) < 1e-12) expected.Add(t);
            }
            expected.Sort();
            var hits = mesh.Tree.Hits(from, d, 1e-9);
            Assert.Equal(expected.Count, hits.Length);
            for (int k = 0; k < hits.Length; k++) Assert.Equal(expected[k], from.DistanceTo(hits[k]), 9);
        }
        // Aim at corners and at the middle of edges: always one way in and one way out of a convex mesh.
        var sphere = Mesh("icosphere(1, 2)");
        var targets = sphere.Vertices.Concat(Enumerable.Range(0, sphere.Topology.EdgeCount)
            .Select(e => MeshTopology.Middle(sphere.Topology.Points[sphere.Topology.From[e]], sphere.Topology.Points[sphere.Topology.To[e]])));
        foreach (var target in targets)
        {
            var outward = target - Point3d.Origin;
            Assert.Equal(2, sphere.Tree.Hits(Point3d.Origin - outward * 2, outward, 1e-9).Length);
            Assert.Single(sphere.Tree.Hits(target, -outward, 1e-9));
            Assert.Empty(sphere.Tree.Hits(target, outward, 1e-9));
        }
    }

    [Fact]
    public void InsideMatchesTheRaysAndCountsTheSurface()
    {
        var random = new Random(3);
        var mesh = Bumpy(3);
        for (int i = 0; i < 1000; i++)
        {
            var p = RandomPoint(random, 1);
            Assert.Equal(mesh.Tree.Hits(p, new Vector3d(0.3, 0.5, 0.7), 1e-12).Length % 2 == 1, mesh.Tree.Contains(p, 0));
        }
        // Points of a grid lie above corners, edges and upright faces of a box.
        var box = Box(size: 2);
        for (int i = 0; i < 1000; i++)
        {
            double x = i % 10 * 0.5 - 1, y = i / 10 % 10 * 0.5 - 1, z = i / 100 * 0.5 - 1;
            Assert.Equal(x is >= 0 and <= 2 && y is >= 0 and <= 2 && z is >= 0 and <= 2, box.Tree.Contains(new(x, y, z), 1e-9));
        }
        // Overlapping solids count once, and a hollow one is empty inside.
        var pair = MeshShaping.Join([Box(), Box(0.5)]);
        Assert.True(pair.Tree.Contains(new(0.75, 0.5, 0.5), 0));
        var hollow = MeshShaping.Thicken(Box(), 0.1);
        Assert.False(hollow.Tree.Contains(new(0.5, 0.5, 0.5), 0));
        Assert.True(hollow.Tree.Contains(new(0.5, 0.5, 1.05), 0));
    }

    // ---- Cuts --------------------------------------------------------------------------------

    [Fact]
    public void CutsAreClosedAndRunAroundTheMaterial()
    {
        var mesh = Bumpy(4);
        var plane = VectorMath.Frame(new(0.1, 0, 0.05), new(1, 2, 3));
        var cuts = MeshSections.Cut(mesh, plane);
        Assert.NotEmpty(cuts);
        double area = 0;
        foreach (var cut in cuts)
        {
            Assert.True(cut.IsClosed);
            Assert.All(cut.Points, p => Assert.Equal(0, (p - plane.Origin) * plane.ZAxis, 12));
            area += VectorMath.AreaVector(cut.Points) * plane.ZAxis / 2;
        }
        // Holes run the other way around, so the sum is the area of material. Slices of it add up to the volume.
        Assert.True(area > 0);
        double volume = 0;
        const int slices = 400;
        for (int i = 0; i < slices; i++)
            volume += MeshSections.Cut(mesh, VectorMath.Frame(new(0, 0, -1 + 2 * (i + 0.5) / slices), Vector3d.ZAxis))
                .Sum(c => VectorMath.AreaVector(c.Points).Z / 2) * 2 / slices;
        Assert.Equal(Volume(mesh), volume, 3);
    }

    [Fact]
    public void CutsThroughCornersEdgesAndFacesStayClean()
    {
        // The plane passes exactly through vertices of every ring.
        var sphere = Mesh("icosphere(1, 3)");
        foreach (var p in sphere.Vertices.Take(60))
            foreach (var cut in MeshSections.Cut(sphere, VectorMath.Frame(p, new Vector3d(p) + new Vector3d(0, 0.3, 0.1))))
                Assert.True(cut.IsClosed);
        // Base, middle and top of a box have the same outline.
        var levels = MeshSections.Contours(Box(size: 2), 1, Vector3d.ZAxis);
        Assert.Equal(3, levels.Length);
        Assert.All(levels, c => { Assert.True(c.IsClosed); Assert.Equal(8, c.Length, 12); });
        Assert.Empty(MeshSections.Cut(Box(), VectorMath.Frame(new(0, 0, 1.01), Vector3d.ZAxis)));
        // 0.1 has no exact binary value, so levels are counted and not added up.
        Assert.Equal(11, MeshSections.Contours(Box(), 0.1, Vector3d.ZAxis).Length);
    }

    [Fact]
    public void ATwistedQuadIsCutTwice()
    {
        var saddle = new PolyMesh([new(0, 0, 1), new(1, 0, -1), new(1, 1, 1), new(0, 1, -1)], [0, 1, 2, 3]);
        var cuts = MeshSections.Cut(saddle, Plane.WorldXY);
        Assert.Equal(2, cuts.Length);
        Assert.All(cuts, c => Assert.Equal(Math.Sqrt(0.5), c.Length, 12));
    }

    [Fact]
    public void BordersAreJoinedIntoLoops()
    {
        var ring = Mesh("triangulate([circle(3), circle(1)])");
        var loops = MeshSections.Boundary(ring);
        Assert.Equal(2, loops.Length);
        Assert.Equal(2 * Math.PI * 4, loops.Sum(l => l.Length), 2);
        // Two triangles that touch at a corner keep their own outline.
        var bow = new PolyMesh([new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(-1, 0, 0), new(-1, -1, 0)], [0, 1, 2, 2, 0, 3, 4, 4]);
        Assert.All(MeshSections.Boundary(bow), l => Assert.Equal(4, l.Points.Length));
    }

    [Fact]
    public void DualCellsCoverTheMesh()
    {
        var sheet = Mesh("grid(6, 9, (r, c) -> point(c, r)) |> mesh_grid()");
        var cells = MeshSections.Dual(sheet);
        Assert.Equal(54, cells.Length);
        Assert.Equal(40, cells.Sum(c => VectorMath.AreaVector(c.Points).Z / 2), 12);
        Assert.All(cells, c => Assert.True(c.IsClosed));
        // Twelve pentagons and otherwise hexagons.
        var ball = MeshSections.Dual(Mesh("icosphere(1, 2)"));
        Assert.Equal(12, ball.Count(c => c.SegmentCount == 5));
        Assert.Equal(150, ball.Count(c => c.SegmentCount == 6));
        // Two fans at the same corner give two cells.
        var bow = new PolyMesh([new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(-1, 0, 0), new(-1, -1, 0)], [0, 1, 2, 2, 0, 3, 4, 4]);
        Assert.Equal(6, MeshSections.Dual(bow).Length);
    }

    // ---- Shaping -----------------------------------------------------------------------------

    [Fact]
    public void SubdivisionFollowsCatmullAndClark()
    {
        var box = MeshShaping.Subdivide(Box(-1, -1, -1, 2), 1);
        AssertSolid(box);
        Assert.Equal((26, 24), (box.Vertices.Length, box.FaceCount));
        Assert.Equal(5 / 9d, Math.Abs(box.Vertices[0].X), 12);
        Assert.Equal(new Point3d(0, 0, 0), Run<Point3d>("m.center", ("m", box)) is var c ? new Point3d(Math.Round(c.X, 9), Math.Round(c.Y, 9), Math.Round(c.Z, 9)) : default);
        // A flat sheet stays flat, and its straight borders stay straight.
        var sheet = MeshShaping.Subdivide(Mesh("grid(4, 4, (r, c) -> point(c, r)) |> mesh_grid()"), 2);
        Assert.All(sheet.Vertices, p => Assert.True(p.Z == 0 && p.X is >= 0 and <= 3 && p.Y is >= 0 and <= 3));
        Assert.Contains(sheet.Vertices, p => p == new Point3d(1.5, 0, 0));
        Assert.Single(MeshSections.Boundary(sheet));
        Assert.All(Run<object[]>("m.face_normals", ("m", sheet)), n => Assert.Equal(Vector3d.ZAxis, n));
    }

    [Fact]
    public void SmoothingCalmsASurfaceAndKeepsItsBorder()
    {
        var random = new Random(5);
        var sheet = Mesh("grid(12, 12, (r, c) -> point(c, r)) |> mesh_grid()");
        bool Border(Point3d p) => p.X is 0 or 11 || p.Y is 0 or 11;
        var rough = sheet.With([.. sheet.Vertices.Select(p => Border(p) ? p : p + Vector3d.ZAxis * random.NextDouble())]);
        var smooth = MeshShaping.Smooth(rough, 500, 0.5);
        for (int i = 0; i < smooth.Vertices.Length; i++)
        {
            if (Border(rough.Vertices[i])) Assert.Equal(rough.Vertices[i], smooth.Vertices[i]);
            Assert.Equal(0, smooth.Vertices[i].Z, 3);
        }
        Assert.Equal(rough.Vertices, MeshShaping.Smooth(rough, 0, 0.5).Vertices);
    }

    [Fact]
    public void ThicknessIsMeasuredAcrossTheFaces()
    {
        // The outer shell of a box grows by the distance on every side.
        var hollow = MeshShaping.Thicken(Box(), 0.25);
        AssertSolid(hollow);
        Assert.Equal(1.5 * 1.5 * 1.5 - 1, Volume(hollow), 12);
        Assert.Equal(1 - 0.5 * 0.5 * 0.5, Volume(MeshShaping.Thicken(Box(), -0.25)), 12);
        foreach (double distance in new[] { 0.5, -0.5 })
        {
            var slab = MeshShaping.Thicken(Mesh("grid(3, 5, (r, c) -> point(c, r)) |> mesh_grid()"), distance);
            AssertSolid(slab);
            Assert.Equal(4, Volume(slab), 12);
            Assert.Equal(Math.Min(0, distance), slab.Vertices.Min(p => p.Z), 12);
            // Seen from outside all faces are in front.
            Assert.True(slab.Tree.Contains(new(2, 1, distance / 2), 0));
            var (corners, _) = slab.Triangles();
            double signed = 0;
            for (int i = 0; i < corners.Length; i += 3)
                signed += new Vector3d(slab.Vertices[corners[i]]) * Vector3d.CrossProduct(new(slab.Vertices[corners[i + 1]]), new(slab.Vertices[corners[i + 2]])) / 6;
            Assert.Equal(4, signed, 12);
        }
    }

    [Fact]
    public void WeldingWorksAcrossCellBorders()
    {
        var random = new Random(6);
        for (int round = 0; round < 50; round++)
        {
            var points = new Point3d[200];
            for (int i = 0; i < points.Length; i++) points[i] = RandomPoint(random, 1);
            var faces = new int[4 * 198];
            for (int i = 0; i < 198; i++) (faces[4 * i], faces[4 * i + 1], faces[4 * i + 2], faces[4 * i + 3]) = (i, i + 1, i + 2, i + 2);
            // Brute force: every point joins the first kept one within reach.
            var kept = new List<Point3d>();
            foreach (var p in points) if (!kept.Any(k => k.DistanceTo(p) <= 0.2)) kept.Add(p);
            var welded = MeshShaping.Weld(new(points, faces), 0.2);
            Assert.All(welded.Vertices, v => Assert.Contains(v, kept));
            for (int i = 0; i < welded.Vertices.Length; i++)
                for (int j = 0; j < i; j++) Assert.True(welded.Vertices[i].DistanceTo(welded.Vertices[j]) > 0.2);
        }
    }

    [Theory]
    [InlineData(5000)]
    [InlineData(500)]
    [InlineData(4)]
    public void DecimationKeepsASolidSolid(int target)
    {
        var sphere = Mesh("icosphere(1, 5)");
        var less = MeshDecimation.Run(sphere, target);
        AssertSolid(less);
        Assert.Equal(target, less.FaceCount);
        if (target >= 500) Assert.InRange(Volume(less) / Volume(sphere), 0.99, 1.01);
        Assert.Equal(less.Vertices, MeshDecimation.Run(sphere, target).Vertices);
    }

    [Fact]
    public void DecimationKeepsCornersAndBorders()
    {
        // A finely divided box needs no more than twelve triangles.
        string side = "grid(11, 11, (r, c) -> point(c, r, 0))";
        var box = MeshShaping.Weld(MeshShaping.Join([.. Enumerable.Range(0, 6).Select(i => Divided(Box(size: 10).Face(i), 10))]), 1e-6);
        AssertSolid(box);
        var less = MeshDecimation.Run(box, 12);
        AssertSolid(less);
        Assert.Equal(12, less.FaceCount);
        Assert.Equal(1000, Volume(less), 1);
        Assert.Equal(600, Area(less), 1);
        var sheet = MeshDecimation.Run(Mesh(side + " |> mesh_grid()"), 2);
        Assert.Equal(2, sheet.FaceCount);
        Assert.Equal(100, Area(sheet), 2);
        // Nothing to remove.
        Assert.Equal(20, MeshDecimation.Run(Mesh("icosphere(1, 0)"), 1000).FaceCount);
    }

    private static PolyMesh Divided(PolyMesh quad, int count)
    {
        var (a, b, c, d) = quad.Corners(0);
        var rows = new object[count + 1];
        for (int r = 0; r <= count; r++)
            rows[r] = Enumerable.Range(0, count + 1).Select(k => (object)(a + (b - a) * ((double)k / count) + (d - a) * ((double)r / count))).ToArray();
        return Run<PolyMesh>("mesh_grid(rows)", ("rows", rows));
    }

    // ---- Hull --------------------------------------------------------------------------------

    private static void AssertHull(Point3d[] points, double tolerance)
    {
        var hull = MeshHull.Of(points);
        AssertSolid(hull);
        Assert.Equal(hull.Vertices.Length * 2 - 4, hull.FaceCount);
        Assert.All(hull.Vertices, v => Assert.Contains(v, points));
        foreach (var (a, b, c) in Triangles(hull))
        {
            var n = PolyMesh.UnitOrZero(Vector3d.CrossProduct(b - a, c - a));
            foreach (var p in points) Assert.True((p - a) * n <= tolerance, $"{(p - a) * n} outside");
        }
    }

    [Fact]
    public void HullsContainAllPoints()
    {
        var random = new Random(7);
        for (int round = 0; round < 60; round++)
        {
            int count = 4 + random.Next(150);
            double away = round % 3 == 0 ? 1e5 : 0;
            AssertHull([.. Enumerable.Range(0, count).Select(_ => RandomPoint(random, 1) + new Vector3d(away, away, 0))], 1e-7);
            AssertHull([.. Enumerable.Range(0, count).Select(_ => Point3d.Origin + VectorMath.Unit(new Vector3d(RandomPoint(random, 1))))], 1e-7);
        }
    }

    [Fact]
    public void HullsOfRegularPointsStayFlat()
    {
        // All points of a cube lie in few planes, straight or turned, which is where rounding breaks most hulls.
        var cube = Enumerable.Range(0, 6 * 6 * 6).Select(i => new Point3d(i % 6, i / 6 % 6, i / 36)).ToArray();
        AssertHull(cube, 1e-8);
        Assert.Equal(125, Volume(MeshHull.Of(cube)), 9);
        var axis = VectorMath.Unit(new(1, 2, 3));
        var turned = cube.Select(p => Point3d.Origin + VectorMath.Turn(new(p), axis, 0.7)).ToArray();
        AssertHull(turned, 1e-7);
        var hull = MeshHull.Of(turned);
        Assert.Equal(125, Volume(hull), 6);
        Assert.Equal((8, 12), (hull.Vertices.Length, hull.FaceCount));
        AssertHull([.. cube, .. cube], 1e-8);
    }

    // ---- Filling outlines --------------------------------------------------------------------

    private static PolyPath Ring(IEnumerable<Point3d> points)
    {
        Point3d[] all = [.. points];
        return new([.. all, all[0]]);
    }

    private static PolyMesh Fill(params PolyPath[] outlines)
    {
        var mesh = PolygonFill.Of([.. outlines.Select(o => PlanarRegion.From(o)!)], 1e-6);
        Assert.Equal((0, 0), (mesh.Topology.CrowdedEdges, mesh.Topology.FlippedEdges));
        var up = PlanarRegion.From(outlines[0])!.Plane.ZAxis;
        Assert.All(mesh.FaceNormals(), n => Assert.Equal(1, n * up, 9));
        return mesh;
    }

    [Fact]
    public void HolesAndIslandsAlternate()
    {
        PolyPath Square(double half) => Ring([new(-half, -half, 2), new(half, -half, 2), new(half, half, 2), new(-half, half, 2)]);
        Assert.Equal(100 - 64 + 36 - 16, Area(Fill(Square(5), Square(4), Square(3), Square(2))), 9);
        // Neighbors that share a side, and the same outline twice.
        Assert.Equal(2, Area(Fill(Square(0.5), Ring([new(0.5, -0.5, 2), new(1.5, -0.5, 2), new(1.5, 0.5, 2), new(0.5, 0.5, 2)]))), 9);
        Assert.Contains("cancel", Assert.Throws<ArgumentException>(() => Fill(Square(1), Square(1))).Message);
        Assert.Contains("Outline 1 is not in the plane", Assert.Throws<ArgumentException>(() => Fill(Square(1), Ring([new(0, 0, 3), new(1, 0, 3), new(0, 1, 3)]))).Message);
        // Two overlapping squares are both filled except where they overlap.
        Assert.Equal(4 + 4 - 2, Area(Fill(Square(1), Ring([new(0, 0, 2), new(2, 0, 2), new(2, 2, 2), new(0, 2, 2)]))), 7);
    }

    [Fact]
    public void AnyOutlineIsFilledByTheEvenOddRule()
    {
        var random = new Random(8);
        for (int round = 0; round < 3000; round++)
        {
            int count = 3 + random.Next(round % 10 == 0 ? 60 : 14);
            // Whole numbers make many points meet, line up and repeat.
            bool grid = round % 2 == 0;
            var outlines = new List<PolyPath>();
            while (outlines.Count < 1 + round % 3)
            {
                var points = new List<Point3d>();
                while (points.Count < count)
                {
                    var p = grid ? new Point3d(random.Next(7), random.Next(7), 0) : new Point3d(7 * random.NextDouble(), 7 * random.NextDouble(), 0);
                    if (points.Count == 0 || p != points[^1] && (points.Count < count - 1 || p != points[0])) points.Add(p);
                }
                var ring = Ring(points);
                if (Math.Abs(VectorMath.AreaVector(ring.Points).Z) > 0.1) outlines.Add(ring);
            }
            var regions = outlines.Select(o => PlanarRegion.From(o)!).ToArray();
            PolyMesh mesh;
            try { mesh = Fill([.. outlines]); }
            catch (ArgumentException e) when (e.Message.Contains("cancel")) { continue; }
            var tree = mesh.Tree;
            for (int i = 0; i < 200; i++)
            {
                var p = new Point3d(7 * random.NextDouble(), 7 * random.NextDouble(), 0);
                if (regions.Any(r => Enumerable.Range(0, r.Corners.Length).Any(k => Near(p, r.Corners[k], r.Corners[(k + 1) % r.Corners.Length])))) continue;
                tree.Closest(p, out double distance);
                Assert.True(regions.Count(r => r.Contains(p.X, p.Y)) % 2 == 1 == distance < 1e-9, $"Round {round} at {p}");
            }
        }

        static bool Near(Point3d p, Point2d a, Point2d b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / (dx * dx + dy * dy), 0, 1);
            return Math.Abs(p.X - a.X - t * dx) + Math.Abs(p.Y - a.Y - t * dy) < 1e-5;
        }
    }

    [Fact]
    public void PointsAlongStraightSidesLeaveNoSlivers()
    {
        var random = new Random(9);
        for (int round = 0; round < 50; round++)
        {
            // A divided rectangle with a divided hole, turned in space.
            Vector3d axis = VectorMath.Unit(new(RandomPoint(random, 1))), shift = new(RandomPoint(random, 1000));
            double angle = random.NextDouble() * 6;
            PolyPath Sides(double half, int count) => Ring(Enumerable.Range(0, 4 * count).Select(i =>
            {
                double t = -half + 2 * half * (i % count) / count;
                var p = (i / count) switch { 0 => new Vector3d(t, -half, 0), 1 => new(half, t, 0), 2 => new(-t, half, 0), _ => new(-half, -t, 0) };
                return Point3d.Origin + VectorMath.Turn(p, axis, angle) + shift;
            }));
            var mesh = Fill(Sides(5, 7), Sides(2, 11));
            Assert.Equal(84, Area(mesh), 5);
            Assert.Equal(72, mesh.Vertices.Length);
            Assert.Equal(2, MeshSections.Boundary(mesh).Length);
            Assert.Equal(56, MeshSections.Boundary(mesh).Sum(b => b.Length), 5);
        }
    }

    [Fact]
    public void FillingKeepsAllCornersOfALongOutline()
    {
        var star = Ring(Enumerable.Range(0, 20_000).Select(i =>
        {
            double r = i % 2 == 0 ? 10 : 7, a = Math.Tau * i / 20_000;
            return new Point3d(r * Math.Cos(a), r * Math.Sin(a), 0);
        }));
        var mesh = Fill(star);
        Assert.Equal((20_000, 19_998), (mesh.Vertices.Length, mesh.FaceCount));
        Assert.Equal(PlanarRegion.From(star)!.Area, Area(mesh), 6);
    }

    // ---- Hanging -----------------------------------------------------------------------------

    private static double Residual(PolyMesh before, PolyMesh after, Point3d[] anchors, Vector3d load, double stiffness)
    {
        var mt = before.Topology;
        var force = new Vector3d[mt.Points.Length];
        foreach (var (a, b, c) in Triangles(before))
            foreach (var p in new[] { a, b, c })
                force[Array.IndexOf(mt.Points, p)] += load * (Vector3d.CrossProduct(b - a, c - a).Length / 6);
        double largest = force.Max(f => f.Length);
        for (int e = 0; e < mt.EdgeCount; e++)
        {
            int a = mt.From[e], b = mt.To[e];
            var d = after.Vertices[mt.VertexOf[b]] - after.Vertices[mt.VertexOf[a]];
            double rest = mt.Points[a].DistanceTo(mt.Points[b]);
            if (d.Length <= rest) continue;
            var pull = d * (stiffness * (1 - rest / d.Length));
            force[a] += pull;
            force[b] -= pull;
        }
        foreach (var anchor in anchors) force[Array.IndexOf(mt.Points, anchor)] = Vector3d.Zero;
        return force.Max(f => f.Length) / largest;
    }

    [Theory]
    [InlineData(1, -0.1)]
    [InlineData(1, 0.1)]
    [InlineData(1000, -0.1)]
    [InlineData(1, -5)]
    public void AHangingNetIsInBalance(double stiffness, double load)
    {
        var net = Mesh("grid(21, 21, (r, c) -> point(c, r)) |> mesh_grid()");
        Point3d[] anchors = [new(0, 0, 0), new(20, 0, 0), new(20, 20, 0), new(0, 20, 0)];
        var hung = MeshRelaxation.Relax(net, anchors, new(0, 0, load), stiffness);
        Assert.InRange(Residual(net, hung, anchors, new(0, 0, load), stiffness), 0, 0.01);
        Assert.All(anchors, a => Assert.Contains(a, hung.Vertices));
        Assert.True(hung.Vertices[10 * 21 + 10].Z * load > 0);
        Assert.Equal(hung.Vertices, MeshRelaxation.Relax(net, anchors, new(0, 0, load), stiffness).Vertices);
    }
}
