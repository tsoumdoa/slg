using Rhino.Geometry;
using Xunit;
using Xunit.Abstractions;

namespace Slg;

/// <summary>Random and deliberately awkward outlines, compared with the plain definition of every operation.</summary>
public class RegionTests(ITestOutputHelper output)
{
    private static readonly int Repeats = int.Parse(Environment.GetEnvironmentVariable("SLG_FUZZ") ?? "1");

    private sealed record Rule(string Name, Func<int, int, bool> Inside);
    private static readonly Rule[] Rules =
    [
        new("union", (a, b) => ((a | b) & 1) != 0),
        new("difference", (a, b) => (a & ~b & 1) != 0),
        new("intersection", (a, b) => (a & b & 1) != 0)
    ];

    public static TheoryData<string> Kinds() =>
        ["stars", "tangles", "grid", "rectangles", "shared", "nudged", "touching", "nested", "copies", "circles", "slanted"];

    [Theory]
    [MemberData(nameof(Kinds))]
    public void BooleansMatchTheirDefinition(string kind)
    {
        int rounds = 0;
        double worst = 0;
        for (int seed = 0; seed < 400 * Repeats; seed++)
        {
            var random = new Random(seed);
            // From a tenth of a millimeter to a hundred kilometers, and up to a thousand sizes from the origin.
            double scale = Math.Pow(10, random.Next(-4, 6));
            var away = seed % 3 == 0 ? new Point2d(scale * random.Next(-1000, 1000), scale * 777) : new Point2d(0, 0);
            var (a, b) = Pair(kind, random);
            a = Place(a, scale, away);
            b = Place(b, scale, away);
            double size = a.Concat(b).SelectMany(o => o).Max(p => Math.Max(Math.Abs(p.X - away.X), Math.Abs(p.Y - away.Y)));
            double near = 1e-5 * size;
            var areas = new double[3];
            for (int r = 0; r < Rules.Length; r++)
            {
                var arrangement = new Arrangement(a, b, [], 1e-5);
                var result = arrangement.Outlines(Rules[r].Inside);
                rounds = Math.Max(rounds, arrangement.Rounds);
                areas[r] = result.Sum(Signed);
                string where = $"{kind} {seed} {Rules[r].Name}";
                CheckOutlines(result, near, where);
                for (int i = 0; i < 60; i++)
                {
                    var p = new Point2d(away.X + size * (2.2 * random.NextDouble() - 1.1), away.Y + size * (2.2 * random.NextDouble() - 1.1));
                    if (Distance(a, p) < near || Distance(b, p) < near) continue;
                    bool expected = Rules[r].Inside(Crossings(a, p), Crossings(b, p));
                    Assert.True(expected == (Crossings(result, p) % 2 == 1), where);
                }
            }
            double total = Area(a) + Area(b), error = Math.Max(Math.Abs(areas[0] + areas[2] - total), Math.Abs(areas[1] + areas[2] - Area(a)));
            worst = Math.Max(worst, error / (size * size));
            Assert.True(error <= 1e-5 * size * size, $"{kind} {seed}: areas differ by {error / size / size}");
        }
        output.WriteLine($"{kind}: {rounds} passes, relative area error {worst:0.0e0}");
    }

    [Fact]
    public void AUnionOfManyCoversWhatAnyOfThemCovers()
    {
        for (int seed = 0; seed < 40 * Repeats; seed++)
        {
            var random = new Random(seed);
            var outlines = Enumerable.Range(0, 30).Select(_ => Pair(seed % 2 == 0 ? "tangles" : "rectangles", random).Item1[0]).ToArray();
            var union = Run("union", (object)Lift(outlines));
            CheckOutlines(union, 1e-5, $"{seed}");
            for (int i = 0; i < 200; i++)
            {
                var p = new Point2d(random.NextDouble() * 12 - 1, random.NextDouble() * 12 - 1);
                if (seed % 2 == 0) p = new(p.X / 6 - 0.8, p.Y / 6 - 0.8);
                if (Distance(outlines, p) < 1e-5) continue;
                Assert.Equal(outlines.Any(o => Crossings([o], p) % 2 == 1), Crossings(union, p) % 2 == 1);
            }
        }
    }

