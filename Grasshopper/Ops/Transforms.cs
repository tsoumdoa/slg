using Rhino.Geometry;

namespace Slg;

/// <summary>Geometry or a vector. A transform turns the direction of a vector and ignores its position.</summary>
internal readonly record struct Movable(object Value);

/// <summary>What a rotation turns around: the vertical axis through a point, the normal of a plane, a line, or a
/// direction through the world origin.</summary>
internal readonly record struct Pivot(Point3d Origin, Vector3d Axis)
{
    internal const string Types = "Point|Plane|Line|Vector";

    internal static object? From(object value) => value switch
    {
        Point3d p => new Pivot(p, Vector3d.ZAxis),
        Plane p => new Pivot(p.Origin, p.ZAxis),
        Line l => new Pivot(l.From, VectorMath.Unit(l.Direction)),
        Vector3d v => new Pivot(Point3d.Origin, VectorMath.Unit(v)),
        _ => null
    };
}

/// <summary>Moving, turning, scaling, mirroring and flattening. Each one makes an
/// <see cref="Affine"/>, which applies to any shape.</summary>
internal static class TransformKit
{
    private const string General = "same or general type";

    private static string[] Turned => Each($"(geometry: Geometry, angle, [around: {Pivot.Types}]) → Geometry",
        vector: $"(vector: Vector, angle, [around: {Pivot.Types}]) → Vector");
    private static string[] Stretched => Each("(geometry: Geometry, x, y, z, [base: Plane]) → " + General, point: "(point: Point, x, y, z, [base: Plane]) → Point");
    private static string[] Flattened => Each("(geometry: Geometry, plane: Plane, [direction: Vector]) → " + General,
        "(point: Point, plane: Plane, [direction: Vector]) → Point", "(vector: Vector, plane: Plane, [direction: Vector]) → Vector");

