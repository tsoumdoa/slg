using Rhino.Geometry;

namespace Slg;

/// <summary>Vectors operations: arithmetic, transforms and frames.</summary>
internal static class VectorKit
{
    internal static readonly Op[] All =
    [
        new("lerp", "Blend from one point or vector to another.", "lerp(origin, point(4, 0), 0.5)",
            (Point3d a, Point3d b, double t) => (1 - t) * a + t * b,
            (Vector3d a, Vector3d b, double t) => (1 - t) * a + t * b),
    ];
}
