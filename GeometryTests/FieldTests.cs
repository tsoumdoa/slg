using Rhino.Geometry;
using Xunit;

namespace Slg;

public class FieldTests
{
    private static T Call<T>(string name, params object[] args) =>
        (T)Shapes.Lift(row => ((Delegate)GeometryIdiomTests.Library[name]) is Native native ? native(row) : ((Raw)GeometryIdiomTests.Library[name])(row), args);

    private static Box Bounds(double low, double high) => Bounds(Plane.WorldXY, low, high);
    private static Box Bounds(Plane plane, double low, double high) =>
        new(plane, new Interval(low, high), new Interval(low, high), new Interval(low, high));

    private static double Sphere(Point3d p, double radius) => Math.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z) - radius;

    private static PolyMesh Mesh(Func<Point3d, double> field, Box bounds, double size, double level = 0)
    {
        var mesh = Isosurface.Extract(field, bounds, size, level)!;
        AssertClosed(mesh);
        return mesh;
    }

    // Every edge runs once in each direction, so it has two faces that agree about the outside.
    private static void AssertClosed(PolyMesh mesh)
    {
        var edges = new HashSet<(int, int)>();
        for (int i = 0; i < mesh.Faces.Length; i += 4)
            for (int k = 0; k < 4; k++)
            {
                int a = mesh.Faces[i + k], b = mesh.Faces[i + (k + 1) % 4];
                Assert.NotEqual(a, b);
                Assert.True(edges.Add((a, b)), $"Edge {a}-{b} is used twice in one direction.");
            }
        Assert.All(edges, e => Assert.Contains((e.Item2, e.Item1), edges));
        Assert.Equal(mesh.Vertices.Length, mesh.Faces.Distinct().Count());
        // The faces around a vertex form one ring, so solids never touch in a single point.
        var after = new Dictionary<(int, int), int>();
        var degree = new int[mesh.Vertices.Length];
        for (int i = 0; i < mesh.Faces.Length; i += 4)
            for (int k = 0; k < 4; k++)
            {
                after[(mesh.Faces[i + k], mesh.Faces[i + (k + 1) % 4])] = mesh.Faces[i + (k + 3) % 4];
                degree[mesh.Faces[i + k]]++;
            }
        foreach (var ((vertex, first), _) in after)
        {
            int at = first, count = 0;
            do { at = after[(vertex, at)]; count++; } while (at != first && count <= 12);
            Assert.Equal(degree[vertex], count);
        }
    }

    private static double Volume(PolyMesh mesh)
    {
        double sum = 0;
        Vector3d V(int i) => mesh.Vertices[mesh.Faces[i]] - mesh.Vertices[0];
        for (int i = 0; i < mesh.Faces.Length; i += 4)
            sum += Vector3d.CrossProduct(V(i), V(i + 1)) * V(i + 2) + Vector3d.CrossProduct(V(i), V(i + 2)) * V(i + 3);
        return sum / 6;
    }

    // Distances ---------------------------------------------------------------------------------------------

    public static TheoryData<string, object[]> Shapes3() => new()
    {
        { "sd_sphere", [1.3] },
        { "sd_box", [2.0, 1.5, 1.0] },
        { "sd_box", [2.0, 1.5, 1.0, 0.3] },
        { "sd_capsule", [new Point3d(-1, -0.5, 0), new Point3d(0.8, 1, 0.4), 0.4] },
        { "sd_cylinder", [0.9, 1.6] },
        { "sd_cone", [1.2, 1.8] },
        { "sd_torus", [1.1, 0.4] },
        { "sd_plane", [VectorMath.Frame(new Point3d(0.2, 0.1, 0), new Vector3d(1, 2, 3))] },
        { "sd_circle", [1.1] },
        { "sd_rectangle", [2.0, 1.0] },
        { "sd_rectangle", [2.0, 1.0, 0.25] },
        { "sd_polygon", [new PolyPath([new(-1, -1, 0), new(1.5, -1, 0), new(0.2, 0, 0), new(1, 1.2, 0), new(-1, 0.8, 0), new(-1, -1, 0)])] },
    };

    // A signed distance has slope 1 wherever the nearest point is unique, and walking back by the distance
    // ends on the surface. Together they fix the value.
    [Theory]
    [MemberData(nameof(Shapes3))]
    public void DistancesAreExact(string name, object[] sizes)
    {
        double Field(Point3d p) => Call<double>(name, [p, .. sizes]);
        var random = new Rng(5);
        const double h = 1e-6;
        int smooth = 0;
        const int count = 2000;
        for (int i = 0; i < count; i++)
        {
            var p = new Point3d(random.Next(-2.5, 2.5), random.Next(-2.5, 2.5), random.Next(-2.5, 2.5));
            var slope = new Vector3d(
                (Field(p + Vector3d.XAxis * h) - Field(p - Vector3d.XAxis * h)) / (2 * h),
                (Field(p + Vector3d.YAxis * h) - Field(p - Vector3d.YAxis * h)) / (2 * h),
                (Field(p + Vector3d.ZAxis * h) - Field(p - Vector3d.ZAxis * h)) / (2 * h));
            if (Math.Abs(Math.Sqrt(slope * slope) - 1) > 1e-5) continue;
            smooth++;
            Assert.Equal(0, Field(p - slope * Field(p)), 5);
        }
        Assert.InRange(smooth, 0.995 * count, count);
    }

    [Fact]
    public void AFilletHasTheGivenRadius()
    {
        // Two walls at a right angle. Every point of the arc around (r, r) lies on the blend.
        const double r = 0.7;
        for (double angle = 0; angle <= Math.PI / 2; angle += 0.1)
        {
            double x = r - r * Math.Cos(angle), y = r - r * Math.Sin(angle);
            Assert.Equal(0, Call<double>("smooth_min", x, y, r), 12);
            Assert.Equal(0, Call<double>("smooth_max", -x, -y, r), 12);
        }
        Assert.Equal(2, Call<double>("smooth_min", 2d, 3d, 1d));
        Assert.Equal(2, Call<double>("smooth_min", 2d, 3d, 0d));
    }

    [Theory]
    [InlineData("gyroid")]
    [InlineData("schwarz_p")]
    [InlineData("diamond")]
    public void PeriodicSurfacesRepeatAndHaveSlopeOne(string name)
    {
        double Field(Point3d p) => Call<double>(name, p);
        var random = new Rng(1);
        double sum = 0, weight = 0;
        for (int i = 0; i < 20000; i++)
        {
            var p = new Point3d(random.Next(), random.Next(), random.Next());
            Assert.Equal(Field(p), Field(p + new Vector3d(1, -2, 3)), 9);
            if (Math.Abs(Field(p)) > 0.02) continue;
            const double h = 1e-5;
            double x = Field(p + Vector3d.XAxis * h) - Field(p), y = Field(p + Vector3d.YAxis * h) - Field(p), z = Field(p + Vector3d.ZAxis * h) - Field(p);
            double slope = Math.Sqrt(x * x + y * y + z * z) / h;
            // A steep part has fewer samples near zero for the same area.
            sum += slope * slope;
            weight += slope;
        }
        Assert.InRange(sum / weight, 0.97, 1.03);
    }

    // Isosurfaces -------------------------------------------------------------------------------------------

    [Fact]
    public void NoCellHasTwoFacesThatASheetPassesTwice()
    {
        for (int corners = 0; corners < 256; corners++)
        {
            var sheets = CellSheets.Default[corners];
            var faces = Enumerable.Range(0, 6).Where(face =>
            {
                var crossed = Enumerable.Range(0, 12).Where(e => e >> 2 != face >> 1 && OnFace(e, face)).Select(e => sheets.Of[e]).ToArray();
                return crossed.All(s => s >= 0) && crossed.Distinct().Count() == 1;
            }).ToArray();
            Assert.True(faces.Length <= 1);
            Assert.Equal(faces.Length == 1 ? faces[0] : -1, sheets.Twice);
            if (faces.Length == 1) Assert.Equal(sheets.Count + 1, CellSheets.Separated[corners].Count);
        }

        static bool OnFace(int edge, int face) => (CellSheets.Start(edge) >> (face >> 1) & 1) == (face & 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void NoiseGivesAClosedMesh(int seed)
    {
        // Independent values at every node reach each of the ambiguous cases next to each other, and the caps.
        double Field(Point3d p)
        {
            long x = (long)Math.Floor(p.X + 0.5), y = (long)Math.Floor(p.Y + 0.5), z = (long)Math.Floor(p.Z + 0.5);
            return new Rng(seed + 1000 * x + 1000_000 * y + 1000_000_000 * z).Next() - 0.45;
        }
        // More than 64 nodes along x, so cells also span two words.
        var box = new Box(Plane.WorldXY, new Interval(0, 90), new Interval(0, 40), new Interval(0, 40));
        Assert.True(Mesh(Field, box, 1).FaceCount > 100_000);
    }

    [Fact]
    public void BlendsOfShapesGiveAClosedMesh()
    {
        for (int seed = 0; seed < 25; seed++)
        {
            var random = new Rng(seed);
            var centers = Enumerable.Range(0, 6).Select(_ => new Vector3d(random.Next(-2, 2), random.Next(-2, 2), random.Next(-2, 2))).ToArray();
            var sizes = centers.Select(_ => random.Next(0.3, 1.5)).ToArray();
            double blend = random.Next(0, 0.8);
            double Field(Point3d p)
            {
                double all = double.MaxValue;
                for (int i = 0; i < centers.Length; i++)
                {
                    var q = p - centers[i];
                    double d = i % 2 == 0 ? Sphere(new Point3d(q), sizes[i])
                        : Math.Max(Math.Abs(q.X), Math.Max(Math.Abs(q.Y), Math.Abs(q.Z))) - sizes[i];
                    double near = Math.Max(blend - Math.Abs(all - d), 0);
                    all = Math.Min(all, d) - (blend > 0 ? near * near / (4 * blend) : 0);
                }
                return seed % 3 == 0 ? Math.Abs(all) - 0.1 : all;
            }
            var mesh = Mesh(Field, Bounds(-2, 2), 0.13);
            Assert.True(Volume(mesh) > 0);
        }
    }

    [Fact]
    public void TheVolumeOfASphereConverges()
    {
        double exact = 4 * Math.PI / 3, last = double.MaxValue;
        foreach (double size in new[] { 0.4, 0.2, 0.1, 0.05 })
        {
            double error = Math.Abs(Volume(Mesh(p => Sphere(p, 1), Bounds(-1.5, 1.5), size)) / exact - 1);
            Assert.True(error < last / 2.5, $"{error} after {last}");
            last = error;
        }
        Assert.InRange(last, 0, 0.001);
    }

    [Theory]
    [InlineData(0.1)]   // faces on the grid
    [InlineData(0.13)]  // faces between its nodes
    public void ABoxKeepsItsEdges(double size)
    {
        var mesh = Mesh(p => Call<double>("sd_box", p, 2d, 1.5, 1d), Bounds(-1.5, 1.5), size);
        Assert.Equal(3, Volume(mesh), 4);
        Assert.All(mesh.Vertices, v => Assert.Equal(0, Call<double>("sd_box", v, 2d, 1.5, 1d), 5));
        foreach (double x in new[] { -1d, 1 }) foreach (double y in new[] { -0.75, 0.75 }) foreach (double z in new[] { -0.5, 0.5 })
            Assert.Contains(mesh.Vertices, v => v.DistanceTo(new Point3d(x, y, z)) < 1e-5);
    }

    [Fact]
    public void ATurnedBoxAndADifferenceKeepTheirEdges()
    {
        var axis = VectorMath.Unit(new Vector3d(1, 2, 3));
        double Turned(Point3d p) => Call<double>("sd_box", new Point3d(VectorMath.Turn(p - Point3d.Origin, axis, 0.7)), 2d, 1.5, 1d);
        var turned = Mesh(Turned, Bounds(-1.5, 1.5), 0.08);
        Assert.Equal(3, Volume(turned), 4);
        // The edges of the mesh never cut across those of the box.
        for (int i = 0; i < turned.Faces.Length; i++)
        {
            Point3d a = turned.Vertices[turned.Faces[i]], b = turned.Vertices[turned.Faces[i % 4 == 3 ? i - 3 : i + 1]];
            Assert.Equal(0, Turned(a + (b - a) / 2), 3);
        }

        // A square hole through a plate has concave and convex edges.
        double Plate(Point3d p) => Math.Max(Call<double>("sd_box", p, 2d, 2d, 0.5), -Call<double>("sd_rectangle", p, 0.9, 0.7));
        Assert.Equal((4 - 0.63) * 0.5, Volume(Mesh(Plate, Bounds(-1.3, 1.3), 0.11)), 4);
    }

    [Fact]
    public void NormalsPointOutward()
    {
        var mesh = Mesh(p => Sphere(p, 1), Bounds(-1.2, 1.2), 0.1);
        for (int i = 0; i < mesh.Faces.Length; i += 4)
        {
            var corners = Enumerable.Range(i, 4).Select(k => mesh.Vertices[mesh.Faces[k]]).ToArray();
            var middle = (corners[0] - Point3d.Origin) + (corners[2] - Point3d.Origin);
            Assert.True(VectorMath.Unit(VectorMath.AreaVector(corners)) * VectorMath.Unit(middle) > 0.95);
        }
    }

    [Fact]
    public void TheBoundsCapTheShape()
    {
        // Nothing but caps: the bounds themselves, turned and moved.
        var plane = VectorMath.Frame(new Point3d(5, 6, 7), new Vector3d(1, 1, 2));
        Assert.Equal(27, Volume(Mesh(_ => -1, Bounds(plane, -1, 2), 0.25)), 6);
        // Half a sphere, and a quarter of it.
        var half = new Box(Plane.WorldXY, new Interval(-2, 2), new Interval(-2, 2), new Interval(0, 2));
        var mesh = Mesh(p => Sphere(p, 1), half, 0.05);
        Assert.InRange(Volume(mesh) / (2 * Math.PI / 3), 0.999, 1.001);
        Assert.Equal(0, mesh.Vertices.Min(v => v.Z));
        var quarter = Mesh(p => Sphere(p, 1), new Box(Plane.WorldXY, new Interval(0, 2), half.Y, half.Z), 0.05);
        Assert.InRange(Volume(quarter) / (Math.PI / 3), 0.999, 1.001);
        Assert.Null(Isosurface.Extract(p => Sphere(p, 1), Bounds(2, 3), 0.1, 0));
    }

    [Fact]
    public void ThreadsAndSlabsDoNotChangeTheMesh()
    {
        // More samples than one slab holds.
        static double Gyroid(Point3d p) => Math.Sin(p.X) * Math.Cos(p.Y) + Math.Sin(p.Y) * Math.Cos(p.Z) + Math.Sin(p.Z) * Math.Cos(p.X);
        int thread = Environment.CurrentManagedThreadId;
        bool alone = true;
        Func<Point3d, double> watched = p => { alone &= Environment.CurrentManagedThreadId == thread; return Gyroid(p); };
        var many = Mesh(Gyroid, Bounds(0, 12), 0.1);
        var one = Isosurface.Extract(watched, Bounds(0, 12), 0.1, 0, watched)!;
        Assert.True(alone);
        Assert.Equal(one.Vertices, many.Vertices);
        Assert.Equal(one.Faces, many.Faces);
    }

    [Fact]
    public void AnotherLevelAndAJumpWork()
    {
        Assert.Equal(4 * Math.PI / 3 * 1.5 * 1.5 * 1.5, Volume(Mesh(p => Sphere(p, 1), Bounds(-2, 2), 0.05, 0.5)), 1);
        // A condition has no slope. The surface still lies where it changes.
        var box = Mesh(p => Math.Abs(p.X) < 0.52 && Math.Abs(p.Y) < 0.52 && Math.Abs(p.Z) < 0.52 ? -1 : 1, Bounds(-1, 1), 0.1);
        Assert.InRange(Volume(box), 1.04 * 1.04 * 1.04 * 0.97, 1.04 * 1.04 * 1.04);
        // Undefined and infinite values are outside.
        Mesh(p => p.X > 0 ? double.NaN : p.Y > 0 ? double.PositiveInfinity : Sphere(p, 1), Bounds(-2, 2), 0.1);
    }

    [Theory]
    [InlineData(0.001)]
    [InlineData(1e-300)]
    public void TooManyCellsNameASizeThatFits(double size)
    {
        double[] lengths = [8, 6, 0.5];
        string message = Assert.Throws<ArgumentException>(() => FieldGrid.Divide(size, 1_000_000, lengths)).Message;
        double fits = double.Parse(message[(message.LastIndexOf(' ') + 1)..^1], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(FieldGrid.Divide(fits, 1_000_000, lengths).Aggregate(1d, (a, n) => a * n), 400_000, 1_000_000);
        Assert.Equal([80, 60, 5], FieldGrid.Divide(0.1, 1_000_000, lengths));
    }

    // Isolines ----------------------------------------------------------------------------------------------

    private static Rectangle3d Square(double low, double high) => new(Plane.WorldXY, new Interval(low, high), new Interval(low, high));
    private static double Circle(Point3d p, double radius) => Math.Sqrt(p.X * p.X + p.Y * p.Y) - radius;

    [Theory]
    [InlineData(0.1)]
    [InlineData(0.0937)]
    public void ACircleIsOneClosedLine(double size)
    {
        var line = Assert.Single(new Isolines(p => Circle(p, 1), Square(-2, 2), size).Draw(0));
        Assert.True(line.IsClosed);
        Assert.All(line.Points, p => Assert.Equal(0, Circle(p, 1), 6));
        Assert.Equal(2 * Math.PI, line.Length, 1);
        // The low side is on the left, so the line runs counterclockwise around it.
        Assert.True(VectorMath.AreaVector(line.Points).Z > 0);
    }

    [Fact]
    public void LinesEndAtTheBorder()
    {
        var lines = new Isolines(p => Math.Abs(p.X) - 0.53, Square(-1, 1), 0.1).Draw(0);
        Assert.Equal(2, lines.Length);
        Assert.All(lines, l => { Assert.False(l.IsClosed); Assert.Equal(2, l.Length, 9); });
        // Samples exactly on the level leave no points on top of each other.
        Assert.Equal(2, new Isolines(p => Math.Abs(p.X) - 0.5, Square(-1, 1), 0.1).Draw(0).Length);
        Assert.Empty(new Isolines(p => p.X + 9, Square(-1, 1), 0.1).Draw(0));
    }

    [Fact]
    public void EveryCrossingIsUsedOnce()
    {
        // Independent values reach both kinds of saddle. Each grid edge with a sign change holds one point.
        double Field(Point3d p) => new Rng((long)Math.Floor(p.X + 0.5) + 1000 * (long)Math.Floor(p.Y + 0.5)).Next() - 0.5;
        var lines = new Isolines(Field, Square(0, 60), 1).Draw(0);
        int crossed = 0;
        for (int y = 0; y <= 60; y++)
            for (int x = 0; x <= 60; x++)
            {
                bool here = Field(new(x, y, 0)) < 0;
                if (x < 60 && here != Field(new(x + 1, y, 0)) < 0) crossed++;
                if (y < 60 && here != Field(new(x, y + 1, 0)) < 0) crossed++;
            }
        Assert.Equal(crossed, lines.Sum(l => l.IsClosed ? l.Points.Length - 1 : l.Points.Length));
        var inside = new Interval(1e-9, 60 - 1e-9);
        foreach (var open in lines.Where(l => !l.IsClosed))
            Assert.All(new[] { open.Points[0], open.Points[^1] }, p => Assert.False(inside.T0 < p.X && p.X < inside.T1 && inside.T0 < p.Y && p.Y < inside.T1));
    }

    [Fact]
    public void ThreadsDoNotChangeTheLines()
    {
        Func<Point3d, double> field = p => Math.Sin(p.X * 3) * Math.Cos(p.Y * 2) + 0.2 * Math.Sin(p.X * p.Y);
        var many = new Isolines(field, Square(-5, 5), 0.03).Draw(0.1);
        var one = new Isolines(field, Square(-5, 5), 0.03, field).Draw(0.1);
        Assert.True(many.Length > 5);
        Assert.Equal(one.Select(l => l.Points), many.Select(l => l.Points));
    }

    // Flow --------------------------------------------------------------------------------------------------

    [Fact]
    public void AStreamlineAroundTheOriginStaysOnItsCircle()
    {
        var line = (PolyPath)Script.Compile("streamline(p -> vector(-p.y, p.x), point(2, 0), 0.1, 1000)").Run(library: GeometryIdiomTests.Library);
        Assert.Equal(1001, line.Points.Length);
        Assert.All(line.Points, p => Assert.Equal(2, p.DistanceTo(Point3d.Origin), 5));
        Assert.Equal(100, line.Length, 0);
    }
}
