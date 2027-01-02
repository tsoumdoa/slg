using Rhino.Geometry;
using Xunit;

namespace Slg;

/// <summary>The building blocks that several kits share.</summary>
public class SharedGeometryTests
{
    private static PolyPath Path(params double[] xyz)
    {
        var points = new Point3d[xyz.Length / 3 + 1];
        for (int i = 0; i < points.Length - 1; i++) points[i] = new(xyz[3 * i], xyz[3 * i + 1], xyz[3 * i + 2]);
        points[^1] = points[0];
        return new(points);
    }

    // Compiled callbacks and the editor choose an overload by these names alone.
    [Fact]
    public void AParameterNamesEveryTypeThatItTakes()
    {
        string[] shapes =
        [
            "1", "true", "\"text\"", "rgb(1, 2, 3)", "interval(0, 1)", "translation(:X)", "point(1, 2, 3)", "vector(1, 2, 3)", "world_xy",
            "line(origin, point(1, 0))", "circle(1)", "arc(1, 90deg)", "ellipse(1, 2)", "rec(1, 2)", "box(1, 2, 3)", "sphere(1)",
            "cylinder(1, 2)", "polygon(1, 5)"
        ];
        object[] samples = [.. shapes.Select(s => Script.Compile(s).Run(library: GeometryIdiomTests.Library)),
            new PolyMesh([new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)], [0, 1, 2, 2])];
        var types = Catalog.Current.Declared.Where(op => op.IsTyped).SelectMany(op => op.Typed).SelectMany(f => f.Parameters)
            .Select(p => Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType).Distinct()
            .Where(t => t != typeof(object) && t != typeof(Value) && t != typeof(Tree) && !typeof(Delegate).IsAssignableFrom(t)
                && !Conversions.NameOf(t).EndsWith("[]", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(types);
        foreach (var type in types)
            foreach (object sample in samples)
            {
                object? made;
                // Some need the kernel, and some refuse the sample itself.
                try { made = Reader.Of(type).Once(sample, true); }
                catch (Exception) { continue; }
                string given = Conversions.NameOf(sample.GetType());
                Assert.True(made == null || Conversions.Takes(type, given), $"{type.Name} ({Conversions.NameOf(type)}) takes a {given}.");
            }
    }

    [Fact]
    public void AnOutlineHasTheSameRegionInBothDirections()
    {
        var left = PlanarRegion.From(Path(1, 1, 5, 4, 1, 5, 4, 3, 5, 1, 3, 5))!;
        var right = PlanarRegion.From(Path(1, 3, 5, 4, 3, 5, 4, 1, 5, 1, 1, 5))!;
        foreach (var region in new[] { left, right })
        {
            Assert.Equal(6, region.Area, 9);
            Assert.Equal(Vector3d.ZAxis, region.Plane.ZAxis);
            Assert.Equal(new Point3d(2.5, 2, 5), region.At(region.Center.X, region.Center.Y));
            Assert.True(region.Contains(2, 2));
            Assert.False(region.Contains(0, 2));
            Assert.Equal(new Point2d(1, 1), region.Min);
            Assert.Equal(new Point2d(4, 3), region.Max);
        }
    }

    [Fact]
    public void ARegionWorksFarAwayAndInAnyPlane()
    {
        var region = PlanarRegion.From(Path(1e6, 0, 0, 1e6, 3, 0, 1e6, 3, 2, 1e6, 0, 2))!;
        Assert.Equal(6, region.Area, 6);
        Assert.Equal(Vector3d.XAxis, region.Plane.ZAxis);
        var center = region.At(region.Center.X, region.Center.Y);
        Assert.Equal(0, center.DistanceTo(new Point3d(1e6, 1.5, 1)), 6);
        Assert.Equal(5, region.Outline().Points.Length);
    }

    [Theory]
    [InlineData("open", "must be a closed curve")]
    [InlineData("bent", "must be planar")]
    [InlineData("flat", "has no area")]
    public void ABadOutlineSaysWhy(string kind, string message)
    {
        object outline = kind switch
        {
            "open" => new PolyPath([Point3d.Origin, new(1, 0, 0), new(1, 1, 0)]),
            "bent" => Path(0, 0, 0, 1, 0, 0, 1, 1, 0.1, 0, 1, 0),
            _ => Path(0, 0, 0, 1, 0, 0, 2, 0, 0)
        };
        Assert.Contains(message, Assert.Throws<ArgumentException>(() => PlanarRegion.From(outline)).Message);
    }

    [Fact]
    public void CurvedOutlinesAreDividedFinely()
    {
        var region = PlanarRegion.From(new Circle(Plane.WorldXY, 10))!;
        Assert.InRange(region.Area / (Math.PI * 100), 0.9998, 1);
    }

    private sealed record Cloud(int Count);

    [Fact]
    public void AnOperationCanKeepATreeForAWholeList()
    {
        int made = 0;
        Conversions.Register<Cloud>("Point[]", shared: true, from: v =>
        {
            if (v is not object[] items || !items.All(i => i is Point3d)) return null;
            made++;
            return new Cloud(items.Length);
        });
        var op = new Op("cloud_size", "", "", (Cloud points, double n) => points.Count + n);
        Assert.Equal("cloud_size(points: Point[], n) → Number", op.Signatures[0].Text);
        var library = new Dictionary<string, object>(GeometryIdiomTests.Library) { ["cloud_size"] = op.Bind(new Units(1000)) };
        object Run(string source) => Script.Compile(source).Run(library: library);

        // One list, asked three times.
        Assert.Equal(new object[] { 3d, 4d, 5d }, Run("ps = [origin, origin]\nmap([1, 2, 3], n -> cloud_size(ps, n))"));
        Assert.Equal(1, made);
        // Nothing is remembered for the next solve, and rows are matched around the list.
        Assert.Equal(new object[] { 1d, 2d }, Run("cloud_size([[origin], [origin, origin]], 0)"));
        Assert.Equal(3, made);
    }
}
