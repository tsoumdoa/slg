using Rhino.Geometry;

namespace Slg;

/// <summary>Lines on a mesh: cuts by planes, open borders and the cells around vertices.</summary>
internal static class MeshSections
{
    internal static PolyPath[] Cut(PolyMesh mesh, Plane plane)
    {
        var mt = mesh.Topology;
        var heights = Heights(mt, plane.Origin, VectorMath.Unit(plane.ZAxis), out double low, out double high);
        if (low > 0 || high < 0) return [];
        var all = new int[mesh.FaceCount];
        for (int i = 0; i < all.Length; i++) all[i] = i;
        var paths = new List<PolyPath>();
        Cut(mt, heights, 0, all, new PathJoiner(), paths);
        return [.. paths];
    }

    internal static PolyPath[] Contours(PolyMesh mesh, double spacing, Vector3d direction)
    {
        if (!(spacing > 0)) throw new ArgumentException("spacing must be positive.");
        var mt = mesh.Topology;
        // In units of the spacing every contour is a whole number.
        var heights = Heights(mt, Point3d.Origin, VectorMath.Unit(direction) / spacing, out double low, out double high);
        double first = Math.Ceiling(low), last = Math.Floor(high);
        if (last < first) return [];
        if (last - first > 100_000) throw new ArgumentException($"spacing would give {last - first + 1:0} contours. Up to 100000 are possible.");
        int levels = (int)(last - first) + 1;

        // List the faces that each level can touch.
        var range = new (int From, int To)[mesh.FaceCount];
        var start = new int[levels + 1];
        long total = 0;
        for (int i = 0; i < range.Length; i++)
        {
            range[i] = (0, -1);
            if (mt.Sides(i) == 0) continue;
            double a = double.MaxValue, b = double.MinValue;
            for (int k = 0; k < 4; k++)
            {
                double h = heights[mt.Corners[4 * i + k]];
                a = Math.Min(a, h);
                b = Math.Max(b, h);
            }
            range[i] = ((int)(Math.Ceiling(a) - first), (int)(Math.Floor(b) - first));
            total += Math.Max(0, range[i].To - range[i].From + 1);
        }
        ExpansionBudget.Reserve(total);
        foreach (var (from, to) in range) for (int level = from; level <= to; level++) start[level + 1]++;
        for (int i = 0; i < levels; i++) start[i + 1] += start[i];
        var fill = start[..^1];
        var faces = new int[total];
        for (int i = 0; i < range.Length; i++)
            for (int level = range[i].From; level <= range[i].To; level++) faces[fill[level]++] = i;

        var found = new List<PolyPath>[levels];
        Work.For(levels, (int)Math.Min(1_000_000, 50 * total / levels), (from, to) =>
        {
            var joiner = new PathJoiner();
            for (int i = from; i < to; i++)
                Cut(mt, heights, first + i, faces.AsSpan(start[i], start[i + 1] - start[i]), joiner, found[i] = []);
        });
        return [.. found.SelectMany(paths => paths)];
    }

    // Distances from a plane. Those that only differ from a whole number by rounding are exactly there,
    // so a cut along an edge or through a corner stays clean.
    private static double[] Heights(MeshTopology mt, Point3d origin, Vector3d normal, out double low, out double high)
    {
        var heights = new double[mt.Points.Length];
        double scale = Math.Abs(normal.X) + Math.Abs(normal.Y) + Math.Abs(normal.Z);
        (low, high) = (double.MaxValue, double.MinValue);
        for (int i = 0; i < heights.Length; i++)
        {
            var offset = mt.Points[i] - origin;
            double height = offset * normal, level = Math.Round(height);
            double rounding = 1e-13 * scale * (Math.Abs(offset.X) + Math.Abs(offset.Y) + Math.Abs(offset.Z));
            heights[i] = Math.Abs(height - level) <= rounding ? level : height;
            low = Math.Min(low, heights[i]);
            high = Math.Max(high, heights[i]);
        }
        return heights;
    }

    private static void Cut(MeshTopology mt, double[] heights, double level, ReadOnlySpan<int> faces, PathJoiner joiner, List<PolyPath> paths)
    {
        int before = paths.Count;
        Cut(mt, heights, level, faces, joiner, paths, false);
        // A flat side at this height is cut when the mesh lies below it. Look at the other side as well,
        // so the base of a box has an outline like its top.
        if (paths.Count == before) Cut(mt, heights, level, faces, joiner, paths, true);
    }

