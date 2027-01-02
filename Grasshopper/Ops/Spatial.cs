using Rhino.Geometry;

namespace Slg;

/// <summary>Spatial operations: nearest neighbors, triangulation, clustering and paths.</summary>
internal static class SpatialKit
{
    internal static readonly Op[] All =
    [
        new("closest_point", "The nearest point of a list.",
            "closest_point([origin, point(3m, 0)], point(2m, 1m))", ClosestPoint)
            { Shows = ["(points: Point[], point: Point) → Point"] },
        // After the list, since a point also works as a plane.
        new("closest_point", "The point on a plane closest to another point.", "closest_point(world_yz, point(1m, 2m, 3m))",
            (Plane plane, Point3d point) => plane.ClosestPoint(point)),
        new("nearest_indices", "Find the positions in the list of the points nearest to a target, nearest first.",
            "nearest_indices([origin, point(3m, 0), point(1m, 0)], origin, 2)", NearestIndices),
        new("neighbors", "List for every point the positions of the other points within a radius.",
            "neighbors([origin, point(1m, 0), point(5m, 0)], 2m)", Neighbors),
        new("distinct", "Keep the first of every group of points that are closer than a tolerance.",
            "distinct([origin, point(1mm, 0), point(1m, 0)], 5mm)", Distinct),
        new("proximity", "Draw lines from every point to its nearest neighbors, each line once.",
            "proximity([origin, point(1m, 0), point(5m, 0)], 1)", Proximity),
        new("delaunay", "Connect points with triangles in the world XY plane, keeping their heights.",
            "delaunay([origin, point(4m, 0), point(4m, 3m, 1m), point(0, 3m)])", Delaunay),
        new("voronoi", "Divide an outline into one closed curve per point, around what is closest to it. Of a cell that a dent in the outline cuts apart, the largest part stays.",
            "voronoi([point(1m, 1m), point(3m, 2m)], rec(4m, 3m))",
            (Point3d[] points, PlanarRegion outline) => Voronoi.Cells(points, outline)),
        new("relax", "Spread points evenly by moving each to the center of its Voronoi cell, again and again.",
            "relax([point(1m, 1m), point(2m, 1m)], rec(4m, 3m))",
            (Point3d[] points, PlanarRegion outline, int count = 10) => Voronoi.Relax(points, outline, count)),
        new("scatter", "Place random points inside closed outlines or a box, or on a mesh. An outline inside another one is a hole.", "scatter(rec(4m, 3m), 20)",
            (OutlineSet outlines, int count, int seed = 0) => Scattering.InOutlines(outlines, count, seed),
            (Box box, int count, int seed = 0) => Scattering.InBox(box, count, seed),
            (PolyMesh mesh, int count, int seed = 0) => Scattering.OnMesh(mesh, count, seed)),
        new("poisson_disc", "Fill closed outlines with random points that keep a distance and leave no gaps. An outline inside another one is a hole.", "poisson_disc(rec(4m, 3m), 50cm)",
            (OutlineSet outlines, double distance, int seed = 0) => Scattering.PoissonDisc(outlines, distance, seed)),
        new("hex_grid", "Make rows of centers for hexagons with two corners along X, as polygon(p, size, 6) draws them.",
            "hex_grid(3, 4, 1m)", Scattering.HexGrid),
        new("cluster", "Sort points into groups that lie close together.",
            "cluster([origin, point(9m, 0), point(1m, 0), point(8m, 0)], 2)",
            (Point3d[] points, int count, int seed = 0) => Scattering.Cluster(points, count, seed)),
        new("pack_circles", "Fill closed outlines with circles of varied size, or push circles apart until none overlap. An outline inside another one is a hole.", "pack_circles(rec(4m, 3m), 20)",
            (OutlineSet outlines, int count, int seed = 0) => Packing.FillWithCircles(outlines, count, seed),
            (Point3d[] centers, double[] radii, Units units) => Packing.PushApart(centers, radii, units)),
        new("pack_rectangles", "Place rectangles on a strip of the given width, turning them where that saves length.",
            "pack_rectangles([rec(3m, 2m), rec(1m, 4m), rec(2m, 2m)], 5m)",
            (Rectangle3d[] rectangles, double width, double gap = 0) => Packing.OnStrip(rectangles, width, gap)),
        new("shortest_path", "Find the shortest way along curves that meet at their ends, or along the edges of a mesh.",
            "shortest_path([line(origin, point(3m, 0)), line(point(3m, 0), point(3m, 2m))], origin, point(3m, 2m))",
            (Network edges, Point3d from, Point3d to, Units units) => edges.ShortestPath(from, to, units),
            (PolyMesh mesh, Point3d from, Point3d to, Units units) => Network.ShortestPath(mesh, from, to, units))
            { Shows = ["(edges: Curve[], from: Point, to: Point) → Curve", "(mesh: Mesh, from: Point, to: Point) → Curve"] },
        new("spanning_tree", "Connect all points with the shortest possible set of lines.",
            "spanning_tree([origin, point(3m, 0), point(3m, 2m)])", (PointTree points) => Network.SpanningTree(points)),
    ];