    [Fact]
    public void OffsetKeepsItsDistance()
    {
        for (int seed = 0; seed < 300 * Repeats; seed++)
        {
            var random = new Random(seed);
            var outline = Pair(seed % 3 == 0 ? "tangles" : seed % 3 == 1 ? "stars" : "shared", random).Item1;
            double distance = (random.NextDouble() - 0.5) * (seed % 4 == 0 ? 2 : 0.2);
            var results = new[] { "bevel", "round", "miter" }.ToDictionary(c => c, c => Run("offset", Lift(outline)[0], distance, c));
            foreach (var (corner, result) in results) CheckOutlines(result, 1e-5, $"{seed} {corner}");
            double near = 1e-5 + 1e-3 * Math.Abs(distance);
            for (int i = 0; i < 200; i++)
            {
                var p = new Point2d(random.NextDouble() * 5 - 2.5, random.NextDouble() * 5 - 2.5);
                double away = Distance(outline, p);
                bool inside = Crossings(outline, p) % 2 == 1;
                if (away < near || Math.Abs(away - Math.Abs(distance)) < near) continue;
                bool In(string corner) => Crossings(results[corner], p) % 2 == 1;
                string where = $"{seed} by {distance} at {p.X}, {p.Y}";
                Assert.True(In("round") == (distance > 0 ? inside || away < distance : inside && away > -distance), where);
                // A miter moves farther than round, and a bevel less far.
                if (Results(results.Values, p) < near) continue;
                Assert.True(distance > 0 ? (!In("bevel") || In("round")) && (!In("round") || In("miter"))
                    : (!In("miter") || In("round")) && (!In("round") || In("bevel")), where);
                if (away > 4 * Math.Abs(distance) + near) Assert.True(In("miter") == inside, where);
            }
        }
        static double Results(IEnumerable<Point2d[][]> results, Point2d p) => results.Min(r => Distance(r, p));
    }

    [Fact]
    public void ARegionGrowsAndShrinksAsAWhole()
    {
        for (int seed = 0; seed < 150 * Repeats; seed++)
        {
            var random = new Random(seed);
            string kind = new[] { "nested", "rectangles", "circles" }[seed % 3];
            var (first, second) = Pair(kind, random);
            var region = kind == "circles" ? [.. first, .. second] : first;
            double distance = (random.NextDouble() - 0.5) * (kind == "rectangles" ? 1.5 : 0.3), near = 1e-5 * 12 + 1e-3 * Math.Abs(distance);
            var clean = new Arrangement(region, [], [], 1e-5).Outlines((a, _) => (a & 1) != 0);
            var moved = Run("offset_region", Lift(region), distance, "round");
            CheckOutlines(moved, near, $"{seed}");
            Assert.InRange((double)Call("area", (object)Lift(region)) - clean.Sum(Signed), -1e-5, 1e-5);
            for (int i = 0; i < 200; i++)
            {
                var p = new Point2d(random.NextDouble() * 14 - 2, random.NextDouble() * 14 - 2);
                if (kind != "rectangles") p = new(p.X / 4 - 1, p.Y / 4 - 1);
                // Edges that two outlines share lie inside the area and do not count.
                double away = Distance(clean, p);
                bool inside = Crossings(region, p) % 2 == 1;
                if (away < near || Distance(region, p) < near || Math.Abs(away - Math.Abs(distance)) < near) continue;
                Assert.True((distance > 0 ? inside || away < distance : inside && away > -distance) == (Crossings(moved, p) % 2 == 1), $"{seed} {distance}");
            }
        }
    }

