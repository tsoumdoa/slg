using Rhino.Geometry;
using Xunit;

namespace Slg;

/// <summary>A transformed shape must hold exactly the transformed points of the original.</summary>
public class TransformTests
{
    private static Vector3d Vector(ref Rng random, double size) => new(random.Next(-size, size), random.Next(-size, size), random.Next(-size, size));

    private static Plane Frame(ref Rng random) =>
        VectorMath.Frame(new Point3d(Vector(ref random, 10)), Vector(ref random, 1), Vector(ref random, 1));

    private static Transform Any(ref Rng random)
    {
        var t = Transform.Identity;
        var (x, y, z, o) = (Vector(ref random, 2), Vector(ref random, 2), Vector(ref random, 2), Vector(ref random, 20));
        (t.M00, t.M01, t.M02, t.M03) = (x.X, x.Y, x.Z, o.X);
        (t.M10, t.M11, t.M12, t.M13) = (y.X, y.Y, y.Z, o.Y);
        (t.M20, t.M21, t.M22, t.M23) = (z.X, z.Y, z.Z, o.Z);
        return t;
    }

    private static Transform Similar(ref Rng random)
    {
        var turn = TransformKit.Rotation(random.Next(-4, 4), new(new Point3d(Vector(ref random, 9)), VectorMath.Unit(Vector(ref random, 1))));
        var t = TransformKit.Scaling(new Point3d(Vector(ref random, 9)), random.Next(0.1, 4)).ToTransform() * turn.ToTransform();
        return random.Next() < 0.5 ? t : TransformKit.Mirroring(Frame(ref random)).ToTransform() * t;
    }

    private static Point3d On(Plane plane, double radiusX, double radiusY, double angle) =>
        plane.Origin + plane.XAxis * (radiusX * Math.Cos(angle)) + plane.YAxis * (radiusY * Math.Sin(angle));

    private static void Near(Point3d expected, Point3d actual) => Assert.True(expected.DistanceTo(actual) < 1e-7, $"{expected} and {actual}");

    // 0 on the ellipse and in its plane.
    private static double Off(Ellipse e, Point3d p)
    {
        var d = p - e.Plane.Origin;
        double x = d * e.Plane.XAxis / e.Radius1, y = d * e.Plane.YAxis / e.Radius2;
        return Math.Abs(x * x + y * y - 1) + Math.Abs(d * e.Plane.ZAxis);
    }

    private static void Square(Plane p)
    {
        Assert.Equal(1, p.XAxis.Length, 9);
        Assert.Equal(1, p.YAxis.Length, 9);
        Assert.Equal(0, (Vector3d.CrossProduct(p.XAxis, p.YAxis) - p.ZAxis).Length, 9);
    }

    [Fact]
    public void RoundShapesBecomeEllipsesUnderAnyTransform()
    {
        var random = new Rng(1);
        for (int n = 0; n < 500; n++)
        {
            var (plane, t) = (Frame(ref random), Any(ref random));
            double a = random.Next(0.1, 5), b = random.Next(0.1, 5);
            var oval = Assert.IsType<Ellipse>(new Affine(t).Of(new Ellipse(plane, a, b)));
            var round = Assert.IsType<Ellipse>(new Affine(t).Of(new Circle(plane, a)));
            Square(oval.Plane);
            Square(round.Plane);
            for (double angle = 0; angle < 6; angle += 0.7)
            {
                Assert.InRange(Off(oval, t * On(plane, a, b, angle)), 0, 1e-6);
                Assert.InRange(Off(round, t * On(plane, a, a, angle)), 0, 1e-6);
            }
        }
    }