    internal static readonly Op[] All =
    [
        // Every form of an operation is declared with its own example.
        new("move", "Move by a vector, along an axis, or by x, y and z. A plane with only a distance moves along its normal.",
            "move(origin, :Z * 2m)", On((Vector3d offset) => Translation(offset), (point, offset) => point + offset))
            { Shows = Each("(geometry: Geometry, offset: Vector) → Geometry") },
        new("move", "Move along an axis.", "move(origin, :Z, 2m)", On((Vector3d axis, double distance) => Translation(VectorMath.Unit(axis) * distance),
            (point, axis, distance) => point + VectorMath.Unit(axis) * distance))
            { Shows = Each("(geometry: Geometry, axis: Vector, distance) → Geometry") },
        new("move", "Move by x, y and z.", "move(origin, 0, 0, 2m)", On((double dx, double dy, double dz) => Translation(new(dx, dy, dz)),
            (point, dx, dy, dz) => new(point.X + dx, point.Y + dy, point.Z + dz)))
            { Shows = Each("(geometry: Geometry, dx, dy, dz) → Geometry") },
        new("move", "Move a plane along its normal.", "move(world_yz, 40mm)", (Shape geometry, double distance) => AlongNormal(geometry.Value, distance))
            { Shows = ["(plane: Plane, distance) → Plane"] },

        new("rotate", "Turn around the vertical axis through a point, the normal of a plane, a line, or a direction through " +
            "the world origin. Without one, geometry turns around the world z axis and a plane around its own normal.",
            "rotate(point(2m, 0), 30deg)",
            [
                .. On((double angle) => Rotation(angle)), .. On((double angle, Pivot around) => Rotation(angle, around)),
                (Plane plane, double angle) => Turn(plane, angle),
                (Plane plane, double angle, Vector3d axis) => Turn(plane, angle, axis)
            ])
            {
                Shows = [.. Turned, .. Turned, "(plane: Plane, angle, [axis: Vector]) → Plane", "(plane: Plane, angle, [axis: Vector]) → Plane"]
            },
        new("scale", "Scale from a point, or differently along the axes of a plane. Without one, scale from the world origin.",
            "scale(point(2m, 1m), 2)",
            [.. On((double factor) => Scaling(Point3d.Origin, factor)), .. On((double factor, Point3d center) => Scaling(center, factor))])
            {
                Shows = [.. Each("(geometry: Geometry, factor, [center: Point]) → Geometry"), .. Each("(geometry: Geometry, factor, [center: Point]) → Geometry")]
            },
        new("scale", "Scale differently along the axes of a plane.", "scale(point(2m, 1m), 2, 1, 1)",
            [
                .. On((double x, double y, double z) => Scaling(Plane.WorldXY, x, y, z)),
                .. On((double x, double y, double z, Plane plane) => Scaling(plane, x, y, z))
            ])
            { Shows = [.. Stretched, .. Stretched] },

        new("mirror", "Mirror to the other side of a plane.", "mirror(point(2m, 1m), world_yz)", On((Plane plane) => Mirroring(plane)))
            { Shows = Each("(geometry: Geometry, plane: Plane) → Geometry", vector: "(vector: Vector, plane: Plane) → Vector") },

        new("orient", "Move and turn from one plane to another. With one plane, start from world XY.",
            "orient(circle(1m), world_yz)", On((Plane to) => Orientation(Plane.WorldXY, to)))
            { Shows = Each("(geometry: Geometry, to: Plane) → Geometry", vector: "(vector: Vector, to: Plane) → Vector") },
        new("orient", "Move and turn from one plane to another.", "orient(circle(1m), world_xy, world_yz)",
            On((Plane from, Plane to) => Orientation(from, to)))
            { Shows = Each("(geometry: Geometry, from: Plane, to: Plane) → Geometry", vector: "(vector: Vector, from: Plane, to: Plane) → Vector") },
        new("project", "Flatten onto a plane, straight down or along a direction.", "project(point(1m, 2m, 3m), world_xy)",
            [.. On((Plane plane) => Projection(plane, plane.ZAxis)), .. On((Plane plane, Vector3d direction) => Projection(plane, direction))])
            { Shows = [.. Flattened, .. Flattened] },
        new("transform", "Apply a transform to a copy.", "transform(origin, translation(:X))", On((Transform transform) => new Affine(transform)))
            { Shows = Each("(geometry: Geometry, transform: Transform) → Geometry", vector: "(vector: Vector, transform: Transform) → Vector") },

        new("translation", "A transform that moves by a vector.", "translation(:Y * 3m)", (Vector3d offset) => Translation(offset).ToTransform()),
        new("rotation", "A transform that turns around the vertical axis through a point, the normal of a plane, a line, or a " +
            "direction through the world origin. Without one, it turns around the world z axis.", "rotation(45deg)",
            (double angle, Pivot? around = null) => Rotation(angle, around).ToTransform()),
        new("scaling", "A transform that scales evenly from a point.", "scaling(origin, 2)",
            (Point3d center, double factor) => Scaling(center, factor).ToTransform()),
        new("mirroring", "A transform that mirrors to the other side of a plane.", "mirroring(world_yz)", (Plane plane) => Mirroring(plane).ToTransform()),
        new("orientation", "A transform that moves and turns from one plane to another.", "orientation(world_xy, world_yz)",
            (Plane from, Plane to) => Orientation(from, to).ToTransform()),
        new("inverse", "The transform that undoes another.", "inverse(translation(:X))", (Transform transform) => new Affine(transform).Inverse().ToTransform()),
        // Rhino uses column vectors. The first operation goes on the right.
        new("compose", "Apply the first transform, then the second.", "compose(translation(:X), scaling(origin, 2))",
            (Transform first, Transform second) => second * first),
    ];

    // What the four functions of On show.
    private static string[] Each(string geometry, string? point = null, string? vector = null) => [geometry, point ?? geometry, vector ?? geometry, geometry];

    // Every operation that makes a transform applies it in four ways: to one point or vector without boxing it
    // twice, to a whole list of them at once, and to any other shape. Moving a point needs no transform at all.
    private static Delegate[] On<A>(Func<A, Affine> make, Func<Point3d, A, Point3d>? point = null) =>
    [
        (Movable geometry, A a) => make(a).Of(geometry.Value),
        point ?? ((p, a) => make(a).Of(p)),
        (Vector3d vector, A a) => make(a).Of(vector),
        (ShapeRow row, A a) => make(a).Of(row)
    ];

    private static Delegate[] On<A, B>(Func<A, B, Affine> make, Func<Point3d, A, B, Point3d>? point = null) =>
    [
        (Movable geometry, A a, B b) => make(a, b).Of(geometry.Value),
        point ?? ((p, a, b) => make(a, b).Of(p)),
        (Vector3d vector, A a, B b) => make(a, b).Of(vector),
        (ShapeRow row, A a, B b) => make(a, b).Of(row)
    ];

