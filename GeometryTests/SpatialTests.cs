using Rhino.Geometry;
using Xunit;
using BigInteger = System.Numerics.BigInteger;

namespace Slg;

/// <summary>Spatial structures against brute force, on random points and on deliberately regular ones.</summary>
public class SpatialTests
{
    private static readonly Units Millimeters = new(1000);

    // Random points, a grid, a turned grid, a line, a circle and a few places that repeat.
    public static TheoryData<string> Kinds() => new("random", "grid", "fine grid", "turned", "line", "circle", "repeated", "far");

    private static Point3d[] Points(string kind, int count, int seed, bool flat = false)
    {
        var random = new Rng(seed);
        var points = new Point3d[count];
        int side = (int)Math.Ceiling(Math.Sqrt(count));
        var (sin, cos) = Math.SinCos(0.3 + seed);
        for (int i = 0; i < count; i++)
        {
            double x = i % side, y = i / side, z = flat ? 0 : random.Next(3);
            points[i] = kind switch
            {
                "random" => new(random.Next(0, 10), random.Next(0, 10), flat ? 0 : random.Next(0, 10)),
                "grid" => new(x, y, z),
                "fine grid" => new(x * 0.1, y * 0.1, z * 0.1),
                "turned" => new(x * cos - y * sin, x * sin + y * cos, z),
                "line" => new(i * 0.1, i * 0.3, 0),
                "circle" => new(Math.Cos(Math.Tau * i / count), Math.Sin(Math.Tau * i / count), 0),
                "repeated" => new(random.Next(4), random.Next(4), flat ? 0 : random.Next(2)),
                _ => new(1e6 + random.Next(20) * 0.1, 1e6 + random.Next(20) * 0.1, 0)
            };
        }
        // Lists do not arrive in order.
        for (int i = count - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (points[i], points[j]) = (points[j], points[i]);
        }
        return points;
    }

    private static double Square(Point3d a, Point3d b) => (b - a).X * (b - a).X + (b - a).Y * (b - a).Y + (b - a).Z * (b - a).Z;

    [Theory, MemberData(nameof(Kinds))]
    public void TheTreeAnswersLikeASearchThroughTheWholeList(string kind)
    {
        foreach (int count in new[] { 1, 2, 8, 9, 17, 200, 900 })
        {
            var points = Points(kind, count, count);
            var tree = new PointTree(points);
            var targets = points.Take(40).Concat(Points("random", 20, 5)).ToArray();
            foreach (var q in targets)
            {
                var sorted = Enumerable.Range(0, count).OrderBy(i => Square(q, points[i])).ThenBy(i => i).ToArray();
                Assert.Equal(sorted[0], tree.Nearest(q));
                foreach (int n in new[] { 1, 2, 7, count + 3 }) Assert.Equal(sorted.Take(n), tree.Nearest(q, n));
                var found = new List<int>();
                tree.Within(q, 1, found);
                Assert.Equal(sorted.Where(i => Square(q, points[i]) <= 1).Order(), found.Order());
            }
        }
    }

    [Fact]
    public void ALargeTreeIsBuiltInPartsThatFitTogether()
    {
        var points = Points("random", 30_000, 3);
        var tree = new PointTree(points);
        foreach (var q in Points("random", 30, 4))
            Assert.Equal(Enumerable.Range(0, points.Length).MinBy(i => Square(q, points[i])), tree.Nearest(q));
    }

    [Theory, MemberData(nameof(Kinds))]
    public void DistinctKeepsTheFirstOfEachGroup(string kind)
    {
        foreach (double tolerance in new[] { 0, 0.15, 1.2 })
        {
            var points = Points(kind, 300, 7);
            var kept = new List<Point3d>();
            foreach (var p in points) if (!kept.Exists(k => Square(k, p) <= tolerance * tolerance)) kept.Add(p);
            Assert.Equal(kept, new PointTree(points).Distinct(tolerance));
        }
    }

