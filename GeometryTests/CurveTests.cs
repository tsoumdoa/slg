using Rhino.Geometry;
using Xunit;

namespace Slg;

/// <summary>Curve algorithms against brute force and closed formulas.</summary>
public class CurveTests
{
    private static readonly Plane Tilted = VectorMath.Frame(new(3, -2, 5), new Vector3d(1, 2, 3), new Vector3d(-2, 1, 0.5));

    private static object Run(string source, params (string Name, object Value)[] inputs) =>
        Script.Compile(source).Run(inputs.ToDictionary(i => i.Name, i => i.Value), GeometryIdiomTests.Library);

    private static T Run<T>(string source, params (string, object)[] inputs) => Assert.IsAssignableFrom<T>(Run(source, inputs));

    private static Point3d[] Cloud(int count, int seed, double size = 10)
    {
        var random = new Rng(seed);
        return Enumerable.Range(0, count).Select(_ => new Point3d(random.Next() * size, random.Next() * size, random.Next() * size)).ToArray();
    }

    // A walk whose neighbors are close together, like a real polyline.
    private static PolyPath Walk(int count, int seed, bool flat = false)
    {
        var random = new Rng(seed);
        var points = new Point3d[count];
        for (int i = 1; i < count; i++)
            points[i] = points[i - 1] + new Vector3d(random.Next() - 0.4, random.Next() - 0.5, flat ? 0 : random.Next() - 0.5);
        return new(points);
    }

    public static TheoryData<string> Kinds() => ["line", "rectangle", "circle", "arc", "ellipse", "polyline", "bezier", "nurbs",
        "closed nurbs", "interpolated", "closed interpolated", "helix", "catenary", "elliptic arc", "rounded", "quintic"];

    private static CurvePath Make(string kind) => CurvePath.Of(kind switch
    {
        "line" => new Line(new Point3d(1, 2, 3), new Point3d(4, -1, 5)),
        "rectangle" => new Rectangle3d(Tilted, 4, 3),
        "circle" => new Circle(Tilted, 2),
        "arc" => OvalPath.Arc(Tilted, 2, 0.5, 4),
        "ellipse" => new Ellipse(Tilted, 5, 2),
        "polyline" => Walk(40, 3),
        "bezier" => Run("bezier(p)", ("p", Boxed(Cloud(6, 1)))),
        "nurbs" => Run("nurbs(p)", ("p", Boxed(Cloud(9, 2)))),
        "quintic" => Run("nurbs(p, 5)", ("p", Boxed(Cloud(12, 2)))),
        "closed nurbs" => Run("nurbs(p, 3, true)", ("p", Boxed(Cloud(9, 2)))),
        "interpolated" => Run("interpolate(p)", ("p", Boxed(Cloud(9, 4)))),
        "closed interpolated" => Run("interpolate(p, true)", ("p", Boxed(Cloud(9, 4)))),
        "helix" => Run("helix(p, 2, 1.5, 3.3)", ("p", Tilted)),
        "catenary" => Run("catenary(point(0, 1, 2), point(5, 3, 4), 11)"),
        "elliptic arc" => Run("ellipse(p, 5, 2) |> trim(0.1, 0.8)", ("p", Tilted)),
        _ => Run("rec(p, 6, 4) |> fillet(1)", ("p", Tilted))
    })!;

    private static object[] Boxed(Point3d[] points) => Array.ConvertAll(points, p => (object)p);

    private static void Near(Point3d expected, Point3d actual, double tolerance = 1e-9) => Assert.InRange(expected.DistanceTo(actual), 0, tolerance);

    // Chords of a very fine division, with their total length corrected for the sagitta by Richardson's method.
    private static double Measured(Func<double, Point3d> at)
    {
        double Chords(int count)
        {
            double sum = 0;
            for (int i = 0; i < count; i++) sum += at((double)i / count).DistanceTo(at((i + 1.0) / count));
            return sum;
        }
        double coarse = Chords(48_000), fine = Chords(96_000);
        return fine + (fine - coarse) / 3;
    }

