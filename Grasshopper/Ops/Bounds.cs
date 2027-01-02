using Rhino.Geometry;

namespace Slg;

/// <summary>Bounding boxes of every shape. Only Rhino's own curves, surfaces and meshes ask the kernel.</summary>
internal static class BoundsKit
{
    internal static readonly Op[] All =
    [
        new("bounds", "The smallest box around each shape, along the world axes or those of a plane.", "bounds(circle(2m))",
            (object geometry) => new Box(Plane.WorldXY, Of(geometry, Plane.WorldXY)),
            (object geometry, Plane plane) => new Box(plane, Of(geometry, plane)))
            { Shows = [.. Enumerable.Repeat("(geometry: Geometry, [plane: Plane]) → Box", 2)] },
        new("bounds_all", "One box around everything in a list.", "bounds_all([circle(2m), point(3m, 0, 1m)])", Together)
            { Shows = ["(items: Geometry[], [plane: Plane]) → Box"] },
    ];

    private static object Together(object[] items, Plane? plane = null)
    {
        var frame = plane ?? Plane.WorldXY;
        BoundingBox? all = null;
        Visit(items, 0);
        return all is { } box ? new Box(frame, box) : Array.Empty<object>();

        void Visit(object[] list, int depth)
        {
            if (depth > 128) throw new ArgumentException("The list is nested too deeply.");
            foreach (var item in list)
            {
                if (item is object[] inner) { Visit(inner, depth + 1); continue; }
                var box = Of(item, frame);
                if (all is { } known) box.Union(known);
                all = box;
            }
        }
    }

    // The geometry itself goes into the coordinates of the plane. Turning a finished box would make it larger.
    private static BoundingBox Of(object item, in Plane frame)
    {
        var box = new Extents(frame);
        switch (item)
        {
            case Point3d point: box.Add(point); break;
            case Line line:
                box.Add(line.From);
                box.Add(line.To);
                break;
            case Rectangle3d rectangle:
                for (int i = 0; i < 4; i++) box.Add(rectangle.Corner(i));
                break;
            case Circle circle: return Round(circle, frame);
            case Arc arc: return OvalPath.Bounds(arc.Plane, arc.Radius, arc.Radius, arc.AngleDomain.T0, arc.AngleDomain.T1 - arc.AngleDomain.T0, frame);
            case PolyMesh mesh: box.Add(mesh.Vertices); break;
            case Box b:
                for (int i = 0; i < 8; i++) box.Add(b.PointAt(i & 1, i >> 1 & 1, i >> 2 & 1));
                break;
            case Sphere sphere:
                var reach = new Vector3d(sphere.Radius, sphere.Radius, sphere.Radius);
                var center = sphere.Center - frame.Origin;
                var middle = new Point3d(center * frame.XAxis, center * frame.YAxis, center * frame.ZAxis);
                return new(middle - reach, middle + reach);
            case Cylinder cylinder:
                if (!cylinder.IsFinite) throw new ArgumentException("bounds needs a cylinder with a height.");
                var ends = Round(cylinder.CircleAt(cylinder.Height1), frame);
                ends.Union(Round(cylinder.CircleAt(cylinder.Height2), frame));
                return ends;
            case GeometryBase geometry:
                var found = GeometrySolveCache.Bounds(geometry, frame);
                return found.IsValid ? found : throw new ArgumentException("This geometry has no size to measure.");
            default:
                return CurvePath.Of(item)?.Bounds(frame)
                    ?? throw new ArgumentException($"bounds needs geometry, received {Geometry.TypeName(item.GetType()) ?? "something else"}.");
        }
        return box.Box;
    }

    private static BoundingBox Round(in Circle circle, in Plane frame) =>
        OvalPath.Bounds(circle.Plane, circle.Radius, circle.Radius, 0, Math.Tau, frame);
}