    [Fact]
    public void SignsAreExact()
    {
        var random = new Rng(1);
        var exact = new Exact();
        int zeros = 0;
        for (int round = 0; round < 20_000; round++)
        {
            // Points near a small grid, moved by next to nothing, so plain arithmetic mostly fails.
            var v = new double[8];
            for (int i = 0; i < 8; i++) v[i] = random.Next(5) * 0.25 + (round % 2) * (random.Next(5) - 2) * Math.ScaleB(1, -50);
            var b = Array.ConvertAll(v, x => new BigInteger(Math.ScaleB(x, 52)));
            var orient = (b[0] - b[4]) * (b[3] - b[5]) - (b[1] - b[5]) * (b[2] - b[4]);
            Assert.Equal(orient.Sign, Math.Sign(exact.Orient(v[0], v[1], v[2], v[3], v[4], v[5])));
            BigInteger ax = b[0] - b[6], ay = b[1] - b[7], bx = b[2] - b[6], by = b[3] - b[7], cx = b[4] - b[6], cy = b[5] - b[7];
            var circle = (ax * ax + ay * ay) * (bx * cy - cx * by) + (bx * bx + by * by) * (cx * ay - ax * cy) + (cx * cx + cy * cy) * (ax * by - bx * ay);
            Assert.Equal(circle.Sign, Math.Sign(exact.InCircle(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7])));
            if (circle.IsZero) zeros++;
        }
        Assert.InRange(zeros, 1000, 19_000);
    }

    [Theory, MemberData(nameof(Kinds))]
    public void DelaunayTrianglesAreEmptyAndFillTheHull(string kind)
    {
        var exact = new Exact();
        for (int seed = 0; seed < 12; seed++)
        {
            int count = 1 + seed * seed;
            var points = Array.ConvertAll(Points(kind, count, seed, true), p => new Point2d(p.X, p.Y));
            var mesh = new Triangulation(points);
            Assert.Equal(points.Select(p => Array.IndexOf(points, p)), mesh.Firsts);
            var corners = mesh.Triangles();
            var used = Enumerable.Range(0, count).Where(i => mesh.Firsts[i] == i).ToArray();
            double Side(int a, int b, int c) => exact.Orient(points[a].X, points[a].Y, points[b].X, points[b].Y, points[c].X, points[c].Y);
            bool line = used.Length < 3 || used.Skip(2).All(i => Side(used[0], used[1], i) == 0);
            Assert.Equal(!line, mesh.HasTriangles);
            var (starts, others) = mesh.Neighbors();
            if (line)
            {
                Assert.Empty(corners);
                Assert.Equal(2 * (used.Length - 1), others.Length);
                continue;
            }
            Assert.Equal(used, corners.Distinct().Order());
            var edges = new HashSet<(int, int)>();
            for (int t = 0; t < corners.Length; t += 3)
            {
                int a = corners[t], b = corners[t + 1], c = corners[t + 2];
                Assert.True(Side(a, b, c) > 0);
                Assert.True(edges.Add((a, b)) && edges.Add((b, c)) && edges.Add((c, a)));
                foreach (int i in used)
                    Assert.False(exact.InCircle(points[a].X, points[a].Y, points[b].X, points[b].Y, points[c].X, points[c].Y, points[i].X, points[i].Y) > 0);
            }
            // An edge without a partner is on the border. Nothing lies beyond it, and Euler's formula holds.
            var border = edges.Where(e => !edges.Contains((e.Item2, e.Item1))).ToArray();
            foreach (var (a, b) in border) Assert.True(used.All(i => Side(a, b, i) >= 0));
            Assert.Equal(2 * used.Length - 2 - border.Length, corners.Length / 3);
            var all = edges.Concat(edges.Select(e => (e.Item2, e.Item1))).ToHashSet();
            Assert.Equal(all.Order(), Enumerable.Range(0, count).SelectMany(i => others[starts[i]..starts[i + 1]].Select(j => (i, j))).Order());
        }
    }

    [Fact]
    public void RowsFarApartStayFast()
    {
        // Adding these in order would flip half of all edges for every point.
        var points = Enumerable.Range(0, 20_000).Select(i => new Point2d(i / 2, i % 2 * 10_000)).ToArray();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(3 * 19_998, new Triangulation(points).Triangles().Length);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 3);
    }

    private static PlanarRegion Region(params double[] xy)
    {
        var points = Enumerable.Range(0, xy.Length / 2).Select(i => new Point3d(xy[2 * i], xy[2 * i + 1], 0)).ToList();
        points.Add(points[0]);
        return PlanarRegion.Of(points.ToArray());
    }

    public static TheoryData<string> Outlines() => new("square", "circle", "corner", "star", "thin", "upright");

    private static PlanarRegion Outline(string kind) => kind switch
    {
        "square" => Region(0, 0, 10, 0, 10, 10, 0, 10),
        "circle" => PlanarRegion.From(new Circle(new Point3d(5, 5, 2), 5))!,
        "corner" => Region(0, 0, 10, 0, 10, 2, 2, 2, 2, 10, 0, 10),
        "star" => PlanarRegion.Of([.. Enumerable.Range(0, 21).Select(i => i % 20).Select(i => new Point3d(
            (i % 2 == 0 ? 6 : 2) * Math.Cos(i * Math.PI / 10), (i % 2 == 0 ? 6 : 2) * Math.Sin(i * Math.PI / 10), 0))]),
        "thin" => Region(0, 0, 100, 99, 100, 100, 0, 1),
        _ => PlanarRegion.From(new Circle(VectorMath.Frame(new Point3d(3, 4, 5), Vector3d.YAxis), 3))!
    };

    private static OutlineSet Set(params PlanarRegion[] outlines) => (OutlineSet)OutlineSet.From(outlines)!;

    private static double Area(IEnumerable<Point3d> closed) => VectorMath.AreaVector(closed.ToArray()).Length / 2;

    [Theory, MemberData(nameof(Outlines))]
    public void RowsAgreeWithTheRegion(string kind)
    {
        var region = Outline(kind);
        var rows = new RegionRows(Set(region));
        var random = new Rng(2);
        for (int i = 0; i < 3000; i++)
        {
            double x = random.Next(region.Min.X - 1, region.Max.X + 1), y = random.Next(region.Min.Y - 1, region.Max.Y + 1);
            if (i % 3 == 0) y = region.Corners[random.Next(region.Corners.Length)].Y;
            Assert.Equal(region.Contains(x, y), rows.Contains(x, y));
        }
    }

    [Theory, MemberData(nameof(Outlines))]
    public void VoronoiCellsHoldWhatIsClosest(string kind)
    {
        var region = Outline(kind);
        foreach (int count in new[] { 1, 2, 3, 30, 300 })
        {
            var points = Scattering.InOutlines(Set(region), count, count);
            var cells = Voronoi.Cells(points, region);
            Assert.Equal(count, cells.Length);
            Assert.All(cells, c => Assert.True(c.IsClosed));
            if (kind is not ("corner" or "star")) Assert.Equal(region.Area, cells.Sum(c => Area(c.Points)), 1e-6 * region.Area);
            var inside = cells.Select(c => PlanarRegion.Of(c.Points)).ToArray();
            foreach (var q in Scattering.InOutlines(Set(region), 200, 9))
            {
                var order = Enumerable.Range(0, count).OrderBy(i => Square(q, points[i])).ToArray();
                if (count > 1 && Square(q, points[order[1]]) - Square(q, points[order[0]]) < 1e-6) continue;
                for (int i = 0; i < count; i++)
                {
                    var at = inside[i].Coordinates(q);
                    bool holds = inside[i].Contains(at.X, at.Y);
                    // A dent can cut off a part, which then belongs to no cell.
                    if (i != order[0]) Assert.False(holds);
                    else if (kind is not ("corner" or "star")) Assert.True(holds);
                }
            }
        }
    }

    [Theory]
    [InlineData("corner")]
    [InlineData("star")]
    [InlineData("comb")]
    public void OfACellInPartsTheLargestStays(string kind)
    {
        var region = kind == "comb" ? Region([0, 0, .. Enumerable.Range(0, 5).SelectMany(i => new double[] { 10 - 2 * i, 0.5, 10 - 2 * i, 9 + 0.1 * i, 9 - 2 * i, 9 + 0.1 * i, 9 - 2 * i, 0.5 }), 0, 0.5])
            : Outline(kind);
        // Color a fine raster by the nearest point and measure the connected patches.
        const int size = 250;
        double step = Math.Max(region.Max.X - region.Min.X, region.Max.Y - region.Min.Y) / size;
        for (int seed = 0; seed < 4; seed++)
        {
            var points = Scattering.InOutlines(Set(region), 9, seed);
            var owner = new int[size, size];
            for (int x = 0; x < size; x++)
                for (int y = 0; y < size; y++)
                {
                    var p = new Point2d(region.Min.X + (x + 0.5) * step, region.Min.Y + (y + 0.5) * step);
                    owner[x, y] = region.Contains(p.X, p.Y) ? Enumerable.Range(0, 9).MinBy(i => Square(region.At(p.X, p.Y), points[i])) : -1;
                }
            var largest = new double[9];
            for (int x = 0; x < size; x++)
                for (int y = 0; y < size; y++)
                {
                    if (owner[x, y] is not (>= 0 and var own)) continue;
                    var open = new Stack<(int X, int Y)>([(x, y)]);
                    int patch = 0;
                    owner[x, y] = -1;
                    while (open.TryPop(out var at))
                    {
                        patch++;
                        foreach (var (i, j) in new[] { (at.X + 1, at.Y), (at.X - 1, at.Y), (at.X, at.Y + 1), (at.X, at.Y - 1) })
                            if (i is >= 0 and < size && j is >= 0 and < size && owner[i, j] == own) { owner[i, j] = -1; open.Push((i, j)); }
                    }
                    largest[own] = Math.Max(largest[own], patch * step * step);
                }
            var cells = Voronoi.Cells(points, region);
            for (int i = 0; i < 9; i++)
            {
                // No line of no width joins what the dents cut apart. The raster misses a neck thinner than its squares.
                double neck = Neck(cells[i].Points);
                Assert.True(neck > 1e-6);
                if (neck > 2 * step) Assert.Equal(largest[i], Area(cells[i].Points), 0.5 * step * cells[i].Length);
            }
        }
    }

    // The smallest distance from a corner to an edge that it is not part of.
    private static double Neck(Point3d[] closed)
    {
        double neck = double.PositiveInfinity;
        int count = closed.Length - 1;
        for (int i = 0; i < count; i++)
            for (int j = 0; j < count; j++)
            {
                if (i == j || i == (j + 1) % count) continue;
                var along = closed[j + 1] - closed[j];
                double t = Math.Clamp((closed[i] - closed[j]) * along / (along * along), 0, 1);
                neck = Math.Min(neck, closed[i].DistanceTo(closed[j] + along * t));
            }
        return neck;
    }

    [Fact]
    public void AnOutlineInsideAnotherIsAHole()
    {
        // A square with a round hole and a turned square that sticks out of it, so edges cross.
        PlanarRegion[] outlines = [Outline("square"), PlanarRegion.From(new Circle(new Point3d(3, 3, 0), 2))!, Region(8, 5, 11, 8, 8, 11, 5, 8)];
        bool Inside(double x, double y) => outlines.Count(o => o.Contains(x, y)) % 2 == 1;
        var area = new RegionRows(Set(outlines));
        var random = new Rng(5);
        int inside = 0;
        for (int i = 0; i < 40_000; i++)
        {
            double x = random.Next(-1, 12), y = random.Next(-1, 12);
            Assert.Equal(Inside(x, y), area.Contains(x, y));
            if (Inside(x, y)) inside++;
        }
        Assert.Equal(inside * 169 / 40_000d, area.Area, 2d);
        var points = Scattering.InOutlines(Set(outlines), 20_000, 1);
        Assert.All(points, p => Assert.True(Inside(p.X, p.Y)));
        // The tip outside the square is as densely covered as the rest.
        double tips = 2 * 1;
        Assert.Equal(tips / area.Area, points.Count(p => p.X > 10 || p.Y > 10) / 20_000d, 0.005);

        var apart = Scattering.PoissonDisc(Set(outlines), 0.5, 1);
        Assert.All(apart, p => Assert.True(Inside(p.X, p.Y)));
        var tree = new PointTree(apart);
        Assert.All(points, p => Assert.True(p.DistanceTo(apart[tree.Nearest(p)]) <= 0.5 + 1e-5));
        foreach (var c in Packing.FillWithCircles(Set(outlines), 100, 1))
            Assert.True(Inside(c.Center.X, c.Center.Y) && area.Clearance(new(c.Center.X, c.Center.Y)) >= c.Radius - 1e-9);
        var above = PlanarRegion.From(new Circle(new Point3d(3, 3, 1), 2))!;
        Assert.Contains("one plane", Assert.Throws<ArgumentException>(() => new RegionRows(Set(outlines[0], above))).Message);
        Assert.Contains("no area", Assert.Throws<ArgumentException>(() => new RegionRows(Set(outlines[0], Outline("square")))).Message);
    }

    [Fact]
    public void VoronoiCellsOfAGridAreSquares()
    {
        var grid = Enumerable.Range(0, 100).Select(i => new Point3d(i % 10 + 0.5, i / 10 + 0.5, 0)).ToArray();
        Assert.All(Voronoi.Cells(grid, Outline("square")), c =>
        {
            Assert.Equal(5, c.Points.Length);
            Assert.Equal(1, Area(c.Points), 9);
        });
        // Points on one line have no triangles, but they do have cells.
        var line = Enumerable.Range(0, 5).Select(i => new Point3d(2 * i + 1, 5, 0)).ToArray();
        Assert.All(Voronoi.Cells(line, Outline("square")), c => Assert.Equal(20, Area(c.Points), 9));
    }

    [Theory, MemberData(nameof(Outlines))]
    public void RelaxingEvensOutTheCells(string kind)
    {
        var region = Outline(kind);
        var points = Scattering.InOutlines(Set(region), 60, 1);
        double Spread(Point3d[] p) => Voronoi.Cells(p, region).Max(c => Area(c.Points)) / region.Area * p.Length;
        var relaxed = Voronoi.Relax(points, region, 30);
        Assert.True(Spread(relaxed) < 0.8 * Spread(points));
        Assert.Equal(points.Length, new PointTree(relaxed).Distinct(1e-6).Length);
    }

    [Theory, MemberData(nameof(Outlines))]
    public void ScatteredPointsAreInsideAndEvenlyLikely(string kind)
    {
        var region = Outline(kind);
        var points = Scattering.InOutlines(Set(region), 20_000, 4);
        Assert.Equal(points, Scattering.InOutlines(Set(region), 20_000, 4));
        Assert.NotEqual(points[0], Scattering.InOutlines(Set(region), 1, 5)[0]);
        // More points keep the first ones.
        Assert.Equal(points[..10], Scattering.InOutlines(Set(region), 10, 4));
        var flat = Array.ConvertAll(points, region.Coordinates);
        Assert.All(flat, p => Assert.True(region.Contains(p.X, p.Y)));
        // Compare the share of each tile with its area, which a fine raster measures.
        const int tiles = 4, raster = 100;
        double width = region.Max.X - region.Min.X, height = region.Max.Y - region.Min.Y;
        int Tile(double x, double y) => Math.Min(tiles - 1, (int)((x - region.Min.X) / width * tiles)) * tiles + Math.Min(tiles - 1, (int)((y - region.Min.Y) / height * tiles));
        double[] found = new double[tiles * tiles], expected = new double[tiles * tiles];
        foreach (var p in flat) found[Tile(p.X, p.Y)] += 1d / flat.Length;
        for (int i = 0; i < tiles * raster; i++)
            for (int j = 0; j < tiles * raster; j++)
            {
                double x = region.Min.X + (i + 0.5) / (tiles * raster) * width, y = region.Min.Y + (j + 0.5) / (tiles * raster) * height;
                if (region.Contains(x, y)) expected[Tile(x, y)] += width * height / (tiles * raster * tiles * raster) / region.Area;
            }
        for (int i = 0; i < found.Length; i++) Assert.Equal(expected[i], found[i], 0.015);
    }

    [Fact]
    public void BoxesAndMeshesAreFilledByVolumeAndArea()
    {
        var box = new Box(Plane.WorldXY, new Interval(0, 1), new Interval(-4, -2), new Interval(5, 6));
        Assert.All(Scattering.InBox(box, 500, 1), p => Assert.True(p.X is >= 0 and <= 1 && p.Y is >= -4 and <= -2 && p.Z is >= 5 and <= 6));
        // A quad of area 2, a triangle of area 1 and one without any.
        var mesh = new PolyMesh([new(0, 0, 0), new(2, 0, 0), new(2, 1, 0), new(0, 1, 0), new(0, 0, 5), new(2, 0, 5), new(0, 1, 5)],
            [0, 1, 2, 3, 0, 1, 1, 1, 4, 5, 6, 6]);
        var points = Scattering.OnMesh(mesh, 9000, 1);
        Assert.Equal(6000, points.Count(p => p.Z == 0), 300d);
        Assert.Equal(3000, points.Count(p => p.Z == 0 && p.X < 1), 300d);
        Assert.All(points, p => Assert.True(p.Z == 0 ? p.X is >= 0 and <= 2 && p.Y is >= 0 and <= 1 : p.Z == 5 && p.X / 2 + p.Y <= 1 + 1e-9));
    }

    [Theory, MemberData(nameof(Outlines))]
    public void PoissonPointsKeepTheirDistanceAndLeaveNoGaps(string kind)
    {
        var region = Outline(kind);
        foreach (double distance in new[] { 0.4, 1.5, 40 })
        {
            var points = Scattering.PoissonDisc(Set(region), distance, 3);
            Assert.NotEmpty(points);
            var tree = new PointTree(points);
            foreach (var p in points)
            {
                var at = region.Coordinates(p);
                Assert.Contains(new[] { -1e-9, 1e-9 }, e => region.Contains(at.X + e, at.Y) || region.Contains(at.X, at.Y + e));
                if (points.Length > 1) Assert.True(p.DistanceTo(points[tree.Nearest(p, 2)[1]]) >= distance * (1 - 1e-9));
            }
            foreach (var q in Scattering.InOutlines(Set(region), 20_000, 8))
                Assert.True(q.DistanceTo(points[tree.Nearest(q)]) <= distance * (1 + 1e-5));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(200)]
    public void ClustersAreWholeAndEachPointIsWithItsCenter(int count)
    {
        var points = Points("random", 400, 2);
        var groups = Scattering.Cluster(points, count, 1);
        Assert.Equal(count, groups.Length);
        Assert.Equal(points.OrderBy(p => p.X), groups.SelectMany(g => g).OrderBy(p => p.X));
        // Groups and their points follow the order of the list.
        Assert.All(groups, g => Assert.Equal(g.Select(p => Array.IndexOf(points, p)).Order(), g.Select(p => Array.IndexOf(points, p))));
        Assert.Equal(groups.Select(g => Array.IndexOf(points, g[0])).Order(), groups.Select(g => Array.IndexOf(points, g[0])));
        var centers = groups.Select(g => new Point3d(g.Average(p => p.X), g.Average(p => p.Y), g.Average(p => p.Z))).ToArray();
        for (int k = 0; k < count; k++)
            foreach (var p in groups[k]) Assert.True(Square(p, centers[k]) <= centers.Min(c => Square(p, c)) + 1e-9);
    }

    [Theory, MemberData(nameof(Outlines))]
    public void CirclesFillAnOutlineWithoutOverlap(string kind)
    {
        var region = Outline(kind);
        var rows = new RegionRows(Set(region));
        foreach (int count in new[] { 1, 30, 400 })
        {
            var circles = Packing.FillWithCircles(Set(region), count, 2);
            Assert.Equal(count, circles.Length);
            for (int i = 0; i < count; i++)
            {
                Assert.True(circles[i].Radius > 0);
                Assert.True(rows.Clearance(region.Coordinates(circles[i].Center)) >= circles[i].Radius - 1e-9);
                for (int j = 0; j < i; j++)
                    Assert.True(circles[i].Center.DistanceTo(circles[j].Center) >= circles[i].Radius + circles[j].Radius - 1e-9);
            }
            // The thin outline is hardly wider than two circles, which leaves much of it empty.
            if (count == 400) Assert.InRange(circles.Sum(c => Math.PI * c.Radius * c.Radius) / region.Area, kind == "thin" ? 0.5 : 0.6, 1);
        }
    }

    [Theory, MemberData(nameof(Kinds))]
    public void PushedCirclesNoLongerOverlap(string kind)
    {
        var random = new Rng(1);
        var radii = Enumerable.Range(0, 300).Select(_ => random.Next(0.2, 3)).ToArray();
        foreach (var centers in new[] { Points(kind, 300, 3), [Point3d.Origin] })
        {
            var circles = Packing.PushApart(centers, radii, Millimeters);
            Assert.Equal(radii, circles.Select(c => c.Radius));
            for (int i = 0; i < circles.Length; i++)
                for (int j = 0; j < i; j++)
                {
                    double x = circles[i].Center.X - circles[j].Center.X, y = circles[i].Center.Y - circles[j].Center.Y;
                    Assert.True(Math.Sqrt(x * x + y * y) >= radii[i] + radii[j] - 1e-9);
                }
        }
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(25, 0)]
    [InlineData(25, 1.5)]
    [InlineData(300, 0.5)]
    public void RectanglesOnAStripKeepTheirSizeAndGap(int count, double gap)
    {
        var random = new Rng(count);
        var rectangles = Enumerable.Range(0, count).Select(i => new Rectangle3d(VectorMath.Frame(new Point3d(i, i, i), Vector3d.XAxis), random.Next(1, 40), random.Next(1, 20))).ToArray();
        var placed = Packing.OnStrip(rectangles, 50, gap);
        Assert.Equal(count, placed.Length);
        double X(Rectangle3d r) => r.Plane.Origin.X; double Y(Rectangle3d r) => r.Plane.Origin.Y;
        for (int i = 0; i < count; i++)
        {
            Assert.Equal(new[] { rectangles[i].Width, rectangles[i].Height }.Order(), new[] { placed[i].Width, placed[i].Height }.Order());
            Assert.True(X(placed[i]) >= 0 && Y(placed[i]) >= 0 && X(placed[i]) + placed[i].Width <= 50 + 1e-6);
            for (int j = 0; j < i; j++)
                Assert.True(X(placed[i]) + placed[i].Width + gap <= X(placed[j]) + 1e-6 || X(placed[j]) + placed[j].Width + gap <= X(placed[i]) + 1e-6
                    || Y(placed[i]) + placed[i].Height + gap <= Y(placed[j]) + 1e-6 || Y(placed[j]) + placed[j].Height + gap <= Y(placed[i]) + 1e-6);
        }
        if (count < 2) return;
        double length = placed.Max(r => Y(r) + r.Height), least = rectangles.Sum(r => (r.Width + gap) * (r.Height + gap)) / (50 + gap) - gap;
        Assert.InRange(length, least - 1e-6, 1.12 * least);
    }

    [Theory, MemberData(nameof(Kinds))]
    public void TheShortestPathIsAsShortAsAnyOther(string kind)
    {
        for (int seed = 0; seed < 10; seed++)
        {
            var places = new PointTree(Points(kind, 25, seed)).Distinct(1e-3);
            int n = places.Length;
            var random = new Rng(seed);
            var lines = new List<object>();
            var best = new double[n, n];
            for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) best[i, j] = i == j ? 0 : double.PositiveInfinity;
            for (int k = 0; k < 2 * n; k++)
            {
                int i = random.Next(n), j = random.Next(n);
                if (i == j) continue;
                // Ends that only almost meet are still connected.
                var end = places[j] + new Vector3d(0, 0, k % 2 * 1e-4);
                lines.Add(k % 3 == 0 ? new PolyPath([places[i], new(places[i].X, places[i].Y, 50), end]) : new Line(places[i], end));
                double length = lines[^1] is Line l ? l.Length : ((PolyPath)lines[^1]).Length;
                best[i, j] = best[j, i] = Math.Min(best[i, j], length);
            }
            if (lines.Count == 0) continue;
            for (int k = 0; k < n; k++) for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) best[i, j] = Math.Min(best[i, j], best[i, k] + best[k, j]);
            var used = Enumerable.Range(0, n).Where(i => Enumerable.Range(0, n).Any(j => j != i && best[i, j] < double.PositiveInfinity)).ToArray();
            var network = Network.From(lines.ToArray())!;
            foreach (int i in used)
                foreach (int j in used)
                {
                    object path = network.ShortestPath(places[i], places[j], Millimeters);
                    if (i == j || double.IsPositiveInfinity(best[i, j])) { Assert.Empty(Assert.IsType<object[]>(path)); continue; }
                    var found = Assert.IsType<PolyPath>(path);
                    Assert.Equal(best[i, j], found.Length, 0.01);
                    Assert.True(found.Points[0].DistanceTo(places[i]) < 1e-3 && found.Points[^1].DistanceTo(places[j]) < 1e-3);
                }
        }
    }

    [Fact]
    public void AMeshPathFollowsEdgesAndCrossesSeams()
    {
        // Two quads side by side that do not share vertices, and a loose vertex right at the target.
        var mesh = new PolyMesh([new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0), new(1, 0, 0), new(3, 0, 0), new(3, 1, 0), new(1, 1, 0), new(3, 1, 1)],
            [0, 1, 2, 3, 4, 5, 6, 7]);
        var path = Assert.IsType<PolyPath>(Network.ShortestPath(mesh, Point3d.Origin, new(3, 1, 1), Millimeters));
        Assert.Equal(4, path.Length, 9);
        Assert.Equal(new Point3d(3, 1, 0), path.Points[^1]);
    }

    [Theory, MemberData(nameof(Kinds))]
    public void TheSpanningTreeIsAsShortAsPrims(string kind)
    {
        foreach (int count in new[] { 0, 1, 2, 30, 400 })
        {
            var points = Points(kind, count, 11);
            var lines = Network.SpanningTree(new PointTree(points));
            var distinct = points.Distinct().ToArray();
            Assert.Equal(Math.Max(0, distinct.Length - 1), lines.Length);
            if (distinct.Length < 2) continue;
            // Prim's algorithm grows one tree from the first point.
            var away = distinct.Select(p => p.DistanceTo(distinct[0])).ToArray();
            var joined = new bool[distinct.Length];
            joined[0] = true;
            double total = 0;
            for (int step = 1; step < distinct.Length; step++)
            {
                int next = Enumerable.Range(0, distinct.Length).Where(i => !joined[i]).MinBy(i => away[i]);
                total += away[next];
                joined[next] = true;
                for (int i = 0; i < distinct.Length; i++) away[i] = Math.Min(away[i], distinct[i].DistanceTo(distinct[next]));
            }
            Assert.Equal(total, lines.Sum(l => l.Length), 1e-6);
            // As many lines as needed and all points reached means there is no loop.
            var groups = distinct.Select((p, i) => (p, i)).ToDictionary(t => t.p, t => t.i);
            var root = Enumerable.Range(0, distinct.Length).ToArray();
            int Root(int i) { while (root[i] != i) i = root[i]; return i; }
            foreach (var l in lines) root[Root(groups[l.From])] = Root(groups[l.To]);
            Assert.Single(Enumerable.Range(0, distinct.Length).Select(Root).Distinct());
        }
    }

    [Theory]
    [InlineData("closest_point(ps, qs)")]
    [InlineData("nearest_indices(ps, tree(chunk(qs, 2)), 2)")]
    public void ManyTargetsShareOneTree(string code)
    {
        // Looking through the whole list again for every target takes several seconds.
        object[] Boxed(int count, int seed) => Points("random", count, seed).Select(p => (object)p).ToArray();
        var inputs = new Dictionary<string, object> { ["ps"] = Boxed(100_000, 1), ["qs"] = Boxed(20_000, 2) };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Script.Compile(code).Run(inputs, GeometryIdiomTests.Library);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 3);
    }

    [Fact]
    public void ProximityDrawsEveryPairOnce()
    {
        foreach (string kind in new[] { "random", "grid", "repeated" })
        {
            var script = Script.Compile("proximity(ps, 3)");
            var points = Points(kind, 150, 6);
            var distinct = points.Distinct().ToArray();
            var expected = new HashSet<(Point3d, Point3d)>();
            for (int i = 0; i < distinct.Length; i++)
                foreach (int j in Enumerable.Range(0, distinct.Length).Where(j => j != i).OrderBy(j => Square(distinct[i], distinct[j])).ThenBy(j => j).Take(3))
                    expected.Add((distinct[Math.Min(i, j)], distinct[Math.Max(i, j)]));
            var inputs = new Dictionary<string, object> { ["ps"] = points.Select(p => (object)p).ToArray() };
            var lines = ((object[])script.Run(inputs, GeometryIdiomTests.Library)).Cast<Line>().ToArray();
            Assert.Equal(expected.Count, lines.Length);
            Assert.All(lines, l => Assert.True(expected.Contains((l.From, l.To)) || expected.Contains((l.To, l.From))));
        }
    }
}