    [Fact]
    public void ACircleHasTheSameRegionFromBothSides()
    {
        var up = VectorMath.Frame(new Point3d(5, 6, 7), new Vector3d(1, 2, 3));
        var down = VectorMath.Of(up.Origin, up.YAxis, up.XAxis, -up.ZAxis);
        foreach (var plane in new[] { up, down })
        {
            var region = PlanarRegion.From(new Ellipse(plane, 3, 2))!;
            Assert.InRange(region.Area / (Math.PI * 6), 0.9998, 1);
            Assert.True(Outline.IsConvex(region.Corners));
            Assert.Equal(0, region.At(region.Center.X, region.Center.Y).DistanceTo(up.Origin), 9);
            Assert.Equal(0, region.At(region.Corners[0].X, region.Corners[0].Y).DistanceTo(plane.Origin + plane.XAxis * 3), 9);
            Assert.Equal(257, PlanarRegion.Divide(new Circle(plane, 1))!.Length);
        }
    }

    [Fact]
    public void LinesAcrossAConvexAreaCutItIntoTheRightNumberOfPieces()
    {
        for (int seed = 0; seed < 200 * Repeats; seed++)
        {
            var random = new Random(seed);
            var circle = Circle(0, 0, 1, 64);
            var lines = Enumerable.Range(0, random.Next(0, 12)).Select(_ =>
            {
                double a = random.NextDouble() * Math.Tau, b = a + 0.3 + random.NextDouble() * 5;
                return new[] { new Point2d(1.5 * Math.Cos(a), 1.5 * Math.Sin(a)), new Point2d(1.5 * Math.Cos(b), 1.5 * Math.Sin(b)) };
            }).ToArray();
            int expected = 1;
            for (int i = 0; i < lines.Length; i++)
            {
                var (p, q) = (lines[i][0], lines[i][1]);
                if (Distance([[p, q]], new(0, 0)) >= 0.99) { expected = -1; break; }
                expected++;
                for (int j = 0; j < i; j++)
                {
                    double s = Outline.Cross(p, q, lines[j][0]), t = Outline.Cross(p, q, lines[j][1]);
                    var hit = Middle(lines[j][0], lines[j][1], s / (s - t));
                    if (s > 0 != t > 0 && Outline.Distance(hit, new(0, 0)) < 0.99) expected++;
                    else if (s > 0 != t > 0 && Outline.Distance(hit, new(0, 0)) < 1.01) { expected = -1; i = lines.Length; break; }
                }
            }
            var pieces = Run("split_region", Lift([circle])[0], lines.Select(l => (object)new Line(At(l[0]), At(l[1]))).ToArray());
            CheckOutlines(pieces, 1e-5, $"{seed}");
            Assert.InRange(pieces.Sum(Signed) - Signed(circle), -1e-6, 1e-6);
            if (expected > 0) Assert.Equal(expected, pieces.Length);
        }
    }

    [Fact]
    public void EveryPlaceBelongsToOnePieceOfASplitRegion()
    {
        for (int seed = 0; seed < 200 * Repeats; seed++)
        {
            var random = new Random(seed);
            var (region, cuts) = Pair(seed % 2 == 0 ? "nested" : "grid", random);
            var cutters = Lift(cuts).Append(new PolyPath([new(-9, 0.1, 0), new(0.2, 0.3, 0), new(9, random.NextDouble(), 0)])).ToArray();
            var pieces = Run("split_region", Lift(region), cutters);
            CheckOutlines(pieces, 1e-5, $"{seed}");
            Assert.InRange(pieces.Sum(Signed) - Area(region), -1e-5, 1e-5);
            for (int i = 0; i < 100; i++)
            {
                var p = new Point2d(random.NextDouble() * 6 - 1, random.NextDouble() * 6 - 1);
                if (Distance(region, p) < 1e-4 || Distance(pieces, p) < 1e-4) continue;
                int around = pieces.Sum(o => Crossings([o], p) % 2 * Math.Sign(Signed(o)));
                Assert.Equal(Crossings(region, p) % 2, around);
            }
        }
    }

    [Fact]
    public void AClosedCutterLeavesAHoleAndAPiece()
    {
        var pieces = Run("split_region", Lift([[new(0, 0), new(9, 0), new(9, 9), new(0, 9)]])[0],
            (object)Lift([[new(3, 3), new(5, 3), new(5, 5), new(3, 5)]]));
        Assert.Equal([81, -4, 4], pieces.Select(Signed));
    }