    [Fact]
    public void ShapesKeepTheirTypeWhenOnlyTheSizeAndPlaceChange()
    {
        var random = new Rng(2);
        for (int n = 0; n < 500; n++)
        {
            var (plane, t) = (Frame(ref random), Similar(ref random));
            var affine = new Affine(t);
            var circle = Assert.IsType<Circle>(affine.Of(new Circle(plane, 2)));
            var arc = Assert.IsType<Arc>(affine.Of(new Arc { Plane = plane, Radius = 2, AngleDomain = new(0.5, 2) }));
            Near(t * On(plane, 2, 2, 1), On(circle.Plane, circle.Radius, circle.Radius, 1));
            Near(t * On(plane, 2, 2, 1), On(arc.Plane, arc.Radius, arc.Radius, 1));
            Assert.Equal(new Interval(0.5, 2), arc.AngleDomain);

            var rectangle = new Rectangle3d(plane, new Interval(-1, 3), new Interval(2, 5));
            var moved = Assert.IsType<Rectangle3d>(affine.Of(rectangle));
            for (int i = 0; i < 4; i++) Near(t * rectangle.Corner(i), moved.Corner(i));

            var box = new Box(plane, new Interval(-1, 3), new Interval(2, 5), new Interval(1, 2));
            var boxed = Assert.IsType<Box>(affine.Of(box));
            Assert.True(boxed.X.IsIncreasing && boxed.Y.IsIncreasing && boxed.Z.IsIncreasing);
            foreach (double x in new[] { -1d, 3 })
                foreach (double z in new[] { 1d, 2 })
                {
                    var p = t * plane.PointAt(x, 2, z);
                    Assert.Contains(Enumerable.Range(0, 8), i => p.DistanceTo(boxed.PointAt(i & 1, i >> 1 & 1, i >> 2)) < 1e-7);
                }

            var sphere = Assert.IsType<Sphere>(affine.Of(new Sphere(plane, 2)));
            Near(t * plane.Origin, sphere.Center);
            Assert.Equal((t * plane.Origin).DistanceTo(t * (plane.Origin + plane.ZAxis * 2)), sphere.Radius, 7);

            var cylinder = Assert.IsType<Cylinder>(affine.Of(new Cylinder(new Circle(plane, 2), 3)));
            var ends = new[] { cylinder.Height1, cylinder.Height2 }.Select(h => cylinder.BasePlane.Origin + cylinder.Axis * h).ToArray();
            Assert.Contains(ends, e => e.DistanceTo(t * plane.Origin) < 1e-7);
            Assert.Contains(ends, e => e.DistanceTo(t * plane.PointAt(0, 0, 3)) < 1e-7);
            Assert.True(cylinder.TotalHeight > 0);
        }
    }

    [Fact]
    public void AnUnevenScaleAlongTheAxesKeepsBoxesAndUprightCylinders()
    {
        var t = TransformKit.Scaling(Plane.WorldXY, 2, 3, 4);
        var box = Assert.IsType<Box>(t.Of(new Box(Plane.WorldXY, new(0, 1), new(0, 1), new(0, 1))));
        Assert.Equal((2, 3, 4), (box.X.Length, box.Y.Length, box.Z.Length));
        var tall = Assert.IsType<Cylinder>(TransformKit.Scaling(Plane.WorldXY, 2, 2, 5).Of(new Cylinder(new Circle(Plane.WorldXY, 1), 3)));
        Assert.Equal((2, 15), (tall.Radius, tall.TotalHeight));
    }

    [Fact]
    public void ASlantedRectangleBecomesItsFourCorners()
    {
        var random = new Rng(3);
        for (int n = 0; n < 200; n++)
        {
            var (plane, t) = (Frame(ref random), Any(ref random));
            var rectangle = new Rectangle3d(plane, 2, 3);
            var path = Assert.IsType<PolyPath>(new Affine(t).Of(rectangle));
            Assert.True(path.IsClosed);
            for (int i = 0; i < 4; i++) Near(t * rectangle.Corner(i), path.Points[i]);
        }
    }

    [Fact]
    public void TheInverseUndoesEveryTransform()
    {
        var random = new Rng(4);
        for (int n = 0; n < 500; n++)
        {
            var t = Any(ref random);
            var p = new Point3d(Vector(ref random, 50));
            var back = new Affine(t).Inverse().Of(t * p);
            // A nearly flat transform loses digits, so compare where it does not.
            if (Math.Abs(Vector3d.CrossProduct(new(t.M00, t.M10, t.M20), new(t.M01, t.M11, t.M21)) * new Vector3d(t.M02, t.M12, t.M22)) > 0.1) Near(p, back);
        }
        var flat = TransformKit.Projection(Frame(ref random), Vector(ref random, 1));
        Assert.Contains("no inverse", Assert.Throws<ArgumentException>(() => flat.Inverse()).Message);
    }