    // An empty list has no nearest point, so the result is empty too.
    private static object ClosestPoint(PointTree points, Point3d point) =>
        points.Nearest(point) is >= 0 and var i ? points.Points[i] : Array.Empty<object>();

    private static int[] NearestIndices(PointTree points, Point3d target, int count = 1)
    {
        if (count < 1) throw new ArgumentException("count must be at least 1.");
        ExpansionBudget.Check(Math.Min(count, points.Count));
        return points.Nearest(target, count);
    }

    private static int[][] Neighbors(PointTree points, double radius, Units units)
    {
        if (!(radius > 0)) throw new ArgumentException("radius must be positive.");
        // Points on a grid as wide as the radius are neighbors, whichever way their coordinates were rounded.
        double reach = radius + units.Tolerance;
        var rows = new int[points.Count][];
        long total = 0;
        const long limit = 2_000_000;
        Work.For(rows.Length, 500, (from, to) =>
        {
            var found = new List<int>();
            for (int i = from; i < to && Volatile.Read(ref total) <= limit; i++)
            {
                found.Clear();
                points.Within(points.Points[i], reach, found);
                found.Remove(i);
                found.Sort();
                rows[i] = [.. found];
                Interlocked.Add(ref total, found.Count);
            }
        });
        ExpansionBudget.Check(total);
        return rows;
    }

    private static Point3d[] Distinct(PointTree points, double tolerance)
    {
        if (!(tolerance >= 0)) throw new ArgumentException("tolerance must not be negative.");
        return points.Distinct(tolerance);
    }

    private static Line[] Proximity(PointTree points, int count)
    {
        if (count < 1) throw new ArgumentException("count must be at least 1.");
        // A line needs two different places, so repeated points count once.
        var tree = new PointTree(points.Distinct(0));
        count = Math.Min(count, tree.Count - 1);
        if (count < 1) return [];
        ExpansionBudget.Check((long)tree.Count * count);
        var near = new int[tree.Count][];
        Work.For(near.Length, 500, (from, to) =>
        {
            // The nearest of all is the point itself.
            for (int i = from; i < to; i++) near[i] = tree.Nearest(tree.Points[i], count + 1)[1..];
        });
        var lines = new List<Line>();
        for (int i = 0; i < near.Length; i++)
            foreach (int j in near[i])
                if (j > i || Array.IndexOf(near[j], i) < 0) lines.Add(new(tree.Points[i], tree.Points[j]));
        return [.. lines];
    }

    private static PolyMesh Delaunay(Point3d[] points)
    {
        var flat = new Triangulation(Array.ConvertAll(points, p => new Point2d(p.X, p.Y)));
        if (!flat.HasTriangles)
            throw new ArgumentException("points must include three that are not on one line, seen from above.");
        // Only the first of several points above each other can be a corner.
        var vertex = new int[points.Length];
        var vertices = new List<Point3d>(points.Length);
        for (int i = 0; i < points.Length; i++)
        {
            if (flat.Firsts[i] != i) continue;
            vertex[i] = vertices.Count;
            vertices.Add(points[i]);
        }
        var corners = flat.Triangles();
        var faces = new int[corners.Length / 3 * 4];
        for (int t = 0; t < corners.Length / 3; t++)
        {
            for (int k = 0; k < 3; k++) faces[4 * t + k] = vertex[corners[3 * t + k]];
            faces[4 * t + 3] = faces[4 * t + 2];
        }
        return new([.. vertices], faces);
    }
}