    [Fact]
    public void TheIndexAgreesWithCountingEveryEdge()
    {
        foreach (string kind in new[] { "stars", "tangles", "rectangles", "nested", "circles" })
            for (int seed = 0; seed < 20 * Repeats; seed++)
            {
                var random = new Random(seed);
                var outlines = Pair(kind, random).Item1;
                var set = (OutlineSet)OutlineSet.From(Lift(outlines))!;
                for (int i = 0; i < 200; i++)
                {
                    var p = new Point2d(random.NextDouble() * 12 - 2, random.NextDouble() * 12 - 2);
                    if (i % 2 == 0) p = new(p.X / 5, p.Y / 5);
                    Assert.Equal(Distance(outlines, p) <= 0.01 || Crossings(outlines, p) % 2 == 1, set.Contains(new(p.X, p.Y, 7), 0.01));
                }
                Assert.All(outlines.SelectMany(o => o), p => Assert.True(set.Contains(At(p), 1e-9)));
            }
    }

    [Fact]
    public void AHullIsConvexAndHoldsEveryPoint()
    {
        for (int seed = 0; seed < 300 * Repeats; seed++)
        {
            var random = new Random(seed);
            int count = random.Next(3, 200);
            bool grid = seed % 2 == 0, tilted = seed % 3 == 0;
            var x = VectorMath.Unit(new(random.NextDouble(), 1, random.NextDouble() - 0.5));
            var y = VectorMath.Unit(Vector3d.CrossProduct(new(0.1, 0.2, 1), x));
            var points = Enumerable.Range(0, count).Select(_ =>
            {
                double u = grid ? random.Next(6) : random.NextDouble(), v = grid ? random.Next(6) : random.NextDouble();
                return tilted ? new Point3d(50, 60, 70) + x * u + y * v : new Point3d(u, v, 3);
            }).ToArray();
            if (count < 12 && grid) continue; // these can lie on one line
            var hull = (PolyPath)Call("convex_hull", (object)points.Cast<object>().ToArray());
            var set = (OutlineSet)OutlineSet.From(hull)!;
            Assert.All(points, p => Assert.True(set.Contains(p, 1e-7)));
            Assert.All(hull.Points, h => Assert.Contains(points, p => p.DistanceTo(h) < 1e-9));
            var corners = set.Outlines[0];
            for (int i = 0; i < corners.Length; i++)
                Assert.True(Outline.Cross(corners[i], corners[(i + 1) % corners.Length], corners[(i + 2) % corners.Length]) > 1e-12);

            // No turned box around the points is smaller.
            var fit = (Rectangle3d)Call("fit_rectangle", (object)points.Cast<object>().ToArray());
            var box = (OutlineSet)OutlineSet.From(fit)!;
            Assert.All(points, p => Assert.True(box.Contains(p, 1e-7)));
            double area = fit.Width * fit.Height, best = double.MaxValue;
            for (int i = 0; i < corners.Length; i++)
            {
                Point2d a = corners[i], b = corners[(i + 1) % corners.Length];
                double length = Outline.Distance(a, b), dx = (b.X - a.X) / length, dy = (b.Y - a.Y) / length;
                best = Math.Min(best, (corners.Max(c => c.X * dx + c.Y * dy) - corners.Min(c => c.X * dx + c.Y * dy))
                    * (corners.Max(c => c.Y * dx - c.X * dy) - corners.Min(c => c.Y * dx - c.X * dy)));
            }
            Assert.Equal(best, area, 7);
        }
    }

