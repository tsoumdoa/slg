using Rhino.Geometry;

namespace Slg;

/// <summary>Spatial operations: nearest neighbors, triangulation, clustering and paths.</summary>
internal static class SpatialKit
{
    internal static readonly Op[] All =
    [
        new("closest_point", "The point on a plane closest to another point.", "closest_point(world_yz, point(1m, 2m, 3m))",
            (Plane plane, Point3d point) => plane.ClosestPoint(point)),
    ];
}
