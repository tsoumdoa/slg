using Rhino.Geometry;
using Xunit;

namespace Slg;

public class VectorTests
{
    private static object Run(string source, params (string Name, object Value)[] inputs) => Script.Compile(source)
        .Run(inputs.ToDictionary(i => i.Name, i => i.Value), GeometryIdiomTests.Library);

    private static object[] Boxed(Point3d[] points) => Array.ConvertAll(points, p => (object)p);

    [Fact]
    public void RefractionFollowsSnell()
    {
        var random = new Rng(1);
        for (int n = 0; n < 200; n++)
        {
            double angle = random.Next(0, 1.5), ratio = random.Next(0.4, 1);
            var result = (Vector3d)Run("refract(v, :Z, n)", ("v", new Vector3d(Math.Sin(angle), 0, -Math.Cos(angle))), ("n", ratio));
            Assert.Equal(Math.Sin(angle) * ratio, result.X, 9);
            Assert.Equal(1, result.Length, 9);
            Assert.True(result.Z < 0);
        }
    }

    [Fact]
    public void SlerpTurnsEvenly()
    {
        var random = new Rng(2);
        for (int n = 0; n < 200; n++)
        {
            Vector3d a = new(random.Next(-1, 1), random.Next(-1, 1), random.Next(-1, 1)), b = new(random.Next(-1, 1), random.Next(-1, 1), random.Next(-1, 1));
            var steps = (object[])Run("slerp(a, b, [0, 0.25, 1])", ("a", a), ("b", b));
            double whole = (double)Run("angle(a, b)", ("a", a), ("b", b)), part = (double)Run("angle(a, b)", ("a", a), ("b", steps[1]));
            Assert.Equal(0, ((Vector3d)steps[0] - a).Length, 9);
            Assert.Equal(0, ((Vector3d)steps[2] - b).Length, 9);
            Assert.Equal(whole / 4, part, 7);
        }
    }

    [Fact]
    public void RandomVectorsFavorNoDirection()
    {
        var vectors = ((object[])Run("random_vectors(20000, 3)")).Cast<Vector3d>().ToArray();
        // The mean of each coordinate is 0 and the mean of its square 1/3.
        foreach (var axis in new[] { Vector3d.XAxis, Vector3d.YAxis, Vector3d.ZAxis, VectorMath.Unit(new(1, 2, 3)) })
        {
            Assert.InRange(vectors.Average(v => v * axis), -0.02, 0.02);
            Assert.InRange(vectors.Average(v => (v * axis) * (v * axis)), 0.32, 0.347);
        }
    }

    [Fact]
    public void JitterFillsItsSphere()
    {
        var points = Boxed(new Point3d[20000]);
        var distances = ((object[])Run("distance(origin, jitter(p, 2))", ("p", points))).Cast<double>().ToArray();
        Assert.InRange(distances.Max(), 1.99, 2);
        // Half of the radius holds an eighth of the volume.
        Assert.InRange(distances.Count(d => d < 1) / 20000d, 0.115, 0.135);
    }

    private static double PlaneError(Plane plane, Point3d[] points) => points.Sum(p => Math.Pow((p - plane.Origin) * plane.ZAxis, 2));
    private static double CircleError(Point3d center, double radius, Point3d[] points) => points.Sum(p => Math.Pow(p.DistanceTo(center) - radius, 2));
    private static double LineError(Line line, Point3d[] points) =>
        points.Sum(p => Vector3d.CrossProduct(p - line.From, VectorMath.Unit(line.Direction)).SquareLength);

    [Theory]
    [InlineData(0)]
    [InlineData(1e6)]
    public void NoNearbyPlaneLineOrCircleFitsBetter(double away)
    {
        var random = new Rng(7);
        for (int n = 0; n < 40; n++)
        {
            var frame = VectorMath.Frame(new(away, random.Next(-5, 5), 0), new(random.Next(-1, 1), random.Next(-1, 1), random.Next(-1, 1)));
            // A noisy arc of a third of a circle, where a simple algebraic fit is clearly too small.
            var arc = new Point3d[30];
            for (int i = 0; i < arc.Length; i++)
                arc[i] = frame.PointAt(5 * Math.Cos(i * 0.07) + random.Next(-0.2, 0.2), 5 * Math.Sin(i * 0.07) + random.Next(-0.2, 0.2));
            var circle = Fit.Circle(arc);
            Assert.InRange(circle.Radius, 4, 6.5);
            double best = CircleError(circle.Center, circle.Radius, arc);
            for (int i = 0; i < 4; i++)
            {
                var step = (i % 2 == 0 ? circle.Plane.XAxis : circle.Plane.YAxis) * (i < 2 ? 0.01 : -0.01);
                double radius = arc.Average(p => p.DistanceTo(circle.Center + step));
                Assert.True(CircleError(circle.Center + step, radius, arc) > best);
            }

            var cloud = new Point3d[50];
            for (int i = 0; i < cloud.Length; i++) cloud[i] = frame.PointAt(random.Next(-9, 9), random.Next(-3, 3), random.Next(-0.5, 0.5));
            var plane = Fit.Plane(cloud);
            var line = Fit.Line(cloud);
            for (int i = 0; i < 20; i++)
            {
                var tilt = new Vector3d(random.Next(-1, 1), random.Next(-1, 1), random.Next(-1, 1)) * 0.01;
                Assert.True(PlaneError(VectorMath.Frame(plane.Origin, plane.ZAxis + tilt), cloud) >= PlaneError(plane, cloud) * (1 - 1e-6));
                Assert.True(LineError(new Line(line.From, line.To + tilt), cloud) >= LineError(line, cloud) * (1 - 1e-6));
            }
        }
    }