    [Fact]
    public void HatchLinesFillTheAreaWithLittleTravel()
    {
        for (int seed = 0; seed < 100 * Repeats; seed++)
        {
            var random = new Random(seed);
            var outlines = Pair(seed % 2 == 0 ? "stars" : "nested", random).Item1;
            outlines = Place(outlines, 1000, new(0, 0));
            double spacing = 10, angle = random.NextDouble() * 7;
            var lines = ((object[])Call("hatch", Lift(outlines), spacing, angle)).Cast<Line>().ToArray();
            Assert.InRange(lines.Sum(l => l.Length) * spacing / Area(outlines), 0.97, 1.03);
            foreach (var line in lines)
            {
                var middle = line.From + (line.To - line.From) * 0.5;
                Assert.Equal(1, Crossings(outlines, new(middle.X, middle.Y)) % 2);
                Assert.InRange(Distance(outlines, new(line.From.X, line.From.Y)), 0, 1e-6);
                Assert.InRange(Distance(outlines, new(line.To.X, line.To.Y)), 0, 1e-6);
            }
        }
        // Around a hole, one side comes first. Row by row the pen would cross the hole a hundred times.
        var ring = ((object[])Call("hatch", Lift([Circle(0, 0, 1000, 256), Circle(0, 0, 900, 256)]), 10d)).Cast<Line>().ToArray();
        double travel = ring.Zip(ring.Skip(1), (a, b) => a.To.DistanceTo(b.From)).Sum();
        Assert.InRange(travel, 1000, 12000);
    }

    [Fact]
    public void RegionsWorkInAnyPlane()
    {
        var tilted = VectorMath.Frame(new Point3d(100, -50, 20), new Vector3d(1, 2, 3));
        object Box(double x, double y, double w, double h) => new PolyPath(new[] { (x, y), (x + w, y), (x + w, y + h), (x, y + h), (x, y) }
            .Select(p => tilted.Origin + tilted.XAxis * p.Item1 + tilted.YAxis * p.Item2).ToArray());
        var joined = (object[])Call("union", Box(0, 0, 4, 2), Box(4, 0, 3, 2));
        var corners = Assert.IsType<PolyPath>(Assert.Single(joined)).Points;
        Assert.Equal(5, corners.Length);
        Assert.Equal(new double[] { 2, 2, 7, 7 }, corners.Zip(corners.Skip(1), (a, b) => Math.Round(a.DistanceTo(b), 9)).Order());
        Assert.Equal(1, (double)Call(".area", ((object[])Call("intersection", Box(0, 0, 4, 2), Box(3, 1, 4, 4)))[0]), 9);
    }

    [Fact]
    public void AFigureEightHasBothItsHalves()
    {
        var eight = new PolyPath([new(0, 0, 0), new(2, 2, 0), new(2, 0, 0), new(0, 2, 0), new(0, 0, 0)]);
        Assert.Equal(2, (double)Call(".area", eight), 9);
        Assert.Equal(0, new Point3d(1, 1, 0).DistanceTo((Point3d)Call(".center", eight)), 9);
        Assert.Equal(2, Run("union", (object)new object[] { eight }).Length);
    }

    private static object Call(string name, params object[] args)
    {
        var function = GeometryIdiomTests.Library[name];
        return function is Raw raw ? raw(args) : ((Native)function)(args);
    }

    private static Point2d[][] Run(string name, params object[] args) => ((object[])Call(name, args))
        .Select(o => ((PolyPath)o).Points[..^1].Select(p => new Point2d(p.X, p.Y)).ToArray()).ToArray();

    private static Point3d At(Point2d p) => new(p.X, p.Y, 0);
    private static object[] Lift(Point2d[][] outlines) =>
        outlines.Select(o => (object)new PolyPath([.. o.Select(At), At(o[0])])).ToArray();

    [Fact]
    public void TwoCloseCornersDoNotRemoveEachOther()
    {
        Point2d[] triangle = [new(3e-9, 2e-9), new(10, 5), new(0, 10), new(0, 0)];
        Assert.Equal(3, Outline.Simplify([.. triangle], 1e-8).Length);
        for (int k = 0; k < 4; k++) Assert.Equal(25 * 2, Signed(Outline.Simplify([.. triangle[k..], .. triangle[..k]], 1e-8)), 6);
    }

    private static double Area(Point2d[][] outlines) =>
        new Arrangement(outlines, [], [], 1e-5).Outlines((a, _) => (a & 1) != 0).Sum(Signed);