    [Fact]
    public void AProjectionLandsOnThePlaneAlongItsDirection()
    {
        var random = new Rng(5);
        for (int n = 0; n < 200; n++)
        {
            var (plane, direction, p) = (Frame(ref random), VectorMath.Unit(Vector(ref random, 1)), new Point3d(Vector(ref random, 9)));
            if (Math.Abs(plane.ZAxis * direction) < 0.05) continue;
            var q = TransformKit.Projection(plane, direction).Of(p);
            Assert.Equal(0, (q - plane.Origin) * plane.ZAxis, 7);
            Assert.Equal(0, Vector3d.CrossProduct(q - p, direction).Length, 7);
        }
    }

    private static double Volume(PolyMesh mesh)
    {
        double volume = 0;
        for (int i = 0; i < mesh.Faces.Length; i += 4)
            foreach (var (a, b, c) in new[] { (0, 1, 2), (0, 2, 3) })
                volume += new Vector3d(mesh.Vertices[mesh.Faces[i + a]]) * Vector3d.CrossProduct(
                    new(mesh.Vertices[mesh.Faces[i + b]]), new(mesh.Vertices[mesh.Faces[i + c]])) / 6;
        return volume;
    }

    [Fact]
    public void AMirroredMeshStillFacesOutward()
    {
        Point3d[] corners = [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0), new(0, 0, 1), new(1, 0, 1), new(1, 1, 1), new(0, 1, 1)];
        var mesh = new PolyMesh(corners, [0, 3, 2, 2, 0, 2, 1, 1, 4, 5, 6, 7, 0, 1, 5, 4, 1, 2, 6, 5, 2, 3, 7, 6, 3, 0, 4, 7]);
        Assert.Equal(1, Volume(mesh), 9);
        var mirrored = Assert.IsType<PolyMesh>(TransformKit.Mirroring(Plane.WorldYZ).Of(mesh));
        Assert.Equal(1, Volume(mirrored), 9);
        for (int i = 0; i < 8; i += 4) Assert.Equal(mirrored.Faces[i + 2], mirrored.Faces[i + 3]);
        // The original is untouched.
        Assert.Equal(new Point3d(1, 0, 0), mesh.Vertices[1]);
        Assert.Equal(1, Volume(mesh), 9);
    }

    [Fact]
    public void AFlattenedPathDropsCornersThatCoincide()
    {
        var path = new PolyPath([new(0, 0, 0), new(1, 0, 0), new(1, 0, 5), new(0, 0, 5), new(0, 0, 0)]);
        var flat = Assert.IsType<PolyPath>(TransformKit.Projection(Plane.WorldXY, Vector3d.ZAxis).Of(path));
        Assert.Equal([new(0, 0, 0), new(1, 0, 0), new(0, 0, 0)], flat.Points);
    }

    [Fact]
    public void ALongListGivesTheSamePointsAsOneAtATime()
    {
        var random = new Rng(6);
        var points = new object[50_000];
        for (int i = 0; i < points.Length; i++) points[i] = i % 3 == 0 ? Vector(ref random, 9) : new Point3d(Vector(ref random, 9));
        var inputs = new Dictionary<string, object> { ["p"] = points };
        object[] Run(string source) => (object[])Script.Compile(source).Run(inputs, GeometryIdiomTests.Library);
        foreach (string call in new[] { "rotate(p, 1, :X)", "scale(p, 1, 2, 3)", "mirror(p, world_yz)", "orient(p, world_yz)" })
            Assert.Equal(Run($"map(p, p -> {call})"), Run(call));
    }

    [Fact]
    public void PerspectiveIsRefused()
    {
        var t = Transform.Identity;
        t.M30 = 1;
        Assert.Contains("perspective", Assert.Throws<ArgumentException>(() => new Affine(t)).Message);
    }
}