    [Theory, MemberData(nameof(Kinds))]
    public void LengthAndDivisionsAgreeWithFineChords(string kind)
    {
        var curve = Make(kind);
        // Chords cut corners short.
        double length = Measured(curve.At), tolerance = kind is "rectangle" or "polyline" ? 1e-3 : 1e-7;
        Assert.InRange(curve.Length / length, 1 - tolerance, 1 + tolerance);
        foreach (double part in new[] { 0, 0.123, 0.5, 0.9, 1 })
        {
            double t = curve.AtLength(part * curve.Length);
            if (part is > 0 and < 1) Assert.InRange(Measured(s => curve.At(s * t)) / length, part - 10 * tolerance, part + 10 * tolerance);
            else Assert.Equal(part, t);
        }
    }

    [Theory, MemberData(nameof(Kinds))]
    public void DerivativesAgreeWithDifferences(string kind)
    {
        var curve = Make(kind);
        const double h = 1e-5;
        foreach (double t in new[] { 0.0371, 0.2913, 0.5127, 0.7739, 0.9681 })
        {
            curve.Derive(t, out var first, out var second);
            var slope = (curve.At(t + h) - curve.At(t - h)) / (2 * h);
            Assert.InRange((slope - first).Length, 0, 1e-5 * (1 + first.Length));
            curve.Derive(t + h, out var after, out _);
            curve.Derive(t - h, out var before, out _);
            Assert.InRange(((after - before) / (2 * h) - second).Length, 0, 1e-4 * (1 + second.Length));
        }
    }

    [Theory, MemberData(nameof(Kinds))]
    public void ClosestPointsAgreeWithSamples(string kind)
    {
        var curve = Make(kind);
        var samples = Enumerable.Range(0, 20_001).Select(i => curve.At(i / 20_000d)).ToArray();
        var box = new BoundingBox(samples);
        foreach (var p in Cloud(60, 11))
        {
            var point = box.Min + new Vector3d(p.X / 10 * box.Diagonal.X, p.Y / 10 * box.Diagonal.Y, p.Z / 10 * box.Diagonal.Z) * 1.5;
            double brute = samples.Min(s => s.DistanceTo(point)), found = curve.At(curve.Closest(point)).DistanceTo(point);
            Assert.InRange(found, 0, brute + 1e-9);
            Assert.InRange(found, brute - 1e-2, brute + 1e-9);
        }
    }

    [Theory, MemberData(nameof(Kinds))]
    public void BoundsAgreeWithSamples(string kind)
    {
        var curve = Make(kind);
        // Samples miss the corners of a polyline.
        double tolerance = kind == "polyline" ? 1e-2 : 1e-5;
        foreach (var plane in new[] { Plane.WorldXY, VectorMath.Frame(new(1, 1, 1), new Vector3d(1, -1, 2)) })
        {
            var samples = new Extents(plane);
            for (int i = 0; i <= 20_000; i++) samples.Add(curve.At(i / 20_000d));
            var box = curve.Bounds(plane);
            Assert.InRange(box.Min.DistanceTo(samples.Min), 0, tolerance);
            Assert.InRange(box.Max.DistanceTo(samples.Max), 0, tolerance);
            for (int i = 0; i < 3; i++) Assert.True(box.Min[i] <= samples.Min[i] + 1e-12 && box.Max[i] >= samples.Max[i] - 1e-12);
        }
    }

    [Fact]
    public void FunctionsThatDifferOnlyInSpeedShareOneSignature() =>
        Assert.Equal("point_at(curve: Curve, t) → Point", Assert.Single(Catalog.Current.ByName["point_at"].Signatures).Text);

    // Lines, circles and arcs have a short way that makes no curve first.
    [Fact]
    public void ShapesAnswerLikeTheirCurves()
    {
        object[] shapes = [new Line(new Point3d(1, 2, 3), new Point3d(4, -1, 5)), new Circle(Tilted, 2), OvalPath.Arc(Tilted, 2, 0.5, 4), OvalPath.Arc(Tilted, 2, 4, -1)];
        foreach (var shape in shapes)
        {
            var curve = CurvePath.Of(shape)!;
            foreach (double t in new[] { 0, 0.3, 0.75, 1 }) Near(curve.At(t), Run<Point3d>("point_at(c, t)", ("c", shape), ("t", t)));
            foreach (var p in Cloud(200, 5, 8)) Near(curve.At(curve.Closest(p)), Run<Point3d>("closest_point(c, p)", ("c", shape), ("p", p)));
            // The center of a circle is equally far from all of it.
            Near(curve.At(0), shape is Line line ? line.From : Run<Point3d>("closest_point(c, p)", ("c", shape), ("p", Tilted.Origin)));
        }
    }