    // Simple outlines without flat corners, outer ones counterclockwise and followed by their holes.
    private static void CheckOutlines(Point2d[][] outlines, double near, string where)
    {
        for (int k = 0; k < outlines.Length; k++)
        {
            var o = outlines[k];
            Assert.True(o.Length >= 3, where);
            Assert.True(k > 0 || Signed(o) > 0, where);
            for (int i = 0; i < o.Length; i++)
            {
                Point2d a = o[i], b = o[(i + 1) % o.Length], c = o[(i + 2) % o.Length];
                Assert.True(a != b, where);
                // Doubling back or running straight on would leave no area at this corner.
                Assert.True(Math.Abs(Outline.Cross(a, b, c)) > 0, $"{where} flat corner {a.X:r},{a.Y:r} {b.X:r},{b.Y:r} {c.X:r},{c.Y:r} near {near}");
                for (int j = i + 2; j < o.Length; j++)
                {
                    if (i == 0 && j == o.Length - 1) continue;
                    Point2d p = o[j], q = o[(j + 1) % o.Length];
                    if (Math.Max(p.X, q.X) < Math.Min(a.X, b.X) || Math.Min(p.X, q.X) > Math.Max(a.X, b.X)
                        || Math.Max(p.Y, q.Y) < Math.Min(a.Y, b.Y) || Math.Min(p.Y, q.Y) > Math.Max(a.Y, b.Y)) continue;
                    double s = Side(a, b, p), t = Side(a, b, q), u = Side(p, q, a), v = Side(p, q, b);
                    bool deep = Math.Min(Math.Min(Math.Abs(s), Math.Abs(t)), Math.Min(Math.Abs(u), Math.Abs(v))) > near;
                    Assert.False(deep && s > 0 != t > 0 && u > 0 != v > 0, where + " crosses itself");
                }
            }
        }
        static double Side(Point2d a, Point2d b, Point2d p) => Outline.Cross(a, b, p) / Outline.Distance(a, b);
    }

    private static (Point2d[][], Point2d[][]) Pair(string kind, Random random)
    {
        double R() => random.NextDouble() * 2 - 1;
        Point2d[] Star(int n, double x, double y, double r) => Enumerable.Range(0, n).Select(i =>
        {
            double d = r * (0.3 + 0.7 * random.NextDouble()), angle = Math.Tau * (i + 0.8 * random.NextDouble()) / n;
            return new Point2d(x + d * Math.Cos(angle), y + d * Math.Sin(angle));
        }).ToArray();
        Point2d[] Tangle(int n) => Enumerable.Range(0, n).Select(_ => new Point2d(R(), R())).ToArray();
        Point2d[] Grid(int n, int cells)
        {
            while (true)
            {
                var points = Enumerable.Range(0, n).Select(_ => new Point2d(random.Next(cells), random.Next(cells))).ToArray();
                if (Enumerable.Range(0, n).All(i => points[i] != points[(i + 1) % n])
                    && Enumerable.Range(0, n).Any(i => Outline.Cross(points[0], points[1], points[i]) != 0)) return points;
            }
        }
        Point2d[] Rectangle(int cells)
        {
            int x = random.Next(cells), y = random.Next(cells), w = random.Next(1, cells), h = random.Next(1, cells);
            return [new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h)];
        }
        Point2d[][] Many(int most, Func<Point2d[]> make) => Enumerable.Range(0, random.Next(1, most + 1)).Select(_ => make()).ToArray();
        Point2d[] Nudge(Point2d[] o, double by) => Array.ConvertAll(o, p => new Point2d(p.X + by * R(), p.Y + by * R()));

