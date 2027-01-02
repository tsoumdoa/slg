using Rhino.Geometry;
using Xunit;

namespace Slg;

/// <summary>The formulas for boxes, spheres and cylinders, compared with sampling and with each other.</summary>
public class SolidMathTests
{
    // A tilted frame away from the origin finds mixed-up axes.
    private static readonly Plane Tilted = VectorMath.Frame(new Point3d(10, -5, 3), new Vector3d(1, 2, 0.5), new Vector3d(-1, 1, 1));
    private static readonly Box Crate = new(Tilted, new Interval(-1, 3), new Interval(0, 2), new Interval(1, 4));
    private static readonly Sphere Ball = new(Tilted, 2.5);
    private static readonly Cylinder Drum = new(new Circle(Tilted, 2), 3);

    public static TheoryData<string, double, double> Meshes()
    {
        var data = new TheoryData<string, double, double>();
        foreach (string shape in new[] { "box", "sphere", "cylinder" })
            foreach (double size in new[] { 0, 10, 1, 0.7, 0.3, 0.1 }) data.Add(shape, size, size is > 0 and < 0.2 ? 0.01 : 0.35);
        return data;
    }

    [Theory]
    [MemberData(nameof(Meshes))]
    public void AMeshIsClosedFacesOutwardAndKeepsItsSize(string shape, double size, double error)
    {
        double? given = size > 0 ? size : null;
        var (mesh, volume) = shape switch
        {
            "box" => (SolidMesh.Box(Crate, given), Crate.Volume),
            "sphere" => (SolidMesh.Sphere(Ball, given), 4 * Math.PI / 3 * 2.5 * 2.5 * 2.5),
            _ => (SolidMesh.Cylinder(Drum, given), Math.PI * 4 * 3)
        };
        // Every edge is used once in each direction, so the mesh is closed and consistently turned.
        var edges = new HashSet<(int, int)>();
        double longest = 0, enclosed = 0;
        for (int f = 0; f < mesh.Faces.Length; f += 4)
        {
            int[] corners = mesh.Faces[f + 2] == mesh.Faces[f + 3] ? mesh.Faces[f..(f + 3)] : mesh.Faces[f..(f + 4)];
            for (int i = 0; i < corners.Length; i++)
            {
                int a = corners[i], b = corners[(i + 1) % corners.Length];
                Assert.True(edges.Add((a, b)));
                longest = Math.Max(longest, mesh.Vertices[a].DistanceTo(mesh.Vertices[b]));
            }
            for (int i = 2; i < corners.Length; i++)
            {
                Vector3d p = mesh.Vertices[corners[0]] - Tilted.Origin, q = mesh.Vertices[corners[i - 1]] - Tilted.Origin, r = mesh.Vertices[corners[i]] - Tilted.Origin;
                enclosed += p * Vector3d.CrossProduct(q, r) / 6;
            }
        }
        Assert.All(edges, e => Assert.Contains((e.Item2, e.Item1), edges));
        Assert.Equal(2, mesh.Vertices.Length - edges.Count / 2 + mesh.FaceCount);
        Assert.Equal(mesh.Vertices.Length, mesh.Faces.Distinct().Count());
        if (given is double limit) Assert.True(longest <= limit * (1 + 1e-9), $"{longest} > {limit}");
        Assert.InRange(enclosed / volume, shape == "box" ? 1 - 1e-9 : 1 - error, 1 + 1e-9);
    }

    [Fact]
    public void ClosestPointsAndInsideTestsAgreeWithSampling()
    {
        var random = new Random(4);
        Check(SolidMesh.Box(Crate, 0.1), p => SolidMath.Closest(Crate, p), p => SolidMath.Contains(Crate, p, 0));
        Check(SolidMesh.Sphere(Ball, 0.1), p => SolidMath.Closest(Ball, p), p => SolidMath.Contains(Ball, p, 0));
        Check(SolidMesh.Cylinder(Drum, 0.1), p => SolidMath.Closest(Drum, p), p => SolidMath.Contains(Drum, p, 0));

        void Check(PolyMesh surface, Func<Point3d, Point3d> closest, Func<Point3d, bool> contains)
        {
            for (int n = 0; n < 300; n++)
            {
                var p = Tilted.Origin + new Vector3d(Next(), Next(), Next());
                var found = closest(p);
                double distance = p.DistanceTo(found), sampled = surface.Vertices.Min(v => v.DistanceTo(p));
                // No sample is nearer, and one lies about as near as the formula says.
                Assert.InRange(sampled - distance, -1e-9, 0.1);
                Assert.Equal(0, found.DistanceTo(closest(found)), 9);
                // A point is inside when its segment to the surface can be extended outward.
                if (distance < 1e-6) continue;
                Assert.Equal(contains(p), !contains(found + (found - p) * 1e-6) && contains(found - (found - p) * 1e-6));
            }
        }
        double Next() => random.NextDouble() * 12 - 6;
    }

    [Fact]
    public void BoxPartsFitTogether()
    {
        var corners = SolidMath.Corners(Crate);
        Assert.Equal(8, corners.Distinct().Count());
        foreach (var edge in SolidMath.Edges(Crate))
        {
            Assert.Contains(edge.From, corners);
            Assert.Contains(edge.To, corners);
        }
        Assert.Equal(4 * (4 + 2 + 3), SolidMath.Edges(Crate).Sum(e => e.Length), 9);
        var center = SolidMath.At(Crate, 1, 1, 2.5);
        foreach (var face in SolidMath.Faces(Crate)) Assert.True((face.Center - center) * face.Plane.ZAxis > 0);
        Assert.Equal(Crate.Area, SolidMath.Faces(Crate).Sum(f => f.Area), 9);
    }

    [Fact]
    public void AnInfiniteCylinderAsksForAHeight()
    {
        var endless = new Cylinder(new Circle(Plane.WorldXY, 2));
        foreach (string member in new[] { "area", "volume", "height", "center" })
            Assert.Contains("Give it a height", Assert.ThrowsAny<Exception>(() =>
                Script.Compile("tube." + member).Run(new Dictionary<string, object> { ["tube"] = endless }, GeometryIdiomTests.Library)).Message);
    }

    [Fact]
    public void ACallbackConvertsASolidOnce()
    {
        // The conversion is shared, so the kernel builds the Brep of a box once per evaluation.
        object box = Crate;
        using (ExpansionBudget.Enter())
        {
            var first = Derived.Of(box, typeof(Body), Body.From);
            Assert.NotNull(first);
            Assert.Same(first, Derived.Of(box, typeof(Body), Body.From));
        }
    }
}