    [Fact]
    public void AnExactCircleIsFoundExactly()
    {
        var frame = VectorMath.Frame(new(3, 4, 5), new(1, 2, 3));
        var points = Enumerable.Range(0, 5).Select(i => frame.PointAt(7 * Math.Cos(i * 0.2), 7 * Math.Sin(i * 0.2))).ToArray();
        var circle = Fit.Circle(points);
        Assert.Equal(7, circle.Radius, 9);
        Assert.Equal(0, circle.Center.DistanceTo(frame.Origin), 9);
    }

    [Fact]
    public void EachCoordinateBehavesLikeANumber()
    {
        var random = new Rng(8);
        foreach (string call in new[] { "abs(n)", "floor(n)", "ceil(n)", "round(n, 1)", "min(n, 2)", "max(2, n)", "clamp(n, -1, 2)", "lerp(n, n * 3, 0.3)" })
            for (int i = 0; i < 20; i++)
            {
                double[] n = [random.Next(-9, 9), random.Next(-9, 9), random.Next(-9, 9)];
                var expected = Array.ConvertAll(n, v => (double)Run(call, ("n", v)));
                Assert.Equal(new Point3d(expected[0], expected[1], expected[2]), Run(call, ("n", new Point3d(n[0], n[1], n[2]))));
                Assert.Equal(new Vector3d(expected[0], expected[1], expected[2]), Run(call, ("n", new Vector3d(n[0], n[1], n[2]))));
            }
    }

    [Theory]
    [InlineData("rotate(p, 1)", "Point")]
    [InlineData("rotate(f, 1, p)", "Plane")]
    [InlineData("rotate(p, 1, [p, p])", "List<Point>")]
    [InlineData("project(p, f)", "Point")]
    [InlineData("project(p, f) + :Z", "Point")]
    [InlineData("orient(v, f)", "Vector")]
    [InlineData("clamp(v, 0, v)", "Vector")]
    [InlineData("sum([p, p])", "Point")]
    [InlineData("average([v, v])", "Vector")]
    [InlineData("sum([1, 2])", "Number")]
    [InlineData("p == p", "Boolean")]
    [InlineData("fit_circle([p, p])", "Circle")]
    public void TheEditorKnowsTheResult(string source, string type)
    {
        Assert.NotEmpty(GeometryIdiomTests.Library);
        var types = new Dictionary<string, string> { ["p"] = "Point", ["v"] = "Vector", ["f"] = "Plane" };
        var hints = Editing.InferHints($"r = {source}; r", types, out _);
        Assert.Contains(hints, h => h.Name == "r" && h.Type == type);
    }

    [Fact]
    public void EveryFunctionIsDescribed()
    {
        Assert.NotEmpty(GeometryIdiomTests.Library);
        Assert.All(Catalog.Current.Declared.Where(op => op.Shows is { Length: > 1 } && op.IsTyped), op => Assert.True(op.Typed.Length == op.Shows!.Length, op.Name));
    }

    [Fact]
    public void TheEditorOffersTheFormThatTakesAValueAsItIs()
    {
        Assert.NotEmpty(GeometryIdiomTests.Library);
        string[] For(string value, string name) => Editing.Complete(value + " |> ").Where(s => s.StartsWith(name + "(", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["lerp(b: Vector, t) → Vector"], For(":X", "lerp"));
        Assert.DoesNotContain("move(distance) → Plane", For("origin", "move"));
        Assert.Contains("move(distance) → Plane", For("world_xy", "move"));
        // A point still works as the plane of a shape.
        Assert.Single(For("origin", "polygon"));
    }

    [Fact]
    public void TheEditorDoesNotPromiseACircleAfterAnUnevenScale()
    {
        Assert.Empty(Editing.InferOutputs("scale(circle(1), 1, 2, 1)"));
        Assert.Equal("Circle", Editing.InferOutputs("scale(circle(1), 2)")["R"]);
    }
}