        switch (kind)
        {
            case "stars": return ([Star(random.Next(3, 60), 0, 0, 1)], [Star(random.Next(3, 60), R() / 2, R() / 2, 1)]);
            case "tangles": return ([Tangle(random.Next(3, 14))], [Tangle(random.Next(3, 14))]);
            case "grid": return (Many(3, () => Grid(random.Next(3, 9), 5)), Many(3, () => Grid(random.Next(3, 9), 5)));
            case "rectangles": return (Many(6, () => Rectangle(6)), Many(6, () => Rectangle(6)));
            case "shared" or "nudged":
                // The neighbor runs along part of the first outline, exactly or with the noise of a sloppy snap.
                var a = Star(random.Next(4, 30), 0, 0, 1);
                int count = random.Next(2, a.Length);
                var b = a[..count].Concat([new(2 * a[count - 1].X, 2 * a[count - 1].Y), new(2 * a[0].X + 0.1, 2 * a[0].Y)]).ToArray();
                if (random.Next(2) == 0) b = b.SelectMany((p, i) => new[] { p, Middle(p, b[(i + 1) % b.Length], random.NextDouble()) }).ToArray();
                return ([a], [kind == "shared" ? b : Nudge(b, Math.Pow(10, random.Next(-15, -5)))]);
            case "touching":
                var t = Star(random.Next(3, 20), 0, 0, 1);
                var corner = random.Next(2) == 0 ? t[0] : Middle(t[0], t[1], random.NextDouble());
                return ([t], [[corner, new(corner.X + R(), corner.Y + R()), new(corner.X + R(), corner.Y + R())]]);
            case "nested": return ([Star(20, 0, 0, 1), Star(12, 0, 0, 0.25)], [Star(9, 0.1, 0, 0.3), Star(5, 0.1, 0, 0.08), Star(5, 3, 0, 0.5)]);
            case "copies":
                var s = Star(random.Next(3, 20), 0, 0, 1);
                return ([s], random.Next(3) switch { 0 => [s], 1 => [[.. s.Reverse()]], _ => [Nudge(s, 1e-9)] });
            case "circles": return ([Circle(0, 0, 1, 256)], random.Next(2) == 0 ? [Circle(R(), R(), 1, 256)] : [Circle(0, 0, 1, 255)]);
            default: // thin triangles that share long slanted lines
                double slope = R();
                Point2d On() { double x = R(); return new(x, slope * x + (random.Next(3) == 0 ? 1e-8 * R() : 0)); }
                return ([[On(), On(), new(R(), R())]], [[On(), On(), new(R(), R())], [On(), On(), new(R(), R())]]);
        }
    }

    private static Point2d Middle(Point2d a, Point2d b, double t) => new(a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y));
    private static Point2d[] Circle(double x, double y, double r, int n) => Enumerable.Range(0, n)
        .Select(i => new Point2d(x + r * Math.Cos(Math.Tau * i / n), y + r * Math.Sin(Math.Tau * i / n))).ToArray();
    private static Point2d[][] Place(Point2d[][] outlines, double scale, Point2d away) =>
        Array.ConvertAll(outlines, o => Array.ConvertAll(o, p => new Point2d(away.X + scale * p.X, away.Y + scale * p.Y)));
    private static double Signed(Point2d[] outline) => Outline.Moments(outline).Area;

    private static int Crossings(Point2d[][] outlines, Point2d p)
    {
        int count = 0;
        foreach (var o in outlines)
            for (int i = 0, j = o.Length - 1; i < o.Length; j = i++)
                if (o[i].Y > p.Y != o[j].Y > p.Y && p.X < (o[j].X - o[i].X) * (p.Y - o[i].Y) / (o[j].Y - o[i].Y) + o[i].X) count++;
        return count;
    }

    private static double Distance(Point2d[][] outlines, Point2d p)
    {
        double best = double.MaxValue;
        foreach (var o in outlines)
            for (int i = 0, j = o.Length - 1; i < o.Length; j = i++)
            {
                double dx = o[i].X - o[j].X, dy = o[i].Y - o[j].Y, squared = dx * dx + dy * dy;
                double t = squared == 0 ? 0 : Math.Clamp(((p.X - o[j].X) * dx + (p.Y - o[j].Y) * dy) / squared, 0, 1);
                best = Math.Min(best, Outline.Distance(p, Middle(o[j], o[i], t)));
            }
        return best;
    }
}