    private static Delegate[] On<A, B, C>(Func<A, B, C, Affine> make, Func<Point3d, A, B, C, Point3d>? point = null) =>
    [
        (Movable geometry, A a, B b, C c) => make(a, b, c).Of(geometry.Value),
        point ?? ((p, a, b, c) => make(a, b, c).Of(p)),
        (Vector3d vector, A a, B b, C c) => make(a, b, c).Of(vector),
        (ShapeRow row, A a, B b, C c) => make(a, b, c).Of(row)
    ];

    private static Delegate[] On<A, B, C, D>(Func<A, B, C, D, Affine> make) =>
    [
        (Movable geometry, A a, B b, C c, D d) => make(a, b, c, d).Of(geometry.Value),
        (Point3d point, A a, B b, C c, D d) => make(a, b, c, d).Of(point),
        (Vector3d vector, A a, B b, C c, D d) => make(a, b, c, d).Of(vector),
        (ShapeRow row, A a, B b, C c, D d) => make(a, b, c, d).Of(row)
    ];

    private static object AlongNormal(object shape, double distance) => shape is Plane plane
        ? Translation(plane.ZAxis * distance).Of(shape)
        : throw new ArgumentException("Only a plane has its own direction. Add one, such as move(geometry, :Z, distance).");

    // A plane turns around its own origin, which stays exactly where it is.
    private static Plane Turn(Plane plane, double angle)
    {
        var (sin, cos) = Math.SinCos(angle);
        return VectorMath.Of(plane.Origin, plane.XAxis * cos + plane.YAxis * sin, plane.YAxis * cos - plane.XAxis * sin, plane.ZAxis);
    }

    private static Plane Turn(Plane plane, double angle, Vector3d axis)
    {
        var n = VectorMath.Unit(axis);
        return VectorMath.Frame(plane.Origin, VectorMath.Turn(plane.XAxis, n, angle), VectorMath.Turn(plane.YAxis, n, angle));
    }

    /// <summary>The transform that takes one point to another and does this to every direction.</summary>
    private static Affine Linear(Point3d from, Point3d to, Func<Vector3d, Vector3d> change)
    {
        Vector3d x = change(Vector3d.XAxis), y = change(Vector3d.YAxis), z = change(Vector3d.ZAxis);
        return new(x, y, z, new Vector3d(to) - (x * from.X + y * from.Y + z * from.Z));
    }

    internal static Affine Translation(Vector3d offset) => new(Vector3d.XAxis, Vector3d.YAxis, Vector3d.ZAxis, offset);

    internal static Affine Rotation(double angle, Pivot? around = null)
    {
        var pivot = around ?? new(Point3d.Origin, Vector3d.ZAxis);
        return Linear(pivot.Origin, pivot.Origin, v => VectorMath.Turn(v, pivot.Axis, angle));
    }

    internal static Affine Scaling(Point3d center, double factor)
    {
        if (!(factor > 0)) throw NotPositive();
        return new(Vector3d.XAxis * factor, Vector3d.YAxis * factor, Vector3d.ZAxis * factor, new Vector3d(center) * (1 - factor));
    }

    internal static Affine Scaling(Plane plane, double x, double y, double z)
    {
        if (!(x > 0 && y > 0 && z > 0)) throw NotPositive();
        return Linear(plane.Origin, plane.Origin, v =>
            plane.XAxis * (x * (plane.XAxis * v)) + plane.YAxis * (y * (plane.YAxis * v)) + plane.ZAxis * (z * (plane.ZAxis * v)));
    }

    private static ArgumentException NotPositive() =>
        new("A scale factor must be positive. Use mirror to flip a shape and project to flatten it.");

    internal static Affine Mirroring(Plane plane) =>
        Linear(plane.Origin, plane.Origin, v => v - plane.ZAxis * (2 * (plane.ZAxis * v)));

    internal static Affine Orientation(Plane from, Plane to) => Linear(from.Origin, to.Origin, v =>
        to.XAxis * (from.XAxis * v) + to.YAxis * (from.YAxis * v) + to.ZAxis * (from.ZAxis * v));

    internal static Affine Projection(Plane plane, Vector3d direction)
    {
        var d = VectorMath.Unit(direction);
        double slope = plane.ZAxis * d;
        if (Math.Abs(slope) < 1e-9) throw new ArgumentException("direction must not be parallel to the plane.");
        return Linear(plane.Origin, plane.Origin, v => v - d * (plane.ZAxis * v / slope));
    }
}