    [Theory, MemberData(nameof(Kinds))]
    public void PartsAndReversedCurvesFollowTheOriginal(string kind)
    {
        var curve = Make(kind);
        var part = curve.Trim(0.2, 0.7);
        Near(curve.At(0.2), part.At(0));
        Near(curve.At(0.7), part.At(1));
        Assert.Equal(curve.Trim(0, 0.2).Length + part.Length + curve.Trim(0.7, 1).Length, curve.Length, 7);
        for (int i = 0; i <= 20; i++) Near(part.At(i / 20d), curve.At(curve.Closest(part.At(i / 20d))), 1e-7);
        var back = curve.Reversed();
        Assert.Equal(curve.Length, back.Length, 8);
        Assert.Equal(curve.IsClosed, back.IsClosed);
        for (int i = 0; i <= 10; i++) Near(curve.At(i / 10d), back.At(1 - i / 10d), 1e-8);
    }

    [Theory, MemberData(nameof(Kinds))]
    public void AFlattenedCurveStaysWithinItsTolerance(string kind)
    {
        var curve = Make(kind);
        var flat = curve.Flatten(0.01);
        Assert.Equal(curve.IsClosed && kind != "line", flat.IsClosed);
        for (int i = 0; i <= 2000; i++)
        {
            var p = curve.At(i / 2000d);
            Assert.InRange(flat.At(flat.Closest(p)).DistanceTo(p), 0, 0.0125);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(1000)]
    public void TheTreeFindsTheClosestSegment(int count)
    {
        // Points in random order make the boxes overlap, which must only cost time.
        foreach (var path in new[] { Walk(count, 5), new PolyPath(Cloud(count, 6)) })
            foreach (var point in Cloud(100, 7, 12))
            {
                double best = double.MaxValue;
                for (int i = 0; i < count - 1; i++)
                    best = Math.Min(best, SegmentTree.Distance(point, path.Points[i], path.Points[i + 1], out _));
                Assert.Equal(Math.Sqrt(best), path.At(path.Closest(point)).DistanceTo(point), 9);
            }
    }

    [Fact]
    public void PolylineIntersectionsAgreeWithEveryPair()
    {
        PolyPath a = Walk(400, 21, true), b = Walk(300, 22, true);
        var expected = new List<Point3d>();
        for (int i = 0; i < a.SegmentCount; i++)
            for (int j = 0; j < b.SegmentCount; j++)
            {
                Vector3d u = a.Points[i + 1] - a.Points[i], v = b.Points[j + 1] - b.Points[j], d = b.Points[j] - a.Points[i];
                double cross = u.X * v.Y - u.Y * v.X, s = (d.X * v.Y - d.Y * v.X) / cross, t = (d.X * u.Y - d.Y * u.X) / cross;
                if (s is >= 0 and <= 1 && t is >= 0 and <= 1) expected.Add(a.Points[i] + u * s);
            }
        var found = Crossings.Of(a, b, 1e-9);
        Assert.True(expected.Count > 20);
        Assert.Equal(expected.Count, found.Length);
        Assert.All(expected, p => Assert.Contains(found, q => q.DistanceTo(p) < 1e-8));
    }

    [Fact]
    public void RoundIntersectionsLieOnBothShapes()
    {
        var random = new Rng(8);
        int hits = 0;
        for (int i = 0; i < 300; i++)
        {
            double Draw() => random.Next() * 4 - 2;
            Plane plane = i % 3 == 0 ? Tilted : Plane.WorldXY, other = i % 2 == 0 ? plane : VectorMath.Frame(plane.Origin, new Vector3d(Draw(), Draw(), Draw()));
            other.Origin = plane.Origin + other.XAxis * Draw() + other.YAxis * Draw();
            CurvePath a = CurvePath.Of(OvalPath.Arc(plane, 1 + random.Next(), 0, 1 + 5 * random.Next()))!;
            CurvePath b = i % 4 < 2 ? CurvePath.Of(new Circle(other, 1 + random.Next()))!
                : new PolyPath([.. Enumerable.Range(0, 5).Select(_ => other.Origin + other.XAxis * Draw() + other.YAxis * Draw())]);
            var found = Crossings.Of(a, b, 1e-6);
            // A fine division of both curves changes sides or touches near every crossing.
            var fine = Crossings.Of(Flat(a), Flat(b), 1e-3);
            Assert.All(found, p =>
            {
                Assert.InRange(a.At(a.Closest(p)).DistanceTo(p), 0, 1e-9);
                Assert.InRange(b.At(b.Closest(p)).DistanceTo(p), 0, 2e-6);
            });
            if (i % 2 == 0) Assert.All(fine, p => Assert.Contains(found, q => q.DistanceTo(p) < 0.1));
            Assert.Equal(found.Length, Crossings.Of(b, a, 1e-6).Length);
            hits += found.Length;
        }
        Assert.InRange(hits, 100, 1000);

        static PolyPath Flat(CurvePath c) => new([.. Enumerable.Range(0, 2001).Select(i => c.At(i / 2000d)).Distinct()]);
    }

    [Fact]
    public void ACatenaryHangsAsItShould()
    {
        foreach (double length in new[] { 5.0000001, 5.001, 6, 12, 200, 20_000 })
        {
            var curve = CurvePath.Of(Run("catenary(origin, point(4, 0, 3), n)", ("n", length)))!;
            Assert.InRange(curve.Length / length, 1 - 1e-6, 1 + 1e-6);
            Near(Point3d.Origin, curve.At(0));
            Near(new(4, 0, 3), curve.At(1));
            if (length > 1000) continue;
            // In z = scale * cosh(x / scale), the height grows evenly with sqrt(1 + slope^2).
            double Steep(double t) { curve.Derive(t, out var d, out _); return Math.Sqrt(1 + d.Z * d.Z / (d.X * d.X)); }
            double Scale(double from, double to) => (curve.At(to).Z - curve.At(from).Z) / (Steep(to) - Steep(from));
            if (length > 5.01) Assert.InRange(Scale(0.5, 0.9) / Scale(0.1, 0.3), 1 - 1e-3, 1 + 1e-3);
        }
        Near(new(0, 0, -2), CurvePath.Of(Run("catenary(origin, point(0, 0, 1), 5)"))!.At(0.5));
    }

    [Fact]
    public void AHelixIsExactToTheNanometer()
    {
        var helix = CurvePath.Of(Run("helix(1000, 300, 2.5)"))!;
        Assert.Equal(2.5 * Math.Sqrt(Math.Pow(Math.Tau * 1000, 2) + 300 * 300), helix.Length, 3);
        for (int i = 0; i <= 1000; i++)
        {
            var p = helix.At(i / 1000d);
            Assert.InRange(double.Hypot(p.X, p.Y), 1000 - 1e-5, 1000 + 1e-5);
            Assert.Equal(750d * i / 1000, p.Z, 8);
            Assert.InRange(Math.IEEERemainder(Math.Atan2(p.Y, p.X) - p.Z / 300 * Math.Tau, Math.Tau), -1e-4, 1e-4);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInterpolatedCurvePassesItsPointsWithoutAJump(bool closed)
    {
        var points = Cloud(30, 9);
        var curve = CurvePath.Of(Run("interpolate(p, c)", ("p", Boxed(points)), ("c", closed)))!;
        Assert.Equal(closed, curve.IsClosed);
        Assert.All(points, p => Near(p, curve.At(curve.Closest(p)), 1e-8));
        double total = 0;
        for (int i = 1; i < points.Length + (closed ? 1 : 0); i++) total += points[i - 1].DistanceTo(points[i % points.Length]);
        double length = 0;
        for (int i = 0; i < points.Length - (closed ? 0 : 1); i++)
        {
            double t = length / total;
            length += points[i].DistanceTo(points[(i + 1) % points.Length]);
            Near(points[i], curve.At(t), 1e-8);
            if (i == 0 && !closed) continue;
            curve.Derive(t, out var first, out var second);
            curve.Derive((t + 1 - 1e-12) % 1, out var before, out var bend);
            Assert.InRange((first - before).Length, 0, 1e-4 * first.Length);
            Assert.InRange((second - bend).Length, 0, 1e-4 * (1 + second.Length));
        }
    }

    [Fact]
    public void InterpolatingACircleComesCloseToIt()
    {
        var curve = CurvePath.Of(Run("circle(10) |> divide(24) |> interpolate(true)"))!;
        for (int i = 0; i < 500; i++) Assert.Equal(10, curve.At(i / 500d).DistanceTo(Point3d.Origin), 3);
    }

    [Theory]
    [InlineData("circle(10)", 16, 3)]
    [InlineData("circle(10)", 16, 2)]
    [InlineData("circle(10)", 24, 7)]
    [InlineData("arc(10, 200deg)", 12, 3)]
    [InlineData("arc(10, 200deg)", 40, 9)]
    public void ARebuiltCurveKeepsItsShape(string source, int count, int degree)
    {
        var curve = CurvePath.Of(Run($"{source} |> rebuild({count}, {degree})"))!;
        Assert.Equal(count, Run<object[]>("c.vertices", ("c", curve)).Length);
        for (int i = 0; i <= 500; i++) Assert.InRange(curve.At(i / 500d).DistanceTo(Point3d.Origin), 9.97, 10.03);
    }

    [Fact]
    public void FramesTurnAsLittleAsPossible()
    {
        // Against its tangent, a helix turns by its torsion. Frames that do not spin turn back by that much.
        const int count = 40;
        var frames = Run<object[]>("helix(3, 2, 4) |> frames(40)").Cast<Plane>().ToArray();
        double rise = 2 / Math.Tau, torsion = rise / (9 + rise * rise), step = 4 * Math.Sqrt(Math.Pow(Math.Tau * 3, 2) + 4) / count;
        double Spin(Plane p)
        {
            var inward = new Vector3d(-p.Origin.X, -p.Origin.Y, 0) / 3;
            return Math.Atan2(inward * p.YAxis, inward * p.XAxis);
        }
        for (int i = 1; i <= count; i++)
        {
            double turn = Spin(frames[i]) - Spin(frames[0]) - i * step * torsion;
            Assert.InRange(Math.IEEERemainder(turn, Math.Tau), -1e-4, 1e-4);
        }
    }

    [Theory, MemberData(nameof(Kinds))]
    public void FramesAreSquareAndFollowTheCurve(string kind)
    {
        var curve = Make(kind);
        var frames = Run<object[]>("c |> frames(36)", ("c", curve.Value)).Cast<Plane>().ToArray();
        Assert.Equal(curve.IsClosed ? 36 : 37, frames.Length);
        foreach (var frame in frames)
        {
            Assert.Equal(1, frame.XAxis.Length, 9);
            Assert.Equal(1, frame.YAxis.Length, 9);
            Assert.Equal(1, Vector3d.CrossProduct(frame.XAxis, frame.YAxis) * frame.ZAxis, 9);
            Assert.InRange(curve.At(curve.Closest(frame.Origin)).DistanceTo(frame.Origin), 0, 1e-8);
        }
    }

    [Fact]
    public void AClosedCurveBringsItsFramesBackWithoutATwist()
    {
        var frames = Run<object[]>("interpolate(p, true) |> frames(400)", ("p", Boxed(Cloud(7, 31)))).Cast<Plane>().ToArray();
        double Step(int i)
        {
            Plane a = frames[i], b = frames[(i + 1) % frames.Length];
            return Math.Acos(Math.Min(1, a.YAxis * b.YAxis));
        }
        double most = Enumerable.Range(0, 399).Max(Step);
        Assert.InRange(Step(399), 0, most);
    }

    [Fact]
    public void RoundedCornersTouchTheirSides()
    {
        var outline = Run<JoinedPath>("polyline(p, true) |> fillet(0.5)", ("p", Boxed([new(0, 0, 0), new(6, 0, 0), new(6, 4, 0), new(3, 2, 0), new(0, 4, 0)])));
        var original = new PolyPath([new(0, 0, 0), new(6, 0, 0), new(6, 4, 0), new(3, 2, 0), new(0, 4, 0), new(0, 0, 0)]);
        Assert.True(outline.IsClosed);
        var parts = outline.Pieces();
        Assert.Equal(10, parts.Length);
        for (int i = 0; i < parts.Length; i++)
        {
            var next = parts[(i + 1) % parts.Length];
            Near(parts[i].At(1), next.At(0));
            Assert.Equal(1, parts[i].Tangent(1) * next.Tangent(0), 9);
            if (parts[i] is PolyPath) Near(parts[i].At(0.5), original.At(original.Closest(parts[i].At(0.5))));
            else Assert.Equal(0.5, Assert.IsType<OvalPath>(parts[i]).RadiusX, 12);
        }
    }

    [Fact]
    public void AShuffledPolylineJoinsAgain()
    {
        var path = Walk(500, 41);
        var random = new Rng(3);
        var lines = Enumerable.Range(0, path.SegmentCount).Select(i => random.Next() < 0.5
            ? new Line(path.Points[i], path.Points[i + 1]) : new Line(path.Points[i + 1], path.Points[i])).OrderBy(_ => random.Next()).ToArray();
        var joined = Assert.IsType<PolyPath>(Assert.Single(Run<object[]>("join_curves(l)", ("l", lines.Cast<object>().ToArray()))));
        Assert.Equal(path.Points.Length, joined.Points.Length);
        Assert.True(joined.Points.SequenceEqual(path.Points) || joined.Points.Reverse().SequenceEqual(path.Points));
    }

    [Fact]
    public void ASimplifiedPolylineStaysWithinItsTolerance()
    {
        var path = Walk(3000, 51);
        var simple = Run<PolyPath>("simplify_curve(p, 2)", ("p", path));
        Assert.True(simple.Points.Length < 1000);
        Assert.All(path.Points, p => Assert.InRange(simple.At(simple.Closest(p)).DistanceTo(p), 0, 2 + 1e-9));
        Assert.Subset(path.Points.ToHashSet(), simple.Points.ToHashSet());
    }

    [Fact]
    public void ATurtleGrowsAPlant()
    {
        string plant = "X";
        for (int i = 0; i < 5; i++) plant = plant.Replace("F", "FF").Replace("X", "F+[[X]-X]-F[-FX]+X");
        var strokes = Run<object[]>("turtle(t, 25deg, 1)", ("t", plant)).Cast<PolyPath>().ToArray();
        Assert.Equal(plant.Count(c => c == 'F'), strokes.Sum(s => s.SegmentCount));
        Assert.Equal(Point3d.Origin, strokes[0].Points[0]);
        // Every branch grows from a place that an earlier stroke has drawn.
        var drawn = new HashSet<(double, double)>();
        static (double, double) Key(Point3d p) => (Math.Round(p.X, 6), Math.Round(p.Y, 6));
        foreach (var stroke in strokes)
        {
            if (drawn.Count > 0) Assert.Contains(Key(stroke.Points[0]), drawn);
            foreach (var p in stroke.Points) drawn.Add(Key(p));
        }
    }

    [Fact]
    public void BoundsOfManyItemsNeedNoKernel()
    {
        var mesh = new PolyMesh([new(0, 0, 0), new(1, 0, 0), new(0, 1, 9)], [0, 1, 2, 2]);
        object[] items = [mesh, Walk(50, 1), new Circle(Tilted, 2), new Line(new Point3d(-30, 0, 0), Point3d.Origin), new Point3d(0, -40, 0), Make("nurbs")];
        var box = Run<Box>("bounds_all(items)", ("items", items));
        Assert.Equal(-30, box.X.T0);
        Assert.Equal(-40, box.Y.T0);
        Assert.InRange(box.Z.T1, 9, 20);
    }
}