    private static void Cut(MeshTopology mt, double[] heights, double level, ReadOnlySpan<int> faces, PathJoiner joiner, List<PolyPath> paths, bool strict)
    {
        var source = (mt, heights, level);
        Span<int> nodes = stackalloc int[4];
        foreach (int face in faces)
        {
            int sides = mt.Sides(face), count = 0;
            bool firstRises = false;
            for (int k = 0; k < sides; k++)
            {
                int side = 4 * face + k;
                bool a = Above(heights[mt.Corners[side]]), b = Above(heights[mt.Corners[mt.After(side)]]);
                if (a == b) continue;
                if (count == 0) firstRises = b;
                nodes[count++] = joiner.Node(mt.EdgeOf[side], source, static (s, edge) => Crossing(s.mt, s.heights, s.level, edge));
            }
            // Rising and falling sides alternate. Going from a falling to a rising one keeps the material on
            // the left, seen from above. A twisted quad is cut twice, once around each raised corner.
            for (int rise = firstRises ? 0 : 1; rise < count; rise += 2) joiner.Add(nodes[(rise + 1) % count], nodes[rise]);
        }
        joiner.Take(paths);

        bool Above(double h) => strict ? h > level : h >= level;
    }

    private static Point3d Crossing(MeshTopology mt, double[] heights, double level, int edge)
    {
        int from = mt.From[edge], to = mt.To[edge];
        double a = heights[from], b = heights[to];
        Point3d p = mt.Points[from], q = mt.Points[to];
        if (a == level) return p;
        if (b == level) return q;
        double t = (level - a) / (b - a);
        return new(p.X + t * (q.X - p.X), p.Y + t * (q.Y - p.Y), p.Z + t * (q.Z - p.Z));
    }

    internal static PolyPath[] Boundary(PolyMesh mesh)
    {
        var mt = mesh.Topology;
        var joiner = new PathJoiner();
        for (int e = 0; e < mt.EdgeCount; e++)
        {
            if (mt.Uses[e] != 1) continue;
            int from = joiner.Node(mt.From[e], mt, static (t, point) => t.Points[point]);
            joiner.Add(from, joiner.Node(mt.To[e], mt, static (t, point) => t.Points[point]));
        }
        var paths = new List<PolyPath>();
        joiner.Take(paths);
        return [.. paths];
    }

    /// <summary>One cell per vertex through the centers of its faces. At an open border it also follows
    /// the border, so that the cells cover the whole mesh.</summary>
    internal static PolyPath[] Dual(PolyMesh mesh)
    {
        var mt = mesh.Topology;
        mt.RequireSimple();
        // The corners at each point, as ranges of one array.
        var start = new int[mt.Points.Length + 1];
        for (int side = 0; side < mt.EdgeOf.Length; side++) if (mt.EdgeOf[side] >= 0) start[mt.Corners[side] + 1]++;
        for (int i = 0; i < mt.Points.Length; i++) start[i + 1] += start[i];
        var fill = start[..^1];
        var corners = new int[start[^1]];
        for (int side = 0; side < mt.EdgeOf.Length; side++) if (mt.EdgeOf[side] >= 0) corners[fill[mt.Corners[side]]++] = side;

        var centers = new Point3d[mesh.FaceCount];
        for (int i = 0; i < centers.Length; i++) if (mt.Sides(i) > 0) centers[i] = mt.Center(i);
        var used = new bool[mt.EdgeOf.Length];
        var cells = new List<PolyPath>(mt.Points.Length);
        var cell = new List<Point3d>();
        for (int point = 0; point < mt.Points.Length; point++)
            for (int i = start[point]; i < start[point + 1]; i++)
            {
                if (used[corners[i]]) continue;
                // Turn back to the border, if there is one, and then collect the faces the other way around.
                int first = corners[i], arrived = first;
                while (mt.Across(arrived) is var back and >= 0)
                {
                    int corner = CornerAt(back, point);
                    arrived = Leaving(corner, back);
                    if (corner == corners[i]) break;
                    first = corner;
                }
                int at = first, side = first;
                cell.Clear();
                if (mt.Across(arrived) < 0)
                {
                    cell.Add(mt.Points[point]);
                    cell.Add(Halfway(arrived));
                    side = arrived;
                }
                while (true)
                {
                    used[at] = true;
                    cell.Add(centers[at / 4]);
                    side = Leaving(at, side);
                    int next = mt.Across(side);
                    if (next < 0) { cell.Add(Halfway(side)); break; }
                    at = CornerAt(next, point);
                    side = next;
                    if (used[at]) break;
                }
                // Two faces back to back leave nothing to enclose.
                if (cell.Count < 3) continue;
                cell.Add(cell[0]);
                cells.Add(new PolyPath([.. cell]));
            }
        return [.. cells];

        int CornerAt(int side, int point) => mt.Corners[side] == point ? side : mt.After(side);
        // The other of the two sides that meet at a corner.
        int Leaving(int corner, int side) => side == corner ? mt.Before(corner) : corner;
        Point3d Halfway(int side) => MeshTopology.Middle(mt.Points[mt.From[mt.EdgeOf[side]]], mt.Points[mt.To[mt.EdgeOf[side]]]);
    }
}
